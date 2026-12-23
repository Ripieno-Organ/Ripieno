using Ripieno.Player.Engine.Layout;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Controls;

public sealed partial class GoPanelView
{
    /// <summary>A bitmap ready to draw at its place: straight, or tiled when the place is bigger than the bitmap.</summary>
    private readonly record struct Tile(Bitmap? Image, Brush? Brush, Rect Rect)
    {
        /// <param name="live">Drawn by the view at every frame (true), or into a drawing kept for later.</param>
        public void Draw(DrawingContext dc, bool live = false)
        {
            if (Image != null)
            {
                if (live) Paint.ImageLive(dc, Image, Rect);
                else Paint.Image(dc, Image, Rect);
            }
            else if (Brush != null) dc.DrawRectangle(Brush, null, Rect);
        }
    }

    /// <summary>A caption already broken into lines, and where it goes.</summary>
    private sealed record Caption(FormattedText Text, Point Origin)
    {
        public void Draw(DrawingContext dc) => dc.DrawText(Text, Origin);
    }

    /// <summary>One step of the drawing order. The panel is drawn and clicked in GrandOrgue's order.</summary>
    private abstract class Layer
    {
        public abstract void Draw(DrawingContext dc, GoPanelView view);
    }

    /// <summary>Wood, images and caption plates between two controls: one frozen drawing, built once.</summary>
    private sealed class StaticLayer(DrawingGroup drawing) : Layer
    {
        public override void Draw(DrawingContext dc, GoPanelView view) => Paint.Replay(dc, drawing);
    }

    /// <param name="makeLive">Shapes the caption of a button that shows a live value (GO's "Current"); null for the others.</param>
    private sealed class ButtonLayer(GoButtonItem item, Tile on, Tile off, Caption? caption, Drawstop? drawstop,
        Func<string, Caption?>? makeLive) : Layer
    {
        private string? _liveText;
        private Caption? _liveCaption;

        public GoButtonItem Item => item;
        public Drawstop? Drawstop => drawstop;

        public override void Draw(DrawingContext dc, GoPanelView view)
        {
            bool held = ReferenceEquals(view._pressed, this);
            bool engaged = drawstop?.IsEngaged ?? (view.Lit(item.Control) is { } lit ? lit || held : held);
            (engaged ^ item.DisplayInverted ? on : off).Draw(dc, live: true);
            var shown = caption;
            if (makeLive != null && view.LiveText(item.Control) is { } text)
            {
                if (text != _liveText) (_liveText, _liveCaption) = (text, makeLive(text));
                shown = _liveCaption;
            }
            shown?.Draw(dc);
        }
    }

    /// <summary>GO's setter displays (sequencer position, general bank, crescendo step): the plate, and the value as caption.</summary>
    private sealed class DisplayLayer(Tile plate, string type, Func<string, Caption?> make) : Layer
    {
        private string? _text;
        private Caption? _caption;

        public override void Draw(DrawingContext dc, GoPanelView view)
        {
            plate.Draw(dc, live: true);
            if (view.Organ is not { } organ || SetterButtons.Display(organ, type) is not { } text) return;
            if (text != _text) (_text, _caption) = (text, make(text));
            _caption?.Draw(dc);
        }
    }

    private sealed class ManualLayer(GoManualItem item, ManualControl? manual, Bitmap?[] on, Bitmap?[] off, Rect[] rects) : Layer
    {
        public GoManualItem Item => item;
        public ManualControl? Manual => manual;

        public override void Draw(DrawingContext dc, GoPanelView view)
        {
            for (int i = 0; i < rects.Length; i++)
            {
                bool down = manual != null && manual.IsKeyDown(item.Keys[i].MidiNote - manual.FirstLogicalKeyMidiNote);
                var bmp = down ? on[i] : off[i];
                if (bmp != null) Paint.ImageLive(dc, bmp, rects[i]);
            }
        }
    }

    private sealed class EnclosureLayer(GoEnclosureItem item, Tile[] positions, Caption? caption) : Layer
    {
        public GoEnclosureItem Item => item;

        public override void Draw(DrawingContext dc, GoPanelView view)
        {
            var organ = view.Organ;
            int value = organ != null && (uint)item.Enclosure < (uint)organ.EnclosureCount ? organ.GetEnclosure(item.Enclosure) : 127;
            positions[item.BitmapIndex(value)].Draw(dc, live: true);
            caption?.Draw(dc);
        }
    }
}
