using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

/// <summary>A Ripieno that closed by itself is noticed at the next start; one that ended well, or a PC that went off, is not.</summary>
public class LastSessionTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ripieno-sessione").FullName;
    private string File_ => Path.Combine(_folder, "sessione.json");
    private const long UpForDays = 5L * 24 * 3600 * 1000;

    public void Dispose()
    {
        LastSession.End();
        Directory.Delete(_folder, true);
    }

    [Fact]
    public void An_end_that_never_came_is_found_with_what_was_going_on()
    {
        LastSession.Begin(File_, DateTime.Now, UpForDays);
        Assert.Null(LastSession.Crashed);
        LastSession.Note(page: "Console", organ: "Azzio.organ", card: "WasapiExclusive");
        using (LastSession.During("carica l'organo"))
        {
            // The process dies here: the next one finds the mark as it was
            string left = File.ReadAllText(File_);
            Assert.Contains("carica l", left);
            LastSession.Begin(File_, DateTime.Now, UpForDays);
            var was = LastSession.Crashed!;
            Assert.Equal(("Console", "Azzio.organ", "WasapiExclusive", "carica l'organo"), (was.Page, was.Organ, was.Card, was.Doing));
            string report = LastSession.Report(was, [new CheckLine(CheckVerdict.Ok, "Programma", "prova")]);
            Assert.True(report.IndexOf("Azzio.organ", StringComparison.Ordinal) < report.IndexOf("Programma", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void An_orderly_end_leaves_nothing_to_ask()
    {
        LastSession.Begin(File_, DateTime.Now, UpForDays);
        LastSession.End();
        Assert.False(File.Exists(File_));
        LastSession.Note(page: "Console");   // a thread that is late writes nothing back
        Assert.False(File.Exists(File_));
        LastSession.Begin(File_, DateTime.Now, UpForDays);
        Assert.Null(LastSession.Crashed);
    }

    [Fact]
    public void A_pc_that_went_off_is_not_a_fault_of_Ripieno()
    {
        LastSession.Begin(File_, DateTime.Now.AddHours(-3), UpForDays);
        // Started again ten minutes ago, the mark is three hours old
        LastSession.Begin(File_, DateTime.Now, 10 * 60 * 1000);
        Assert.Null(LastSession.Crashed);
    }

    [Fact]
    public void A_mark_cut_in_half_is_still_a_sudden_end()
    {
        File.WriteAllText(File_, "{\"Process\":12,\"Sta");
        LastSession.Begin(File_, DateTime.Now, UpForDays);
        Assert.NotNull(LastSession.Crashed);
    }

    [Fact]
    public void What_was_being_done_comes_back_when_a_thing_inside_it_ends()
    {
        LastSession.Begin(File_, DateTime.Now, UpForDays);
        using (LastSession.During("carica l'organo"))
        {
            using (LastSession.During("apre la scheda audio")) Assert.Contains("apre la scheda audio", File.ReadAllText(File_));
            Assert.DoesNotContain("apre la scheda audio", File.ReadAllText(File_));
        }
        LastSession.Begin(File_, DateTime.Now, UpForDays);
        Assert.Equal("", LastSession.Crashed!.Doing);
    }
}
