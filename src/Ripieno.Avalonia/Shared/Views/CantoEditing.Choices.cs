using System.IO;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Score;
using Ripieno.Player.Services;

namespace Ripieno.Player.Views;

/// <summary>
/// The choices of the canto editor asked in a box: the pedal, the hands of an organ piece, the attack and the written
/// introduction, the accompaniment of a bare melody, the staff written for the feet.
/// </summary>
public sealed partial class CantoEditing
{
    /// <summary>The voicing of this canto's staves as any organ with a pedal would play it (for the names shown only).</summary>
    private HymnVoicing PedalPlan(int? choice) => Canto.MusicOnly
        ? HymnVoicing.PlanOrganPiece(Song, 3, hasPedals: true, main: 1, secondManual: 2, choice, Canto.SecondManualTrack, IsTrio)
        : HymnVoicing.Plan(Song, ["Pedale", "Manuale"], hasPedals: true, mainManual: 1, pedalTrack: choice);

    private bool IsTrio => System.IO.Path.GetFileNameWithoutExtension(Path).Contains("trio", StringComparison.OrdinalIgnoreCase);

    private string StaffName(int track) => L.F("rigo {0} «{1}»", PedalPlan(null).PlayedTracks.ToList().IndexOf(track) + 1, Song.TrackNames[track].Trim());

    // ------------------------------------------------------------------ labels

    public string PedalLabel => L.F("Pedaliera: {0}", PedalText());
    public string AttackLabel => L.F("Attacco: {0}", AttackText());
    public string HandsLabel => L.F("Mani: {0}", HandsText());

    /// <summary>An organ piece shows its hands' keyboards instead of the attack it never has; a score Ripieno writes into can get its introduction written.</summary>
    public bool ShowsHands => Canto.MusicOnly;
    public bool ShowsAttack => !Canto.MusicOnly;
    public bool ShowsWriteIntro => !Canto.MusicOnly && MusicEditable;

    private string PedalText()
    {
        int auto = PedalPlan(null).PedalTrack;
        return Canto.PedalTrack switch
        {
            null => auto >= 0 ? L.F("automatica ({0})", StaffName(auto)) : L.T("automatica (nessuna)"),
            < 0 => L.T("nessuna"),
            int t when t < Song.TrackNames.Count => StaffName(t),
            _ => L.T("nessuna"),
        };
    }

    private string AttackText() => Canto.EffectiveAttack switch
    {
        CantoAttack.Introduzione => L.T("introduzione segnata"),
        CantoAttack.Battute => Canto.AttackBars == 1 ? L.T("prima battuta") : L.F("prime {0} battute", Canto.AttackBars),
        CantoAttack.Inventato => L.T("inventato da Ripieno"),
        _ => Canto.MusicOnly ? L.T("nessuno (solo musica)") : L.T("nessuno"),
    };

    private string HandsText()
    {
        var plan = PedalPlan(Canto.PedalTrack);
        int second = plan.SecondManual >= 0 ? plan.PlayedTracks.FirstOrDefault(t => plan.ManualsFor(t) is [2], -1) : -1;
        return second >= 0 ? L.F("due tastiere ({0} sulla seconda)", StaffName(second)) : L.T("una tastiera");
    }

    // ------------------------------------------------------------------ hands and pedal

    /// <summary>
    /// «Mani…» for an organ piece (7 Nov 2026, user: Bach on several manuals and the pedal): both hands on the main
    /// manual, or one staff on a second manual as in a trio.
    /// </summary>
    public async Task ChooseHands()
    {
        var plan = PedalPlan(Canto.PedalTrack);
        var staves = plan.PlayedTracks.Where(t => t != plan.PedalTrack).Take(6).ToList();
        var answers = new List<string> { (IsTrio ? L.T("Automatico (trio: due tastiere)") : L.T("Automatico (una tastiera)")), L.T("Una tastiera per le due mani") };
        answers.AddRange(staves.Select(t => L.F("Sulla seconda tastiera il {0}", StaffName(t))));
        answers.Add(L.T("Annulla"));
        int answer = await _boxes.Ask(L.T("Tastiere delle mani"),
            L.T("Nei preludi e nelle fughe le mani suonano sulla stessa tastiera; nei trii e nei corali con il canto in evidenza una mano va su un'altra tastiera, con un altro suono."),
            answers.ToArray());
        if (answer < 0 || answer == answers.Count - 1) return;
        Canto.SecondManualTrack = answer switch { 0 => null, 1 => -1, _ => staves[answer - 2] };
        Changed();
    }

