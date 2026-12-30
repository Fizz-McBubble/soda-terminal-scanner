using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using ZZZScannerNext.Cleaning;
using ZZZScannerNext.Core;
using ZZZScannerNext.Ocr;
using CvRect = System.Drawing.Rectangle;
using OcrBatchInput = ZZZScannerNext.Ocr.PaddleOcrRecognizer.OcrBatchInput;

namespace ZZZScannerNext.Scanning;

public sealed partial class ScanController
{
    internal readonly record struct ScrollbarThumbProbe(
        bool Found,
        int StartY,
        int EndY,
        int CenterX,
        int CenterY);

    private static ScrollbarThumbProbe CaptureScrollbarThumbProbe(
        GameWindow window,
        ScanProfile profile,
        bool includeThumbEnds = false,
        int? maximumCandidateHeight = null)
    {
        var bounds = ScrollbarProbeBounds(window, profile, includeThumbEnds);
        // Fractional scaling can shift the grey strip outside the five-pixel
        // probe. Capture once so the centre and its neighbours share a frame.
        var area = ThumbSearchArea(bounds, window.ClientScreenRect);
        using var image = window.CaptureFrame(area);
        return LocateScrollbarThumb(image, area, bounds, profile.Color("scrollBar"),
            Math.Max(0, profile.ColorTolerance), maximumCandidateHeight);
    }

    // Use the same client-relative strip for reset, normal traversal and recovery.
    internal static Rectangle ThumbSearchArea(Rectangle bounds, Rectangle client) =>
        Rectangle.Intersect(Rectangle.Inflate(bounds, Math.Max(4, (int)Math.Ceiling(client.Width * 10d / 1920)), 0), client);

    internal static ScrollbarThumbProbe LocateScrollbarThumb(
        CapturedFrame image, Rectangle area, Rectangle bounds, Color expected, int tolerance,
        int? maximumCandidateHeight, Rectangle? searchArea = null)
    {
        // A three-pixel fragment in the centre can otherwise become the
        // reference height for the entire reset, hiding the actual thumb.
        // The clipped centre can be as short as three pixels at 720p.
        var minimumHeight = Math.Clamp(5 * bounds.Height / 620, 3, 5);
        if (maximumCandidateHeight is null)
        {
            var centre = ExtractScrollbarThumbProbe(image, area, bounds, expected, tolerance);
            if (centre.Found && centre.EndY - centre.StartY + 1 >= minimumHeight) return centre;
        }
        // During reset inspect the complete strip even when the centre looks
        // plausible. A second candidate or a single-pixel spur at the top
        // cannot establish the origin. Keep the same colour and track edge.
        var search = searchArea ?? area;
        var neighbour = ExtractBoundedScrollbarThumbProbe(
            image, search, search.X - area.X, search.Y - area.Y, expected, tolerance,
            maximumCandidateHeight ?? bounds.Height - 1, minimumHeight, requireTopSupport: maximumCandidateHeight.HasValue);
        return neighbour.Found && (neighbour.EndY - neighbour.StartY >= 4 ||
            maximumCandidateHeight.HasValue && bounds.Contains(neighbour.CenterX, neighbour.CenterY)) ? neighbour : default;
    }

    private static Rectangle ScrollbarProbeBounds(GameWindow window, ScanProfile profile, bool includeThumbEnds = false) =>
        ScrollbarProbeBounds(window.ToScreenPoint(profile.Point("scrollBarTop")),
            window.ToScreenPoint(profile.Point("scrollBarBottom")), window.ClientScreenRect, includeThumbEnds);

