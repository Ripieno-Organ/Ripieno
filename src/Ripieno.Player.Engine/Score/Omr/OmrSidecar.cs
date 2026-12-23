using System.Globalization;
using Ripieno.Player.Engine.Liturgy;

namespace Ripieno.Player.Engine.Score.Omr;

/// <summary>
/// What a scan-read score keeps beside itself: the page it was read from («nome.scansione.png», shown next to the
/// score in the canto editor to compare bar by bar) and the doubts of the check («nome.scansione.txt», the bars whose
/// beats do not add up). Named after the music file, so a .cantoRipieno made from it finds them too. A .cantoRipieno keeps
/// them INSIDE (3 Dec 2026, user: «meglio che i file di un canto siano dentro il canto»): every reader and writer here
/// goes to the package's entries when the path is a package, and the loose ones still beside it are taken in
/// (<see cref="Absorb"/>).
/// </summary>
public static class OmrSidecar
{
    // ---------- one store: files beside the music, or entries inside a .cantoRipieno ----------

    /// <summary>The entry name inside a package for a suffix («.scansione.png» -> «scansione.png»).</summary>
    private static string Entry(string suffix) => suffix.TrimStart('.');

    private static byte[]? ReadSide(string musicPath, string suffix)
    {
        if (CantoPackage.IsPackage(musicPath)) return CantoPackage.ReadExtra(musicPath, Entry(suffix));
        string path = Base(musicPath) + suffix;
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    private static bool HasSide(string musicPath, string suffix) => CantoPackage.IsPackage(musicPath)
        ? CantoPackage.ExtraNames(musicPath).Contains(Entry(suffix), StringComparer.OrdinalIgnoreCase)
        : File.Exists(Base(musicPath) + suffix);

    /// <summary>Writes (null = deletes) files that go with the music, in one go.</summary>
    private static void WriteSides(string musicPath, IReadOnlyDictionary<string, byte[]?> bySuffix)
    {
        if (CantoPackage.IsPackage(musicPath))
        {
            var changes = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
            var present = CantoPackage.ExtraNames(musicPath);
            foreach (var (suffix, data) in bySuffix)
                if (data != null || present.Contains(Entry(suffix), StringComparer.OrdinalIgnoreCase)) changes[Entry(suffix)] = data;
            CantoPackage.WriteExtras(musicPath, changes);
            return;
        }
        foreach (var (suffix, data) in bySuffix)
        {
            string path = Base(musicPath) + suffix;
            if (data != null) File.WriteAllBytes(path, data);
            else if (File.Exists(path)) File.Delete(path);
        }
    }

    private static string PageSuffix(int page) =>
        page <= 1 ? ScanSuffix : ScanSuffix[..^4] + "-" + page.ToString(CultureInfo.InvariantCulture) + ".png";

    /// <summary>Every suffix of a file that goes with the music (pages counted up to the last one there).</summary>
    private static IEnumerable<string> AllSuffixes(Func<string, bool> has)
    {
        for (int page = 1; page == 1 || has(PageSuffix(page)); page++) yield return PageSuffix(page);
        yield return DoubtsSuffix;
        yield return AcceptedSuffix;
        yield return TitleSuffix;
    }

    /// <summary>
    /// The loose files still beside a package (made before 3 Dec 2026, or by a reading) taken into it and deleted from the
    /// folder; a loose one replaces the one inside (it is the newer).
    /// </summary>
    public static void Absorb(string package)
    {
        if (!File.Exists(package)) return;
        Absorb(package, File.Exists);
    }

    /// <summary>
    /// The same, with what is in the folder told by <paramref name="exists"/> (the listing the caller already has):
    /// 21 Dec 2026, an archive of 419 cantos in one folder on the server asked ten file dates per canto at every opening
    /// of «Suona MIDI…» and of the Canti, the screen frozen for seconds. Returns true when something was taken in (the
    /// folder changed).
    /// </summary>
    public static bool Absorb(string package, Func<string, bool> exists)
    {
        if (!CantoPackage.IsPackage(package)) return false;
        string b = Base(package);
        var loose = AllSuffixes(s => exists(b + s)).Where(s => exists(b + s)).ToList();
        if (loose.Count == 0) return false;
        WriteSides(package, loose.ToDictionary(s => s, s => (byte[]?)File.ReadAllBytes(b + s)));
        foreach (var s in loose)
        {
            try { File.Delete(b + s); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { System.Diagnostics.Debug.WriteLine(ex.Message); }
        }
        return true;
    }

    /// <summary>The files that go with loose music <paramref name="music"/> copied into <paramref name="package"/> (the loose ones stay).</summary>
    public static void CopyInto(string music, string package)
    {
        var have = AllSuffixes(s => ReadSide(music, s) != null).Select(s => (Suffix: s, Data: ReadSide(music, s))).Where(x => x.Data != null).ToList();
        if (have.Count > 0) WriteSides(package, have.ToDictionary(x => x.Suffix, x => x.Data));
    }

    /// <summary>The pages inside a package drawn out to the work folder, where a picture can be shown from (never in the archive).</summary>
    private static IReadOnlyList<string> PagesOut(string package)
    {
        var names = CantoPackage.ExtraNames(package);
        if (!names.Contains(Entry(ScanSuffix), StringComparer.OrdinalIgnoreCase)) return [];
        string key = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(package).ToLowerInvariant())))[..16];
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ripieno", "Scansioni", key);
        Directory.CreateDirectory(folder);
        var pages = new List<string>();
        for (int page = 1; names.Contains(Entry(PageSuffix(page)), StringComparer.OrdinalIgnoreCase); page++)
        {
            string file = Path.Combine(folder, "pagina-" + page.ToString(CultureInfo.InvariantCulture) + ".png");
            byte[]? data = CantoPackage.ReadExtra(package, Entry(PageSuffix(page)));
            if (data == null) break;
            try { if (!File.Exists(file) || !File.ReadAllBytes(file).AsSpan().SequenceEqual(data)) File.WriteAllBytes(file, data); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { if (!File.Exists(file)) break; System.Diagnostics.Debug.WriteLine(ex.Message); }
            pages.Add(file);
        }
        return pages;
    }

