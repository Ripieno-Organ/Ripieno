using Ripieno.Core.Io;

namespace Ripieno.Player.Engine.Loading.Import;

/// <summary>A question of the import to the user; the last answer is the one that changes nothing (also given by Esc).</summary>
public sealed record ImportQuestion(string Title, string Text, IReadOnlyList<string> Answers)
{
    /// <summary>True when the last answer loses nothing: with nobody at the computer it is taken without asking, and the result says why.</summary>
    public bool CanGoUnasked { get; init; }

    /// <summary>True when one answer holds for every organ imported in the same go: who asks keeps the first and gives it again.</summary>
    public bool SameForAll { get; init; }
}

/// <summary>
/// What an import never decides alone (7 Dec 2026, user): a cache already there is replaced only for a patch or when the
/// user says so, a half-made cache is completed, discarded or left as the user says, a set with samples that cannot be
/// read is not «pronto». Without <see cref="Ask"/> (tools, the Fourier variants) nothing is asked and the import does
/// what it did before.
/// </summary>
public sealed partial class OrganImporter
{
    /// <summary>Asks the user; the index of the answer. Called on the import's thread.</summary>
    public Func<ImportQuestion, int>? Ask { get; init; }

    /// <summary>The answer's index (anything else = the last one); null when nobody can be asked.</summary>
    private int? Answer(string title, string text, params string[] answers) => Answer(new ImportQuestion(title, text, answers));

    private int? Answer(ImportQuestion question)
    {
        if (Ask == null) return null;
        int answer = Ask(question);
        return answer >= 0 && answer < question.Answers.Count ? answer : question.Answers.Count - 1;
    }

    /// <summary>
    /// The user's word on the tuning a Hauptwerk organ starts with (28 Dec 2026, user: «se lo chiedessimo in fase di
    /// installazione, spiegando il motivo?»): true = as recorded (<see cref="Sound.RecordedPitch"/>), false = equal
    /// temperament as the conversion writes it (at the diapason the set declares, 440 Hz as a rule), null = not asked. Nothing of it goes into the package: who
    /// imports sets the temperament the organ starts with.
    /// </summary>
    public bool? StartsAsRecorded { get; private set; }

    /// <summary>
    /// Asked once for an import, with the other questions before the work, and only for a Hauptwerk organ that brings its
    /// samples (a patch has none: its organ was asked about when it came in).
    /// </summary>
    private void AskTuning(bool hauptwerk)
    {
        if (!hauptwerk || Ask == null || StartsAsRecorded != null) return;
        // The last answer is the one that changes nothing: the organ as every import made it until now
        StartsAsRecorded = Answer(new ImportQuestion(L.T("Accordatura dell'organo"),
            L.T("Gli organi di Hauptwerk sono registrati con l'accordatura vera dello strumento, che spesso non è quella moderna. «Come registrato» lo fa suonare così com'è, alla sua altezza e nel suo temperamento, e il computer lavora meno. «Temperamento equabile» accorda ogni canna in temperamento equabile, di solito a 440 Hz: è la scelta per suonare con un coro o con altri strumenti. Si cambia quando si vuole in Impostazioni organo › Temperamento, senza importare di nuovo."),
            [L.T(Sound.Temperaments.AsRecordedName), L.T(Sound.Temperaments.EqualTemperamentName)]) { SameForAll = true }) == 0;
    }

    /// <summary>The user's word on the cache already there: true = replaced, false = the new one gets another name, null = not asked.</summary>
    private bool? _replace;