    /// <summary>
    /// «Pedaliera…» (6 Nov 2026, user: the hymns without a pedal staff were played with the pedal): automatic = the
    /// pedal only for a staff written for the feet; none = every staff on one keyboard; or the staff the feet take.
    /// </summary>
    public async Task ChoosePedal()
    {
        var staves = PedalPlan(null).PlayedTracks.Take(6).ToList();
        var answers = new List<string> { L.T("Automatica"), L.T("Nessuna: tutto su una tastiera") };
        answers.AddRange(staves.Select(t => L.F("Al pedale il {0}", StaffName(t))));
        // A score for the hands alone can get a staff for the feet written by Ripieno (17 Nov 2026)
        var (canWrite, written) = WrittenPedalState();
        int write = canWrite ? answers.Count : -1;
        if (canWrite) answers.Add(written ? L.T("Riscrivi il rigo della pedaliera") : L.T("Scrivi un rigo per la pedaliera"));
        int remove = written ? answers.Count : -1;
        if (written) answers.Add(L.T("Togli il rigo scritto da Ripieno"));
        answers.Add(L.T("Annulla"));
        int answer = await _boxes.Ask(L.T("Pedaliera"),
            L.T("Un organista suona la pedaliera solo quando la partitura ha il suo rigo. «Automatica» fa così; se no scegli tu quale rigo va al pedale.")
                + (canWrite && !written ? " " + L.T("Se il brano è scritto per le sole mani, Ripieno può scrivere un rigo per la pedaliera: il basso di quello che suonano le mani, che poi vedi e correggi sulla partitura.") : ""),
            answers.ToArray());
        if (answer < 0 || answer == answers.Count - 1) return;
        if (answer == write || answer == remove) { await WritePedal(remove: answer == remove); return; }
        Canto.PedalTrack = answer == 0 ? null : answer == 1 ? -1 : staves[answer - 2];
        Changed();
    }

    /// <summary>Whether Ripieno can write a staff for the feet under this score, and whether it already did.</summary>
    private (bool CanWrite, bool Written) WrittenPedalState()
    {
        try
        {
            if (!StanzaWords.CanEdit(Path)) return (false, false);
            byte[] music = StanzaWords.LoadMusic(Path);
            // The feet of an accompaniment written by Ripieno are its bass: asked with «Accompagnamento…», not here
            return (MelodyAccompaniment.CanAddPedal(music), MelodyAccompaniment.HasWrittenPedal(music) && !MelodyAccompaniment.PedalOfAccompaniment(music));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return (false, false); }
    }

    /// <summary>
    /// The staff for the feet written into the score (or taken away): the bass of what the hands play. The pedal choice
    /// goes back to automatic, which sends a staff named «Pedale» to the feet.
    /// </summary>
    private async Task WritePedal(bool remove)
    {
        if (LoadMusicBytes() is not { } music) return;
        try
        {
            byte[] changed = remove ? MelodyAccompaniment.RemovePedal(music) : MelodyAccompaniment.AddPedal(music);
            if (!WriteMusic(changed)) return;
            PushUndo(music);
            Unpick();
            Canto.PedalTrack = null;
            Changed();
            ShowHint(remove ? L.T("Rigo della pedaliera tolto.") : L.T("Rigo della pedaliera scritto in fondo alla partitura: ascoltalo con «Prova il canto»."));
        }
        catch (InvalidDataException ex)
        {
            await _boxes.Ask(L.T("Pedaliera"), ex.Message, L.T("Va bene"));
        }
    }

    // ------------------------------------------------------------------ the stops a part has of its own

    /// <summary>«Ritornello: come le strofe», «Ultima strofa: Ripieno», «Ritornello: registri memorizzati».</summary>
    public string PartLabel(CantoPart part) =>
        part == CantoPart.Ritornello ? L.F("Ritornello: {0}", PartText(part)) : L.F("Ultima strofa: {0}", PartText(part));

    /// <summary>A refrain's stops only where a refrain is marked; an organ piece has no parts.</summary>
    public bool ShowsPart(CantoPart part) => !Canto.MusicOnly && (part != CantoPart.Ritornello || HasRefrain);

