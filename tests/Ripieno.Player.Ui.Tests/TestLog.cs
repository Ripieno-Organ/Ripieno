using System.IO;
using System.Runtime.CompilerServices;
using Ripieno.Player.Services;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// The errors the tests make on purpose (a broken theme, a broken canto) are written in a log of their own, never in the
/// user's `audio-log.txt` (25 Dec 2026: «Controlla Ripieno» counted them as errors of the day).
/// </summary>
public static class TestLog
{
    public static string File { get; } = Path.Combine(Path.GetTempPath(), "ripieno-prove-audio-log.txt");

    [ModuleInitializer]
    internal static void Use() => AudioLoadLog.FileForTests = File;
}

public sealed class TestLogTests
{
    [Fact]
    public void TheTestsNeverWriteInTheUsersLog()
    {
        Assert.Equal(TestLog.File, AudioLoadLog.FilePath);
        Assert.False(AudioLoadLog.FilePath.StartsWith(PlayerSettings.Folder, StringComparison.OrdinalIgnoreCase));
    }
}
