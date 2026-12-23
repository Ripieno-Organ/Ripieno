using System.Diagnostics;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Player.Services;
using Ripieno.ScoreWriter.Engraving;
using Ripieno.ScoreWriter.IO;
using Ripieno.ScoreWriter.Model;
using SkiaSharp;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>
/// File › Esporta (4 Dec 2026, user: every MuseScore feature): the score as a PDF to print, a part alone (the voices, the
/// organ), the words for the choir, a MIDI file, and the sound of the loaded organ playing it (WAV, FLAC or MP3 as the
/// recordings are set).
/// </summary>
internal sealed partial class ScoreWriterPage
{
    /// <summary>How finely a page is drawn into the PDF: 300 dots per inch, as a printer wants.</summary>
    private const double PrintDpi = 300;

    private Task<string?> AskExportPath(string title, string extension, string suffix = "") =>
        AskSavePath(title, _ed.FilePath != null ? Path.GetDirectoryName(_ed.FilePath)! : ScoresFolder, extension: "." + extension, suffix: suffix);

    /// <summary>The file opened with the program the system uses for it (the PDF reader prints it).</summary>
    private static void OpenWithSystem(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { AudioLoadLog.AppendError("file esportato non aperto", ex); }
    }

    private async Task ExportFailed(Exception ex) => await TouchChoice.Tell(Owner, L.T("Esportazione non riuscita"), ex.Message);

    // ---------- PDF ----------

