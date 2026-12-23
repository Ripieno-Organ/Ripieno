namespace Ripieno.Player.Engine.Score.Omr;

/// <summary>A staff of a page: its first and last line as the reader followed them (scans are skewed and bent).</summary>
internal sealed record PageStaff(int Id, int Part, int Left, int Right, (float X, float Y)[] TopLine, (float X, float Y)[] BottomLine)
{
    public float TopAt(float x) => At(TopLine, x);
    public float BottomAt(float x) => At(BottomLine, x);

    private static float At((float X, float Y)[] line, float x)
    {
        if (line.Length == 0) return 0;
        if (x <= line[0].X) return line[0].Y;
        for (int i = 1; i < line.Length; i++)
            if (x <= line[i].X)
            {
                float t = (x - line[i - 1].X) / Math.Max(1e-3f, line[i].X - line[i - 1].X);
                return line[i - 1].Y + (line[i].Y - line[i - 1].Y) * t;
            }
        return line[^1].Y;
    }
}

/// <summary>One system: its staves top to bottom and its bars left to right (where each begins and ends on the page).</summary>
/// <param name="Heads">Every note head the reader saw, with its staff and its middle: where notes are printed, whatever it made of their rhythm.</param>
internal sealed record PageSystem(int Id, IReadOnlyList<PageStaff> Staves, IReadOnlyList<(int Left, int Right)> Bars, IReadOnlyList<(int Staff, float X)> Heads, bool Recited = false);

/// <summary>One scanned page as the reader measured it.</summary>
/// <param name="StemWidth">The widest a note stem is on this page, in pixels.</param>
internal sealed record PageSheet(int Number, int Interline, int StemWidth, IReadOnlyList<PageSystem> Systems);
