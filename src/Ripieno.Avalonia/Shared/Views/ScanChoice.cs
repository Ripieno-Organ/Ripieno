using System.Globalization;

namespace Ripieno.Player.Views;

/// <summary>A rectangle on a page, in the picture's own pixels.</summary>
internal readonly record struct PixelBox(double X, double Y, double Width, double Height)
{
    /// <summary>The rectangle a finger draws from <paramref name="x1"/>,<paramref name="y1"/> to <paramref name="x2"/>,<paramref name="y2"/>, either way round.</summary>
    public static PixelBox Between(double x1, double y1, double x2, double y2) =>
        new(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1));

    /// <summary>Big enough to be a choice (a smaller one is a slip of the finger, a tap).</summary>
    public bool Big => Width >= ScanChoice.MinSide && Height >= ScanChoice.MinSide;
}

/// <summary>One page of the scan: where it is and what the organist chose on it.</summary>
internal sealed class ScanPage(string path, int number)
{
    public string Path { get; } = path;
    /// <summary>Its place in the hymn, from 1 (moved with «Sposta», 3 Dec 2026).</summary>
    public int Number { get; set; } = number;
    /// <summary>In image pixels; null = the whole page.</summary>
    public PixelBox? Chosen { get; set; }
    /// <summary>A rectangle drawn is used exactly as drawn; a half or a whole page is cut down to the staves.</summary>
    public bool HandDrawn { get; set; }
    /// <summary>Part of the hymn.</summary>
    public bool Included { get; set; }
}

/// <summary>
/// What the organist chooses on a scan before it is read (ScanCropper, 5-14 Nov 2026), apart from how it is drawn
/// (19 Nov 2026, Avalonia port): the pages, the one on screen, the rectangle on each, whether the chosen part alone is
/// shown to be confirmed, and every word the window says. The WPF window and the Avalonia page are both made on it.
/// </summary>
internal sealed class ScanChoice
{
    /// <summary>The smallest side of a rectangle that counts, in image pixels.</summary>
    public const double MinSide = 50;

    private readonly List<ScanPage> _pages;

    public ScanChoice(IReadOnlyList<string> pages, string name)
    {
        // A hymn of two or three photos: every page is part of it. A whole book: the organist picks the hymn's pages.
        _pages = pages.Select((p, i) => new ScanPage(p, i + 1) { Included = pages.Count <= 4 }).ToList();
        Name = name;
    }

    public IReadOnlyList<ScanPage> Pages => _pages;
    public string Name { get; }
    public bool Several => _pages.Count > 1;
    public int Current { get; private set; }
    public ScanPage Now => _pages[Current];
    /// <summary>The chosen part alone on screen, waiting for «Leggi questo» or «Cambia riquadro».</summary>
    public bool Confirming { get; private set; }
    /// <summary>The size of the page on screen, in pixels (set when it is loaded).</summary>
    public int PixelWidth { get; set; }
    public int PixelHeight { get; set; }

    /// <summary>The page index to go to for <paramref name="index"/> (clamped): the caller loads it, then calls <see cref="ShowPage"/>.</summary>
    public int Target(int index) => Math.Clamp(index, 0, _pages.Count - 1);

    /// <summary>The page at <paramref name="index"/> is now on screen, <paramref name="width"/> x <paramref name="height"/> pixels.</summary>
    public void ShowPage(int index, int width, int height)
    {
        Current = Target(index);
        PixelWidth = width;
        PixelHeight = height;
        Confirm(false);
    }

    /// <summary>The finger moving from <paramref name="x1"/>,<paramref name="y1"/> to <paramref name="x2"/>,<paramref name="y2"/> (image pixels).</summary>
    public void Drag(double x1, double y1, double x2, double y2)
    {
        Now.Chosen = PixelBox.Between(x1, y1, x2, y2);
        Now.HandDrawn = true;
    }

    /// <summary>
    /// The finger lifted: a rectangle too small is dropped (false); a real one puts the page in the hymn and shows it alone
    /// to be confirmed (true; 8 Nov 2026, user: a rectangle on a two-hymn page also took bits of the other hymn).
    /// </summary>
    public bool Release()
    {
        if (Now.Chosen is not { } c) return false;
        if (!c.Big) { Now.Chosen = null; return false; }
        Now.Included = true;   // a rectangle drawn on a page puts it in the hymn
        return Confirm(true);
    }

