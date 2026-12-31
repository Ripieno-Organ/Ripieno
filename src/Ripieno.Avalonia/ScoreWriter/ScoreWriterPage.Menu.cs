using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Player.Services;
using Ripieno.ScoreWriter.Editing;
using Ripieno.ScoreWriter.IO;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>The menus (MuseScore's File, Modifica, Aggiungi, Formato, Strumenti, Riproduci, Aiuto) and the file commands.</summary>
internal sealed partial class ScoreWriterPage
{
    /// <summary>Where scores are kept unless the organist chooses another folder: Documenti\Ripieno\Partiture.</summary>
    private static string ScoresFolder => Path.Combine(PlayerSettings.DataFolder, "Partiture");

    private Control Menu()
    {
        var menu = new Menu { Background = Look.Panel, Foreground = Look.Ink };
        menu.Items.Add(Group(L.T("_File"),
            Item(L.T("Nuova partitura…"), "Ctrl+N", () => _ = New()),
            Item(L.T("Apri…"), "Ctrl+O", () => _ = Open()),
            Item(L.T("Apri recenti…"), "", () => _ = OpenRecent()),
            null,
            Item(L.T("Salva"), "Ctrl+S", () => _ = Save()),
            Item(L.T("Salva con nome…"), "Ctrl+Shift+S", () => _ = SaveAs()),
            null,
            Item(L.T("Stampa / PDF…"), "Ctrl+P", () => _ = ExportPdf()),
            Item(L.T("Parte del canto e del coro in PDF…"), "", () => _ = ExportPdf(ScoreExport.PartKind.Voices)),
            Item(L.T("Parte dell'organo in PDF…"), "", () => _ = ExportPdf(ScoreExport.PartKind.Organ)),
            Item(L.T("Parole per il coro in PDF…"), "", () => _ = ExportChoirWords()),
            Item(L.T("Esporta in MIDI…"), "", () => _ = ExportMidi()),
            Item(L.T("Esporta il suono dell'organo…"), "", () => _ = ExportAudio()),
            null,
            Item(L.T("Chiudi partitura"), "", () => _ = CloseScore())));
        menu.Items.Add(Group(L.T("_Modifica"),
            Item(L.T("Annulla"), "Ctrl+Z", _ed.Undo),
            Item(L.T("Ripeti"), "Ctrl+Y", _ed.Redo),
            null,
            Item(L.T("Taglia"), "Ctrl+X", () => _ed.Cut()),
            Item(L.T("Copia"), "Ctrl+C", CopyChosen),
            Item(L.T("Incolla"), "Ctrl+V", PasteHere),
            Item(L.T("Ripeti la selezione dopo sé stessa"), "R", () => _ed.RepeatSelection()),
            null,
            Item(L.T("Elimina selezione"), "Delete", _ed.Delete),
            Item(L.T("Pausa visibile / invisibile"), "V", _ed.ToggleInvisible)));
        menu.Items.Add(Group(L.T("_Aggiungi"),
            Item(L.T("Testo sopra il rigo…"), "Ctrl+T", () => _ = TextAbove()),
            Item(L.T("Dinamica…"), "Ctrl+D", () => _ = Dynamic()),
            Item(L.T("Parole sulla partitura, nota per nota"), "Ctrl+L", StartLyricBox),
            Item(L.T("Testo cantato tutto di seguito…"), "", () => _ = Lyrics()),
            Item(L.T("Cancella tutte le parole…"), "", () => _ = ClearWords()),
            Item(L.T("Parole della strofa (detta, canta o incolla)…"), "Ctrl+Shift+L", () => _ = Dictate()),
            Item(L.T("Abbellimenti…"), "Ctrl+G", () => _ = Graces()),
            null,
            Item(L.T("Corona"), "", _ed.ToggleFermata),
            Item(L.T("Trillo"), "", _ed.ToggleTrill),
            null,
            Item(L.T("Forcella crescendo"), "", () => _ed.SetHairpin(WedgeType.Crescendo)),
            Item(L.T("Forcella diminuendo"), "", () => _ed.SetHairpin(WedgeType.Diminuendo)),
            Item(L.T("rit. (l'organo rallenta)"), "", () => _ed.SetText("rit.")),
            Item(L.T("a tempo"), "", () => _ed.SetText("a tempo")),
            Item(L.T("Ottava sopra (8va)"), "", () => _ed.ToggleOttava(1)),
            Item(L.T("Ottava sotto (8vb)"), "", () => _ed.ToggleOttava(-1)),
            Item(L.T("Lettera di chiamata…"), "", () => _ = Rehearsal()),
            Item(L.T("Diteggiatura…"), "", () => _ = Fingering()),
            null,
            Item(L.T("Duina"), "Ctrl+Shift+2", () => Tuplet(2)),
            Item(L.T("Terzina"), "Ctrl+Shift+3", () => Tuplet(3)),
            Item(L.T("Quartina"), "Ctrl+Shift+4", () => Tuplet(4)),
            Item(L.T("Quintina"), "Ctrl+Shift+5", () => Tuplet(5)),
            null,
            Item(L.T("Righi del canto o del coro…"), "I", () => _ = AddVoiceStaff()),
            Item(L.T("Togli il rigo scelto…"), "", () => _ = RemoveStaff()),
            null,
            Item(L.T("Inserisci battuta prima della selezione"), "Insert", _ed.InsertMeasure),
            Item(L.T("Aggiungi battuta alla fine"), "Ctrl+B", () => _ed.AppendMeasures(1)),
            Item(L.T("Aggiungi 4 battute alla fine"), "", () => _ed.AppendMeasures(4))));
        menu.Items.Add(Group(L.T("_Formato"),
            Item(L.T("Proprietà della partitura…"), "", () => _ = Properties()),
            Item(L.T("Armatura di chiave…"), "", () => _ = KeySignature()),
            Item(L.T("Indicazione di tempo…"), "", () => _ = TimeSignature()),
            Item(L.T("Battuta in levare…"), "", () => _ = Pickup()),
            Item(L.T("Durata della battuta…"), "", () => _ = MeasureLength()),
            Item(L.T("Metronomo…"), "", () => _ = Metronome()),
            null,
            Item(L.T("A capo dopo questa battuta"), "", _ed.ToggleSystemBreak)));
        menu.Items.Add(Group(L.T("_Strumenti"),
            Item(L.T("Elimina battute selezionate"), "Ctrl+Delete", _ed.DeleteMeasures),
            Item(L.T("Trasporta tutta la partitura…"), "", () => _ = TransposeAll()),
            Item(L.T("Nota enarmonica (Do♯ ↔ Re♭)"), "J", _ed.Respell),
            null,
            Item(L.T("Metodo di scrittura…"), "", () => _ = ChooseMethod()),
            Check(L.F("Metodo: {0}", MethodName(WriteMethod.Classic)), () => Method == WriteMethod.Classic, _ => SetMethod(WriteMethod.Classic)),
            Check(L.F("Metodo: {0}", MethodName(WriteMethod.Timed)), () => Method == WriteMethod.Timed, _ => SetMethod(WriteMethod.Timed)),
            Check(L.F("Metodo: {0}", MethodName(WriteMethod.Quick)), () => Method == WriteMethod.Quick, _ => SetMethod(WriteMethod.Quick)),
            Item(L.T("Impara il tasto della pausa…"), "", () => Learn(Learning.Rest)),
            Item(L.T("Impara il tasto che cambia gruppo di valori…"), "", () => Learn(Learning.Group)),
            null,
            Check(L.T("Ogni tastiera dell'organo scrive sul suo rigo"), () => _keyboardChoosesStaff, v => { _keyboardChoosesStaff = v; UpdateOrganStatus(); })));
        menu.Items.Add(Group(L.T("_Riproduci"),
            Item(L.T("Riproduci / Ferma"), "Space", TogglePlay)));
        menu.Items.Add(Group(L.T("A_iuto"),
            Item(L.T("Scorciatoie da tastiera"), "", () => _ = Help())));
        return menu;
    }

    private static MenuItem Group(string header, params MenuItem?[] items)
    {
        var g = new MenuItem { Header = header };
        foreach (var i in items) g.Items.Add(i ?? (object)new Separator());
        return g;
    }

    private MenuItem Item(string header, string gesture, Action clicked)
    {
        // The gesture is only shown (the page's key handler does the work), as MuseScore shows it beside the command
        var i = new MenuItem { Header = header, InputGesture = gesture.Length > 0 ? global::Avalonia.Input.KeyGesture.Parse(gesture) : null };
        // the keys go back to the score: a box opened by the command gives them back to it, not to the closed menu
        // (5 Dec 2026: after «Trasporta…» Ctrl+Z did nothing)
        i.Click += (_, _) => { _view.Focus(); clicked(); };
        return i;
    }

    private static MenuItem Check(string header, Func<bool> get, Action<bool> set)
    {
        var i = new MenuItem { Header = header, ToggleType = MenuItemToggleType.CheckBox, IsChecked = get() };
        i.Click += (_, _) => { set(!get()); i.IsChecked = get(); };
        return i;
    }

    // ---------- file ----------


    /// <summary>«Apri…»: the confirmed cantos too (5 Dec 2026, user: «non mi fa scegliere un .canto»), opened as «Modifica nell'Editor partiture».</summary>
    private static readonly string[] CantiAndScores = [Ripieno.Player.Engine.Liturgy.CantoPackage.Extension, ".musicxml", ".xml", ".mxl"];

    /// <summary>Saves or lets go of the work (asked when it has changes), then leaves the writer: the other pages open again.</summary>
    private async Task CloseScore()
    {
        if (!await ConfirmDiscard()) return;
        StopPlaying();
        _ed.Dirty = false;
        FollowCopy();
        Closed?.Invoke();
    }

    /// <summary>
    /// On a canto's own music no other score is made or opened: «Salva» and «Fatto ›» would put it in the canto (30 Dec 2026).
    /// True = refused, and said.
    /// </summary>
    private async Task<bool> OnlyTheCanto()
    {
        if (!ForCanto) return false;
        await TouchChoice.Tell(Owner, L.T("Editor partiture"), L.T("Stai correggendo la musica di un canto: finisci con «Fatto › torna al canto», poi apri o scrivi un'altra partitura da «Editor partiture»."));
        return true;
    }

    private async Task<bool> ConfirmDiscard()
    {
        KeepTypedWords();
        if (!_ed.Dirty) return true;
        int answer = await TouchChoice.Ask(Owner, L.T("Modifiche non salvate"), L.T("Ci sono modifiche non salvate. Vuoi salvarle?"),
            L.T("Salva"), L.T("Non salvare"), L.T("Annulla"));
        if (answer == 1) LetGo();
        return answer switch { 0 => await Save(), 1 => true, _ => false };
    }

    /// <summary>A new or just opened score starts with its first bar chosen and the keys on the sheet (user, 1 Dec 2026).</summary>
    private void FirstBarChosen()
    {
        _ed.SelectMeasure(0, 0);
        _view.Focus();
    }

    /// <summary>
    /// Sung staves put on top of the organ, as MuseScore's «Strumenti» (4 Dec 2026, user: «vorrei aggiungere le voci del canto,
    /// soprano contralto tenore basso»): the melody alone or the choir, on four staves or two. Staves already there stay.
    /// </summary>
    private async Task AddVoiceStaff()
    {
        var d = new ScoreForm(L.T("Righi del canto o del coro"));
        var choice = d.AddCombo(L.T("Aggiungi"), Editor.SungChoices.Select(c => L.T(c.Label)), 0);
        d.AddNote(L.T("I righi vanno sopra l'organo, ognuno con la sua chiave (il tenore in chiave di violino un'ottava sotto) e si salvano come parti separate, " +
            "così «Prove» trova ogni voce. Su «Soprano e Contralto» il soprano è la voce 1 e il contralto la voce 2 (lo stesso per tenore e basso). " +
            "I righi che ci sono già restano."));
        if (!await d.Ask(Owner)) return;
        var names = Editor.SungChoices[Math.Max(0, choice.SelectedIndex)].Names;
        int added = _ed.AddSungStaves(names);
        if (added > 0) _status.Text = L.T("Aggiunti i righi: scrivi la melodia e poi le parole sotto.");
        else await TouchChoice.Tell(Owner, L.T("Righi del canto o del coro"), L.T("La partitura ha già questi righi."));
    }

    /// <summary>The staff of the selection taken away, asked first (its music goes with it; Annulla brings it back).</summary>
    private async Task RemoveStaff()
    {
        var sc = _ed.Score;
        int s = _ed.CurrentStaff;
        if (sc.Staves.Count < 2 || s >= sc.Staves.Count)
        {
            await TouchChoice.Tell(Owner, L.T("Togli il rigo"), L.T("La partitura ha un solo rigo: non si può togliere."));
            return;
        }
        string name = sc.Staves[s].Name.Length > 0 ? Score.ShownName(sc.Staves[s].Name) : L.F("Rigo {0}", s + 1);
        int answer = await TouchChoice.Ask(Owner, L.T("Togli il rigo"),
            L.F("Tolgo il rigo «{0}» con tutta la sua musica? (Ctrl+Z lo rimette)", name), L.T("Togli"), L.T("Annulla"));
        if (answer == 0 && _ed.RemoveStaff(s)) _status.Text = L.F("Tolto il rigo «{0}».", name);
    }

    private async Task New()
    {
        if (await OnlyTheCanto()) return;
        if (!await ConfirmDiscard()) return;
        StopPlaying();
        var d = new ScoreForm(L.T("Nuova partitura"));
        var title = d.AddText(L.T("Titolo"), L.T("Senza titolo"));
        var subtitle = d.AddText(L.T("Sottotitolo"), "");
        var composer = d.AddText(L.T("Compositore"), "");
        var preset = d.AddCombo(L.T("Organico"), Score.Presets.Select(L.T), 0);
        var key = d.AddCombo(L.T("Tonalità"), KeyChoices(), 7);
        var time = d.AddCombo(L.T("Tempo (metro)"), TimeChoices, 0, editable: true);
        var count = d.AddText(L.T("Numero di battute"), "16");
        if (!await d.Ask(Owner)) return;
        var ts = ParseTime(time.Text ?? "") ?? new TimeSig();
        int n = int.TryParse(count.Text, out var c) ? Math.Clamp(c, 1, 2000) : 16;
        var created = Score.Create(Math.Max(0, preset.SelectedIndex), title.Text ?? "", composer.Text ?? "", Math.Max(0, key.SelectedIndex) - 7, ts, n);
        created.Subtitle = (subtitle.Text ?? "").Trim();
        _ed.Load(created, null);
        FirstBarChosen();
    }

    private async Task Open()
    {
        if (await OnlyTheCanto()) return;
        if (!await ConfirmDiscard()) return;
        Directory.CreateDirectory(ScoresFolder);
        // The Canti's way (5 Dec 2026): the archive's moments, entered as folders, confirmed cantos and loose scores alike
        string? root = CantoLibrary.Root(_session.Settings);
        if (await TouchFilePicker.Open(Owner, new PickRequest(L.T("Apri partitura"), PickMode.Open, CantiAndScores)
                { Root = root, Start = root ?? ScoresFolder, AllInArchive = true }) is string path)
            await OpenChosen(path);
    }

    /// <summary>A file chosen in «Apri…» or among the recent ones: a score here, a canto through the Canti.</summary>
    private async Task OpenChosen(string path)
    {
        if (!Ripieno.Player.Engine.Liturgy.CantoPackage.IsPackage(path)) await OpenFile(path);
        else if (OpenCanto != null)
        {
            Remember(path);
            OpenCanto(path);
        }
        else await TouchChoice.Tell(Owner, L.T("Apri partitura"), L.T("Un canto si apre nell'Editor partiture dai Canti: toccalo e scegli «Modifica nell'Editor partiture»."));
    }

    /// <summary>A score or canto of the organist's goes first among the recent ones (not the work copy of a canto's music).</summary>
    private void Remember(string path)
    {
        if (ForCanto || _saved != null) return;
        _session.Settings.TouchRecentScore(path);
        _session.Settings.Save();
    }

    /// <summary>Opens a MusicXML file (also used by the console to open a canto's music).</summary>
    public async Task OpenFile(string path)
    {
        try
        {
            var sc = MusicXmlReader.Load(path);
            bool mxl = path.EndsWith(".mxl", StringComparison.OrdinalIgnoreCase);
            _ed.Load(sc, mxl ? null : path);
            Remember(path);
            _opened = true;
            FirstBarChosen();
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            await TouchChoice.Tell(Owner, L.T("Impossibile aprire il file"), ex.Message);
        }
    }

    /// <summary>What a score that cannot be read throws.</summary>
    private static bool IsUnreadable(Exception ex) => ex is IOException or UnauthorizedAccessException or System.Xml.XmlException or InvalidDataException
        or FormatException or ArgumentException or InvalidOperationException;

    /// <summary>The canto's music has been opened: until then what the page shows is an empty sheet, never written into the canto.</summary>
    private bool _opened;

    private async Task<bool> Save()
    {
        KeepTypedWords();
        if (ForCanto && !_opened)
        {
            await TouchChoice.Tell(Owner, L.T("Impossibile aprire il file"), L.T("La musica di questo canto non si è aperta: non salvo niente, il canto resta com'è. Torna ai Canti con File › Chiudi partitura."));
            return false;
        }
        return _ed.FilePath is { } file ? await WriteTo(() => file)
            : _saveFolder != null ? await WriteTo(() => NewFileIn(_saveFolder)) : await PutInCanti();
    }

    /// <summary>«Salva con nome…»: on the Canti's moments; a canto's own music (or the Canti's own folder): a copy anywhere, from where it is.</summary>
    private async Task<bool> SaveAs() => _saveFolder != null || ForCanto
        ? await AskSavePath(L.T("Salva partitura"), _ed.FilePath != null ? Path.GetDirectoryName(_ed.FilePath)! : ScoresFolder) is string path && await WriteTo(() => path)
        : await PutInCanti();

    /// <param name="where">The file; found here, so that a folder no longer there (a share gone) is said as every other error.</param>
    private async Task<bool> WriteTo(Func<string> where)
    {
        try
        {
            KeepTypedWords();
            string path = where();
            MusicXmlWriter.Save(_ed.Score, path);
            _ed.FilePath = path;
            // The canto first: when it could not take the music the work is not saved, and the page is not left
            if (_saved != null && await _saved(path) is { } why)
            {
                _ed.Dirty = true;
                await TouchChoice.Tell(Owner, L.T("Salvataggio non riuscito"), L.F("Il canto non ha preso le modifiche: {0}\n\nRestano qui: riprova, oppure «Salva con nome…» su questo PC.", why));
                return false;
            }
            _ed.Dirty = false;
            Remember(path);
            UpdateChrome();
            if (_saved != null) _status.Text = L.T("Salvato anche nel canto");
            return true;
        }
        // (ArgumentException, XmlException: a character XML refuses, pasted into a title or the words)
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Xml.XmlException)
        {
            await TouchChoice.Tell(Owner, L.T("Salvataggio non riuscito"), ex.Message);
            return false;
        }
    }

    private static string SafeName(string s)
    {
        foreach (var c in Ripieno.Core.Io.FileNames.Invalid) s = s.Replace(c, '_');
        return string.IsNullOrWhiteSpace(s) ? "partitura" : s.Trim();
    }

    /// <summary>Asked by the window before the page is left: false = stay (unsaved changes kept).</summary>
    public Task<bool> CanLeave() => ConfirmDiscard();
}
