using System.IO;

namespace Ripieno.Player;

/// <summary>
/// What the credits say (who made what Ripieno contains), apart from how they are drawn: the WPF page and the Avalonia
/// one show the same facts (17 Nov 2026). The same facts as THIRD-PARTY-NOTICES.md; the photos are read from
/// LoadingPhotos/CREDITS.md, embedded in the program, so the list never drifts.
/// </summary>
internal static class CreditsText
{
    /// <summary>A heading and the lines under it.</summary>
    public sealed record Section(string Title, IReadOnlyList<string> Lines);

    public static string Title => L.Pick("Crediti e licenze", "Credits and licences");

    // The page before the credits at the first start (9 Dec 2026, the user): Ripieno is open source and is NOT a
    // replacement for a professional product; who needs a safe instrument should buy one.
    public static string NoticeTitle => L.Pick("Prima di cominciare", "Before you start");

    public static string NoticeText => L.Pick(
        "Ripieno è un programma libero e open source: si distribuisce gratuitamente, così com'è, senza alcuna garanzia.\n\n"
        + "È fatto per studiare, provare i canti e suonare un organo virtuale a casa o in parrocchia, ma non è un prodotto "
        + "professionale e non vuole sostituirne uno: non può garantire la qualità del suono su ogni computer e su ogni scheda "
        + "audio, né che il suono non si interrompa o non abbia scatti mentre suoni.\n\n"
        + "Se ti serve uno strumento sicuro per la liturgia, i concerti o le registrazioni, con qualità garantita, assistenza e "
        + "senza fermi durante il suono, ti consigliamo di acquistare un software professionale per organo virtuale.\n\n"
        + "Grazie di provare Ripieno: ogni segnalazione aiuta a migliorarlo.",
        "Ripieno is free and open-source software: it is given away free of charge, as it is, without any warranty.\n\n"
        + "It is made for studying, rehearsing hymns and playing a virtual organ at home or in a parish, but it is not a "
        + "professional product and does not mean to replace one: it cannot guarantee the quality of the sound on every "
        + "computer and every sound card, nor that the sound never stops or clicks while you play.\n\n"
        + "If you need a dependable instrument for the liturgy, concerts or recordings, with guaranteed quality, support and "
        + "no dropouts while playing, we recommend buying professional virtual organ software.\n\n"
        + "Thank you for trying Ripieno: every report helps to make it better.");

    public static string NoticeContinue => L.Pick("Ho capito, continua", "I understand, continue");

    /// <summary>Under the name of the program: what it is and its version.</summary>
    public static string ProgramLine => L.Pick(AppInfo.Subtitle, AppInfo.SubtitleEnglish)
        + (AppInfo.VersionHidden ? "" : " · " + L.Pick("versione ", "version ") + AppInfo.Version);

    public static string Licence => L.Pick(
        "Ripieno è software libero: si distribuisce con la GNU General Public License versione 3 o successiva. Chi riceve il programma riceve anche i sorgenti.",
        "Ripieno is free software, released under the GNU General Public License version 3 or later. Whoever receives the program also receives its source code.");

    /// <summary>
    /// The three columns of the page: the code Ripieno comes from (under the program's name, <see cref="ProgramLine"/>
    /// and <see cref="Licence"/>), the libraries, then the sounds and the photos of the loading page.
    /// </summary>
    public static IReadOnlyList<Section>[] Columns() => [Program(), Libraries(), SoundsAndPhotos()];

    private static List<Section> Program() =>
    [
        new(L.Pick("Codice da altri progetti liberi", "Code from other free projects"),
        [
            "GrandOrgue — GPL 2.0+ · " + L.Pick("file ODF, combinazioni, temperamenti, pannelli e loro immagini, motore audio, riverbero, setter",
                "ODF files, combinations, temperaments, panels and their pictures, audio engine, reverb, setter"),
            "OdfEdit © Eric Turpault — GPL 3.0 · " + L.Pick("la conversione dei set campionati in formato Hauptwerk", "the conversion of sample sets in Hauptwerk format"),
        ]),
        new(L.Pick("Organi campionati", "Sampled organs"),
        [
            L.Pick("I campioni e le definizioni degli organi sono di chi li ha prodotti, con le loro licenze: Ripieno non li contiene, li legge sul tuo PC. Converti un set solo se la sua licenza lo permette.",
                "Organ samples and definitions belong to their makers, under their own licences: Ripieno does not contain them, it reads them on your PC. Convert a set only if its licence allows it."),
        ]),
        new(L.Pick("Marchi", "Trademarks"),
        [
            // 12 Dec 2026, the user: only marks of things Ripieno uses (ASIO), no Hauptwerk here; OdfEdit is credited above
            L.Pick("ASIO è un marchio di Steinberg Media Technologies GmbH.",
                "ASIO is a trademark of Steinberg Media Technologies GmbH."),
        ]),
    ];

