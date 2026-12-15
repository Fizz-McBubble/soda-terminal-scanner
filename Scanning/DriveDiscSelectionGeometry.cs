using System.Drawing;

namespace ZZZScannerNext.Scanning;

internal static class DriveDiscSelectionGeometry
{
    // The profile grid point samples the rarity strip near the lower right.
    // Selection input must target the card interior, without moving that probe.
    internal static Point Center(Point rarityAnchor, Rectangle client, ScanProfile profile)
    {
        if (!profile.Points.TryGetValue("driveDiscSelectionOffset", out var offset) || offset.Length != 2)
            return rarityAnchor;
        return new Point(
            rarityAnchor.X + (int)Math.Round(offset[0] * client.Width / (double)profile.StandardScreen[0]),
            rarityAnchor.Y + (int)Math.Round(offset[1] * client.Height / (double)profile.StandardScreen[1]));
    }

    internal static Rectangle Probe(Point center, Rectangle client, ScanProfile? profile)
    {
        var standardWidth = profile?.StandardScreen[0] ?? client.Width;
        var standardHeight = profile?.StandardScreen[1] ?? client.Height;
        var halfWidth = Math.Max(1, (int)Math.Round(72d * client.Width / standardWidth));
        var halfHeight = Math.Max(1, (int)Math.Round(84d * client.Height / standardHeight));
        var left = Math.Clamp(center.X - halfWidth, client.Left, Math.Max(client.Left, client.Right - 1));
        var top = Math.Clamp(center.Y - halfHeight, client.Top, Math.Max(client.Top, client.Bottom - 1));
        var right = Math.Clamp(center.X + halfWidth, left + 1, client.Right);
        var bottom = Math.Clamp(center.Y + halfHeight, top + 1, client.Bottom);
        return Rectangle.FromLTRB(left, top, right, bottom);
    }

    // The clipped list height is not the card pitch (684 / 4 vs 175 at 1080p).
    // Sample each disc face at the same offsets, away from borders and level text.
    internal static RowVisualSignature[] ReadRows(
        CapturedFrame frame, Rectangle bounds, Rectangle client, ScanProfile profile, int rowCount)
    {
        var offset = profile.Points["driveDiscOffset"];
        var step = profile.Points["driveDiscStep"];
        double scaleX = client.Width / (double)profile.StandardScreen[0];
        double scaleY = client.Height / (double)profile.StandardScreen[1];
        var pitchX = step[0] * scaleX;
        var pitchY = step[1] * scaleY;
        var first = Center(new Point(
            client.Left + (int)Math.Round((offset[0] + step[0]) * scaleX),
            client.Top + (int)Math.Round((offset[1] + step[1]) * scaleY)), client, profile);
        const int across = 4;
        var sampleX = new int[profile.VisibleColumns * across];
        var originX = first.X - bounds.Left - (int)(pitchX / 2);
        for (var i = 0; i < sampleX.Length; i++)
        {
            var cell = i / across;
            var offsetInCell = (i % across + 0.5) / across - 0.5;
            sampleX[i] = originX + (int)Math.Round((cell + 0.5 + offsetInCell * 0.5) * pitchX);
        }

        var result = new RowVisualSignature[rowCount];
        var halfHeight = Math.Max(1, (int)Math.Round(pitchY * 0.2));
        var sampleY = new int[RowVisualSignatureExtractor.Rows];
        for (var row = 0; row < rowCount; row++)
        {
            var top = first.Y - bounds.Top + (int)Math.Round(row * pitchY) - halfHeight;
            for (var i = 0; i < sampleY.Length; i++)
                sampleY[i] = top + (2 * i + 1) * halfHeight / sampleY.Length;
            if (sampleX.Length == 0 || sampleX[0] < 0 || sampleX[^1] >= frame.Width ||
                sampleY[0] < 0 || sampleY[^1] >= frame.Height)
                throw new InvalidDataException("Disc row lies outside the captured inventory.");
            result[row] = RowVisualSignatureExtractor.Sample(sampleX.Length,
                (x, y) => frame.GetPixel(sampleX[x], sampleY[y]));
        }
        return result;
    }

    internal static int WitnessColumn(int target, int columns)
    {
        // Do not re-click the immediately preceding (possibly still selected)
        // card when recovering an ignored target click.
        if (target > 2) return target - 2;
        if (columns >= 3) return 3;
        return target == 1 && columns >= 2 ? 2 : target == 2 ? 1 : 0;
    }
}
