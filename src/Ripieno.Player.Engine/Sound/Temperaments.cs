namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// A temperament as GrandOrgue defines it (GOTemperamentList): the offset in cents of each of the
/// 12 notes from equal temperament, C first. "Originale" is GrandOrgue's "Original temperament":
/// the pipes keep the tuning of the sample set and nothing is added. <see cref="AsRecorded"/> is Ripieno's own:
/// nothing is added and each pipe's own tuning is taken away (<see cref="RecordedPitch"/>).
/// </summary>
public sealed record Temperament(string Name, string Group, float[] Cents, bool AsRecorded = false)
{
    public bool IsOriginal => Cents.Length == 0;

    /// <summary>Offset in cents for a MIDI note (GrandOrgue: GetOffset(MidiKey % 12)).</summary>
    public float OffsetFor(int midiKey) => IsOriginal ? 0f : Cents[((midiKey % 12) + 12) % 12];
}

/// <summary>
/// GrandOrgue's built-in temperaments, copied from refs/grandorgue/src/core/temperaments/GOTemperamentList.cpp
/// (names and groups as there). Our converter tunes every pipe to equal temperament through
/// PitchTuning, so these offsets go on top of it, the same as GrandOrgue's "auto tuning" base.
/// </summary>
public static class Temperaments
{
    public const string OriginalName = "Originale";
    public const string EqualName = "Equabile";
    public const string AsRecordedName = "Come registrato";

    /// <summary>
    /// What <see cref="Original"/> is called on an organ whose import tuned the pipes to equal temperament: the one name of
    /// that choice, in the question at the import and in the list of the organ's sound (28 Dec 2026: the question said
    /// «Temperamento equabile», the list «Originale»).
    /// </summary>
    public const string EqualTemperamentName = "Temperamento equabile";

    public static readonly Temperament Original = new(OriginalName, "", []);
    public static readonly Temperament Recorded = new(AsRecordedName, "", [], AsRecorded: true);

