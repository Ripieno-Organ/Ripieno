using Ripieno.Core.Parsing.Go;
using Ripieno.Player.Engine.Loading;

namespace Ripieno.OrganCheck;

/// <summary>
/// «immagini»: for every cache in a folder, the pictures its organ names that the cache does not hold (15 Nov 2026: SP Modern
/// cache without the Hauptwerk standard knobs, package 000001). Only the organ file is read, no samples.
/// </summary>
internal static class ImageCheck
{
    public static int Run(string[] args)
    {
        if (args.Length < 2) { Console.WriteLine("uso: immagini <cartella delle cache | file .ripienoCache>"); return 2; }
        var files = Directory.Exists(args[1])
            ? Directory.GetFiles(args[1], "*" + WholeOrganPack.Extension).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList()
            : [args[1]];
        int bad = 0;
        string temp = Path.Combine(Path.GetTempPath(), "RipienoImageCheck");
        foreach (string file in files)
        {
            using var pack = WholeOrganPack.TryOpen(file);
            string name = Path.GetFileNameWithoutExtension(file);
            if (pack?.OrganFile == null) { Console.WriteLine($"ILLEGGIBILE  {name}"); bad++; continue; }
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
            string organ = Path.Combine(temp, pack.OrganFile);
            Directory.CreateDirectory(Path.GetDirectoryName(organ)!);
            File.WriteAllBytes(organ, pack.ReadAttachment(pack.OrganFile));
            var held = new HashSet<string>(pack.Attachments.Select(k => k.Replace('/', '\\')), StringComparer.OrdinalIgnoreCase);
            var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var section in OdfReader.ParseSections(organ).Values)
                foreach (var (_, value) in section.Values)
                {
                    string v = value.Trim();
                    if (!WholeOrganPack.IsImage(v)) continue;
                    string full = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(organ)!, v.Replace('/', '\\').TrimStart('.', '\\')));
                    named.Add(WholeOrganPack.KeyFor(temp, full));
                }
            var missing = named.Where(k => !held.Contains(k)).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
            if (missing.Count == 0) { Console.WriteLine($"ok ({named.Count,4})  {name}"); continue; }
            bad++;
            Console.WriteLine($"MANCANO {missing.Count}/{named.Count}  {name}");
            foreach (var group in missing.GroupBy(k => Path.GetDirectoryName(k) ?? "", StringComparer.OrdinalIgnoreCase))
                Console.WriteLine($"      {group.Key}  ({group.Count()}, es. {Path.GetFileName(group.First())})");
        }
        try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch (IOException) { }
        return bad == 0 ? 0 : 1;
    }
}
