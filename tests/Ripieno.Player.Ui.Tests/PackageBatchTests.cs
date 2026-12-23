using System.IO;
using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

/// <summary>«Crea tutti i pacchetti» (6 Nov 2026): what the evening batch finds to do in the organ folders.</summary>
public sealed class PackageBatchTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ripieno-batch-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private string Organ(string relative, string church)
    {
        string path = Path.Combine(_dir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        new OdfWriter().Write(new GoOrgan { ChurchName = church }, path);
        return path;
    }

    [Fact]
    public void It_finds_grandorgue_organs_and_hauptwerk_organs_not_converted_yet()
    {
        string go = Organ(Path.Combine("GrandOrgue", "Pibrac", "Pibrac.organ"), "Pibrac");
        string defs = Path.Combine(_dir, "Hauptwerk", "OrganDefinitions");
        Directory.CreateDirectory(defs);
        File.WriteAllText(Path.Combine(defs, "Friesach.Organ_Hauptwerk_xml"), "<Hauptwerk/>");
        File.WriteAllText(Path.Combine(defs, "Bureå.Organ_Hauptwerk_xml"), "<Hauptwerk/>");
        Organ(Path.Combine("Hauptwerk", "OrganDefinitions", "Bureå.organ"), "Bureå"); // converted already: packed as a .organ

        var jobs = PackageBatch.Jobs([_dir], [Path.Combine(_dir, "cache")]);

        Assert.Equal(3, jobs.Count);
        Assert.Contains(jobs, j => j.Organ == go && j.Hauptwerk == null);
        Assert.Contains(jobs, j => j.Organ != null && j.Organ.EndsWith("Bureå.organ", StringComparison.OrdinalIgnoreCase));
        var hw = Assert.Single(jobs, j => j.Hauptwerk != null);
        Assert.Equal(Path.Combine(defs, "Friesach.organ"), hw.Hauptwerk!.OutputPath);
    }

    [Fact]
    public void An_organ_opened_from_a_package_is_not_packed_again()
    {
        string unpacked = Organ(Path.Combine("cache", "Aperti", "T (1234)", "T.organ"), "T");
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(unpacked)!, Ripieno.Player.Engine.Loading.WholeOrganPack.MarkerName), @"D:\T.ripienoCache|1");

        Assert.Empty(PackageBatch.Jobs([_dir], [Path.Combine(_dir, "cache")]));
    }
}
