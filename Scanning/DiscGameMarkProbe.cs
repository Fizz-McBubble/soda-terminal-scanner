using System.Drawing;

namespace ZZZScannerNext.Scanning;

// Read only the accepted target. The selected outline and both buttons must
// corroborate its badge. Never turn a failed observation into a default false.
internal static class DiscGameMarkProbe
{
    internal static string? Read(GameWindow window, Rectangle card)
    {
        var client = window.ClientScreenRect;
        if (window.IsCloud || client.Size != new Size(1920, 1080) || card.Size != new Size(144, 168))
            return null;
        using var selected = window.CaptureFrame(card);
        if (!PreselectedCardSelectionProbe.IsSelected(selected)) return "unknown";
        using var buttons = window.CaptureFrame(new Rectangle(client.X + 1417, client.Y + 804, 142, 60));
        return Combine(Badge(selected), Button(buttons, 30), Button(buttons, 112));
    }

    internal static string Combine(string badge, bool? discard, bool? locked) =>
        (badge, discard, locked) switch
        {
            ("locked", false, true) => "locked",
            ("discarded", true, false) => "discarded",
            ("clear", false, false) => "clear",
            _ => "unknown"
        };

    // Central disc of the lower right badge, excluding the gold S-rank strip.
    internal static string Badge(CapturedFrame frame)
    {
        int red = 0, light = 0, dark = 0;
        for (var y = -11; y <= 11; y++)
        for (var x = -11; x <= 11; x++)
        {
            if (x * x + y * y > 128) continue;
            var c = frame.GetPixel(115 + x, 109 + y);
            if (c.R > 156 && c.G < 64 && c.B < 65) red++;
            else if (Math.Min(c.R, Math.Min(c.G, c.B)) > 156) light++;
            else if (Math.Max(c.R, Math.Max(c.G, c.B)) < 60) dark++;
        }
        if (dark > 290 && red < 15 && light < 15) return "clear";
        if (dark is < 75 or > 250) return "unknown";
        if (red > 155 && light < 20) return "discarded";
        return light > 155 && red < 20 ? "locked" : "unknown";
    }

    // Inactive: white glyph on black. Active: black glyph on a filled disc.
    // A missing panel, transition, hover or double mark is not actionable.
    internal static bool? Button(CapturedFrame frame, int cx)
    {
        int fill = 0, white = 0, black = 0;
        for (var y = -21; y <= 21; y += 2)
        for (var x = -21; x <= 21; x += 2)
        {
            var r = x * x + y * y;
            if (r > 441) continue;
            var c = frame.GetPixel(cx + x, 30 + y);
            if (r >= 289 && c.R >= 108 && c.B < 215) fill++;
            if (r > 169) continue;
            if (Math.Min(c.R, Math.Min(c.G, c.B)) >= 221) white++;
            if (Math.Max(c.R, Math.Max(c.G, c.B)) <= 45) black++;
        }
        if (fill >= 78 && black >= 40 && white < 5) return true;
        if (fill <= 8 && white >= 25 && black >= 10) return false;
        return null;
    }
}