    public static readonly IReadOnlyList<Temperament> All =
    [
        Original,
        Recorded,
        new(EqualName, "", [0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f]),
        new("1/4 comma meantone (Aaron 1523)", "", [10.26f, -13.69f, 3.42f, 20.52f, -3.43f, 13.68f, -10.27f, 6.84f, -17.11f, 0f, 17.1f, -6.85f]),
        new("1/4-comma meantone approximation", "1/4 comma variants", [15.64f, -7.4f, 8.2f, 31.28f, 1.95f, 13.69f, -1.85f, 17.6f, -11.73f, 0f, 23.08f, -1.12f]),
        new("1/4-comma equal beating fifths", "1/4 comma variants", [7.91f, -6.37f, 2.85f, 13.58f, -1.25f, 9.98f, -4.5f, 4.49f, -9.53f, 0f, 11.03f, -3.59f]),
        new("Alexander Metcalf Fisher", "1/4 comma variants", [10.26f, -13.69f, 3.42f, 7.75f, -3.42f, 12.69f, -10.26f, 6.84f, -9.67f, 0f, 15.12f, -6.84f]),
        new("Chaumont", "1/4 comma variants", [10.27f, -13.69f, 3.42f, 1.17f, -3.42f, 13.69f, -10.26f, 6.84f, -17.11f, 0f, 7.43f, -6.84f]),
        new("Corrette (1753)", "1/4 comma variants", [11.73f, -15.64f, 3.91f, 7.82f, -3.91f, 15.64f, -11.73f, 7.82f, -11.73f, 0f, 11.73f, -7.82f]),
        new("Couperin", "1/4 comma variants", [10.26f, -13.69f, 3.42f, 7.37f, -3.42f, 13.69f, -10.26f, 6.84f, -6.35f, 0f, 17.11f, -6.84f]),
        new("d'Alembert modified meantone (1726)", "1/4 comma variants", [10.26f, -11.59f, 3.42f, -8.16f, -3.42f, 4.12f, -8.86f, 6.84f, -14.31f, 0f, -2.02f, -6.14f]),
        new("Ferdinand Bossard (1743/44) Klosterkirche Muri", "1/4 comma variants", [8.8f, -10.75f, 3.91f, 14.66f, -2.93f, 10.75f, -8.8f, 7.82f, -11.73f, 0f, 9.77f, -5.86f]),
        new("Fisk-Vogel: Memorial Church at Stanford", "1/4 comma variants", [8.21f, -12.32f, 2.74f, 17.79f, -2.74f, 10.95f, -8.9f, 5.47f, -15.74f, 0f, 14.37f, -5.48f]),
        new("Mersenne's Improved Meantone 1", "1/4 comma variants", [10.26f, -13.69f, 3.42f, 9.78f, -3.42f, 13.69f, -10.26f, 6.84f, -17.11f, 0f, 11.73f, -6.84f]),
        new("Rameau bemols", "1/4 comma variants", [10.26f, 2.93f, 3.42f, 15.15f, -3.42f, 13.69f, -7.53f, 6.84f, 10.26f, 0f, 17.11f, -6.84f]),
        new("Rameau dieses", "1/4 comma variants", [10.26f, -13.69f, 3.42f, -4.13f, -3.42f, 8.31f, -10.26f, 6.84f, -14.42f, 0f, 3.47f, -6.84f]),
        new("Rameau's modified meantone temperament (1725)", "1/4 comma variants", [10.27f, -2.93f, 3.42f, 8.07f, -3.42f, 13.69f, -4.89f, 6.84f, -0.98f, 0f, 17.11f, -6.84f]),
        new("Rameau Nouveau Systeme (1726)", "1/4 comma variants", [10.26f, 2.74f, 3.42f, 12.32f, -3.42f, 13.69f, -2.05f, 6.84f, 7.53f, 0f, 17.11f, -6.84f]),
        new("Stade St. Cosmae", "1/4 comma variants", [10.26f, -8.31f, 3.42f, 0f, -3.42f, 8.31f, -10.26f, 6.84f, -6.35f, 0f, 6.35f, -6.84f]),
        new("1/5-comma meantone (Verheijen)", "1/5 comma", [7.04f, -9.39f, 2.35f, 14.08f, -2.35f, 9.38f, -7.04f, 4.69f, -11.73f, 0f, 11.73f, -4.69f]),
        new("Holden (John) 1770", "1/5 comma", [7.04f, 18.77f, 2.35f, 14.08f, -2.35f, 9.38f, -7.04f, 4.69f, 16.42f, 0f, 11.73f, 14.86f]),
        new("Scheffer (1748) modified, Sweden", "1/5 comma", [7.04f, -9.39f, 2.35f, 0f, -2.35f, 9.38f, -7.04f, 4.69f, -11.73f, 0f, 11.73f, -4.69f]),
        new("Keller (Gottfried) 1707", "1/5 comma", [8.16f, -10.89f, 2.72f, 16.33f, -2.72f, 10.89f, -8.16f, 5.44f, -13.61f, 0f, 13.61f, -5.44f]),
        new("Schnitger organ St. Jakobi, Hamburg ", "1/5 comma", [7.04f, -5.08f, 2.35f, 3.13f, -2.35f, 9.39f, -7.04f, 4.69f, -3.13f, 0f, 7.43f, -4.69f]),
        new("1/6-comma meantone", "1/6 comma", [5.87f, -3.91f, 1.96f, 0f, -1.95f, 7.82f, -3.91f, 3.91f, -1.96f, 0f, 5.87f, -3.91f]),
        new("1/6-comma (bemols)", "1/6 comma", [4.89f, -6.52f, 1.63f, 9.78f, -1.63f, 6.52f, -4.89f, 3.26f, 11.39f, 0f, 8.15f, -3.26f]),
        new("1/6-comma (dieses)", "1/6 comma", [4.89f, -6.52f, 1.63f, 9.78f, -1.63f, 6.52f, -4.89f, 3.26f, -8.15f, 0f, 8.15f, -3.26f]),
        new("1/6-comma equal beating fifths", "1/6 comma", [3.31f, -1.61f, 1.24f, 5.15f, -0.18f, 4.04f, -1.02f, 1.68f, -3.04f, 0f, 4.09f, -1.07f]),
        new("1/6-comma, wolf over 4 fifths", "1/6 comma", [4.89f, -1.63f, 1.63f, 0f, -1.63f, 6.52f, -4.89f, 3.26f, 1.63f, 0f, 3.26f, -3.26f]),
        new("Freytag Organ Bellingwolde 1798/2002", "1/6 comma", [5.87f, -3.91f, 1.96f, 7.82f, -1.95f, 7.82f, -5.87f, 3.91f, 1.96f, 0f, 5.87f, -3.91f]),
        new("G. Silbermann nr 2", "1/6 comma", [5.87f, -7.82f, 1.96f, 11.73f, -1.95f, 7.82f, -5.87f, 3.91f, -9.77f, 0f, 9.77f, -3.91f]),
        new("Sauveur (Memoires 1701)", "1/6 comma", [5.46f, 14.55f, 1.82f, 10.91f, -1.82f, 7.27f, 16.36f, 3.64f, 12.73f, 0f, 9.09f, -3.64f]),
        new("3/14-comma meantone (Giordano Riccati, 1762)", "Various comma", [7.96f, -10.61f, 2.65f, 15.92f, -2.65f, 10.61f, -7.96f, 5.31f, -13.27f, 0f, 13.27f, -5.31f]),
        new("Lambert (1774) 1/7 comma", "Various comma", [4.19f, -2.24f, 1.4f, 1.67f, -1.4f, 5.58f, -4.19f, 2.79f, -0.28f, 0f, 3.63f, -2.79f]),
        new("Variable meantone 1", "Various comma", [10.26f, -8.31f, 3.42f, 15.15f, -3.42f, 11.89f, -6.68f, 6.84f, -9.94f, 0f, 13.52f, -5.05f]),
        new("Variable meantone 2", "Various comma", [10.26f, -8.51f, 3.42f, 15.36f, -3.42f, 12.61f, -7.4f, 6.84f, -9.25f, 0f, 14.24f, -5.77f]),
        new("Variable meantone 3", "Various comma", [10.26f, -1.14f, 3.42f, 7.98f, -3.42f, 11.89f, -3.1f, 6.84f, 0.81f, 0f, 9.94f, -5.05f]),
        new("Variable meantone 4", "Various comma", [10.26f, -2.93f, 3.42f, 9.78f, -3.42f, 13.69f, -4.89f, 6.84f, -0.98f, 0f, 11.73f, -6.84f]),
        new("William Holder equal beating (1694)", "Various comma", [9.99f, -8.54f, 3.58f, 17.39f, -1.74f, 12.66f, -6.08f, 5.76f, -12.48f, 0f, 14.17f, -4.73f]),
        new("Zarlino (1558) 2/7-comma meantone", "Various comma", [12.57f, -16.76f, 4.19f, 25.14f, -4.19f, 16.76f, -12.57f, 8.38f, -20.95f, 0f, 20.95f, -8.38f]),
        new("Pythagorean", "Pythagorean", [-5.87f, 7.82f, -1.96f, -11.74f, 1.95f, -7.83f, 5.86f, -3.92f, 9.77f, 0f, -9.78f, 3.91f]),
        new("Boulliau (1373)/Mersenne 1636. ", "Pythagorean", [-5.87f, -6.91f, -1.96f, -3f, 1.95f, -7.82f, -8.87f, -3.91f, -4.96f, 0f, -9.77f, -10.82f]),
        new("De Caus (1615)", "Pythagorean", [15.64f, -13.69f, -1.96f, -9.78f, 1.95f, 13.69f, -15.64f, 17.6f, -11.73f, 0f, 11.73f, 3.91f]),
        new("Grammateus (1518)", "Pythagorean", [-5.87f, -3.91f, -1.96f, 0f, 1.95f, -7.82f, -5.87f, -3.91f, -1.96f, 0f, 1.96f, 3.91f]),
        new("Henri Arnaut De Zwolle. (1436).", "Pythagorean", [-5.87f, -15.64f, -1.96f, -11.73f, 1.95f, -7.82f, -17.6f, -3.91f, -13.69f, 0f, -9.77f, 3.91f]),
        new("Sauveur 1702", "Pythagorean", [15.64f, -13.69f, 19.55f, 31.28f, 1.95f, 13.69f, 5.87f, 17.6f, 29.33f, 0f, 33.24f, 3.91f]),
        new("Pure Major", "Other just", [16f, 28f, 20f, 32f, 0f, 14f, 6f, 18f, 30f, 0f, 12f, 4f]),
        new("Pure Minor", "Other just", [16f, -13f, 0f, 32f, 0f, 14f, 6f, 18f, 30f, 0f, 12f, 4f]),
        new("Smith's (Robert) Equal Harmony 1749", "Other just", [12.07f, -16.09f, 4.02f, 24.13f, -4.02f, 16.09f, -12.07f, 8.04f, -20.11f, 0f, 20.11f, -8.04f]),
        new("Bach (Bradley Lehman)", "Well tempered", [5.9f, 3.9f, 2f, 3.9f, -1.9f, 7.9f, 2f, 3.9f, 3.9f, 0f, 3.9f, 0f]),
        new("Barca 1786", "Well tempered", [4.56f, -3.26f, 1.95f, 0.65f, -1.96f, 2.61f, -5.21f, 2.61f, -1.3f, 0f, 0.65f, -3.91f]),
        new("Bethisy temperament ordinaire (1764)", "Well tempered", [10.26f, -2.93f, 3.42f, -0.98f, -3.42f, 6.52f, -2.93f, 6.84f, -2.93f, 0f, 2.77f, -3.42f]),
        new("Freres Jullien Organ, France (1690)", "Well tempered", [7f, -11f, 3f, 1f, -1f, 4f, -8f, 5f, -13f, 0f, 3f, -2f]),
        new("Ganassi (Sylvestro) - 1543", "Well tempered", [15.64f, 4.44f, -1.96f, -3f, 1.95f, 13.69f, 12.64f, 17.6f, 6.4f, 0f, -1.05f, 3.91f]),
        new("Gottfried Silbermann nr 1", "Well tempered", [4.89f, -7.82f, 4.89f, 12.71f, -4.89f, 7.82f, -4.89f, 4.89f, -10.75f, 0f, 10.75f, -4.89f]),
        new("Heun (Jan) 1805", "Well tempered", [5.45f, -7.27f, 1.82f, 10.91f, -1.82f, 7.27f, -5.45f, 3.64f, -9.09f, 0f, 9.09f, -3.64f]),
        new("Hinsz (1704 - 1785), Pelstergasthuiskerk Groningen", "Well tempered", [11.73f, -3.91f, 3.91f, 5.87f, -3.91f, 9.78f, -5.87f, 7.82f, -1.95f, 0f, 7.82f, -1.95f]),
        new("Kellner's Bach tuning", "Well tempered", [8.21f, -1.56f, 2.74f, 2.35f, -2.74f, 6.26f, -3.52f, 5.47f, 0.39f, 0f, 4.3f, -0.78f]),
        new("Kepler's choice system (1619)", "Well tempered", [-5.87f, -13.69f, -1.96f, 9.78f, -19.55f, -7.82f, -15.64f, -3.91f, -11.73f, 0f, 11.73f, 3.91f]),
        new("Kirnberger III", "Well tempered", [10.26f, 0.44f, 3.42f, 4.39f, -3.43f, 8.3f, 0.48f, 6.84f, 2.44f, 0f, 6.35f, -1.47f]),
        new("Koenig, Balthasar Organ Nederehe 1714", "Well tempered", [9f, 18.5f, 8f, 15f, -4.5f, 13f, 22.5f, 4f, 16.5f, 0f, 15.5f, -2.5f]),
        new("Mercadier's well-temperament", "Well tempered", [5.87f, 0f, 1.96f, 1.95f, -1.95f, 5.87f, 0f, 3.91f, 0f, 0f, 3.91f, 0f]),
        new("Malerbi's well-temperament nr 1 (1794)", "Well tempered", [8.21f, -1.56f, 2.74f, 2.35f, -2.74f, 6.26f, -3.52f, 5.47f, 0.39f, 0f, 4.3f, -5.47f]),
        new("Mark Lindley, Grosvenor Chapel, London", "Well tempered", [5.87f, -3.91f, 1.96f, 0f, -1.95f, 7.82f, -3.91f, 3.91f, -1.96f, 0f, 3.91f, -3.91f]),
        new("Marpurg nr 1", "Well tempered", [15.64f, 5.87f, 19.55f, 9.78f, 1.95f, 13.69f, 5.87f, 17.6f, 7.82f, 0f, 11.73f, 3.91f]),
        new("Marpurg nr 2", "Well tempered", [-5.87f, 3.91f, -1.96f, 7.82f, 1.95f, -7.82f, 1.96f, -3.91f, 5.87f, 0f, 9.77f, 0f]),
        new("Marpurg nr 3", "Well tempered", [-5.87f, -9.78f, -1.96f, -5.87f, 1.95f, -7.82f, -11.73f, -3.91f, -7.82f, 0f, -9.77f, -13.68f]),
        new("Marpurg nr 4", "Well tempered", [-5.87f, -7.82f, -1.96f, -11.73f, 1.95f, -7.82f, -9.77f, -3.91f, -5.87f, 0f, -9.77f, -11.73f]),
        new("Marpurg nr 5", "Well tempered", [-5.87f, -1.96f, -1.96f, 1.95f, 1.95f, -7.82f, -3.91f, -3.91f, 0f, 0f, 3.91f, -5.87f]),
        new("Marpurg nr 7", "Well tempered", [1.96f, 0f, -1.95f, -3.91f, 1.96f, 0f, -1.95f, -3.91f, 1.96f, 0f, -1.95f, -3.91f]),
        new("Marpurg nr 8", "Well tempered", [0f, 1.95f, -1.96f, 0f, 1.95f, -1.95f, 0f, -3.91f, -1.96f, 0f, 1.96f, -1.95f]),
        new("Marpurg nr 9", "Well tempered", [-5.87f, -3.91f, -1.96f, 0f, 1.95f, -1.95f, 0f, -3.91f, -1.96f, 0f, 1.96f, 3.91f]),
        new("Marpurg nr 11", "Well tempered", [-5.87f, 0f, -1.96f, -3.91f, 1.95f, -7.82f, 1.96f, -3.91f, -1.96f, 0f, -5.87f, 3.91f]),
        new("Marpurg nr 12", "Well tempered", [-7.82f, 3.91f, -1.96f, -11.73f, -1.96f, -7.82f, 1.95f, -3.91f, 5.86f, 0f, -9.78f, 0f]),
        new("Mod. Silbermann nr 2", "Well tempered", [5.87f, -7.82f, 1.96f, 3.91f, -1.95f, 7.82f, -5.87f, 3.91f, -9.77f, 0f, 9.77f, -3.91f]),
        new("Neidhardt I (1724)", "Well tempered", [5.87f, 0f, 1.96f, 1.95f, -1.95f, 3.91f, -1.96f, 3.91f, 1.96f, 0f, 1.96f, -1.95f]),
        new("Neidhardt II (1724)", "Well tempered", [5.87f, 1.96f, 1.96f, 3.91f, 0f, 5.87f, 1.96f, 3.91f, 1.96f, 0f, 5.87f, 1.95f]),
        new("Neidhardt III (1724)", "Well tempered", [5.87f, 1.96f, 1.96f, 3.91f, 0f, 3.91f, 1.96f, 3.91f, 1.96f, 0f, 3.91f, 1.95f]),
        new("Norden", "Well tempered", [8.21f, -6.26f, 2.74f, 2.35f, -2.74f, 10.95f, -8.21f, 5.47f, -4.3f, 0f, 8.99f, -5.1f]),
        new("Prelleur (Peter) 1731", "Well tempered", [4.31f, -0.45f, 1.59f, 3.15f, -0.41f, 5.33f, -0.84f, 2.29f, 1.2f, 0f, 4.37f, -1.62f]),
        new("Rousseau's temperament (1768)", "Well tempered", [3.12f, 0.83f, 1.04f, 3.24f, -1.04f, 3.66f, -0.62f, 2.08f, 2.29f, 0f, 3.7f, -2.08f]),
        new("Schlick (Arnolt), 1511", "Well tempered", [5.87f, -3.91f, 1.96f, 7.82f, -1.95f, 7.82f, -3.91f, 3.91f, 1.96f, 0f, 7.82f, -3.91f]),
        new("Schlick: 1555", "Well tempered", [5.87f, -5.86f, 1.96f, 9.78f, -1.95f, 7.82f, -4.89f, 3.91f, 4.89f, 0f, 8.8f, -3.91f]),
        new("Schlick's (1991)", "Well tempered", [5.87f, -5.86f, 1.96f, 9.78f, -1.95f, 7.82f, -3.91f, 3.91f, 5.87f, 0f, 7.82f, -3.91f]),
        new("Sorge, 1744 (A)", "Well tempered", [3.91f, 1.95f, 0f, 5.86f, 0f, 5.86f, 1.95f, 1.95f, 3.91f, 0f, 5.87f, 1.96f]),
        new("Sorge, 1744 (B)", "Well tempered", [5.87f, 0f, 1.96f, 3.91f, 1.95f, 3.91f, 0f, 3.91f, 1.96f, 0f, 3.91f, 0f]),
        new("Sorge, 1758", "Well tempered", [5.87f, 1.96f, 1.96f, 3.91f, 0f, 3.91f, 1.96f, 3.91f, 3.91f, 0f, 3.91f, 1.95f]),
        new("Thomas/Philpott 1829/1881 organ, St. Jansklooster", "Well tempered", [-7.82f, 14.66f, -1.95f, 7.82f, 4.89f, -2.93f, 13.69f, -7.82f, 14.66f, 0f, 1.94f, 11.73f]),
        new("Valotti", "Well tempered", [6.13f, -0.18f, 2.04f, 4.26f, -2.05f, 8.17f, -2.14f, 4.09f, 2.31f, 0f, 6.22f, -4.09f]),
        new("Wegscheider 20 note", "Well tempered", [10.26f, 3.81f, 3.42f, 7.39f, 0.95f, 9.3f, 2.86f, 6.84f, 4.77f, 0f, 8.35f, 1.91f]),
        new("Werckmeister III", "Well tempered", [11.73f, 1.95f, 3.91f, 5.87f, 1.96f, 9.78f, 0f, 7.82f, 3.91f, 0f, 7.82f, 3.91f]),
        new("Werckmeister 4 (1691)", "Well tempered", [9.77f, -7.82f, 5.86f, 3.91f, 1.95f, 7.82f, -1.96f, 3.91f, -5.86f, 0f, 13.68f, -3.91f]),
        new("Werckmeister 5 (1691)", "Well tempered", [0f, -3.91f, 3.91f, 0f, -3.91f, 3.91f, 0f, 1.96f, -7.82f, 0f, 1.96f, -1.95f]),
        new("Werckmeister 6", "Well tempered", [6.79f, -2.55f, -6.88f, 4.85f, 1.96f, 4.83f, 1.71f, 4.33f, -0.6f, 0f, 6.81f, 3.91f]),
        new("Agricola's Monochord, Rudimenta musices (1539)", "Harpsichord/Piano/Monochord", [-5.87f, -13.69f, -1.96f, -9.78f, 1.95f, -7.82f, -15.64f, -3.91f, -11.73f, 0f, -9.77f, 3.91f]),
        new("Bermudo (1555) ", "Harpsichord/Piano/Monochord", [-2.16f, -2.06f, -1.95f, -8.03f, -1.75f, -4.12f, -4.01f, -0.21f, -0.1f, 0f, -6.07f, 0.21f]),
        new("d'Alembert's: John Sankey's Scarlatti", "Harpsichord/Piano/Monochord", [11.3f, -3.1f, 4.7f, 2.7f, -2.39f, 9.34f, -4f, 8f, -1.2f, 0f, 6.2f, -2.38f]),
        new("Equal beating Victorian piano temperament", "Harpsichord/Piano/Monochord", [3.8f, -0.77f, 0.86f, 3.14f, -1.98f, 1.84f, -2.72f, 3.11f, 1.19f, 0f, 2.36f, -0.03f]),
        new("Hummel's quasi-equal temperament (1829)", "Harpsichord/Piano/Monochord", [0.5f, 0.42f, -0.2f, -0.02f, -0.39f, 0.02f, -0.14f, 0.48f, 0.52f, 0f, 0.28f, 0f]),
        new("Mersenne spinet 1", "Harpsichord/Piano/Monochord", [15.64f, 27.37f, -1.95f, 31.28f, 1.96f, 13.69f, 25.42f, 17.6f, 29.33f, 0f, 11.73f, 3.91f]),
        new("Mersenne spinet 2", "Harpsichord/Piano/Monochord", [15.64f, -13.69f, 19.55f, -9.78f, 1.95f, 13.69f, -15.64f, 17.6f, -11.73f, 0f, 11.73f, 3.91f]),
        new("Ramos de Pareja 1482 - Monochord", "Harpsichord/Piano/Monochord", [15.64f, 7.82f, -1.96f, 9.78f, 1.95f, 13.69f, 5.87f, 17.6f, 7.82f, 0f, 11.73f, 3.91f]),
        new("Sauveur harpsichord 1697", "Harpsichord/Piano/Monochord", [6.71f, -7.86f, 1.03f, 18.5f, 2.4f, 9.04f, -6.07f, 3.87f, 14.42f, 0f, 16.63f, -3.01f]),
        new("Sorge Monochord (1756)", "Harpsichord/Piano/Monochord", [15.64f, -13.69f, 19.55f, -9.78f, 1.95f, 13.69f, 5.87f, 17.6f, -11.73f, 0f, 33.24f, 3.91f]),
        new("Stevin (Simon), monochord 1585", "Harpsichord/Piano/Monochord", [-0.59f, -0.46f, -0.6f, -0.6f, -0.37f, -0.47f, -0.58f, -0.54f, -0.15f, 0f, -0.19f, -0.16f]),
        new("Victorian temperament 1885", "Harpsichord/Piano/Monochord", [5f, 1f, 3f, 3f, -2f, 5f, 0f, 5f, 2f, 0f, 4f, -1f]),
    ];

