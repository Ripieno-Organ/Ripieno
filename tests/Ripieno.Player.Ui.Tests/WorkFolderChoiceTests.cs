using System.IO;
using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

/// <summary>The work folder on another disk (28 Dec 2026): chosen in a small file, moved at the next start.</summary>
public sealed class WorkFolderChoiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ripieno-lavoro-" + Guid.NewGuid().ToString("N"));
    private string Default => Path.Combine(_root, "predefinita");
    private string Other => Path.Combine(_root, "disco grande", "Ripieno lavoro");
    private string Settings => Path.Combine(_root, "impostazioni");
    private string Choice => Path.Combine(Settings, "cartella-lavoro.txt");

    public WorkFolderChoiceTests()
    {
        Directory.CreateDirectory(Path.Combine(Default, "Aperti", "Azzio"));
        File.WriteAllText(Path.Combine(Default, "Aperti", "Azzio", "Azzio.organ"), "organo");
        File.WriteAllText(Path.Combine(Default, "indice-canti.json"), "{}");
        Directory.CreateDirectory(Path.Combine(Default, "native-target"));
        File.WriteAllText(Path.Combine(Default, "native-target", "x.o"), "sviluppo");
        Directory.CreateDirectory(Settings);
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    [Fact]
    public void Nothing_chosen_is_the_default() => Assert.Equal(Default, WorkFolderChoice.Current(Choice, Default));

    [Fact]
    public void A_folder_of_organs_is_refused()
    {
        string organs = Path.Combine(_root, "disco grande", "Organi");
        Assert.NotNull(WorkFolderChoice.Change(organs, Default, [organs], Choice, Default));
        Assert.NotNull(WorkFolderChoice.Change(Path.Combine(organs, "lavoro"), Default, [organs], Choice, Default));
        Assert.NotNull(WorkFolderChoice.Change(Path.Combine(_root, "disco grande"), Default, [organs], Choice, Default));   // it holds the organs
        Assert.False(File.Exists(Choice));
        Assert.NotNull(WorkFolderChoice.Change(Default, Default, [organs], Choice, Default));   // already there
    }

    [Fact]
    public void The_change_is_done_at_the_next_start_with_everything_moved_and_the_saved_paths_following()
    {
        string saved = Path.Combine(Settings, "settings.json");
        string oldOrgan = Path.Combine(Default, "Aperti", "Azzio", "Azzio.organ");
        File.WriteAllText(saved, System.Text.Json.JsonSerializer.Serialize(new { StartupOrgan = oldOrgan }));

        Assert.Null(WorkFolderChoice.Change(Other, Default, [], Choice, Default));
        Assert.True(File.Exists(oldOrgan));   // nothing moves while Ripieno runs
        string now = WorkFolderChoice.Current(Choice, Default);
        Assert.Equal(Path.GetFullPath(Other), now);

        Assert.True(WorkFolderChoice.FinishMove(now, Choice, Settings));
        Assert.Equal("organo", File.ReadAllText(Path.Combine(Other, "Aperti", "Azzio", "Azzio.organ")));
        Assert.True(File.Exists(Path.Combine(Other, "indice-canti.json")));
        Assert.False(Directory.Exists(Path.Combine(Default, "Aperti")));
        Assert.True(File.Exists(Path.Combine(Default, "native-target", "x.o")));   // a developer's builds are not Ripieno's work
        Assert.Contains(System.Text.Json.JsonSerializer.Serialize(Path.Combine(now, "Aperti", "Azzio", "Azzio.organ")).Trim('"'), File.ReadAllText(saved));
        Assert.False(WorkFolderChoice.FinishMove(now, Choice, Settings));   // once
        Assert.Equal(now, WorkFolderChoice.Current(Choice, Default));
    }

    [Fact]
    public void Back_to_the_default_moves_everything_back()
    {
        Assert.Null(WorkFolderChoice.Change(Other, Default, [], Choice, Default));
        string there = WorkFolderChoice.Current(Choice, Default);
        Assert.True(WorkFolderChoice.FinishMove(there, Choice, Settings));
        Assert.Null(WorkFolderChoice.Change(null, there, [], Choice, Default));
        Assert.Equal(Default, WorkFolderChoice.Current(Choice, Default));
        Assert.True(WorkFolderChoice.FinishMove(Default, Choice, Settings));
        Assert.True(File.Exists(Path.Combine(Default, "Aperti", "Azzio", "Azzio.organ")));
        Assert.False(Directory.Exists(Path.Combine(Other, "Aperti")));
    }

    [Fact]
    public void A_move_waits_while_this_run_works_elsewhere_than_chosen()
    {
        Assert.Null(WorkFolderChoice.Change(Other, Default, [], Choice, Default));
        // the disk chosen was not there at this start: Ripieno works in the default, and nothing is moved or forgotten
        Assert.False(WorkFolderChoice.FinishMove(Default, Choice, Settings));
        Assert.Equal(2, File.ReadAllLines(Choice).Length);
        Assert.True(File.Exists(Path.Combine(Default, "Aperti", "Azzio", "Azzio.organ")));
    }
}
