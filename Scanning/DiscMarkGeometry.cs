using System.Drawing;

namespace ZZZScannerNext.Scanning;

// GameWindow already reports client pixels. Apply the reference scale once,
// then translate to the active monitor (including negative monitor origins).
internal readonly record struct DiscMarkGeometry(Rectangle Client)
{
    internal static bool Supports(Size size, bool cloud) =>
        !cloud && size.Width is >= 1280 and <= 3840 &&
        Math.Abs(size.Height - size.Width * 9d / 16) <= 1;

    internal Point PointAt(int x, int y) => new(
        Client.Left + (int)Math.Round(x * Client.Width / 1920d),
        Client.Top + (int)Math.Round(y * Client.Height / 1080d));

    private Rectangle Region(int x, int y, int w, int h)
    {
        var a = PointAt(x, y);
        var b = PointAt(x + w, y + h);
        return Rectangle.FromLTRB(a.X, a.Y, b.X, b.Y);
    }

    internal Rectangle Buttons => Region(1417, 804, 142, 60);
    internal Rectangle EquippedBadge => Region(1466, 324, 25, 25);
    internal Point Park => PointAt(938, 102);
    internal Point Toggle(string desired) => desired switch
    {
        "locked" => PointAt(1529, 834),
        "discarded" => PointAt(1447, 834),
        _ => throw new InvalidDataException("mark_position_uncertain")
    };

    internal bool FullCard(Rectangle card) => Client.Contains(card)
        && card.Width == 2 * (int)Math.Round(72 * Client.Width / 1920d)
        && card.Height == 2 * (int)Math.Round(84 * Client.Height / 1080d);

    // Reuse the calibrated patches and thresholds, including at fractional
    // scales. Do not resample a full screenshot or blur coloured edges.
    internal static Color Sample(CapturedFrame frame, int x, int y, int width, int height) =>
        frame.GetPixel((int)Math.Round((x + .5) * frame.Width / width - .5),
            (int)Math.Round((y + .5) * frame.Height / height - .5));
}