    /// <summary>The chosen part alone on screen (<paramref name="on"/>), when there is one big enough; what it is now.</summary>
    public bool Confirm(bool on) => Confirming = on && Now.Chosen is { Big: true };

    /// <summary>«Tutta la pagina».</summary>
    public void Whole()
    {
        Now.Chosen = null;
        Now.HandDrawn = false;
        Now.Included = true;
        Confirming = false;
    }

    /// <summary>«Metà sinistra/destra» of a two-page scan, shown alone to be confirmed.</summary>
    public void Half(bool left)
    {
        Now.Chosen = new PixelBox(left ? 0 : PixelWidth / 2.0, 0, PixelWidth / 2.0, PixelHeight);
        Now.HandDrawn = false;
        Now.Included = true;
        Confirm(true);
    }

    /// <summary>
    /// «◀ Sposta» / «Sposta ▶»: the page on screen one place earlier (<paramref name="by"/> = -1) or later (+1); the pages are
    /// read in this order. 3 Dec 2026, user: pictures whose names are not in the hymn's order are put right by hand here.
    /// </summary>
    public bool Move(int by)
    {
        int to = Current + by;
        if (to < 0 || to >= _pages.Count) return false;
        (_pages[Current], _pages[to]) = (_pages[to], _pages[Current]);
        for (int i = 0; i < _pages.Count; i++) _pages[i].Number = i + 1;
        Current = to;
        return true;
    }

    public static (string Text, string Tip) MoveEarlier => (L.T("◀ Sposta"), L.T("Mette questa pagina un posto prima: le pagine si leggono nell'ordine delle miniature"));
    public static (string Text, string Tip) MoveLater => (L.T("Sposta ▶"), L.T("Mette questa pagina un posto dopo: le pagine si leggono nell'ordine delle miniature"));

    /// <summary>«Cambia riquadro»: back to the whole page to draw again.</summary>
    public void Redraw()
    {
        Now.Chosen = null;
        Confirm(false);
    }

    /// <summary>«Togli dal canto» / «Metti nel canto».</summary>
    public void ToggleIncluded() => Now.Included = !Now.Included;

    /// <summary>
    /// 14 Nov 2026: a picture of two facing pages read whole gave three files and sixty doubts (two hymns side by side,
    /// the words of one under the notes of the other). Before reading it whole the organist is asked which page.
    /// </summary>
    public bool AsksWhichHalf => !Confirming && (!Several || Now.Included) && Now.Chosen == null && TwoPages;

    /// <summary>The page on screen is two facing pages: from its shape when shown, then from its ink (<see cref="ScanCut.LooksTwoPages(IScanPicture)"/>) where the picture is read.</summary>
    public bool TwoPages { get; set; }

    /// <summary>A picture wider than tall by more than 15 %: two pages side by side.</summary>
    public static bool LooksTwoPages(int width, int height) => width > height * 1.15;

    /// <summary>The pages to read, in order: those in the hymn (every one, with a single page).</summary>
    public IReadOnlyList<ScanPage> ToRead => Several ? _pages.Where(p => p.Included).ToList() : _pages;

    /// <summary>Where the cut of <paramref name="page"/> goes: in <paramref name="outputFolder"/>, or its own «paginaN» folder when there are several.</summary>
    public string FolderFor(string outputFolder, ScanPage page) =>
        Several ? System.IO.Path.Combine(outputFolder, $"pagina{page.Number}") : outputFolder;

    // ------------------------------------------------------------------ what the window says

    public string Title => L.F("Scansione · {0}", Name);

    public string PageLabel => Several ? L.F("Pagina {0} di {1} · nel canto: {2}", Now.Number, _pages.Count, _pages.Count(p => p.Included)) : "";

    /// <summary>«Pagina non nel canto» over a page left out of the hymn.</summary>
    public bool ShowsLeftOut => Several && !Now.Included && !Confirming;
    public static string LeftOut => L.T("Pagina non nel canto");

