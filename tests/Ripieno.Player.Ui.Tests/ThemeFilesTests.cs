using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using Ripieno.Player.Themes;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// Every theme is a folder with its theme.json, in a folder per kind (12 Dec 2026, user: «tutto in una cartella divisa
/// per tipologia»): the ones shipped beside the program are all read, and one broken file never takes the others with it.
/// </summary>
public class ThemeFilesTests
{
    [Fact]
    public void Every_shipped_theme_is_read_from_its_file()
    {
        // the program adds only the plain list to the stops; the kits and the 3D keyboards stay with their models
        Assert.Equal(17, ConsoleTheme.BuiltIn.Count(t => t.Style != PieceStyle.List));
        Assert.All(ConsoleTheme.BuiltIn.Where(t => t.Style != PieceStyle.List), t => Assert.True(t.IsBuiltIn));
        Assert.Equal(14, ConsoleTheme.Backgrounds.Count);
        Assert.Equal(10, ConsoleTheme.OakGrounds.Count);
        Assert.Equal(5, KeyboardTheme.Flat.Count);
        Assert.Equal(8, PedalboardTheme.Flat.Count);
        Assert.Equal(["Noce scuro intagliato", "Noce gotico", "Noce gotico con tastiere d'avorio"], SpecialSet.All.Select(s => s.Name));
        // the order of the files, the first being the default
        Assert.Equal("Cavaillé (pomelli di porcellana)", ConsoleTheme.BuiltIn[0].Name);
        Assert.Equal("Bianco e nero", KeyboardTheme.BuiltIn[0].Name);
        Assert.Equal("Fourier (rovere chiaro, fondo scuro)", PedalboardTheme.BuiltIn[0].Name);
    }

