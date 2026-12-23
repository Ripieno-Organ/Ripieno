using System.Text;

namespace Ripieno.Player.Engine.Layout;

/// <summary>
/// How GrandOrgue sets the captions of its panels (GODC::WrapText and GOGUIPanelWidget::initFont),
/// so a drawstop breaks its name on the same words as in GrandOrgue.
/// </summary>
public static class GoTextWrap
{
    /// <summary>
    /// GrandOrgue scales every font so that a 39 point font is 62 pixels high on the panel,
    /// whatever the screen DPI: a line is points * 62/39 panel pixels tall.
    /// </summary>
    public static double LineHeight(int points) => points * 62.0 / 39.0;

    /// <summary>
    /// Breaks the text into lines no wider than width (as measured), word by word. Like GrandOrgue,
    /// a single letter is glued to the word after it ("A Flute" never breaks after the "A"),
    /// and a word wider than the limit stays whole on its own line.
    /// </summary>
    /// <param name="measure">Width of a line of text, in the same units as width.</param>
    public static string Wrap(string text, double width, Func<string, double> measure)
    {
        var str = new StringBuilder();
        string line = "";
        var work = new StringBuilder();
        for (int i = 0; i <= text.Length; i++)
        {
            char c = i < text.Length ? text[i] : '\0';
            bool space = c is ' ' or '\n';
            bool mayBreak = space && work.Length >= 2;
            if (mayBreak || i == text.Length)
            {
                if (work.Length == 0) continue;
                string word = work.ToString();
                if (measure(line + " " + word) > width)
                {
                    if (str.Length > 0) str.Append('\n');
                    str.Append(line);
                    line = "";
                }
                line = line.Length == 0 ? word : line + " " + word;
                work.Clear();
            }
            else if (space)
            {
                if (work.Length > 0 && work[^1] != ' ') work.Append(' ');
            }
            else
            {
                work.Append(c);
            }
        }
        if (str.Length > 0) str.Append('\n');
        return str.Append(line).ToString();
    }
}