    private static string PartAsRest(CantoPart part) => part == CantoPart.Ritornello ? L.T("come le strofe") : L.T("come le altre");

    private string PartText(CantoPart part)
    {
        if (Canto.RegistrationFor(part, Session.OrganName) != null) return L.T("registri memorizzati");
        return Canto.SoundOf(part) is { } sound ? L.T(Sounds.First(s => s.Sound == sound).Text) : PartAsRest(part);
    }

    /// <summary>
    /// «Ritornello…» and «Ultima strofa…» (26 Dec 2026, user: «la strofa con una certa registrazione, il ritornello con
    /// un'altra»): as the rest of the canto, one of the sounds found on any organ, or the stops drawn now on this organ.
    /// Ripieno draws them when it plays the canto by itself; the rule of which part wins is <see cref="Canto.PartAt"/>.
    /// </summary>
    public async Task ChoosePart(CantoPart part)
    {
        var sounds = Sounds.Where(s => s.Sound != null).ToList();
        bool organ = Session.OrganName.Length > 0;
        var answers = new List<string> { part == CantoPart.Ritornello ? L.T("Come le strofe") : L.T("Come le altre strofe") };
        answers.AddRange(sounds.Select(s => L.T(s.Text)));
        if (organ) answers.Add(L.T("I registri accesi adesso su questo organo"));
        answers.Add(L.T("Annulla"));
        string what = part == CantoPart.Ritornello
            ? L.T("Quando Ripieno suona il canto da solo (Liturgia, «Prova il canto»), all'inizio del ritornello accende questi registri e alla strofa rimette quelli di prima.")
            : L.T("Quando Ripieno suona il canto da solo (Liturgia, «Prova il canto»), all'ultima strofa accende questi registri e li tiene fino alla fine, anche nel ritornello che la segue.");
        int answer = await _boxes.Ask(part == CantoPart.Ritornello ? L.T("Registri del ritornello") : L.T("Registri dell'ultima strofa"),
            what + " " + L.T("Un suono vale su ogni organo; i registri accesi adesso valgono solo per questo organo. Mentre suoni tu con le mani non cambia niente."),
            answers.ToArray());
        if (answer < 0 || answer == answers.Count - 1) return;
        if (answer == 0) Canto.SetSoundOf(part, null, Session.OrganName);
        else if (answer <= sounds.Count) Canto.SetSoundOf(part, sounds[answer - 1].Sound, Session.OrganName);
        else
        {
            var drawn = Session.CaptureRegistration();
            if (drawn.Count(e => !e.StartsWith("@", StringComparison.Ordinal)) == 0)
            {
                await _boxes.Ask(L.T("Nessun registro acceso"), L.T("Torna all'organo, accendi i registri che vuoi per questa parte del canto (tastiera e pedaliera) e poi scegli di nuovo «I registri accesi adesso su questo organo»."), L.T("Va bene"));
                return;
            }
            Canto.SetRegistration(part, Session.OrganName, drawn);
        }
        Changed();
    }

    // ------------------------------------------------------------------ attack and introduction

    /// <summary>
    /// «Attacco…» (7 Nov 2026, user: the made-up introduction is not nice; often the first one or two bars are enough):
    /// nothing, the marked introduction, the first 1-4 bars of the stanza, or the made-up one. A score Ripieno can write
    /// into gets its introduction as real bars before the hymn, to see, change and delete (17 Nov 2026, user: the made-up
    /// one «non viene bene», the copied bars «vanno aggiunte prima dell'inizio e poi le posso modificare»).
    /// </summary>
    public async Task ChooseAttack()
    {
        if (Canto.MusicOnly)
        {
            await _boxes.Ask(L.T("Attacco"), L.T("È un brano di solo musica: si suona dalla prima battuta, senza introduzione."), L.T("Va bene"));
            return;
        }
        bool hasIntro = Canto.Intro != null;
        if (MusicEditable) { await ChooseWrittenAttack(hasIntro); return; }
        var answers = new List<(string Text, CantoAttack Attack, int Bars)> { (L.T("Nessuno: parte subito la strofa"), CantoAttack.Nessuno, 0) };
        if (hasIntro) answers.Add((L.T("L'introduzione segnata"), CantoAttack.Introduzione, 0));
        for (int n = 1; n <= 4; n++) answers.Add((n == 1 ? L.T("La prima battuta") : L.F("Le prime {0} battute", n), CantoAttack.Battute, n));
        answers.Add((L.T("Inventato da Ripieno"), CantoAttack.Inventato, 0));
        int answer = await _boxes.Ask(L.T("Attacco del canto"),
            L.T("Che cosa suona l'organo prima che entri il coro. Le battute si contano dall'inizio della strofa.")
                + (hasIntro ? "" : " " + L.T("Per un'introduzione diversa, segnala con «Introduzione».")),
            answers.Select(a => a.Text).Append(L.T("Annulla")).ToArray());
        if (answer < 0 || answer >= answers.Count) return;
        Canto.Attack = answers[answer].Attack;
        if (answers[answer].Bars > 0) Canto.AttackBars = answers[answer].Bars;
        Changed();
    }

