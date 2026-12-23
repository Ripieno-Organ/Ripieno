using Ripieno.Player.Engine.Score.Omr;
using Xunit;

namespace Ripieno.Player.Tests;

/// <summary>Where the music is on a scanned page: the staves with the room round them, not the title, credits or the book's dark edge.</summary>
public class StaffRegionTests
{
    private const int W = 2000, H = 1500, Interline = 12;

    /// <summary>A page: title text, credits, the dark edge of the book on the right, and three systems of two staves.</summary>
    private static byte[] Page(out int firstLine, out int lastLine)
    {
        var page = new byte[W * H];
        Array.Fill(page, (byte)255);
        void Rect(int x0, int y0, int x1, int y1) { for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) page[y * W + x] = 0; }
        Rect(700, 90, 1300, 120);                 // the title
        Rect(1500, 180, 1900, 200);               // the credits
        Rect(1960, 0, 2000, H);                   // the dark edge of the book
        Rect(0, 0, 25, H);                        // and the left one
        firstLine = 300; lastLine = 0;
        for (int system = 0; system < 3; system++)
            for (int staff = 0; staff < 2; staff++)
            {
                int top = 300 + system * 380 + staff * 130;
                for (int line = 0; line < 5; line++)
                {
                    int y = top + line * Interline;
                    Rect(200, y, 1800, y + 2);
                    lastLine = y;
                }
                for (int note = 0; note < 12; note++) Rect(260 + note * 120, top + 6, 276 + note * 120, top + 24);   // notes crossing the lines
            }
        return page;
    }

    [Fact]
    public void The_box_keeps_the_staves_and_leaves_out_title_credits_and_the_book_edge()
    {
        var box = StaffRegion.Find(Page(out int first, out int last), W, H);
        Assert.NotNull(box);
        var b = box!.Value;
        Assert.True(b.X <= 200 && b.X + b.Width >= 1800, "all the staves are inside, sideways");
        Assert.True(b.Y <= first && b.Y + b.Height >= last + 3 * Interline, "the words under the last staff are inside");
        Assert.True(b.Y > 200, "the title and the credits are out");
        Assert.True(b.X + b.Width < 1960, "the dark edge of the book is out");
        Assert.True(b.X > 25, "and the left one");
    }

    [Fact]
    public void A_page_without_staves_is_left_as_it_is()
    {
        var blank = new byte[W * H];
        Array.Fill(blank, (byte)255);
        Assert.Null(StaffRegion.Find(blank, W, H));
        Assert.Null(StaffRegion.Find(new byte[10], 5, 2));
    }
}
