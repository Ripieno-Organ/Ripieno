using System.Xml.Linq;
using Ripieno.Core.Models.Hw;

namespace Ripieno.Core.Parsing.Hw;

public class HwXmlReader
{
    private readonly HwAttributeCodeMap? _codeMap;

    // Per-type counters used to assign synthetic IDs to objects that have no own ID attribute
    private readonly Dictionary<string, int> _syntheticIds = new();

    // Types without an own ID (fallback when no code map is available)
    private static readonly HashSet<string> IdLessTypes = new()
    {
        "SwitchLinkage", "StopRank", "ImageSetElement", "KeyAction", "KeyboardKey",
        "DivisionInput", "EnclosurePipe", "ContinuousControlLinkage", "ContinuousControlDoubleLinkage",
        "ContinuousControlImageSetStage", "ContinuousControlStageSwitch", "WindCompartmentLinkage",
        "TremulantWaveformPipe", "SwitchExclusiveSelectGroupElement", "ThreePositionSwitchImage", "ExternalPipe",
    };

    private bool IsIdLess(string typeName) =>
        _codeMap != null && _codeMap.HasType(typeName) ? _codeMap.IsIdLess(typeName) : IdLessTypes.Contains(typeName);

    private static readonly HashSet<string> KnownTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "_General", "Combination", "CombinationElement", "ContinuousControl",
        "ContinuousControlDoubleLinkage", "ContinuousControlImageSetStage",
        "ContinuousControlLinkage", "ContinuousControlStageSwitch",
        "DisplayPage", "Division", "DivisionInput", "Enclosure", "EnclosurePipe",
        "ExternalPipe", "ExternalRank", "ImageSet", "ImageSetElement",
        "ImageSetInstance", "KeyAction", "Keyboard", "KeyboardKey", "KeyImageSet",
        "Pipe_SoundEngine01", "Pipe_SoundEngine01_AttackSample",
        "Pipe_SoundEngine01_Layer", "Pipe_SoundEngine01_ReleaseSample",
        "Rank", "RequiredInstallationPackage", "Sample", "Stop", "StopRank",
        "Switch", "SwitchExclusiveSelectGroup", "SwitchExclusiveSelectGroupElement",
        "SwitchLinkage", "TextInstance", "TextStyle", "ThreePositionSwitchImage",
        "Tremulant", "TremulantWaveform", "TremulantWaveformPipe",
        "WindCompartment", "WindCompartmentLinkage"
    };

    /// <summary>
    /// The type as everything after the reader knows it: Hauptwerk 2 files of 2007 write the types all lower case («stoprank»),
    /// and then the rows with no ID were taken for objects with one and overwrote each other (Prib Pozitiv: 0 stops).
    /// </summary>
    private static string Canonical(string typeName) => KnownTypes.TryGetValue(typeName, out string? known) ? known : typeName;

    public HwXmlReader(HwAttributeCodeMap? codeMap = null)
    {
        _codeMap = codeMap;
    }

    public HwObjectGraph Parse(string filePath, IProgress<string>? progress = null)
    {
        _syntheticIds.Clear();
        var graph = new HwObjectGraph();
        progress?.Report($"Loading {Path.GetFileName(filePath)}...");

        XDocument doc;
        using (var xml = Ripieno.Core.Io.OrganFiles.OpenRead(filePath)) doc = XDocument.Load(xml);
        var root = doc.Root;
        if (root == null)
            throw new InvalidOperationException("Empty XML document");

        bool isCompressed = DetectCompressedFormat(root);
        progress?.Report(isCompressed
            ? $"Detected compressed/mixed format (code map {(_codeMap != null ? "loaded" : "NOT loaded - attributes may not decode!")})"
            : "Detected uncompressed format");
        progress?.Report($"Code map: {(_codeMap != null ? "available" : "NOT available")}");

        // HW XML can have different structures:
        // 1) Flat: root directly contains object elements (each <Keyboard> is one keyboard)
        // 2) Grouped: root contains ObjectList/type wrappers that contain <o> instances
        // 3) Mixed: some objects at root level, some in wrappers

        foreach (var element in root.Elements())
        {
            string elementName = element.Name.LocalName;

            if (KnownTypes.Contains(elementName))
            {
                // This element IS an object instance (flat structure)
                ParseSingleObject(element, elementName, graph, isCompressed);
            }
            else if (elementName == "ObjectList" || elementName == "objectlist")
            {
                // Grouped structure: <ObjectList ObjectType="Keyboard">
                //   <o><a>1</a><b>PEDAL</b></o>           (compressed instances)
                //   <_General>...</_General>               (uncompressed instances)
                // </ObjectList>
                string? objType = element.Attribute("ObjectType")?.Value
                               ?? element.Attribute("objecttype")?.Value;
                if (objType != null)
                {
                    foreach (var child in element.Elements())
                    {
                        string childName = child.Name.LocalName;
                        if (childName == "o" || childName == "O")
                        {
                            // Compressed instance element
                            ParseSingleObject(child, objType, graph, true);
                        }
                        else if (childName == objType || KnownTypes.Contains(childName))
                        {
                            // Uncompressed instance element (e.g., <_General> inside ObjectList)
                            ParseSingleObject(child, childName == objType ? objType : childName, graph, false);
                        }
                        else
                        {
                            // Unknown child, try as object of the declared type
                            ParseSingleObject(child, objType, graph, isCompressed);
                        }
                    }
                }
            }
            else
            {
                // Unknown wrapper - check if children are known types
                bool hasKnownChildren = element.Elements().Any(e => KnownTypes.Contains(e.Name.LocalName));

                if (hasKnownChildren)
                {
                    // Wrapper contains object elements at next level
                    foreach (var child in element.Elements())
                    {
                        string childName = child.Name.LocalName;
                        if (KnownTypes.Contains(childName))
                            ParseSingleObject(child, childName, graph, isCompressed);
                    }
                }
                else
                {
                    // Maybe all children of this element are instances of this type
                    // e.g., <Keyboards><Keyboard>...</Keyboard></Keyboards>
                    // Try singular form
                    string singular = elementName.TrimEnd('s');
                    if (KnownTypes.Contains(singular))
                    {
                        foreach (var child in element.Elements())
                            ParseSingleObject(child, singular, graph, isCompressed);
                    }
                }
            }
        }

        progress?.Report($"Loaded {graph.TotalObjectCount} objects across {graph.ObjectTypes.Count()} types");

        // Log object type counts for debugging
        foreach (var type in graph.ObjectTypes.OrderBy(t => t))
        {
            int count = graph.GetObjectCount(type);
            if (count > 0)
                progress?.Report($"  {type}: {count}");
        }

        return graph;
    }

    private void ParseSingleObject(XElement element, string typeName, HwObjectGraph graph, bool isCompressed)
    {
        typeName = Canonical(typeName);
        // Uncompressed files spell the ID as the dictionary does (attack samples: UniqueID)
        string idAttrName = _codeMap?.GetIdAttribute(typeName) ?? GetIdAttributeName(typeName);
        int objectId = 0;

        if (IsIdLess(typeName))
        {
            // Link tables have no ID: 'a' is a foreign key shared by many rows.
            // Assign a sequential synthetic ID so rows don't overwrite each other.
            _syntheticIds.TryGetValue(typeName, out int last);
            objectId = last + 1;
            _syntheticIds[typeName] = objectId;
        }

        // First pass: find the ID
        if (objectId == 0)
        foreach (var child in element.Elements())
        {
            string attrName = DecodeAttributeName(typeName, child.Name.LocalName, isCompressed);

            if (attrName == idAttrName || child.Name.LocalName == "a") // 'a' is always the ID in compressed format
            {
                if (int.TryParse(child.Value.Trim(), out var id))
                {
                    objectId = id;
                    break;
                }
            }
        }

        // Check XML attributes for ID
        if (objectId == 0)
        {
            foreach (var attr in element.Attributes())
            {
                if (attr.Name.LocalName.Equals("ID", StringComparison.OrdinalIgnoreCase) ||
                    attr.Name.LocalName == idAttrName)
                {
                    if (int.TryParse(attr.Value, out var id))
                    {
                        objectId = id;
                        break;
                    }
                }
            }
        }

        if (objectId == 0) objectId = 1; // singleton like _General

        var hwObj = new HwObject(typeName, objectId);

        // Parse all child elements as attributes
        foreach (var child in element.Elements())
        {
            string attrName = DecodeAttributeName(typeName, child.Name.LocalName, isCompressed);
            hwObj.SetAttribute(attrName, child.Value.Trim());

            // Also store with original compressed code for fallback
            if (isCompressed && attrName != child.Name.LocalName)
                hwObj.SetAttribute(child.Name.LocalName, child.Value.Trim());
        }

        // XML attributes
        foreach (var attr in element.Attributes())
            hwObj.SetAttribute(attr.Name.LocalName, attr.Value);

        graph.Add(hwObj);
    }

    private string DecodeAttributeName(string typeName, string code, bool isCompressed)
    {
        if (!isCompressed) return code;
        if (_codeMap != null) return _codeMap.Decode(typeName, code);
        return code; // fallback: return raw code
    }

    private static string GetIdAttributeName(string typeName)
    {
        return typeName switch
        {
            "_General" => "OrganID",
            "Combination" => "CombinationID",
            "CombinationElement" => "CombinationElementID",
            "ContinuousControl" => "ControlID",
            "DisplayPage" => "PageID",
            "Division" => "DivisionID",
            "DivisionInput" => "DivisionInputID",
            "Enclosure" => "EnclosureID",
            "EnclosurePipe" => "EnclosurePipeID",
            "ImageSet" => "ImageSetID",
            "ImageSetElement" => "ImageSetElementID",
            "ImageSetInstance" => "ImageSetInstanceID",
            "KeyAction" => "KeyActionID",
            "Keyboard" => "KeyboardID",
            "KeyboardKey" => "KeyboardKeyID",
            "KeyImageSet" => "KeyImageSetID",
            "Pipe_SoundEngine01" => "PipeID",
            "Pipe_SoundEngine01_AttackSample" => "AttackSampleID",
            "Pipe_SoundEngine01_Layer" => "LayerID",
            "Pipe_SoundEngine01_ReleaseSample" => "ReleaseSampleID",
            "Rank" => "RankID",
            "Sample" => "SampleID",
            "Stop" => "StopID",
            "StopRank" => "StopRankID",
            "Switch" => "SwitchID",
            "SwitchLinkage" => "SwitchLinkageID",
            "TextInstance" => "TextInstanceID",
            "TextStyle" => "TextStyleID",
            "Tremulant" => "TremulantID",
            "TremulantWaveform" => "TremulantWaveformID",
            "WindCompartment" => "WindCompartmentID",
            _ => typeName + "ID"
        };
    }

    private static bool DetectCompressedFormat(XElement root)
    {
        // Find first object element with children
        foreach (var el in root.Elements())
        {
            var children = el.Elements().ToList();
            if (children.Count >= 2)
            {
                int shortNames = children.Count(e => e.Name.LocalName.Length <= 2);
                return shortNames > children.Count / 2;
            }
            // Check one level deeper for grouped structures
            foreach (var child in el.Elements())
            {
                var grandchildren = child.Elements().ToList();
                if (grandchildren.Count >= 2)
                {
                    int shortNames = grandchildren.Count(e => e.Name.LocalName.Length <= 2);
                    return shortNames > grandchildren.Count / 2;
                }
            }
        }
        return false;
    }
}
