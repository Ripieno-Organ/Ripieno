using System.Text.Json;

namespace Ripieno.Core.Parsing.Hw;

/// <summary>
/// Maps Hauptwerk compressed attribute codes (single/two chars like 'a','b','aa')
/// to their full attribute names per object type.
/// Loaded from HwObjectsAttributesDict.txt resource file.
/// </summary>
public class HwAttributeCodeMap
{
    private readonly Dictionary<string, Dictionary<string, string>> _map = new();
    // Object type -> name of its ID attribute ("" when the type has no own ID, e.g. SwitchLinkage)
    private readonly Dictionary<string, string> _idAttr = new();

    /// <summary>
    /// Where HwObjectsAttributesDict.txt is: beside the program (Resources, copied there by Ripieno.Core), or in the repo when a
    /// tool runs from its folder. Null when it is nowhere (12 Nov 2026: moved here from the organ editor, which left Ripieno).
    /// </summary>
    public static string? FindFile()
    {
        const string fileName = "HwObjectsAttributesDict.txt";
        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "Resources", fileName),
            Path.Combine(AppContext.BaseDirectory, fileName),
            Path.Combine(Directory.GetCurrentDirectory(), "src", "Ripieno.Core", "Resources", fileName),
        };
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)   // a test or tool deep in bin\: walk up to the repo
        {
            string? parent = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar));
            if (parent == null || parent == dir) break;
            dir = parent;
            candidates.Add(Path.Combine(dir, "src", "Ripieno.Core", "Resources", fileName));
        }
        return candidates.Select(Path.GetFullPath).FirstOrDefault(File.Exists);
    }

    public static HwAttributeCodeMap LoadFromFile(string filePath)
    {
        var map = new HwAttributeCodeMap();
        var content = File.ReadAllText(filePath);

        // The file is a Python-style dict literal; parse it manually
        // Format: "ObjectType": { "a": "FullName", "b": "FullName", ... }
        string? currentType = null;
        foreach (var line in content.Split('\n'))
        {
            var trimmed = line.Trim().TrimEnd(',');
            if (string.IsNullOrEmpty(trimmed) || trimmed == "{" || trimmed == "}")
                continue;

            // Check if this is an object type header like "Division":
            if (trimmed.EndsWith(':') || (trimmed.Contains(':') && !trimmed.Contains("\":\"")))
            {
                var typeName = trimmed.Trim('"', ':', ' ', '{');
                if (!string.IsNullOrEmpty(typeName) && !typeName.Contains('"'))
                {
                    currentType = typeName;
                    if (!map._map.ContainsKey(currentType))
                        map._map[currentType] = new Dictionary<string, string>();
                }
                continue;
            }

            // Check if this is an attribute mapping like "a":"FullAttributeName"
            if (currentType != null && trimmed.Contains("\":\""))
            {
                var parts = trimmed.Split("\":\"");
                if (parts.Length == 2)
                {
                    var code = parts[0].Trim().Trim('"', ' ');
                    var fullName = parts[1].Trim().Trim('"', ' ', ',');
                    if (code == "IDattr")
                    {
                        map._idAttr[currentType] = fullName;
                        continue;
                    }
                    if (!string.IsNullOrEmpty(code) && !string.IsNullOrEmpty(fullName))
                        map._map[currentType][code] = fullName;
                }
            }
        }

        return map;
    }

    public string Decode(string objectType, string code)
    {
        if (_map.TryGetValue(objectType, out var typeMap) &&
            typeMap.TryGetValue(code, out var fullName))
            return fullName;
        return code; // fallback: return code as-is
    }

    public bool HasType(string objectType) => _map.ContainsKey(objectType);

    /// <summary>
    /// True when the dictionary knows this type and declares it has no own ID attribute
    /// (link/child tables such as SwitchLinkage, StopRank, ImageSetElement, KeyAction...).
    /// Objects of these types must get synthetic sequential IDs, otherwise they overwrite each other.
    /// </summary>
    public bool IsIdLess(string objectType) =>
        _idAttr.TryGetValue(objectType, out var idAttr) && string.IsNullOrEmpty(idAttr);

    /// <summary>Name of the type's own ID attribute ("UniqueID" for attack samples), or null when unknown or ID-less.</summary>
    public string? GetIdAttribute(string objectType) =>
        _idAttr.TryGetValue(objectType, out var idAttr) && !string.IsNullOrEmpty(idAttr) ? idAttr : null;

    public IEnumerable<string> GetObjectTypes() => _map.Keys;
}