    public string IncludeText => Now.Included ? L.T("Togli dal canto") : L.T("Metti nel canto");

    public string Hint => Confirming
        ? (Now.HandDrawn ? L.T("Questo è esattamente il riquadro che hai disegnato, e tutto ciò che verrà letto di questa pagina. ") : L.T("Questo è ciò che verrà letto: Ripieno ha tolto da solo titolo, crediti e bordi, tenendo le righe della musica con le parole. ")) + L.T("Se contiene pezzi di un altro canto o manca qualcosa, premi «Cambia riquadro» e ridisegnalo.")
        : Several
            ? L.T("Sfoglia le pagine con ◀ ▶ (o le frecce della tastiera, o tocca una pagina in basso). Su ogni pagina del canto disegna col dito un rettangolo intorno alla musica, o prendi la pagina intera o una metà; le pagine che non c'entrano toglile con «Togli dal canto». Poi «Leggi la partitura»: le pagine scelte diventano una partitura sola.")
            : L.T("Disegna col dito un rettangolo intorno al canto da leggere (titolo compreso va bene), oppure prendi una pagina intera. Poi «Leggi la partitura».");

    public static string Number(ScanPage page) => page.Number.ToString(CultureInfo.CurrentCulture);

    /// <summary>The question of <see cref="AsksWhichHalf"/>: «Pagina sinistra» = 0, «Pagina destra» = 1, «Tutta» = 2.</summary>
    public static (string Title, string Message, string[] Answers) WhichHalf => (L.T("Questa scansione sembra di due pagine"),
        L.T("Due pagine affiancate si leggono una alla volta: lette insieme le note di un canto e le parole dell'altro si mescolano. Quale pagina leggo?"),
        [L.T("Pagina sinistra"), L.T("Pagina destra"), L.T("Tutta, è un solo canto")]);

    public static (string Title, string Message) NothingChosen => (L.T("Nessuna pagina scelta"),
        L.T("Sfoglia le pagine e, su quelle del canto, disegna un riquadro o premi «Metti nel canto»."));

    public static string CannotOpenImage => L.T("Non riesco ad aprire l'immagine");
    public static string CannotOpenPage => L.T("Non riesco ad aprire la pagina");
    public static string CannotCut => L.T("Non riesco a preparare l'immagine");

    /// <summary>The buttons, as (text, tip): the choosing row, then the confirming row.</summary>
    public static (string Text, string Tip) WholeButton => (L.T("Tutta la pagina"), L.T("Legge l'immagine intera"));
    public static (string Text, string Tip) LeftButton => (L.T("Metà sinistra"), L.T("Una scansione di due pagine: la pagina di sinistra"));
    public static (string Text, string Tip) RightButton => (L.T("Metà destra"), L.T("Una scansione di due pagine: la pagina di destra"));
    public static string IncludeTip => L.T("Questa pagina non fa parte del canto (o sì, se era tolta)");
    public (string Text, string Tip) ReadButton => (L.T("Leggi la partitura"), Several
        ? L.T("Ripieno converte in partitura le pagine scelte, una dopo l'altra (mezzo minuto a pagina)")
        : L.T("Ripieno converte in partitura le note e le parole di quel che hai scelto (mezzo minuto)"));
    public static (string Text, string Tip) CancelButton => (L.T("Annulla"), L.T("Torna indietro senza leggere"));
    public (string Text, string Tip) ReadThisButton => (Several ? L.T("Leggi la partitura") : L.T("Leggi questo"),
        L.T("Ripieno converte in partitura quel che hai scelto (mezzo minuto a pagina)"));
    public static (string Text, string Tip) NextPageButton => (L.T("Va bene, pagina dopo ▶"), L.T("Tiene questo riquadro e passa alla pagina seguente"));
    public static (string Text, string Tip) RedrawButton => (L.T("Cambia riquadro"), L.T("Torna alla pagina intera per disegnare un altro riquadro"));
    public static (string Text, string Tip) PreviousArrow => ("◀", L.T("Pagina precedente (freccia sinistra)"));
    public static (string Text, string Tip) NextArrow => ("▶", L.T("Pagina seguente (freccia destra)"));
}