    private static List<Section> Libraries() =>
    [
        new(L.Pick("Librerie", "Libraries"),
        [
            "NAudio © Mark Heath — MIT",
            "FFmpeg © " + L.Pick("gli autori di FFmpeg — GPL, programma a parte scaricato al primo video, FLAC o MP3", "the FFmpeg developers — GPL, a separate program fetched for the first video, FLAC or MP3"),
            "Concentus (Opus) © Xiph.Org, Skype, CSIRO, Microsoft, Logan Stromberg — BSD",
            "PortAudio © Ross Bencina, Phil Burk — MIT",
            "7-Zip © Igor Pavlov — LGPL 2.1+ " + L.Pick("con restrizione unRAR", "with the unRAR restriction"),
            "WavPack © David Bryant — BSD",
            "ONNX Runtime © Microsoft — MIT",
            "SkiaSharp © Microsoft — MIT",
            "wgpu © the gfx-rs developers — MIT / Apache 2.0 · " + L.Pick("disegno dell'organo 3D", "drawing of the 3D organ"),
            "Docnet © Modestas Petravicius — MIT · PDFium © The PDFium Authors — BSD / Apache 2.0",
            "PdfPig © UglyToad — Apache 2.0",
            "PaddleOCR © PaddlePaddle Authors — Apache 2.0 · RapidOCR © RapidAI — Apache 2.0 · " +
                L.Pick("modelli ONNX e procedimento di lettura delle parole", "ONNX models and the way the words are read"),
        ]),
        new(L.Pick("Caratteri", "Fonts"),
        [
            "Bravura © Steinberg Media Technologies — SIL Open Font License 1.1 · " + L.Pick("note sulle partiture", "notes on the scores"),
            "Selawik © Microsoft · Gelasio © Eben Sorkin · Noto Sans Mono, Noto Sans Symbols 2, Noto Music © Google · Arimo © Google — SIL Open Font License 1.1 · "
                + L.Pick("testi e segni dell'interfaccia", "text and signs of the interface"),
            "Fluent UI System Icons © Microsoft — MIT · " + L.Pick("icone", "icons"),
            "IM Fell English © Igino Marini · Cardo © David Perry · EB Garamond © Georg Duffner, Octavio Pardo · Sorts Mill Goudy © Barry Schwartz · " +
                "Crimson Text © Sebastian Kosch · Cinzel © Natanael Gama · Cormorant © Christian Thalmann · UnifrakturMaguntia © J. 'Mach' Wust · " +
                "Felipa © Fontstage · Marcellus, Quintessential © Astigmatic · Playfair Display © Claus Eggers Sørensen · " +
                "Barlow © Jeremy Tribby · Oswald © Vernon Adams — SIL Open Font License 1.1 · " + L.Pick("scritte dei registri (licenze in Fonts\\Licenze)", "stop lettering (licences in Fonts\\Licenze)"),
        ]),
    ];

    private static List<Section> SoundsAndPhotos()
    {
        var sections = new List<Section>();
        var rooms = Engine.Sound.ImpulseResponseCatalog.Load();
        if (rooms.Count > 0)
            sections.Add(new(L.Pick("Chiese del riverbero (OpenAIR, CC BY 4.0, modificate)", "Reverb churches (OpenAIR, CC BY 4.0, modified)"),
                rooms.Select(r => $"{r.Room} — {r.Author}").ToList()));
        sections.Add(new(L.Pick("Foto della pagina di caricamento (Wikimedia Commons, CC BY-SA, ridotte e sfocate)",
            "Loading page photos (Wikimedia Commons, CC BY-SA, resized and blurred)"), PhotoCredits().ToList()));
        return sections;
    }

    /// <summary>«subject — author, licence» for every row of LoadingPhotos/CREDITS.md.</summary>
    internal static IEnumerable<string> PhotoCredits()
    {
        using Stream? stream = typeof(CreditsText).Assembly.GetManifestResourceStream("Ripieno.LoadingPhotos.CREDITS.md");
        if (stream == null) yield break;
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            string[] cells = line.Split('|', StringSplitOptions.TrimEntries);
            // | file | subject | author | licence | link |  -> cells[1..5]
            if (cells.Length < 6 || !cells[1].EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)) continue;
            yield return $"{cells[2]} — {cells[3]}, {cells[4]}";
        }
    }
}