    /// <summary>
    /// «Attacco…» for a canto whose score Ripieno can write into: every introduction is written as bars before the hymn -
    /// the first bars of the stanza, or the one Ripieno proposes (how the hymn begins and how it ends) - and can be taken
    /// out again. Nothing is made up while playing.
    /// </summary>
    private async Task ChooseWrittenAttack(bool hasIntro)
    {
        var written = CantoEdit.WrittenIntro(Canto);
        var answers = new List<(string Text, Func<Task> Do)> { (L.T("Nessuno: parte subito la strofa"), () => SetAttack(CantoAttack.Nessuno)) };
        if (hasIntro) answers.Add((L.T("L'introduzione segnata"), () => SetAttack(CantoAttack.Introduzione)));
        if (written != null)
        {
            // The bars of the introduction (25 Nov 2026): an empty one added at the very start only (the user: «solo all'inizio e non in mezzo»), its first or last taken away
            answers.Add((L.T("Aggiungi una battuta vuota all'inizio dell'introduzione"), () => ResizeWrittenIntro(written, 1, +1)));
            if (written.ToBar > 1)
            {
                answers.Add((L.T("Togli la prima battuta dell'introduzione"), () => ResizeWrittenIntro(written, 1, -1)));
                answers.Add((L.T("Togli l'ultima battuta dell'introduzione"), () => ResizeWrittenIntro(written, written.ToBar, -1)));
            }
            answers.Add((L.F("Togli l'introduzione scritta (battute 1–{0})", written.ToBar), () => RemoveWrittenIntro(written)));
        }
        else
        {
            answers.Add((L.T("Battute vuote in testa, da scrivere a mano…"), EmptyIntro));
            int from = Math.Max(1, CantoEdit.AttackFromBar(Canto));
            answers.Add((L.T("Proponi un'introduzione: l'inizio e la chiusa del canto"), () => ProposeIntro(from)));
            for (int n = 1; n <= 4; n++)
            {
                int bars = n;
                answers.Add((n == 1 ? L.T("Scrivi la prima battuta") : L.F("Scrivi le prime {0} battute", n), () => WriteIntro(m => MusicXmlEdit.PrependBars(m, [(from, bars)]))));
            }
        }
        int answer = await _boxes.Ask(L.T("Attacco del canto"),
            written != null
                ? L.T("Che cosa suona l'organo prima che entri il coro. L'introduzione è scritta in testa alla partitura: la cambi con «Note», le aggiungi o le togli battute qui, oppure la togli tutta e ne scrivi un'altra.")
                : L.T("Che cosa suona l'organo prima che entri il coro. L'introduzione viene scritta in testa alla partitura, senza parole: poi la vedi, la cambi con «Note» o la togli. Per copiare altre battute, toccale sulla partitura e usa «Duplica come introduzione»."),
            answers.Select(a => a.Text).Append(L.T("Annulla")).ToArray());
        if (answer < 0 || answer >= answers.Count) return;
        await answers[answer].Do();
    }

    private Task SetAttack(CantoAttack attack)
    {
        Canto.Attack = attack;
        Changed();
        return Task.CompletedTask;
    }

