using System.Runtime.CompilerServices;
using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// No test of this project writes the user's own settings (28 Dec 2026: a test that added an organ folder saved a new, empty
/// PlayerSettings over the real settings.json of the PC it ran on, and nothing was left to put back). Set before any test
/// runs, for the whole run: a test that wants to see a save writes to a file of its own.
/// </summary>
internal static class NeverTheUsersFiles
{
#pragma warning disable CA2255   // the only place that runs before every test of the assembly
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Set() => PlayerSettings.ReadOnly = LibraryPrefs.ReadOnly = true;
}
