using Ripieno.Player.Controls;

namespace Ripieno.Player.Tests;

/// <summary>The scanned page that zooms inside its frame in the canto editor (ZoomFrame, shared arithmetic).</summary>
public class ZoomFrameTests
{
    // A portrait page (1000 x 2000 pixels) in a 400 x 400 frame: at zoom 1 it is 200 x 400, centred left-right
    private static ZoomFrame Page()
    {
        var frame = new ZoomFrame();
        frame.SetFrame(400, 400);
        frame.SetPicture(1000, 2000);
        return frame;
    }

    [Fact]
    public void A_new_page_is_shown_whole_and_centred()
    {
        var f = Page();
        Assert.Equal(1, f.Zoom);
        Assert.Equal((100.0, 0.0, 200.0, 400.0), (f.Left, f.Top, f.Width, f.Height));
        Assert.Equal("100%", f.Percent);
    }

    [Fact]
    public void Zooming_keeps_the_point_under_the_fingers_where_it_is()
    {
        var f = Page();
        // The point of the page at frame (150, 100) = a quarter across, a quarter down
        Assert.True(f.ZoomBy(3, 150, 100));
        Assert.Equal(3, f.Zoom, 9);
        Assert.Equal((600.0, 1200.0), (f.Width, f.Height));
        Assert.Equal(150, f.Left + 0.25 * f.Width, 6);
        Assert.Equal(100, f.Top + 0.25 * f.Height, 6);
    }

    [Fact]
    public void The_zoom_stays_between_the_whole_page_and_six_times()
    {
        var f = Page();
        Assert.False(f.ZoomOut());
        Assert.Equal(1, f.Zoom);
        for (int i = 0; i < 30; i++) f.ZoomIn();
        Assert.Equal(ZoomFrame.MaxZoom, f.Zoom, 9);
        Assert.False(f.ZoomIn());
        Assert.Equal("600%", f.Percent);
    }

    [Fact]
    public void A_zoomed_page_is_dragged_but_never_leaves_a_gap_at_an_edge()
    {
        var f = Page();
        f.ZoomBy(2, 200, 200);   // 400 x 800: fills the width, taller than the frame
        f.Pan(500, 500);
        Assert.Equal((0.0, 0.0), (f.Left, f.Top));
        f.Pan(-5000, -5000);
        Assert.Equal((0.0, -400.0), (f.Left, f.Top));
        f.Pan(0, 150);
        Assert.Equal(-250, f.Top, 9);
    }

    [Fact]
    public void A_page_narrower_than_the_frame_stays_centred_on_that_side()
    {
        var f = Page();
        f.ZoomBy(1.5, 0, 0);     // 300 x 600: still narrower than 400
        f.Pan(-80, 0);
        Assert.Equal(50, f.Left, 9);
    }

    [Fact]
    public void Double_tap_doubles_around_the_touch_then_fits_again()
    {
        var f = Page();
        f.Toggle(200, 100);
        Assert.Equal(2, f.Zoom, 9);
        Assert.Equal(100, f.Top + 0.25 * f.Height, 6);
        f.Toggle(200, 100);
        Assert.Equal(1, f.Zoom);
        Assert.Equal((100.0, 0.0), (f.Left, f.Top));
    }

    [Fact]
    public void A_resized_frame_keeps_the_same_point_of_the_page_in_the_middle()
    {
        var f = Page();
        f.ZoomBy(4, 200, 100);   // look at the upper part of the page
        double v = (200 - f.Top) / f.Height;   // what is in the middle of the frame now
        f.SetFrame(400, 600);
        Assert.Equal(v, (300 - f.Top) / f.Height, 6);
    }

    [Fact]
    public void The_next_page_comes_whole_and_Adatta_fits_again()
    {
        var f = Page();
        f.ZoomBy(3, 10, 10);
        f.SetPicture(2000, 1000);   // a landscape page: 400 x 200, centred top-bottom
        Assert.Equal((1.0, 0.0, 100.0), (f.Zoom, f.Left, f.Top));
        f.ZoomIn();
        f.Fit();
        Assert.Equal((1.0, 400.0, 200.0), (f.Zoom, f.Width, f.Height));
    }

    [Fact]
    public void No_picture_yet_is_harmless()
    {
        var f = new ZoomFrame();
        f.SetFrame(300, 200);
        f.ZoomIn();
        f.Pan(10, 10);
        Assert.Equal((0.0, 0.0), (f.Width, f.Height));
    }
}