    /// <summary>The introduction an organist gives: the first phrase of the stanza and its close, as bars before the hymn.</summary>
    private async Task ProposeIntro(int from)
    {
        if (LoadMusicBytes() is not { } music) return;
        int to = Canto.Sections.FirstOrDefault(s => s.FromBar <= from && from <= s.ToBar)?.ToBar ?? Song.BarStarts.Count;
        var runs = MelodyAccompaniment.IntroBars(music, from, to);
        if (runs.Count == 0) { await _boxes.Ask(L.T("Attacco del canto"), L.T("Non trovo la melodia della strofa da cui prendere l'introduzione."), L.T("Va bene")); return; }
        await WriteIntro(m => MusicXmlEdit.PrependBars(m, runs));
    }

    /// <summary>Empty bars before the hymn, for an introduction written by hand with «Note».</summary>
    private async Task EmptyIntro()
    {
        int[] counts = [1, 2, 4, 8];
        int answer = await _boxes.Ask(L.T("Battute vuote per l'introduzione"),
            L.T("Quante battute vuote scrivo prima del canto? Diventano l'«Introduzione»: le riempi con «Note», e da «Attacco…» ne aggiungi o ne togli quando vuoi."),
            [.. counts.Select(n => n == 1 ? L.T("1 battuta") : L.F("{0} battute", n)), L.T("Annulla")]);
        if (answer < 0 || answer >= counts.Length) return;
        await WriteIntro(m => MusicXmlEdit.InsertEmptyBars(m, 1, counts[answer]));
    }

    /// <summary>
    /// One bar of the written introduction added (empty, before bar <paramref name="atBar"/>) or taken away (bar
    /// <paramref name="atBar"/>): score and canto saved together, the sections after it move with it.
    /// </summary>
    private async Task ResizeWrittenIntro(CantoSection intro, int atBar, int delta)
    {
        if (LoadMusicBytes() is not { } music) return;
        var changed = delta > 0 ? MusicXmlEdit.InsertEmptyBars(music, atBar, 1) : MusicXmlEdit.RemoveBars(music, atBar, 1);
        if (ReferenceEquals(changed, music))
        {
            await _boxes.Ask(L.T("Attacco del canto"), L.T("Qui non riesco ad aggiungere o togliere una battuta: la partitura non ha battute regolari in questo punto."), L.T("Va bene"));
            return;
        }
        CantoEdit.ResizeIntro(Canto, intro, delta);
        if (!WriteMusic(changed) || !await SaveWithMusic(music))
        {
            CantoEdit.ResizeIntro(Canto, intro, -delta);   // music not written: the canto goes back as it was
            return;
        }
        ClearUndo();   // an undo of the notes alone would leave the sections moved
        _planned = null;
        Raise(CantoChange.Canto | CantoChange.Hint | CantoChange.Title);
        Select(1, intro.ToBar);
        Reveal?.Invoke(delta > 0 ? Math.Min(atBar, intro.ToBar) : 1);
        ShowHint(delta > 0 ? L.T("Battuta vuota aggiunta all'introduzione: riempila con «Note».") : L.T("Battuta tolta dall'introduzione."));
    }

    /// <summary>The written introduction taken out of the score and of the canto, saved together like when it was written.</summary>
    private async Task RemoveWrittenIntro(CantoSection intro)
    {
        if (LoadMusicBytes() is not { } music) return;
        int count = intro.ToBar;
        var changed = MusicXmlEdit.RemoveFirstBars(music, count);
        if (ReferenceEquals(changed, music)) return;
        var before = Canto.Before.ToList();
        var attack = Canto.Attack;
        CantoEdit.RemoveIntro(Canto, intro);
        if (!WriteMusic(changed) || !await SaveWithMusic(music))
        {
            // Music not written: the canto goes back as it was
            foreach (var s in Canto.Sections) { s.FromBar += count; s.ToBar += count; }
            Canto.Sections.Insert(0, intro);
            Canto.Before = before;
            Canto.Intro = intro.Name;
            Canto.Attack = attack;
            return;
        }
        ClearUndo();   // an undo of the notes alone would bring the bars back without their section
        _planned = null;
        Raise(CantoChange.Canto | CantoChange.Hint | CantoChange.Title);
        Reveal?.Invoke(1);
        ShowHint(L.T("Introduzione tolta dalla partitura: il canto parte dalla strofa."));
    }

    /// <summary>The score shows this bar (after a change at its start); the program scrolls its score.</summary>
    public event Action<int>? Reveal;