    internal static Rectangle ScrollbarProbeBounds(Point top, Point bottom, Rectangle client, bool includeThumbEnds)
    {
        var minY = Math.Min(top.Y, bottom.Y);
        var maxY = Math.Max(top.Y, bottom.Y);
        if (includeThumbEnds)
        {
            // At 1080p the thumb reaches y=238, four pixels above y=242.
            // The same grey arrows end at 229 and start at 874. Keep the
            // rounded ends without admitting either arrow when the thumb fades.
            var padding = Math.Max(2, (int)Math.Ceiling(client.Height * 8 / 1080d));
            minY = Math.Max(client.Top, minY - padding);
            maxY = Math.Min(client.Bottom - 1, maxY + padding);
        }
        return new Rectangle(top.X - 2, minY, 5, Math.Max(1, maxY - minY + 1));
    }

    internal static ScrollbarThumbProbe ExtractScrollbarThumbProbe(
        CapturedFrame image,
        Rectangle frameBounds,
        Rectangle bounds,
        Color expected,
        int tolerance,
        int? maximumCandidateHeight = null)
    {
        var minY = bounds.Top;
        var maxY = bounds.Bottom - 1;
        var localLeft = bounds.Left - frameBounds.Left;
        var localTop = bounds.Top - frameBounds.Top;
        if (localLeft < 0 || localTop < 0
            || localLeft + bounds.Width > image.Width || localTop + bounds.Height > image.Height)
        {
            return default;
        }

        var bestStart = 0;
        var found = false;
        var bestEnd = -1;
        var bestCenterX = bounds.Left + bounds.Width / 2;
        var currentStart = 0;
        var running = false;
        var currentXCounts = new int[bounds.Width];

        void CompleteRun(int endY)
        {
            if (!running)
            {
                return;
            }

            if (!found || endY - currentStart > bestEnd - bestStart)
            {
                found = true;
                bestStart = currentStart;
                bestEnd = endY;
                long weightedX = 0;
                var matchedPixels = 0;
                for (var x = 0; x < currentXCounts.Length; x++)
                {
                    weightedX += (long)x * currentXCounts[x];
                    matchedPixels += currentXCounts[x];
                }

                bestCenterX = bounds.Left + (matchedPixels > 0
                    ? (int)Math.Round(weightedX / (double)matchedPixels, MidpointRounding.AwayFromZero)
                    : bounds.Width / 2);
            }

            running = false;
            Array.Clear(currentXCounts);
        }

        for (var localY = 0; localY < bounds.Height; localY++)
        {
            var matched = false;
            for (var localX = 0; localX < bounds.Width; localX++)
            {
                if (image.GetPixel(localLeft + localX, localTop + localY).IsCloseTo(expected, tolerance))
                {
                    matched = true;
                    currentXCounts[localX]++;
                }
            }

            if (matched)
            {
                if (!running) currentStart = minY + localY;
                running = true;
            }
            else
            {
                CompleteRun(minY + localY - 1);
            }
        }

        CompleteRun(maxY);
        // Preserve the proven detector for ordinary (including narrow or
        // antialiased) thumbs. Only recover an oversized row union that reset
        // would otherwise reject. Never split an oversized connected region.
        if (found && maximumCandidateHeight is int maximumHeight
            && bestEnd - bestStart + 1 > maximumHeight)
        {
            return ExtractBoundedScrollbarThumbProbe(
                image, bounds, localLeft, localTop, expected, tolerance, maximumHeight);
        }

        return !found
            ? default
            : new ScrollbarThumbProbe(true, bestStart, bestEnd, bestCenterX, bestStart + (bestEnd - bestStart) / 2);
    }