    [Fact]
    public void Every_shipped_file_says_its_kind_and_is_in_the_folder_of_that_kind()
    {
        var files = Directory.GetFiles(ThemeFiles.ProgramRoot, ThemeFiles.FileName, SearchOption.AllDirectories);
        Assert.Equal(47, files.Length);
        foreach (var file in files)
        {
            var json = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            Assert.Equal(Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(file))), (string?)json[ThemeFiles.KindField]);
            Assert.NotNull(json[ThemeFiles.OrderField]);
        }
    }

    [Fact]
    public void A_special_set_gives_its_measures_in_pixels_of_its_picture()
    {
        var gothic = SpecialSet.All.Single(s => s.Folder.EndsWith("noce-gotico", StringComparison.Ordinal));
        Assert.Equal(5.5 / 9.44, gothic.SharpBody, 12);
        Assert.Equal(86 / 9.0, gothic.PedalLength, 12);
        Assert.Equal(new global::Avalonia.Rect(476, 225, 379, 147), gothic.KeysBay);
        // its parts are named after it and its stops read their pictures from its folder
        Assert.Equal(gothic.Name, gothic.Keys.Sprites);
        Assert.Equal(KeyModel.Sprites, gothic.Keys.Model);
        Assert.Equal(gothic.Name, gothic.Ground.Special);
        Assert.True(File.Exists(Path.Combine(gothic.Stops!.Folder!, gothic.Stops.StopOn!)));
        Assert.True(File.Exists(Path.Combine(gothic.Folder, "sfondo.jpg")));
        // the third set (12 Dec 2026) uses the second set's turned knob by name, no copy of its pictures (13 Dec 2026)
        var ivory = SpecialSet.All.Single(s => s.Folder.EndsWith("noce-avorio", StringComparison.Ordinal));
        Assert.Same(gothic.Stops, ivory.Stops);
        Assert.True(File.Exists(Path.Combine(ivory.Stops!.Folder!, ivory.Stops.KnobHead!)));
        Assert.Equal(390 / 32.3, ivory.PedalLength, 12);
        // a saved choice of the dropped stops reads as the shared ones, and «Registri» lists each look once
        Assert.Equal(gothic.Stops!.Name, ConsoleTheme.CurrentName(ivory.Name));
        // the names the sets had before 13 Dec 2026 still find them, and their stops
        Assert.Same(gothic, SpecialSet.Named("Noce gotico con pomelli d'ottone"));
        Assert.Same(ivory, SpecialSet.Named("Rovere classico"));
        Assert.Equal(gothic.Stops.Name, ConsoleTheme.CurrentName("Noce gotico con pomelli d'ottone"));
        var names = ConsoleTheme.All().Select(t => t.Name).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.DoesNotContain(ivory.Name, names);
    }

    [Fact]
    public void An_imported_special_set_never_takes_a_name_and_never_copies_a_knob_already_there()
    {
        string work = Path.Combine(Path.GetTempPath(), "ripieno-importa-" + Guid.NewGuid().ToString("N"));
        try
        {
            // the ivory set packed as one file, carrying its own copy of the Gothic set's knob and plate
            var gothic = SpecialSet.All.Single(s => s.Folder.EndsWith("noce-gotico", StringComparison.Ordinal));
            var ivory = SpecialSet.All.Single(s => s.Folder.EndsWith("noce-avorio", StringComparison.Ordinal));
            string folder = Path.Combine(work, "tema");
            Directory.CreateDirectory(folder);
            foreach (var f in Directory.GetFiles(ivory.Folder)) File.Copy(f, Path.Combine(folder, Path.GetFileName(f)));
            var gothicJson = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(gothic.Folder, ThemeFiles.FileName)))!;
            var json = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(folder, ThemeFiles.FileName)))!;
            json["Stops"] = gothicJson["Stops"]!.DeepClone();
            File.WriteAllText(Path.Combine(folder, ThemeFiles.FileName), json.ToJsonString());
            foreach (var f in new[] { "registro-inclinato.png", "registro-testa.png", "targa.png" })
                File.Copy(Path.Combine(gothic.Folder, f), Path.Combine(folder, f));
            string file = Path.Combine(work, "prova" + ThemeImport.Extension);
            ThemeImport.Pack(folder, file);

            var done = ThemeImport.Import(file, Path.Combine(work, "utente"));
            Assert.Equal(ivory.Name + " 2", done.Name);
            Assert.Equal(gothic.Name, done.StopsOf);
            Assert.False(File.Exists(Path.Combine(done.Folder, "registro-testa.png")));
            Assert.True(File.Exists(Path.Combine(done.Folder, "sfondo.jpg")));
            var written = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(done.Folder, ThemeFiles.FileName)))!;
            Assert.Equal(gothic.Name, written["Stops"]!.GetValue<string>());

            // a file with folders inside is refused, nothing written
            string bad = Path.Combine(work, "cattivo" + ThemeImport.Extension);
            using (var zip = System.IO.Compression.ZipFile.Open(bad, System.IO.Compression.ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(Path.Combine(folder, ThemeFiles.FileName), ThemeFiles.FileName);
                zip.CreateEntry("../fuori.txt");
            }
            Assert.Throws<InvalidDataException>(() => ThemeImport.Import(bad, Path.Combine(work, "utente2")));
            Assert.False(Directory.Exists(Path.Combine(work, "utente2")));
        }
        finally
        {
            SpecialSet.Reload();
            Directory.Delete(work, true);
        }
    }

    [Fact]
    public void A_special_set_carrying_a_copy_of_earlier_stops_shares_them()
    {
        string root = Path.Combine(Path.GetTempPath(), "ripieno-speciali-" + Guid.NewGuid().ToString("N"));
        try
        {
            void Set(string folder, double order, string name, byte knob)
            {
                string dir = Path.Combine(root, ThemeFiles.Special, folder);
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, "pomello.png"), [1, 2, knob]);
                File.WriteAllText(Path.Combine(dir, ThemeFiles.FileName),
                    $$"""{ "Kind": "Special", "Order": {{order}}, "Name": "{{name}}", "Stops": { "Style": "Porcelain", "StopOn": "pomello.png" } }""");
            }
            Set("a", 1, "Primo", 7);
            Set("b", 2, "Secondo", 7);   // the same knob, byte for byte (an imported set with a copy)
            Set("c", 3, "Terzo", 9);     // a knob of its own
            var sets = SpecialSet.LoadFrom([root]);
            Assert.Same(sets[0].Stops, sets[1].Stops);
            Assert.NotSame(sets[0].Stops, sets[2].Stops);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void A_broken_theme_file_is_skipped_and_the_others_still_load()
    {
        string root = Path.Combine(Path.GetTempPath(), "ripieno-temi-" + Guid.NewGuid().ToString("N"));
        try
        {
            void Theme(string folder, string json)
            {
                Directory.CreateDirectory(Path.Combine(root, ThemeFiles.Keyboards, folder));
                File.WriteAllText(Path.Combine(root, ThemeFiles.Keyboards, folder, ThemeFiles.FileName), json);
            }
            Theme("b", """{ "Order": 20, "Name": "Secondo", "Naturals": "#FFFFFF" }""");
            Theme("a", """{ "Order": 10, "Name": "Primo" }""");
            Theme("c", """{ "Name": "Rotto", "Model": "NessunModello" }""");
            Theme("d", "non è json");
            Theme("e", """{ "Name": "Senza ordine" }""");
            var read = ThemeFiles.Load(ThemeFiles.Keyboards, (json, _) => ThemeFiles.As<KeyboardTheme>(json), t => t.Name, [root]);
            Assert.Equal(["Primo", "Secondo", "Senza ordine"], read.Select(t => t.Name));
            Assert.Equal("#FFFFFF", read[1].Naturals);
            Assert.Equal(new KeyboardTheme().Sharps, read[1].Sharps);
        }
        finally { Directory.Delete(root, true); }
    }
}
