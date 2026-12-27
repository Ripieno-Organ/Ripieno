using System.IO;
using Ripieno.Player.Services;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>«Controlla Ripieno» (25 Dec 2026): what each check says from what it is given, and what the report hides.</summary>
public class SelfCheckTests
{
    private static string TempFolder()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ripieno-selfcheck-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    [Fact]
    public void AFolderThatIsNotThereIsAProblemOnlyWhenRipienoWritesIntoIt()
    {
        string gone = Path.Combine(Path.GetTempPath(), "ripieno-non-esiste-" + Guid.NewGuid().ToString("N"));
        Assert.Equal(CheckVerdict.Fail, SelfCheck.Folder("Lavoro", gone, written: true).Verdict);
        Assert.Equal(CheckVerdict.Warn, SelfCheck.Folder("Organi", gone, written: false).Verdict);
    }

    [Fact]
    public void AFolderIsJudgedByTheRoomLeftAndNothingIsLeftBehind()
    {
        string folder = TempFolder();
        try
        {
            Assert.Equal(CheckVerdict.Ok, SelfCheck.Folder("Lavoro", folder, written: true, _ => 50L << 30).Verdict);
            Assert.Equal(CheckVerdict.Warn, SelfCheck.Folder("Lavoro", folder, written: true, _ => SelfCheck.LittleRoom - 1).Verdict);
            Assert.Equal(CheckVerdict.Fail, SelfCheck.Folder("Lavoro", folder, written: true, _ => SelfCheck.NoRoom - 1).Verdict);
            Assert.Equal(CheckVerdict.Ok, SelfCheck.Folder("Lavoro", folder, written: true, _ => null).Verdict);
            Assert.Empty(Directory.GetFiles(folder));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void LittleMemoryIsAWarning()
    {
        Assert.Equal(CheckVerdict.Warn, SelfCheck.Memory(1L << 30, 16L << 30).Verdict);
        Assert.Equal(CheckVerdict.Ok, SelfCheck.Memory(8L << 30, 16L << 30).Verdict);
    }

    [Fact]
    public void MidiSaysWhichChosenKeyboardIsNotPlugged()
    {
        Assert.Equal(CheckVerdict.Ok, SelfCheck.Midi(["Viscount", "Pedali"], ["viscount"]).Verdict);
        var missing = SelfCheck.Midi(["Pedali"], ["Viscount", "Pedali"]);
        Assert.Equal(CheckVerdict.Warn, missing.Verdict);
        Assert.Contains("Viscount", missing.Said);
        Assert.Equal(CheckVerdict.Warn, SelfCheck.Midi([], []).Verdict);
        Assert.Equal(CheckVerdict.Ok, SelfCheck.Midi(["Pedali"], []).Verdict);
    }

    [Fact]
    public void AnOrganWithSamplesMissingIsAProblem()
    {
        Assert.Equal(CheckVerdict.Ok, SelfCheck.Organ("Azzio", 900, 3L << 30, 0, 0, 0).Verdict);
        Assert.Equal(CheckVerdict.Warn, SelfCheck.Organ("Azzio", 900, 3L << 30, 0, 0, 4).Verdict);
        Assert.Equal(CheckVerdict.Fail, SelfCheck.Organ("Azzio", 900, 3L << 30, 2, 0, 0).Verdict);
        Assert.Equal(CheckVerdict.Fail, SelfCheck.Organ("Azzio", 900, 3L << 30, 0, 1, 0).Verdict);
        Assert.Equal(CheckVerdict.Fail, SelfCheck.Organ("Azzio", 0, 0, 0, 0, 0).Verdict);
    }

    [Fact]
    public void OnlyTheErrorsOfTheLastDayCount()
    {
        var now = new DateTime(2026, 12, 25, 20, 0, 0);
        string[] log =
        [
            "2026-12-20 10:00:00.000 ERRORE [MIDI]: vecchio",
            "2026-12-25 09:00:00.000 [memoria dopo il caricamento]: Ripieno 3.0 GB",
            "2026-12-25 10:00:00.000 ERRORE [registrazione]: il file non si apre",
            "   at Ripieno.Player.Services.Something()",
            "",
        ];
        var found = SelfCheck.Errors(log, now);
        Assert.Equal(CheckVerdict.Warn, found.Verdict);
        Assert.StartsWith("1 ", found.Said);
        Assert.Contains("il file non si apre", found.Said);
        Assert.Equal(CheckVerdict.Ok, SelfCheck.Errors(log, now.AddDays(3)).Verdict);
        Assert.Equal(CheckVerdict.Ok, SelfCheck.Errors([], now).Verdict);
    }

    [Fact]
    public void TheReportHidesTheUserAndEndsWithTheLastLinesOfTheLog()
    {
        var lines = new[]
        {
            new CheckLine(CheckVerdict.Ok, "Cartella di lavoro", @"C:\Users\mario.rossi\AppData\Local\Ripieno"),
            new CheckLine(CheckVerdict.Fail, "Audio", "Audio spento"),
        };
        var log = Enumerable.Range(1, 100).Select(i => $"riga {i} di mario.rossi").ToArray();
        string report = SelfCheck.Report(lines, log, new DateTime(2026, 12, 25, 20, 0, 0), "mario.rossi", @"C:\Users\mario.rossi");

        Assert.DoesNotContain("mario", report, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(@"C:\Users\<utente>\AppData\Local\Ripieno", report);
        Assert.Contains("✗ Audio: Audio spento", report);
        Assert.Contains("riga 100 ", report);
        Assert.Contains("riga 41 ", report);
        Assert.DoesNotContain("riga 40 ", report);
    }

    [Fact]
    public void TheBoxShowsTheTroublesFirst()
    {
        var lines = new[]
        {
            new CheckLine(CheckVerdict.Ok, "Programma", "Ripieno"),
            new CheckLine(CheckVerdict.Warn, "MIDI", "nessuna tastiera"),
            new CheckLine(CheckVerdict.Fail, "Audio", "spento"),
        };
        string shown = SelfCheck.Shown(lines);
        Assert.True(shown.IndexOf("✗ Audio", StringComparison.Ordinal) < shown.IndexOf("⚠ MIDI", StringComparison.Ordinal));
        Assert.True(shown.IndexOf("⚠ MIDI", StringComparison.Ordinal) < shown.IndexOf("✓ Programma", StringComparison.Ordinal));
        Assert.Equal(SelfCheck.Summary([lines[0]]), L.T("Tutto in ordine."));
    }

    [Fact]
    public void TheReportIsSavedWhereAsked()
    {
        string folder = TempFolder();
        try
        {
            var (path, error) = SelfCheck.SaveReport("rapporto", folder);
            Assert.Null(error);
            Assert.Equal("rapporto", File.ReadAllText(path!));
        }
        finally { Directory.Delete(folder, true); }
    }
}
