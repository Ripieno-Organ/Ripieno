namespace Ripieno.ScoreWriter.Model;

/// <summary>Operazioni su una voce di una battuta: la voce e' sempre piena (note + pause = lunghezza battuta).</summary>
public static class VoiceOps
{
    public static List<int> Starts(List<MusicEvent> v)
    {
        var r = new List<int>(v.Count);
        int t = 0;
        foreach (var e in v) { r.Add(t); t += e.Ticks; }
        return r;
    }

    public static int Total(List<MusicEvent> v) => v.Sum(e => e.Ticks);

    /// <summary>Indice dell'evento che inizia esattamente a <paramref name="tick"/>, -1 se nessuno.</summary>
    public static int IndexStartingAt(List<MusicEvent> v, int tick)
    {
        int t = 0;
        for (int i = 0; i < v.Count; i++) { if (t == tick) return i; t += v[i].Ticks; if (t > tick) break; }
        return -1;
    }

    /// <summary>Indice dell'evento che contiene <paramref name="tick"/>.</summary>
    public static int IndexContaining(List<MusicEvent> v, int tick)
    {
        int t = 0;
        for (int i = 0; i < v.Count; i++) { int en = t + v[i].Ticks; if (tick >= t && tick < en) return i; t = en; }
        return -1;
    }

    public static List<MusicEvent> RestsFor(int ticks) =>
        Dur.Decompose(ticks).Select(d => MusicEvent.Rest(d.Type, d.Dots)).ToList();

    /// <summary>Rests filling <paramref name="ticks"/> from <paramref name="start"/>, split on the beats of the metre.</summary>
    public static List<MusicEvent> RestsFor(int start, int ticks, Meter meter) =>
        Dur.SplitAt(start, ticks, meter, rest: true).Select(d => MusicEvent.Rest(d.Type, d.Dots)).ToList();

    /// <summary>Gruppi irregolari (terzine) come intervalli [indiceInizio, indiceFine] e tick.</summary>
    public static List<(int First, int Last, int Start, int End)> TupletGroups(List<MusicEvent> v)
    {
        var res = new List<(int, int, int, int)>();
        var starts = Starts(v);
        int i = 0;
        while (i < v.Count)
        {
            var e = v[i];
            if (e.Tuplet == null) { i++; continue; }
            int groupLen = e.Tuplet.Normal * Dur.Base(e.Type);
            int first = i, acc = 0;
            while (i < v.Count && v[i].Tuplet != null && acc < groupLen) { acc += v[i].Ticks; i++; }
            res.Add((first, i - 1, starts[first], starts[first] + acc));
        }
        return res;
    }

    /// <summary>Divide un evento in pezzi legati che durano in tutto <paramref name="ticks"/>.</summary>
    public static List<MusicEvent> SplitHead(MusicEvent ev, int ticks) => SplitHead(ev, 0, ticks, null);

    /// <summary>Like <see cref="SplitHead(MusicEvent, int)"/>, the pieces split on the beats when the place and metre are known.</summary>
    public static List<MusicEvent> SplitHead(MusicEvent ev, int start, int ticks, Meter? meter)
    {
        if (ev.IsRest) return meter is Meter mr ? RestsFor(start, ticks, mr) : RestsFor(ticks);
        var parts = meter is Meter mn ? Dur.SplitAt(start, ticks, mn, rest: false) : Dur.Decompose(ticks);
        var res = new List<MusicEvent>();
        for (int i = 0; i < parts.Count; i++)
        {
            var p = ev.Clone();
            p.Type = parts[i].Type; p.Dots = parts[i].Dots; p.Tuplet = null; p.FixedTicks = null;
            bool last = i == parts.Count - 1;
            foreach (var n in p.Notes) n.Tie = !last;
            p.SlurStop = false;
            if (i > 0) { p.SlurStart = false; p.Text = null; p.Dynamic = null; p.Fermata = false; p.Wedge = WedgeType.None; p.Ottava = 0; p.Fingering = null; p.Pedal = PedalMark.None; }
            if (!last) { p.WedgeStop = false; p.OttavaStop = false; }
            res.Add(p);
        }
        return res;
    }

    static void ExpandPartialTuplets(List<MusicEvent> v, int start, int end, Meter? meter)
    {
        foreach (var g in TupletGroups(v).OrderByDescending(g => g.First))
        {
            bool intersects = g.Start < end && g.End > start;
            bool covered = start <= g.Start && g.End <= end;
            if (!intersects || covered) continue;
            v.RemoveRange(g.First, g.Last - g.First + 1);
            v.InsertRange(g.First, Rests(g.Start, g.End - g.Start, meter));
        }
    }

    /// <summary>Scrive <paramref name="e"/> a partire da <paramref name="start"/> sovrascrivendo quello che c'e'.</summary>
    public static void Overwrite(List<MusicEvent> v, int measureLen, int start, MusicEvent e, Meter? meter = null)
    {
        if (Total(v) < measureLen) v.AddRange(Rests(Total(v), measureLen - Total(v), meter));
        int end = start + e.Ticks;
        ExpandPartialTuplets(v, start, end, meter);
        var starts = Starts(v);
        var res = new List<(int Start, MusicEvent Ev)>();
        for (int i = 0; i < v.Count; i++)
        {
            int st = starts[i], en = st + v[i].Ticks;
            if (en <= start || st >= end) { res.Add((st, v[i])); continue; }
            if (st < start)
            {
                int pos = st;
                foreach (var piece in SplitHead(v[i], st, start - st, meter)) { res.Add((pos, piece)); pos += piece.Ticks; }
            }
            if (en > end)
            {
                int pos = end;
                foreach (var r in Rests(end, en - end, meter)) { res.Add((pos, r)); pos += r.Ticks; }
            }
        }
        res.Add((start, e));
        v.Clear();
        v.AddRange(res.OrderBy(x => x.Start).Select(x => x.Ev));
    }

    static List<MusicEvent> Rests(int start, int ticks, Meter? meter) => meter is Meter m ? RestsFor(start, ticks, m) : RestsFor(ticks);

    /// <summary>Adatta la voce a una nuova lunghezza di battuta (tronca o riempie con pause).</summary>
    public static void Fit(List<MusicEvent> v, int len, bool isVoice1, Meter? meter = null)
    {
        if (v.Count == 0) { if (isVoice1) v.Add(MusicEvent.MeasureRest(len)); return; }
        if (v.Count == 1 && v[0].IsMeasureRest) { v[0].FixedTicks = len; return; }
        int total = Total(v);
        if (total < len) { v.AddRange(Rests(total, len - total, meter)); return; }
        if (total == len) return;
        var res = new List<MusicEvent>();
        int t = 0;
        foreach (var e in v)
        {
            if (t >= len) break;
            if (t + e.Ticks <= len) res.Add(e);
            else res.AddRange(SplitHead(e, t, len - t, meter));
            t += e.Ticks;
        }
        v.Clear(); v.AddRange(res);
    }

    public static bool AllRests(List<MusicEvent> v) => v.All(e => e.IsRest);
}