    /// <summary>True when the file cannot be replaced now: the organ is loaded (its cache is kept open), or the file is protected.</summary>
    private static bool InUse(string file)
    {
        try
        {
            using var only = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (FileNotFoundException) { return false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <summary>
    /// The organ of the files has its cache already (<paramref name="existing"/>): a patch goes into it, anything else asks.
    /// Null = go on; else why the import stops here.
    /// </summary>
    private string? SettleExisting(string existing, string organ, bool patch, bool mayCancel = true)
    {
        string name = Path.GetFileNameWithoutExtension(existing);
        if (InUse(existing))
        {
            // Said at once (it used to fail at the very end, after the whole import)
            string open = L.F("«{0}» è l'organo aperto adesso: la sua cache non si può sostituire mentre suona.", name);
            if (patch || Ask == null) return patch || mayCancel ? open + " " + L.T("Torna alla pagina iniziale, apri un altro organo e ripeti l'importazione.") : Keep();
            if (!mayCancel) return Keep();
            return Answer(L.T("Organo aperto"), open + " " + L.T("Posso fare una cache nuova con un altro nome, accanto a quella."),
                L.T("Fanne un'altra"), L.T("Annulla")) == 0 ? Keep() : L.T("Importazione annullata.");
        }
        if (patch || _replace != null) return null;
        string text = L.F("«{0}» è già fra i tuoi organi. Sostituisco la cache che c'è con quella fatta da questi file, o ne faccio un'altra con un nuovo nome?", name);
        if (mayCancel)
            switch (Answer(L.T("Organo già importato"), text, L.T("Sostituisci"), L.T("Fanne un'altra"), L.T("Annulla")))
            {
                case 0: _replace = true; break;
                case 1: _replace = false; break;
                case 2: return L.T("Importazione annullata.");
            }
        else _replace = Answer(L.T("Organo già importato"), text, L.T("Sostituisci"), L.T("Fanne un'altra")) switch { 0 => true, 1 => false, _ => null };
        return null;

        string? Keep() { _replace = false; return null; }
    }

    /// <summary>«Nome (2).ripienoCache»: the first name no cache of the folder has.</summary>
    private static string FreePath(string folder, string name)
    {
        for (int n = 2; ; n++)
        {
            string path = Path.Combine(folder, $"{SafeName(name)} ({n}){WholeOrganPack.Extension}");
            if (!File.Exists(path)) return path;
        }
    }

    private static string PartialName(string partial) => Path.GetFileNameWithoutExtension(partial);

    /// <summary>
    /// The files have no organ and half-made caches are waiting: the user says which one they complete, that they are
    /// another organ (<paramref name="mayBeAnother"/>: there are archives inside to look into), or discards what is waiting.
    /// </summary>
    /// <returns>The half-made cache to go on with; "" = look for another organ in the files; null = stop, with <paramref name="why"/>.</returns>
    private string? SettlePending(IReadOnlyList<string> waiting, bool mayBeAnother, out string why)
    {
        why = L.T("Importazione annullata.");
        var answers = waiting.Select(p => L.F("Completa «{0}»", PartialName(p))).ToList();
        int another = mayBeAnother ? answers.Count : -1;
        if (mayBeAnother) answers.Add(L.T("È un altro organo"));
        int discard = answers.Count;
        answers.Add(waiting.Count == 1 ? L.T("Scarta la cache a metà") : L.T("Scarta tutte le cache a metà"));
        answers.Add(L.T("Annulla"));
        string names = string.Join(", ", waiting.Select(p => "«" + PartialName(p) + "»"));
        int answer = Answer(L.T("Cache lasciata a metà"),
            L.F("Nei file scelti non vedo un organo, e c'è una cache lasciata a metà: {0}. Questi file servono a completarla?", names),
            [.. answers])!.Value;
        if (answer < waiting.Count) return waiting[answer];
        if (answer == another) return "";
        if (answer != discard) return null;
        foreach (string partial in waiting) TryDelete(partial);
        if (mayBeAnother) return "";
        why = L.T("Cache a metà scartata. Nei file scelti non c'è un organo: né un file .organ né un organo Hauptwerk.");
        return null;
    }

    /// <summary>
    /// Writes the archives <paramref name="entries"/> that sit inside <paramref name="source"/> into <paramref name="dir"/>
    /// and gives back the files written. A disk without room says so (7 Dec 2026: the failed write was only logged, and
    /// the import ended with «Mancano N campioni»).
    /// </summary>
    private static List<string> WriteInner(ImportSource source, List<ImportEntry> entries, string dir, string name, CancellationToken cancel)
    {
        Directory.CreateDirectory(dir);
        long need = entries.Sum(e => e.Size);
        if (FreeBytes(dir) is { } free && free < need) throw Full(free, null);
        var written = new List<string>();
        try
        {
            var errors = source.Extract(entries, (_, _) => { }, e =>
            {
                string target = Path.Combine(dir, OrganPath.FileName(e.Path));
                written.Add(target);
                return new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
            }, cancel);
            foreach (string error in errors) EngineLog.Report("archivio interno non estratto", new InvalidDataException(error));
            // (an archive reader that swallows the failed write: no room left is the reason)
            if (errors.Count > 0 && FreeBytes(dir) is { } left && left < 16 << 20) throw Full(left, null);
        }
        catch (IOException ex) when (ex is not DiskFullException && IsDiskFull(ex)) { throw Full(FreeBytes(dir) ?? 0, ex); }
        return written;

        DiskFullException Full(long room, Exception? inner) => new(
            L.F("Il disco {0} è pieno: per aprire «{1}», un archivio che sta dentro l'archivio scelto, servono {2:0.0} GB liberi e ce ne sono {3:0.0}. "
                + "Libera spazio, oppure scegli un'altra cartella per gli organi in Impostazioni → Cartelle, poi riprendi con «Carica nuovo organo»: quello che è già dentro resta.",
                Disk.NameOf(dir), name, need / 1e9, room / 1e9),
            inner ?? new IOException("spazio libero " + room));
    }
}
