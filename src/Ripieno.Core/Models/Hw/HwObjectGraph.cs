namespace Ripieno.Core.Models.Hw;

public class HwObjectGraph
{
    // Object types in any case: Hauptwerk 2 files of 2007 write them all lower case (ObjectType="stop", "_general"; 12 Dec
    // 2026, Prib Pozitiv read as an organ with no stops)
    private readonly Dictionary<string, Dictionary<int, HwObject>> _objects = new(StringComparer.OrdinalIgnoreCase);

    public void Add(HwObject obj)
    {
        if (!_objects.TryGetValue(obj.ObjectType, out var byId))
        {
            byId = new Dictionary<int, HwObject>();
            _objects[obj.ObjectType] = byId;
        }
        byId[obj.Id] = obj;
    }

    public HwObject? GetObject(string type, int id) =>
        _objects.TryGetValue(type, out var byId) && byId.TryGetValue(id, out var obj) ? obj : null;

    public IEnumerable<HwObject> GetObjectsByType(string type) =>
        _objects.TryGetValue(type, out var byId) ? byId.Values : Enumerable.Empty<HwObject>();

    public int GetObjectCount(string type) =>
        _objects.TryGetValue(type, out var byId) ? byId.Count : 0;

    public IEnumerable<string> ObjectTypes => _objects.Keys;

    public int TotalObjectCount => _objects.Values.Sum(d => d.Count);

    // General organ properties (from _General object, ID=1)
    public HwObject? General => GetObject("_General", 1);

    public const double DefaultBasePitchHz = 440.0;

    /// <summary>
    /// _General AudioEngine_BasePitchHz (compressed n1) as written in the file, or null when absent
    /// or unreadable. Some HW files carry 0 here, which is not a pitch: see <see cref="BasePitchHz"/>.
    /// </summary>
    public double? RawBasePitchHz
    {
        get
        {
            var general = General;
            if (general == null) return null;
            foreach (var attr in new[] { "AudioEngine_BasePitchHz", "n1" })
                if (general.HasAttribute(attr) && double.TryParse(general.GetString(attr),
                        System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var hz))
                    return hz;
            return null;
        }
    }

    /// <summary>
    /// The organ base pitch, falling back to 440 Hz when the file gives none or a value GrandOrgue
    /// could not reach: its organ PitchTuning is limited to ±1800 cents, i.e. 440·2^±1.5 Hz.
    /// </summary>
    public double BasePitchHz => IsPlausibleBasePitch(RawBasePitchHz) ? RawBasePitchHz!.Value : DefaultBasePitchHz;

    public static bool IsPlausibleBasePitch(double? hz) =>
        hz is double v && double.IsFinite(v)
        && v >= DefaultBasePitchHz * Math.Pow(2, -1.5) && v <= DefaultBasePitchHz * Math.Pow(2, 1.5);

    public string? ChurchName => General?.GetString("Identification_Name")
                             ?? General?.GetString("OrganInfo_ChurchName");
    public string? ChurchAddress => General?.GetString("OrganInfo_Location")
                                 ?? General?.GetString("OrganInfo_ChurchAddress");
    public string? OrganBuilder => General?.GetString("OrganInfo_OrganBuilder");
    public string? OrganBuildDate => General?.GetString("OrganInfo_OrganBuildDate");
}
