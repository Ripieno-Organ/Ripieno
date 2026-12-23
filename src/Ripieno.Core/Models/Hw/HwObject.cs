namespace Ripieno.Core.Models.Hw;

public class HwObject
{
    public string ObjectType { get; }
    public int Id { get; }
    public string UniqueId => $"{ObjectType}_{Id}";

    private readonly Dictionary<string, string> _attributes = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<HwObjectLink> _childLinks = new();
    private readonly List<HwObjectLink> _parentLinks = new();

    public string? GoUid { get; set; }

    public HwObject(string objectType, int id)
    {
        ObjectType = objectType;
        Id = id;
    }

    public void SetAttribute(string name, string value) => _attributes[name] = value;

    public string? GetString(string attr) =>
        _attributes.TryGetValue(attr, out var val) ? val : null;

    public string GetString(string attr, string defaultValue) =>
        _attributes.TryGetValue(attr, out var val) ? val : defaultValue;

    public int GetInt(string attr, int defaultValue = 0) =>
        _attributes.TryGetValue(attr, out var val) && int.TryParse(val, out var result) ? result : defaultValue;

    public float GetFloat(string attr, float defaultValue = 0f) =>
        _attributes.TryGetValue(attr, out var val) && float.TryParse(val,
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var result) ? result : defaultValue;

    public double GetDouble(string attr, double defaultValue = 0.0) =>
        _attributes.TryGetValue(attr, out var val) && double.TryParse(val,
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var result) ? result : defaultValue;

    public bool HasAttribute(string attr) => _attributes.ContainsKey(attr);

    public IReadOnlyDictionary<string, string> Attributes => _attributes;
    public IReadOnlyList<HwObjectLink> ChildLinks => _childLinks;
    public IReadOnlyList<HwObjectLink> ParentLinks => _parentLinks;

    public void AddChildLink(HwObjectLink link) => _childLinks.Add(link);
    public void AddParentLink(HwObjectLink link) => _parentLinks.Add(link);

    public IEnumerable<HwObject> GetChildren(string childType) =>
        _childLinks.Where(l => l.Child.ObjectType == childType).Select(l => l.Child);

    public IEnumerable<HwObject> GetParents(string parentType) =>
        _parentLinks.Where(l => l.Parent.ObjectType == parentType).Select(l => l.Parent);

    public HwObject? GetParent(string parentType) =>
        _parentLinks.FirstOrDefault(l => l.Parent.ObjectType == parentType)?.Parent;

    public override string ToString() => $"{ObjectType}[{Id}]";
}

public class HwObjectLink
{
    public HwObject Parent { get; }
    public HwObject Child { get; }
    public string LinkAttribute { get; }

    public HwObjectLink(HwObject parent, HwObject child, string linkAttribute)
    {
        Parent = parent;
        Child = child;
        LinkAttribute = linkAttribute;
    }
}