    public const string ScanSuffix = ".scansione.png";
    public const string DoubtsSuffix = ".scansione.txt";
    /// <summary>The title read from the page above the staves («Magnificat»), offered as the canto's name.</summary>
    public const string TitleSuffix = ".titolo.txt";

    public static string ScanFor(string musicPath) => Base(musicPath) + ScanSuffix;
    public static string DoubtsFor(string musicPath) => Base(musicPath) + DoubtsSuffix;
    public static string TitleFor(string musicPath) => Base(musicPath) + TitleSuffix;
    /// <summary>Bars the organist checked against the page and called right: their «?» stays off even if they do not add up.</summary>
    public const string AcceptedSuffix = ".scansione-ok.txt";
    public static string AcceptedFor(string musicPath) => Base(musicPath) + AcceptedSuffix;

    /// <summary>The title read from the page, or null.</summary>
    public static string? LoadTitle(string musicPath)
    {
        try
        {
            return ReadSide(musicPath, TitleSuffix) is { } bytes && System.Text.Encoding.UTF8.GetString(bytes).Trim() is { Length: > 0 } title ? title : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static string Base(string musicPath) =>
        Path.Combine(Path.GetDirectoryName(musicPath) ?? "", Path.GetFileNameWithoutExtension(musicPath));

    /// <summary>The scan page beside <paramref name="musicPath"/>, or null when it was not read from one.</summary>
    public static string? FindScan(string musicPath) => FindScans(musicPath).FirstOrDefault();

    /// <summary>
    /// Page <paramref name="page"/> (1-based) of a score read from several pages (11 Nov 2026): the first is «nome.scansione.png»
    /// as before, the next ones «nome.scansione-2.png», «nome.scansione-3.png»…
    /// </summary>
    public static string ScanFor(string musicPath, int page) =>
        page <= 1 ? ScanFor(musicPath) : Base(musicPath) + ScanSuffix[..^4] + "-" + page.ToString(CultureInfo.InvariantCulture) + ".png";

    /// <summary>A scan page kept beside a score: «nome.scansione.png» or «nome.scansione-N.png».</summary>
    public static bool IsScanPage(string path) =>
        System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(path), @"\.scansione(-\d+)?\.png$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Every page the score was read from, in order (empty when it was not read from a scan).</summary>
    public static IReadOnlyList<string> FindScans(string musicPath)
    {
        if (CantoPackage.IsPackage(musicPath)) return PagesOut(musicPath);
        var pages = new List<string>();
        for (int page = 1; File.Exists(ScanFor(musicPath, page)); page++) pages.Add(ScanFor(musicPath, page));
        return pages;
    }

    /// <summary>
    /// The pages kept beside <paramref name="musicPath"/>: copies of <paramref name="pages"/> in order; pages of an earlier
    /// reading beyond them go. No pages = no scan beside it.
    /// </summary>
    public static void SaveScans(string musicPath, IReadOnlyList<string> pages)
    {
        if (CantoPackage.IsPackage(musicPath))
        {
            var changes = new Dictionary<string, byte[]?>();
            for (int i = 0; i < pages.Count; i++) changes[PageSuffix(i + 1)] = File.ReadAllBytes(pages[i]);
            for (int page = pages.Count + 1; HasSide(musicPath, PageSuffix(page)); page++) changes[PageSuffix(page)] = null;
            WriteSides(musicPath, changes);
            return;
        }
        for (int i = 0; i < pages.Count; i++)
        {
            string target = ScanFor(musicPath, i + 1);
            if (!string.Equals(Path.GetFullPath(pages[i]), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                File.Copy(pages[i], target, overwrite: true);
        }
        for (int page = pages.Count + 1; File.Exists(ScanFor(musicPath, page)); page++) File.Delete(ScanFor(musicPath, page));
    }

    /// <summary>
    /// Every file that goes with the music, as pairs (beside <paramref name="from"/>, beside <paramref name="to"/>): the pages, the
    /// doubts and the title. What is copied or renamed with a canto.
    /// </summary>
    public static IEnumerable<(string From, string To)> Sidecars(string from, string to)
    {
        int pages = Math.Max(1, FindScans(from).Count);
        for (int page = 1; page <= pages; page++) yield return (ScanFor(from, page), ScanFor(to, page));
        yield return (DoubtsFor(from), DoubtsFor(to));
        yield return (AcceptedFor(from), AcceptedFor(to));
        yield return (TitleFor(from), TitleFor(to));
    }

    /// <summary>
    /// The bar (1-based, the score's measures in order) each page of the scan begins with: Audiveris marks a page turn with
    /// &lt;print new-page="yes"&gt;. One page = [1]. Read from the first part, the one every bar is counted in.
    /// </summary>
    public static IReadOnlyList<int> PageStartBars(byte[] music)
    {
        var starts = new List<int> { 1 };
        var part = StanzaWords.Parse(music).Root!.Elements().FirstOrDefault(e => e.Name.LocalName == "part");
        if (part == null) return starts;
        int bar = 0;
        foreach (var measure in part.Elements().Where(e => e.Name.LocalName == "measure"))
        {
            bar++;
            if (bar > 1 && measure.Elements().Any(e => e.Name.LocalName == "print" && (string?)e.Attribute("new-page") == "yes")) starts.Add(bar);
        }
        return starts;
    }

    /// <summary>The page (1-based) <paramref name="bar"/> is printed on, given where each page begins.</summary>
    public static int PageOfBar(IReadOnlyList<int> pageStarts, int bar)
    {
        int page = 1;
        for (int i = 0; i < pageStarts.Count; i++) if (bar >= pageStarts[i]) page = i + 1;
        return page;
    }

    public static void SaveDoubts(string musicPath, OmrScoreReport report)
    {
        byte[]? data = report.Doubts.Count == 0 ? null : System.Text.Encoding.UTF8.GetBytes(string.Join(Environment.NewLine,
            [string.Join(" ", report.DoubtfulBars.Select(b => b.ToString(CultureInfo.InvariantCulture))), .. report.Doubts]));
        if (data == null && !HasSide(musicPath, DoubtsSuffix)) return;
        WriteSides(musicPath, new Dictionary<string, byte[]?> { [DoubtsSuffix] = data });
    }

    /// <summary>Whether a check of the reading was kept (the doubts are there).</summary>
    public static bool HasDoubts(string musicPath) => HasSide(musicPath, DoubtsSuffix);

    private static string[] Lines(byte[] data) =>
        System.Text.Encoding.UTF8.GetString(data).TrimStart((char)0xFEFF).Split(['\r', '\n'], StringSplitOptions.None)
            .Where((l, i) => i == 0 || l.Length > 0).ToArray();

    /// <summary>The doubtful bars (1-based) and their explanations, or empty when nothing was left to check.</summary>
    public static (IReadOnlyList<int> Bars, IReadOnlyList<string> Doubts) LoadDoubts(string musicPath)
    {
        if (ReadSide(musicPath, DoubtsSuffix) is not { } data) return ([], []);
        var lines = Lines(data);
        if (lines.Length == 0) return ([], []);
        var bars = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int b) ? b : 0).Where(b => b > 0).ToList();
        var accepted = LoadAccepted(musicPath);
        return (bars.Where(b => !accepted.Contains(b)).ToList(),
            lines.Skip(1).Where(l => l.Length > 0 && !(BarOf(l) is int b && accepted.Contains(b))).ToList());
    }

    /// <summary>The bar a doubt speaks of: its first number («Battuta 8, …», «Bar 8, …»).</summary>
    public static int? BarOf(string doubt)
    {
        var m = System.Text.RegularExpressions.Regex.Match(doubt, @"\d+");
        return m.Success && int.TryParse(m.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int b) ? b : null;
    }

    public static IReadOnlySet<int> LoadAccepted(string musicPath)
    {
        if (ReadSide(musicPath, AcceptedSuffix) is not { } data) return new HashSet<int>();
        return System.Text.Encoding.UTF8.GetString(data).Split([' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int b) ? b : 0).Where(b => b > 0).ToHashSet();
    }

    public static void SaveAccepted(string musicPath, IEnumerable<int> bars) =>
        WriteSides(musicPath, new Dictionary<string, byte[]?> { [AcceptedSuffix] = System.Text.Encoding.UTF8.GetBytes(string.Join(" ", bars.Distinct().Order().Select(b => b.ToString(CultureInfo.InvariantCulture)))) });

    /// <summary>Checks the music again and writes what is still in doubt, leaving out the bars the organist called right.</summary>
    public static (IReadOnlyList<int> Bars, IReadOnlyList<string> Doubts) Recheck(string musicPath, byte[] music)
    {
        SaveDoubts(musicPath, OmrScoreCheck.Recheck(music));
        return LoadDoubts(musicPath);
    }
}