    /// <summary>The whole score, or a part of it (<paramref name="kind"/>), into a PDF opened for printing.</summary>
    private async Task ExportPdf(ScoreExport.PartKind? kind = null)
    {
        var sc = _ed.Score;
        if (kind is { } k)
        {
            var staves = ScoreExport.StavesOf(sc, k);
            if (staves.Count == 0)
            {
                await TouchChoice.Tell(Owner, L.T("Parte vuota"), k == ScoreExport.PartKind.Voices
                    ? L.T("Questa partitura non ha righi del canto o del coro.") : L.T("Questa partitura non ha righi dell'organo."));
                return;
            }
            if (staves.Count < sc.Staves.Count) sc = ScoreExport.Part(sc, staves)!;
        }
        string suffix = kind switch
        {
            ScoreExport.PartKind.Voices => " - " + L.T("canto"),
            ScoreExport.PartKind.Organ => " - " + L.T("organo"),
            _ => "",
        };
        if (await AskExportPath(L.T("Stampa in PDF"), "pdf", suffix) is not string path) return;
        try
        {
            WritePdf(Engraver.Render(sc, new Ripieno.ScoreWriter.Engraving.RenderOptions()), path);
            OpenWithSystem(path);
            _status.Text = L.F("PDF salvato: {0}", path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await ExportFailed(ex); }
    }

    /// <summary>
    /// The PDF of a MusicXML file (the score of a «Registra» take, 6 Dec 2026: no more Score Creator), printed as the editor
    /// prints its own scores. The drawing runs on the UI thread, where Avalonia's pictures are made.
    /// </summary>
    internal static void WritePdfOf(string musicXml, string pdf)
    {
        var score = MusicXmlReader.Load(musicXml);
        void Draw() => WritePdf(Engraver.Render(score, new Ripieno.ScoreWriter.Engraving.RenderOptions()), pdf);
        if (Application.Current == null || Dispatcher.UIThread.CheckAccess()) Draw();
        else Dispatcher.UIThread.Invoke(Draw);
    }

    /// <summary>Every page drawn at <see cref="PrintDpi"/> on white paper, one PDF page each, at the page's real size.</summary>
    internal static void WritePdf(RenderResult r, string path)
    {
        double scale = PrintDpi / 96;   // the engraver's pages are in 1/96 inch
        int w = (int)Math.Round(r.PageWidth * scale), h = (int)Math.Round(r.PageHeight * scale);
        float pw = (float)(r.PageWidth * 0.75), ph = (float)(r.PageHeight * 0.75);   // points: 72 per inch
        string temp = path + ".tmp";
        using (var stream = File.Create(temp))
        using (var document = SKDocument.CreatePdf(stream))
        {
            foreach (var page in r.Pages)
            {
                using var bitmap = new RenderTargetBitmap(new PixelSize(w, h));
                using (var dc = bitmap.CreateDrawingContext())
                {
                    dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
                    using (dc.PushTransform(Matrix.CreateScale(scale, scale))) page.Draw(dc);
                }
                using var png = new MemoryStream();
                bitmap.Save(png);
                png.Position = 0;
                using var picture = SKBitmap.Decode(png);
                var canvas = document.BeginPage(pw, ph);
                using (var paint = new SKPaint { IsAntialias = true })
                using (var image = SKImage.FromBitmap(picture))
                    canvas.DrawImage(image, new SKRect(0, 0, pw, ph), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
                document.EndPage();
            }
            document.Close();
        }
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>The words of every stanza on A4 pages, the title on top, for the choir (no notes).</summary>
    private async Task ExportChoirWords()
    {
        var stanzas = ScoreExport.Stanzas(_ed.Score).Where(s => s.Length > 0).ToList();
        if (stanzas.Count == 0)
        {
            await TouchChoice.Tell(Owner, L.T("Nessuna parola"), L.T("Questa partitura non ha ancora parole sotto le note: scrivile con «Parole sulla partitura» o «Testo cantato tutto di seguito»."));
            return;
        }
        if (await AskExportPath(L.T("Parole per il coro"), "pdf", " - " + L.T("parole")) is not string path) return;
        try
        {
            WriteWordsPdf(_ed.Score.Title, stanzas, path);
            OpenWithSystem(path);
            _status.Text = L.F("PDF salvato: {0}", path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await ExportFailed(ex); }
    }

    internal static void WriteWordsPdf(string title, IReadOnlyList<string> stanzas, string path)
    {
        const float pw = 595, ph = 842, margin = 64, size = 15, gap = 14;
        var face = Ripieno.Player.Controls.RipienoFonts.Skia(Ripieno.Player.Controls.RipienoFonts.Titles);
        var bold = Ripieno.Player.Controls.RipienoFonts.Skia(Ripieno.Player.Controls.RipienoFonts.Titles, bold: true);
        using var font = new SKFont(face, size);
        using var number = new SKFont(bold, size);
        using var heading = new SKFont(bold, 22);
        using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        string temp = path + ".tmp";
        using (var stream = File.Create(temp))
        using (var document = SKDocument.CreatePdf(stream))
        {
            var canvas = document.BeginPage(pw, ph);
            float y = margin + 22;
            canvas.DrawText(title, pw / 2, y, SKTextAlign.Center, heading, ink);
            y += 40;
            float indent = number.MeasureText("00. ");
            for (int i = 0; i < stanzas.Count; i++)
            {
                var lines = Wrap(stanzas[i], font, pw - 2 * margin - indent);
                float height = lines.Count * font.Spacing;
                if (y + height > ph - margin && y > margin + 70)
                {
                    document.EndPage();
                    canvas = document.BeginPage(pw, ph);
                    y = margin + size;
                }
                canvas.DrawText($"{i + 1}.", margin, y, SKTextAlign.Left, number, ink);
                foreach (string line in lines)
                {
                    canvas.DrawText(line, margin + indent, y, SKTextAlign.Left, font, ink);
                    y += font.Spacing;
                }
                y += gap;
            }
            document.EndPage();
            document.Close();
        }
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>The words broken into lines no wider than <paramref name="width"/>, a new line after a full stop or a comma when the line is long.</summary>
    private static List<string> Wrap(string text, SKFont font, float width)
    {
        var lines = new List<string>();
        string line = "";
        foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string next = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && font.MeasureText(next) > width) { lines.Add(line); line = word; }
            else line = next;
            // a verse ends at its punctuation, as a hymnal prints it, once the line is half full
            if (word.Length > 0 && ".;:!?".Contains(word[^1]) && font.MeasureText(line) > width / 2) { lines.Add(line); line = ""; }
        }
        if (line.Length > 0) lines.Add(line);
        return lines;
    }

    // ---------- MIDI ----------

    private async Task ExportMidi()
    {
        if (await AskExportPath(L.T("Esporta in MIDI"), "mid") is not string path) return;
        try
        {
            await File.WriteAllBytesAsync(path, ScoreExport.Midi(_ed.Score));
            _status.Text = L.F("MIDI salvato: {0}", path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await ExportFailed(ex); }
    }

    // ---------- the sound of the organ ----------

    private bool _exportingAudio;

    /// <summary>
    /// The score played from the start on the organ loaded while «Registra» records it (the same recording, its format from
    /// the settings): when the music and its echo have ended the sound file is renamed after the score and shown.
    /// </summary>
    private async Task ExportAudio()
    {
        if (_session.Organ == null || _session.Engine is not { } engine)
        {
            await TouchChoice.Tell(Owner, L.T("Nessun organo"), L.T("Per avere il suono carica prima un organo: la partitura si sente e si registra su quello."));
            return;
        }
        var recording = _session.Recording;
        if (recording.IsRecording || _exportingAudio)
        {
            await TouchChoice.Tell(Owner, RecordingSession.Title, L.T("Una registrazione è già in corso: fermala prima."));
            return;
        }
        var take = _session.Settings.Recording.Take(video: false);
        take.Midi = false;
        if (take.NeedsFfmpeg && await Task.Run(Ffmpeg.Find) == null) take.AudioFormat = RecordingFormat.Wav;   // nothing to download here: a WAV
        StopPlaying();
        _exportingAudio = true;
        try
        {
            recording.Start(take, engine.SampleRate, _session.Organ);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _exportingAudio = false;
            await TouchChoice.Tell(Owner, RecordingSession.NotStartedTitle, RecordingSession.NotStarted(ex));
            return;
        }
        var ended = new TaskCompletionSource();
        void OnEnd() => ended.TrySetResult();
        _player.Stopped += OnEnd;
        try
        {
            if (!PlayFrom(0)) ended.TrySetResult();
            _status.Text = L.T("Registro la partitura suonata dall'organo… (Spazio per fermare)");
            await ended.Task;
            await Task.Delay(2500);   // the last chord dies away in the church
        }
        finally { _player.Stopped -= OnEnd; }
        var result = await recording.StopAsync();
        _exportingAudio = false;
        // only the sound is kept: the take's own score of the keys is not wanted here
        string? sound = null;
        foreach (string f in result.Files)
        {
            string ext = Path.GetExtension(f).ToLowerInvariant();
            if (ext is ".wav" or ".flac" or ".mp3" && sound == null) sound = f;
            else try { File.Delete(f); } catch (IOException) { }
        }
        if (sound == null)
        {
            await TouchChoice.Tell(Owner, L.T("Esportazione non riuscita"), string.Join("\n", result.Problems.DefaultIfEmpty(L.T("Nessun suono registrato."))));
            return;
        }
        string named = Ripieno.Player.Views.ScoreImport.FreeName(Path.GetDirectoryName(sound)!, SafeName(_ed.Score.Title), Path.GetExtension(sound));
        try { File.Move(sound, named); sound = named; } catch (IOException) { }
        var shown = result with { Files = [sound] };
        if (await TouchChoice.Confirm(Owner, L.T("Suono esportato"), L.F("{0}\n{1}", sound, result.Summary), RecordingResult.OpenFolderText, RecordingResult.FineText))
            shown.ShowFolder();
        UpdateChrome();
    }
}