    /// <summary>
    /// «Duplica come introduzione» (11 Nov 2026, user: the attack must be added to the canto, to see what sounds before the words
    /// and change it; «duplica prima battuta e l'aggiunge oppure selezioni le battute e le duplichi come intro»): the bars
    /// selected (bar 1 when the editor opens) are copied before bar 1 of the score, the sections move on, the copy is the
    /// canto's introduction. Music and canto are saved together, or the sections would point at the wrong bars.
    /// </summary>
    public async Task WriteAttackIntoCanto()
    {
        int first = From, last = To;
        if (first <= 0) first = Math.Max(1, CantoEdit.AttackFromBar(Canto));
        if (last < first) last = first;
        int count = last - first + 1;
        string bars = count == 1 ? L.F("La battuta {0}", first) : L.F("Le battute {0}–{1}", first, last);
        if (await _boxes.Ask(L.T("Duplicare come introduzione?"),
                L.F("{0} vengono copiate all'inizio della partitura, senza parole, e diventano l'«Introduzione» del canto: è quello che "
                + "l'organo suona prima che entri il coro. Poi con «Note» le puoi cambiare nota per nota. Le battute del canto si spostano "
                + "avanti di {1}. Il canto viene salvato subito.\n\nPer duplicare altre battute, tocca prima la prima e l'ultima sulla partitura.", bars, count),
                L.T("Duplica come introduzione"), L.T("Annulla")) != 0) return;
        await WriteIntro(m => MusicXmlEdit.PrependBars(m, [(first, count)]));
    }

    /// <summary>
    /// The runs of bars copied one after the other before bar 1 as the canto's introduction (every run without words or
    /// ties to the music around it); the sections move on. Music and canto are saved together.
    /// </summary>
    private async Task WriteIntro(Func<byte[], byte[]> write)
    {
        if (LoadMusicBytes() is not { } music) return;
        var changed = write(music);
        int count = ReferenceEquals(changed, music) ? 0 : MusicXmlSong.Read(changed).BarStarts.Count - Song.BarStarts.Count;
        if (count <= 0) { await _boxes.Ask(L.T("Attacco del canto"), L.T("Non ho trovato le battute da scrivere in testa alla partitura."), L.T("Va bene")); return; }
        var intro = CantoEdit.InsertIntro(Canto, count);
        if (!WriteMusic(changed) || !await SaveWithMusic(music))
        {
            // Music not written: the canto goes back as it was
            Canto.Sections.Remove(intro);
            foreach (var sec in Canto.Sections) { sec.FromBar -= count; sec.ToBar -= count; }
            return;
        }
        ClearUndo();   // an undo of the notes alone would leave the sections moved on: the introduction is taken off by clearing it
        _planned = null;
        Raise(CantoChange.Canto | CantoChange.Hint | CantoChange.Title);
        Select(1, count);
        Reveal?.Invoke(1);
        ShowHint(count == 1 ? L.F("Introduzione scritta nel canto: battuta 1, «{0}». Tocca «Note» per cambiarla.", L.Numbered(intro.Name))
                           : L.F("Introduzione scritta nel canto: battute 1–{0}, «{1}». Tocca «Note» per cambiarle.", count, L.Numbered(intro.Name)));
    }

    // ------------------------------------------------------------------ accompaniment