    /// <summary>
    /// Whether «Come registrato» is offered for this organ: not for a composition of several organs, whose pipes are
    /// brought to one pitch by their own tuning (CompositionBuilder): as recorded each set would stay at its own, tens
    /// of cents apart (28 Dec 2026, user: «ma quando fai le composizioni?»).
    /// The organ loaded is the working .organ a composition is unpacked into (`workRoot` = where Ripieno keeps them),
    /// or the composition's own file.
    /// </summary>
    public static bool RecordedOffered(string? organPath, string workRoot) =>
        !Ripieno.Player.Engine.Loading.Composition.OrganComposition.Is(organPath)
        && !Ripieno.Player.Engine.Loading.Composition.CompositionBuilder.IsWorkOrgan(organPath, workRoot);

    /// <summary>The temperaments to choose from for this organ.</summary>
    public static IReadOnlyList<Temperament> For(string? organPath, string workRoot) =>
        RecordedOffered(organPath, workRoot) ? All : [.. All.Where(t => !t.AsRecorded)];

    /// <summary>The temperament with this name as this organ plays it: one not offered for it is <see cref="Original"/>.</summary>
    public static Temperament ByName(string? name, string? organPath, string workRoot)
    {
        var chosen = ByName(name);
        return chosen.AsRecorded && !RecordedOffered(organPath, workRoot) ? Original : chosen;
    }

    /// <summary>The temperament with this name; unknown or empty names give <see cref="Original"/>.</summary>
    public static Temperament ByName(string? name) =>
        All.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.Ordinal)) ?? Original;
}
