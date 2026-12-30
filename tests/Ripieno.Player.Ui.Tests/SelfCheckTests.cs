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
        // The laptop of 27 Dec 2026: 800 MHz under load on a processor of 3600. Held back = a warning that names the PC
        var held = SelfCheck.Processor(new Ripieno.Core.Io.ProcessorClock.Reading(800, 3600), 8);
        Assert.Equal(CheckVerdict.Warn, held.Verdict);
        Assert.Contains("800", held.Said);
        Assert.Contains("3600", held.Said);
        Assert.Equal(CheckVerdict.Ok, SelfCheck.Processor(new Ripieno.Core.Io.ProcessorClock.Reading(3400, 3600), 8).Verdict);
        Assert.Equal(CheckVerdict.Ok, SelfCheck.Processor(null, 8).Verdict);   // a system that does not say: no fault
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
        // the user's folder as this system writes it
        string users = OperatingSystem.IsWindows() ? @"C:\Users" : "/home", home = Path.Combine(users, "mario.rossi");
        var lines = new[]
        {
            new CheckLine(CheckVerdict.Ok, "Cartella di lavoro", Path.Combine(home, "Dati", "Ripieno")),
            new CheckLine(CheckVerdict.Fail, "Audio", "Audio spento"),
        };
        var log = Enumerable.Range(1, 100).Select(i => $"riga {i} di mario.rossi").ToArray();
        string report = SelfCheck.Report(lines, log, new DateTime(2026, 12, 25, 20, 0, 0), "mario.rossi", home);

        Assert.DoesNotContain("mario", report, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(Path.Combine(users, "<utente>", "Dati", "Ripieno"), report);
        Assert.Contains("✗ Audio: Audio spento", report);
        Assert.Contains("riga 100 ", report);
        Assert.Contains("riga 41 ", report);
        Assert.DoesNotContain("riga 40 ", report);
    }

    [Fact]
    public void TheReportLeavesOutTheOtherProgramsOpenOnThePc()
    {
        // the memory line as AudioLoadLog writes it: the box promises Ripieno, the PC and the card, nothing of what else is open
        string[] log = ["2026-12-30 11:09:41.000 [memoria dopo il caricamento]: Ripieno 3.4 GB, heap .NET 0.1 GB; PC: libera 40.0 GB su 45.7 GB; programmi più pesanti: gnome-shell 0.4 GB, posta 0.3 GB"];
        string report = SelfCheck.Report([], log, new DateTime(2026, 12, 30, 12, 0, 0), "mario.rossi", "/home/mario.rossi");

        Assert.Contains("PC: libera 40.0 GB su 45.7 GB", report);
        Assert.DoesNotContain("gnome-shell", report);
        Assert.DoesNotContain("posta 0.3", report);
        Assert.Equal("riga senza elenco", AudioLoadLog.WithoutOtherPrograms("riga senza elenco"));
    }

    [Fact]
    public void TheMailIsAnAddressTheSystemCanOpenShortAndToTheProjectsBox()
    {
        var link = new Uri(SelfCheck.MailLink);

        Assert.Equal("mailto", link.Scheme);
        Assert.StartsWith("mailto:" + SelfCheck.SupportMail + "?subject=", SelfCheck.MailLink);
        Assert.Contains("&body=", SelfCheck.MailLink);
        Assert.DoesNotContain(" ", SelfCheck.MailLink);
        Assert.InRange(SelfCheck.MailLink.Length, 1, 1500);   // the report goes by the clipboard: an address holds only a few lines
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
