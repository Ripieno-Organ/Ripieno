using System.IO;
using System.Runtime.InteropServices;
using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

/// <summary>A newer Ripieno (30 Dec 2026): what GitHub's answer is read as, which copies may be replaced, and the change of the files.</summary>
public sealed class ProgramUpdateTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ripieno-aggiornamento").FullName;
    public void Dispose() { try { Directory.Delete(_folder, true); } catch (IOException) { } }

    private const string Releases = "https://github.com/Ripieno-Organ/Ripieno/releases/";

    private static string Release(string tag, string? digest = "sha256:abc", string? url = null) => $$"""
        { "tag_name": "{{tag}}", "html_url": "{{Releases}}tag/{{tag}}", "assets": [
          { "name": "Ripieno-{{tag.TrimStart('v')}}-win-x64.zip", "size": 139316500, "digest": {{(digest == null ? "null" : $"\"{digest}\"")}},
            "browser_download_url": "{{url ?? Releases + "download/" + tag + "/r.zip"}}" },
          { "name": "Ripieno-{{tag.TrimStart('v')}}-x86_64.AppImage", "size": 5, "digest": "sha256:def", "browser_download_url": "{{Releases}}download/{{tag}}/r.AppImage" } ] }
        """;

    private static NewerRipieno? Read(string json, bool windows = true, Architecture machine = Architecture.X64) => ProgramUpdate.Read(json, "0.9.262", windows, machine);

    [Fact]
    public void OnlyANewerVersionIsOfferedWithTheFileOfThisSystem()
    {
        Assert.Null(Read(Release("v0.9.262")));
        Assert.Null(Read(Release("v0.9.197")));
        Assert.Equal(new UpdateFile("Ripieno-0.10.0-win-x64.zip", Releases + "download/v0.10.0/r.zip", 139316500, "abc"), Read(Release("v0.10.0"))!.File);   // 0.10 after 0.9
        Assert.Equal("def", Read(Release("v0.10.0"), windows: false)!.File!.Sha256);
        Assert.Null(Read(Release("v0.10.0"), windows: false, Architecture.Arm64)!.File);
    }

    [Fact]
    public void AFileWithoutItsFingerprintOrFromElsewhereIsNeverTaken()
    {
        Assert.Null(Read(Release("v0.10.0", digest: null))!.File);
        Assert.Null(Read(Release("v0.10.0", digest: "md5:abc"))!.File);
        Assert.Null(Read(Release("v0.10.0", url: "https://example.org/r.zip"))!.File);
        Assert.Null(Read(Release("v0.10.0; calc")));   // the number goes into a command: nothing but a number
    }

    [Fact]
    public void ACopyBuiltFromTheSourcesIsNeverReplacedByADownloadedOne()
    {
        string app = Path.Combine(_folder, "publish", "app");
        Write(app, "dotnet/versione.txt", "10");
        Assert.Equal(RipienoCopy.WindowsFolder, ProgramUpdate.CopyOf(true, app, false, windows: true));
        Assert.Equal(RipienoCopy.Other, ProgramUpdate.CopyOf(false, app, false, windows: true));       // no sources around it
        Write(_folder, "tools/aggiorna-da-sorgenti.ps1", "");
        Assert.Equal(RipienoCopy.BuiltHere, ProgramUpdate.CopyOf(false, app, false, windows: true));
        Assert.Equal(RipienoCopy.AppImage, ProgramUpdate.CopyOf(true, app, true, windows: false));
        Assert.Equal(RipienoCopy.Other, ProgramUpdate.CopyOf(false, app, true, windows: false));
        Assert.Equal(RipienoCopy.Other, ProgramUpdate.CopyOf(true, _folder, false, windows: true));    // a build of Visual Studio
    }

    [Fact]
    public void AVersionSkippedIsNotAskedAgainTheNextOneIs()
    {
        var settings = new PlayerSettings { SkippedVersion = "0.9.300" };
        Assert.False(ProgramUpdate.ToAsk(settings, new NewerRipieno("0.9.300", "", null)));
        Assert.True(ProgramUpdate.ToAsk(settings, new NewerRipieno("0.9.301", "", null)));
        settings.LookForUpdates = false;
        Assert.False(ProgramUpdate.ToAsk(settings, new NewerRipieno("0.9.301", "", null)));
    }

    private static void Write(string folder, string file, string text)
    {
        string path = Path.Combine(folder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private (string Source, string Target) OldAndNew()
    {
        string source = Path.Combine(_folder, "nuovo"), target = Path.Combine(_folder, "Ripieno");
        foreach (string f in new[] { "Ripieno.exe", "Lingue/it.json", "dotnet/a.dll" }) { Write(target, f, "vecchio"); Write(source, f, "nuovo"); }
        Write(target, "Themes/tolto.json", "vecchio");
        Write(source, "Themes/aggiunto.json", "nuovo");
        File.WriteAllLines(Path.Combine(target, UpdateInstall.ListName), ["Ripieno.exe", @"Themes\tolto.json", @"..\fuori.txt"]);
        Write(target, "Organi miei/Azzio.ripieno", "dell'utente");
        Write(_folder, "fuori.txt", "dell'utente");
        return (source, target);
    }

    [Fact]
    public void TheNewFilesTakeThePlaceOfTheOldWhichAreKeptAndTheUsersOwnStay()
    {
        var (source, target) = OldAndNew();
        UpdateInstall.Prepare(source, target);
        Assert.Equal("vecchio", File.ReadAllText(Path.Combine(target, "Ripieno.exe")));   // nothing in use touched yet
        UpdateInstall.Swap(target, TimeSpan.Zero);

        foreach (string f in new[] { "Ripieno.exe", "Lingue/it.json", "dotnet/a.dll", "Themes/aggiunto.json" }) Assert.Equal("nuovo", File.ReadAllText(Path.Combine(target, f)));
        Assert.False(File.Exists(Path.Combine(target, "Themes", "tolto.json")));
        Assert.Equal("dell'utente", File.ReadAllText(Path.Combine(target, "Organi miei", "Azzio.ripieno")));
        Assert.True(File.Exists(Path.Combine(_folder, "fuori.txt")));                     // a list that leads out of the folder
        string old = Path.Combine(target, UpdateInstall.OldName);
        foreach (string f in new[] { "Ripieno.exe", "Lingue/it.json", "dotnet/a.dll", "Themes/tolto.json" }) Assert.Equal("vecchio", File.ReadAllText(Path.Combine(old, f)));
        Assert.False(Directory.Exists(Path.Combine(target, UpdateInstall.NewName)));
    }

    [Fact]
    public void AFileHeldPutsEverythingBackAsItWas()
    {
        if (!OperatingSystem.IsWindows()) return;   // elsewhere an open file can be moved
        var (source, target) = OldAndNew();
        UpdateInstall.Prepare(source, target);
        using (File.Open(Path.Combine(target, "Ripieno.exe"), FileMode.Open, FileAccess.Read, FileShare.None))   // the last one moved
            Assert.ThrowsAny<IOException>(() => UpdateInstall.Swap(target, TimeSpan.FromMilliseconds(300)));
        foreach (string f in new[] { "Ripieno.exe", "Lingue/it.json", "dotnet/a.dll", "Themes/tolto.json" }) Assert.Equal("vecchio", File.ReadAllText(Path.Combine(target, f)));
        Assert.False(File.Exists(Path.Combine(target, "Themes", "aggiunto.json")));
        UpdateInstall.Swap(target, TimeSpan.Zero);                                        // and it can be tried again
        Assert.Equal("nuovo", File.ReadAllText(Path.Combine(target, "Ripieno.exe")));
    }
}