    private static ScrollbarThumbProbe ExtractBoundedScrollbarThumbProbe(
        CapturedFrame image,
        Rectangle bounds,
        int localLeft,
        int localTop,
        Color expected,
        int tolerance,
        int maximumHeight,
        int minimumHeight = 3,
        bool requireTopSupport = false)
    {
        if (maximumHeight <= 0)
        {
            return default;
        }

        var matched = new bool[bounds.Width * bounds.Height];
        for (var localY = 0; localY < bounds.Height; localY++)
        {
            for (var localX = 0; localX < bounds.Width; localX++)
            {
                matched[localY * bounds.Width + localX] =
                    image.GetPixel(localLeft + localX, localTop + localY)
                    .IsCloseTo(expected, tolerance);
            }
        }

        var visited = new bool[matched.Length];
        var legalCandidate = default(ScrollbarThumbProbe);
        var legalCandidates = 0;
        var pending = new Stack<(int X, int Y)>();

        for (var localY = 0; localY < bounds.Height; localY++)
        {
            for (var localX = 0; localX < bounds.Width; localX++)
            {
                var startIndex = localY * bounds.Width + localX;
                if (!matched[startIndex] || visited[startIndex])
                {
                    continue;
                }

                var minX = localX;
                var maxX = localX;
                var minY = localY;
                var maxY = localY;
                var pixelCount = 0;
                var topSupport = 0;
                visited[startIndex] = true;
                pending.Push((localX, localY));

                while (pending.Count > 0)
                {
                    var (x, y) = pending.Pop();
                    pixelCount++;
                    if (y == 0) topSupport++;
                    minX = Math.Min(minX, x);
                    maxX = Math.Max(maxX, x);
                    minY = Math.Min(minY, y);
                    maxY = Math.Max(maxY, y);

                    Visit(x - 1, y);
                    Visit(x + 1, y);
                    Visit(x, y - 1);
                    Visit(x, y + 1);
                }

                var height = maxY - minY + 1;
                var width = maxX - minX + 1;
                // Two columns of support, allowing a pixel per rounded corner;
                // a thin border with one sideways spur is not a thumb.
                if (height < minimumHeight || height > maximumHeight || width < 2
                    || (requireTopSupport && minY == 0 && topSupport < 2)
                    || pixelCount < 2 * height - 4)
                {
                    continue;
                }

                legalCandidates++;
                if (legalCandidates > 1)
                {
                    return default;
                }

                var centerX = bounds.Left + (int)Math.Round(
                    (minX + maxX) / 2d, MidpointRounding.AwayFromZero);
                legalCandidate = new ScrollbarThumbProbe(
                    true,
                    bounds.Top + minY,
                    bounds.Top + maxY,
                    centerX,
                    bounds.Top + (minY + maxY) / 2);
            }
        }

        return legalCandidate;

        void Visit(int x, int y)
        {
            if (x < 0 || x >= bounds.Width || y < 0 || y >= bounds.Height)
            {
                return;
            }

            var index = y * bounds.Width + x;
            if (!matched[index] || visited[index])
            {
                return;
            }

            visited[index] = true;
            pending.Push((x, y));
        }
    }

    private static int? ScrollbarDelta(ScrollbarThumbProbe before, ScrollbarThumbProbe after) =>
        before.Found && after.Found ? after.CenterY - before.CenterY : null;

    private static int? DirectionalScrollbarDelta(
        ScrollbarThumbProbe before,
        ScrollbarThumbProbe after,
        bool upward)
    {
        var delta = ScrollbarDelta(before, after);
        return delta is int value ? (upward ? -value : value) : null;
    }

    private static double ScrollbarPixelsPerLogicalRow(
        GameWindow window,
        ScanProfile profile,
        ScrollbarThumbProbe thumb,
        int maxVisibleTop)
    {
        if (!thumb.Found || maxVisibleTop <= 1)
        {
            return 0;
        }

        var top = window.ToScreenPoint(profile.Point("scrollBarTop"));
        var bottom = window.ToScreenPoint(profile.Point("scrollBarBottom"));
        var thumbHeight = Math.Max(1, thumb.EndY - thumb.StartY + 1);
        var halfThumb = (thumbHeight - 1) / 2.0;
        var minimumCenter = Math.Min(top.Y, bottom.Y) + halfThumb;
        var maximumCenter = Math.Max(top.Y, bottom.Y) - halfThumb;
        return Math.Max(0, maximumCenter - minimumCenter) / (maxVisibleTop - 1);
    }

}
