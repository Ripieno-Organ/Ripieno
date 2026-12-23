namespace Ripieno.Conversion.Mapping;

/// <summary>
/// Maps Hauptwerk object IDs to GrandOrgue section UIDs.
/// Example: HW Keyboard 3 -> GO Manual002
/// </summary>
public class IdMapper
{
    private readonly Dictionary<string, string> _hwToGo = new();
    private readonly Dictionary<string, int> _hwToGoIndex = new();
    private readonly Dictionary<string, string> _goToHw = new();

    public void MapObject(string hwUid, string goUid, int goIndex)
    {
        _hwToGo[hwUid] = goUid;
        _hwToGoIndex[hwUid] = goIndex;
        _goToHw[goUid] = hwUid;
    }

    public string? GetGoUid(string hwUid) =>
        _hwToGo.TryGetValue(hwUid, out var uid) ? uid : null;

    public int GetGoIndex(string hwUid) =>
        _hwToGoIndex.TryGetValue(hwUid, out var idx) ? idx : -1;

    public string? GetHwUid(string goUid) =>
        _goToHw.TryGetValue(goUid, out var uid) ? uid : null;

    public static string MakeHwUid(string objectType, int id) => $"{objectType}_{id}";
}