    /// <summary>«Accompagnamento…» is offered (under «Altro…») only for a score that is a melody alone, a Gregorian chant too (with or without the parts written here).</summary>
    public bool CanAccompany()
    {
        try { return StanzaWords.CanEdit(Path) && MelodyAccompaniment.CanAccompany(StanzaWords.LoadMusic(Path)); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// «Accompagnamento…» (17 Nov 2026, asked on 14 Nov: «si può aggiungere armonizzazione da solo melodia?»): a canto that
    /// is a melody alone gets the organ part written under it by Ripieno (<see cref="MelodyAccompaniment"/>), as staves of
    /// the score - seen, heard, fixed note by note with «Note» - never remade silently. It can be written again or taken away.
    /// </summary>
    public async Task ChooseAccompaniment()
    {
        if (LoadMusicBytes() is not { } music) return;
        bool written = MelodyAccompaniment.HasAccompaniment(music);
        // Hands alone, hands and feet (the bass of the harmony on a staff for the pedalboard), and - once written - away
        string pedalWhy = L.T("«Con la pedaliera»: il basso dell'armonia va su un rigo per i piedi e le mani tengono le voci di mezzo, come suona un organista.");
        int answer = written
            ? await _boxes.Ask(L.T("Accompagnamento"),
                L.T("Sotto la melodia c'è l'accompagnamento scritto da Ripieno. Riscriverlo cancella le correzioni fatte a mano sulle sue note.") + "\n\n" + pedalWhy,
                L.T("Riscrivilo per le mani sole"), L.T("Riscrivilo con la pedaliera"), L.T("Toglilo: resta la melodia sola"), L.T("Annulla"))
            : await _boxes.Ask(L.T("Accompagnamento"),
                L.T("Questo canto ha la melodia sola. Ripieno può scrivere sotto l'accompagnamento dell'organo: sceglie gli accordi dalla tonalità (o dal modo, nel canto gregoriano) e dalla melodia, con le cadenze a fine frase. Lo vedi sulla partitura, lo senti e lo correggi con «Note»; con «Annulla» torni indietro.") + "\n\n" + pedalWhy,
                L.T("Scrivilo per le mani sole"), L.T("Scrivilo con la pedaliera"), L.T("Annulla"));
        bool remove = written && answer == 2;
        if (answer < 0 || answer > (written ? 2 : 1)) return;
        try
        {
            byte[] changed = remove ? MelodyAccompaniment.Remove(music) : MelodyAccompaniment.Add(music, pedal: answer == 1);
            if (!WriteMusic(changed)) return;
            PushUndo(music);
            Unpick();
            // A staff named «Pedale» goes to the feet when the pedal choice is automatic
            if (!remove && answer == 1) Canto.PedalTrack = null;
            Changed();
            ShowHint(remove ? L.T("Accompagnamento tolto: resta la melodia.")
                : answer == 1 ? L.T("Accompagnamento scritto sotto la melodia, con il rigo della pedaliera: ascoltalo con «Prova il canto».")
                : L.T("Accompagnamento scritto sotto la melodia: ascoltalo con «Prova il canto»."));
        }
        catch (InvalidDataException ex)
        {
            await _boxes.Ask(L.T("Accompagnamento"), ex.Message, L.T("Va bene"));
        }
    }

    // ------------------------------------------------------------------ «a risposta»

    /// <summary>«A risposta: …» on the button; an organ piece never has it.</summary>
    public string ResponseLabel => L.F("A risposta: {0}", Canto.Responsorial switch
    {
        true => L.T("sì"),
        false => L.T("no"),
        null => Canto.Answers(Canto, OwnMoment) ? L.T("automatico (sì)") : L.T("automatico (no)"),
    });

    public bool ShowsResponse => !Canto.MusicOnly;

    /// <summary>
    /// «A risposta…» (19 Dec 2026, user: the Salmo, the Preghiera dei fedeli): in the Liturgia the canto is played, waits while
    /// a part is read, and «Di nuovo» plays it again from the top until «Ferma ora». Automatic = yes in those two moments.
    /// </summary>
    public async Task ChooseResponse()
    {
        int answer = await _boxes.Ask(L.T("Canto a risposta"),
            L.T("Per il Salmo responsoriale o la risposta della Preghiera dei fedeli: in Liturgia l'organo suona il canto e poi aspetta la lettura. "
                + "«Di nuovo» lo rifà da capo, senza introduzione, tutte le volte che serve; «Ferma ora» lo finisce. "
                + "«Automatico» lo fa nei momenti Salmo e Preghiera dei fedeli."),
            L.T("Automatico"), L.T("Sì: suona, aspetta, rifà da capo"), L.T("No: si suona una volta"), L.T("Annulla"));
        if (answer is < 0 or > 2) return;
        Canto.Responsorial = answer switch { 1 => true, 2 => false, _ => null };
        Changed();
        ShowHint(L.T("Scelta «a risposta» cambiata: si salva nel canto con «Salva»."));
    }

    // ------------------------------------------------------------------ other moments

    /// <summary>
    /// The moments the canto is sung at as it is being edited, its main one first: CantoLibrary.MomentsOf, the one reader
    /// (the tags, else the folder and «Anche per» of a canto of before the tags).
    /// </summary>
    public IReadOnlyList<string> Moments => CantoLibrary.MomentsOf(Session.Settings, Path, Canto);

    /// <summary>The canto's main moment (null = none said).</summary>
    public string? OwnMoment => Moments.FirstOrDefault();

    /// <summary>The moments the «Momenti» box offers: every moment of the catalogue in the order of the rite.</summary>
    public static IReadOnlyList<string> AllMoments { get; } = MassMoments.All.OrderBy(m => m.Order).Select(m => m.Name).ToList();

    /// <summary>
    /// The seasons the «Momenti» box offers for <see cref="Canto.Season"/> (20 Dec 2026, user: «come faccio a inserirlo
    /// nell'Avvento»): the first, «Tutto l'anno», writes no season. The ONE list; a season already written that is not here
    /// is offered too by the box.
    /// </summary>
    public static IReadOnlyList<string> AllSeasons { get; } = [WholeYear, "Avvento", "Natale", "Quaresima", "Settimana santa", "Pasqua", "Pentecoste"];

    /// <summary>The season that is no season: the canto is sung all year round.</summary>
    public const string WholeYear = "Tutto l'anno";

    /// <summary>What the «Momenti» box says above the seasons.</summary>
    public static string SeasonText => L.T("Tempo: sotto quale tempo dell'anno il canto compare nell'elenco (uno solo).");

    /// <summary>What the «Momenti» box says above the moments.</summary>
    public static string MomentsText => L.T("Tocca i momenti in cui si canta, almeno uno: in Liturgia lo trovi in ognuno, senza copiarlo.");

    /// <summary>
    /// «Momenti» chosen (19 Dec 2026: the moments are tags inside the canto, all alike), saved with «Salva». The main
    /// moment stays the first while it is still ticked; an empty choice changes nothing (at least one).
    /// </summary>
    public void SetMoments(IReadOnlyList<string> moments, string? season)
    {
        if (moments.Count == 0) return;
        Canto.SetMoments(CantoLibrary.MainFirst(moments, OwnMoment));
        Canto.Season = season;
        Changed();
        ShowHint(L.F("In Liturgia il canto si sceglie per: {0}. Si salva con «Salva».", string.Join(", ", Canto.Moments.Select(L.T))));
    }

    // ------------------------------------------------------------------ «Scheda del brano»

    /// <summary>
    /// The piece's card as the archive lists it: what is written in the canto, each empty field read off its name
    /// (PieceCard, the owner; the same rule as CantoLibrary.CardOf for a canto not open).
    /// </summary>
    public PieceCard Card => Canto.Card.Or(PieceCard.Recognise(Name));

    /// <summary>
    /// «Scheda del brano» (19 Dec 2026, user: «catalogare con più informazioni possibili»): the five fields as buttons
    /// with what they hold, one touched is asked and written into the canto (saved with «Salva»); «Cerca» then finds
    /// the piece by any of them. The box comes back until «Fatto».
    /// </summary>
    public async Task EditCard()
    {
        var names = PieceCard.FieldNames;
        while (true)
        {
            var card = Card;
            var answers = names.Select((n, i) => L.F("{0}: {1}", L.T(n), card.Field(i).Length > 0 ? card.Field(i) : "—")).Append(L.T("Fatto")).ToArray();
            int answer = await _boxes.Ask(L.T("Scheda del brano"),
                L.T("Tocca una voce per scriverla: compositore, forma (Corale, Toccata, Preludio e fuga…), raccolta, numero di catalogo (BWV, K., Op.…) ed etichette libere separate da virgole. «Cerca» trova il brano da ognuna. Quello che il nome dice già è proposto da Ripieno."),
                answers);
            if (answer < 0 || answer >= names.Count) return;
            string? typed = await _boxes.AskText(L.T(names[answer]), L.F("{0} di «{1}»:", L.T(names[answer]), Name), card.Field(answer));
            if (typed == null || typed.Trim() == card.Field(answer)) continue;
            Canto.Card = Canto.Card.With(answer, typed);
            Changed(layout: false);
        }
    }

    /// <summary>«Coro…» chosen: which line of the score sings each voice (17 Nov 2026), saved with «Salva».</summary>
    public void SetChoirParts(Dictionary<ChoirVoice, string> parts)
    {
        Canto.ChoirParts = ChoirParts.ToCanto(parts);
        Changed();
        ShowHint(L.T("Parti del coro scelte: si salvano nel canto con «Salva»."));
    }
}
