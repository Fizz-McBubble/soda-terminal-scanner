using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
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
    private static void ConsumeOcrResults(
        BlockingCollection<OcrWorkResult> ocrResults,
        ConcurrentBag<DriveDiscExport> results,
        ConcurrentDictionary<int, R4ScanRecord> r4Records,
        Counters counters,
        string outputDir,
        IProgress<ScanProgress> progress,
        ScanLog scanLog,
        ScanOptions options,
        CancellationTokenSource linked)
    {
        var pending = new SortedDictionary<int, OcrWorkResult>();
        var nextIndex = 1;
        foreach (var result in ocrResults.GetConsumingEnumerable())
        {
            if (Volatile.Read(ref counters.StopAfterIndex) > 0)
            {
                continue;
            }

            pending[result.Index] = result;
            nextIndex = FlushOcrResults(pending, nextIndex, allowGaps: false, results, r4Records, counters, outputDir, progress, scanLog, options, linked);
        }

        _ = FlushOcrResults(pending, nextIndex, allowGaps: true, results, r4Records, counters, outputDir, progress, scanLog, options, linked);
    }

    private static int FlushOcrResults(
        SortedDictionary<int, OcrWorkResult> pending,
        int nextIndex,
        bool allowGaps,
        ConcurrentBag<DriveDiscExport> results,
        ConcurrentDictionary<int, R4ScanRecord> r4Records,
        Counters counters,
        string outputDir,
        IProgress<ScanProgress> progress,
        ScanLog scanLog,
        ScanOptions options,
        CancellationTokenSource linked)
    {
        if (Volatile.Read(ref counters.StopAfterIndex) > 0)
        {
            pending.Clear();
            return nextIndex;
        }

        while (pending.Count > 0)
        {
            var index = nextIndex;
            if (!pending.TryGetValue(index, out var result))
            {
                if (!allowGaps)
                {
                    break;
                }

                index = pending.Keys.First();
                result = pending[index];
            }

            pending.Remove(index);
            nextIndex = Math.Max(nextIndex, index + 1);
            if (result.Export is not null)
            {
                if (options.StopAtNonLevel15 && result.Export.Level != 15)
                {
                    Interlocked.CompareExchange(ref counters.StopAfterIndex, result.Index, 0);
                    Interlocked.CompareExchange(ref counters.StopReason, "non_level_15_stop", null);
                    pending.Clear();
                    var detail = result.ErrorDetail ?? BuildExportDetail(result.Export);
                    File.WriteAllText(Path.Combine(outputDir, $"{result.Index:0000}.non15.txt"), detail);
                    scanLog.Write($"Stop at #{result.Index}: detected non-15 drive disc {result.Export.Name} {result.Export.Rarity} {result.Export.Level}/{result.Export.MaxLevel}.");
                    Report(progress, counters, $"检测到非15级驱动盘 #{result.Index}：{result.Export.Level}/{result.Export.MaxLevel}，扫描停止。");
                    linked.Cancel();
                    return nextIndex;
                }

                // Stats are not a disc identity. Capture and traversal verify
                // the physical target; distinct sequence numbers retain even
                // fully identical discs without a content-based stop limit.
                scanLog.WriteEvent(
                    "ITEM_TARGET_VERIFICATION",
                    $"index={result.Index}, kind={result.TargetVerificationKind}");

                results.Add(result.Export);
                if (result.R4Record is not null && !r4Records.TryAdd(result.Index, result.R4Record))
                    throw new InvalidDataException($"r4_sequence_duplicate:{result.Index}");
                Interlocked.Increment(ref counters.Completed);
                var message = result.Export.Index % 25 == 0
                    ? $"识别 #{result.Export.Index}：{result.Export.Name} {result.Export.Rarity} {result.Export.Level}/{result.Export.MaxLevel}"
                    : "";
                Report(progress, counters, message, result.Export);
            }
            else if (result.R4Record is not null)
            {
                if (!r4Records.TryAdd(result.Index, result.R4Record))
                    throw new InvalidDataException($"r4_sequence_duplicate:{result.Index}");
                Interlocked.Increment(ref counters.Completed);
                File.WriteAllText(Path.Combine(outputDir, $"{result.Index:0000}.review.txt"), result.ErrorDetail ?? result.ErrorMessage ?? "OCR review required");
                scanLog.Write($"OCR item needs review #{result.Index}: {result.ErrorMessage}");
                Report(progress, counters, $"待复核 #{result.Index}：{result.ErrorMessage}");
            }
            else
            {
                Interlocked.Increment(ref counters.Failed);
                File.WriteAllText(Path.Combine(outputDir, $"{result.Index:0000}.error.txt"), result.ErrorDetail ?? result.ErrorMessage ?? "Unknown OCR error");
                scanLog.Write($"OCR item failed #{result.Index}: {result.ErrorMessage}");
                Report(progress, counters, $"识别失败 #{result.Index}：{result.ErrorMessage}");
            }
        }

        return nextIndex;
    }

    private static bool TryTakeBatch(BlockingCollection<DiscCapture> queue, int maxBatchSize, out List<DiscCapture> batch)
    {
        batch = new List<DiscCapture>(Math.Max(1, maxBatchSize));
        try
        {
            batch.Add(queue.Take());
        }
        catch (InvalidOperationException)
        {
            return false;
        }

        while (batch.Count < maxBatchSize && queue.TryTake(out var next, millisecondsTimeout: 3))
        {
            batch.Add(next);
        }

        return true;
    }

    private static int DisposeQueuedCaptures(BlockingCollection<DiscCapture> queue)
    {
        var count = 0;
        while (queue.TryTake(out var capture))
        {
            capture.Dispose();
            count++;
        }

        return count;
    }

    internal sealed record WrappedEnglishDiscTitle(OcrResult First, OcrResult Second, int Slot)
    {
        internal OcrResult Combined => new(Math.Min(First.Score, Second.Score), $"{First.Text.Trim()} {Second.Text.Trim()}");

        internal IReadOnlyList<string> Evidence =>
        [
            $"line1={First.Text}", $"line1Confidence={First.Score.ToString("G9", CultureInfo.InvariantCulture)}",
            $"line2={Second.Text}", $"line2Confidence={Second.Score.ToString("G9", CultureInfo.InvariantCulture)}",
        ];
    }

    private static readonly Regex WrappedTitleSlot = new(
        @"(?:\[\s*(?<slot>[1-6])\s*\]|\(\s*(?<slot>[1-6])\s*\))\s*$",
        RegexOptions.CultureInvariant);

    internal static bool NeedsWrappedEnglishDiscTitle(OcrResult original, DiscNameMatcher names)
    {
        var originalText = original.Text ?? "";
        return !names.Match(originalText).Accepted
            || !originalText.Normalize(NormalizationForm.FormKC).Any(character => character is >= '1' and <= '6');
    }

    internal static WrappedEnglishDiscTitle? TryResolveWrappedEnglishDiscTitle(
        OcrResult original, DiscNameMatcher names, IReadOnlyList<OcrResult> lines)
    {
        const float highConfidence = 0.75f;
        if (lines.Count != 2 || !NeedsWrappedEnglishDiscTitle(original, names)
            || lines[0].Score is < highConfidence or > 1 || !float.IsFinite(lines[0].Score)
            || lines[1].Score is < highConfidence or > 1 || !float.IsFinite(lines[1].Score))
            return null;

        var first = (lines[0].Text ?? "").Normalize(NormalizationForm.FormKC).Trim();
        var second = (lines[1].Text ?? "").Normalize(NormalizationForm.FormKC).Trim();
        var slot = WrappedTitleSlot.Match(second);
        static bool EnglishText(string text) => text.All(character =>
            char.IsAsciiLetter(character) || char.IsWhiteSpace(character) || character is '&' or '-' or '\'' or '’');
        if (!slot.Success || !first.Any(char.IsAsciiLetter) || !EnglishText(first) || !EnglishText(second[..slot.Index]))
            return null;

        var originalText = original.Text ?? "";
        var existingSlot = WrappedTitleSlot.Match(originalText.Normalize(NormalizationForm.FormKC));
        if (existingSlot.Success && existingSlot.Groups["slot"].Value != slot.Groups["slot"].Value) return null;

        var recovery = new WrappedEnglishDiscTitle(lines[0], lines[1], slot.Groups["slot"].Value[0] - '0');
        var recoveredName = names.Match(recovery.Combined.Text);
        var existingName = names.Match(originalText);
        return recoveredName is { Accepted: true, Rule: "exact_versioned_catalog_alias" }
            && (!existingName.Accepted || existingName.Name == recoveredName.Name) ? recovery : null;
    }

    internal static IReadOnlyList<CvRect> FindWrappedDiscTitleBands(Bitmap image, CvRect nameRoi, CvRect levelRoi)
    {
        // The standard title row misses the lower English line. Inspect only its
        // left-hand title column, above the next contracted OCR field.
        var bottom = Math.Min(levelRoi.Top, nameRoi.Top + nameRoi.Height * 12 / 5);
        var title = CvRect.FromLTRB(nameRoi.Left, nameRoi.Top, nameRoi.Right, bottom);
        if (title.Width <= 0 || title.Height <= nameRoi.Height
            || !new CvRect(Point.Empty, image.Size).Contains(title)) return [];

        var requiredPixels = Math.Max(4, title.Width / 20);
        var minBandHeight = Math.Max(3, nameRoi.Height / 5);
        var maxBandHeight = nameRoi.Height * 4 / 5;
        var textBands = new List<(int Top, int Bottom)>(2);
        var row = new byte[title.Width * 3];
        var pixels = image.LockBits(title, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            var start = -1;
            for (var y = 0; y <= title.Height; y++)
            {
                var white = 0;
                if (y < title.Height)
                {
                    Marshal.Copy(IntPtr.Add(pixels.Scan0, y * pixels.Stride), row, 0, row.Length);
                    for (var x = 0; x < row.Length && white < requiredPixels; x += 3)
                        if (row[x] >= 200 && row[x + 1] >= 200 && row[x + 2] >= 200) white++;
                }
                if (white >= requiredPixels)
                {
                    if (start < 0) start = y;
                }
                else if (start >= 0)
                {
                    var height = y - start;
                    if (height > maxBandHeight) return [];
                    if (height >= minBandHeight) textBands.Add((title.Top + start, title.Top + y));
                    start = -1;
                }
            }
        }
        finally
        {
            image.UnlockBits(pixels);
        }

        // The equipped character portrait may enter the bottom edge. Only
        // ignore this clipped band when a full half-line separates it from
        // both title lines. Three adjacent text rows remain ambiguous.
        if (textBands.Count == 3 && textBands[2].Bottom == title.Bottom
            && textBands[2].Top - textBands[1].Bottom >= nameRoi.Height / 2
            && textBands[2].Top >= nameRoi.Top + nameRoi.Height * 2)
            textBands.RemoveAt(2);
        if (textBands.Count != 2 || textBands[0].Top >= nameRoi.Bottom
            || textBands[1].Top <= textBands[0].Bottom) return [];
        var padding = Math.Max(1, nameRoi.Height / 8);
        var split = (textBands[0].Bottom + textBands[1].Top) / 2;
        return
        [
            CvRect.FromLTRB(title.Left, Math.Max(title.Top, textBands[0].Top - padding), title.Right,
                Math.Min(split, textBands[0].Bottom + padding)),
            CvRect.FromLTRB(title.Left, Math.Max(split, textBands[1].Top - padding), title.Right,
                Math.Min(title.Bottom, textBands[1].Bottom + padding)),
        ];
    }

    internal static WrappedEnglishDiscTitle? RecoverWrappedDiscTitle(
        IOcrRecognizer recognizer, Bitmap image, IReadOnlyList<CvRect> rois, OcrResult original,
        DiscNameMatcher names, CancellationToken token)
    {
        if (recognizer is not PpOcrV6ProcessRecognizer || !NeedsWrappedEnglishDiscTitle(original, names)) return null;
        var bands = FindWrappedDiscTitleBands(image, rois[0], rois[1]);
        if (bands.Count != 2) return null;
        token.ThrowIfCancellationRequested();
        var result = TryResolveWrappedEnglishDiscTitle(original, names, recognizer.Recognize(image, bands));
        if (result is not null) return result;

        // A wrapped English title can place the closing [slot] just beyond
        // the single-line field. Keep the line detector out of the cover art,
        // then retry both lines with one extra line-height of right margin.
        var right = Math.Min(image.Width, rois[0].Right + rois[0].Height);
        if (right <= rois[0].Right) return null;
        var wider = new[] { bands[0], CvRect.FromLTRB(bands[1].Left, bands[1].Top, right, bands[1].Bottom) };
        token.ThrowIfCancellationRequested();
        var wideLines = recognizer.Recognize(image, wider);
        var recovered = TryResolveWrappedEnglishDiscTitle(original, names, wideLines);
        if (recovered is not null || wideLines.Count != 2) return recovered;

        // Downsampling the second line's outline can leave a false punctuation
        // mark at the foot of line one. Read a tighter first line from the
        // very same frame. Never delete punctuation or infer a missing slot.
        var inset = Math.Max(1, rois[0].Height / 16);
        var first = bands[0];
        if (first.Height <= inset * 2) return null;
        first.Height -= inset;
        token.ThrowIfCancellationRequested();
        var tighter = recognizer.Recognize(image, [first]);
        return tighter.Count == 1 ? TryResolveWrappedEnglishDiscTitle(original, names, [tighter[0], wideLines[1]]) : null;
    }

    internal static OcrResult[] WithDiscTitle(IReadOnlyList<OcrResult> ocr, OcrResult title)
    {
        var copy = ocr.ToArray();
        copy[0] = title;
        return copy;
    }

    private static void KeepRawDiscTitle(DriveDiscExport? export, IReadOnlyList<OcrResult> rawOcr, WrappedEnglishDiscTitle? recovery)
    {
        if (export is not null && recovery is not null)
            export.RawOcr = string.Join(" | ", rawOcr.Select(row => row.Text));
    }

    private static string BuildOcrDetail(DiscCapture capture, IReadOnlyList<OcrResult> ocr)
    {
        var lines = new List<string>
        {
            $"Index: {capture.Index}",
            $"Rarity: {capture.Rarity}",
            $"Rois: {capture.Rois.Length}",
            $"OcrResults: {ocr.Count}",
            "OCR:",
        };
        lines.AddRange(ocr.Select((item, index) => $"{index:D2}: {item.Score:P1} {item.Text}"));
        return string.Join(Environment.NewLine, lines);
    }


    private static string BuildErrorDetail(DiscCapture capture, IReadOnlyList<OcrResult> ocr, Exception ex)
    {
        var lines = new List<string>
        {
            BuildOcrDetail(capture, ocr),
            "Exception:",
            ex.ToString()
        };
        return string.Join(Environment.NewLine, lines);
    }

    private static string BuildExportDetail(DriveDiscExport export)
    {
        return JsonSerializer.Serialize(export, JsonDefaults.Write);
    }

    private static string BuildBatchErrorDetail(DiscCapture capture, Exception ex)
    {
        return string.Join(Environment.NewLine, [
            $"Index: {capture.Index}",
            $"Rarity: {capture.Rarity}",
            $"Rois: {capture.Rois.Length}",
            "Batch OCR exception:",
            ex.ToString()
        ]);
    }

    private static async Task WaitUntilAsync(
        Func<bool> condition,
        TimeSpan timeout,
        TimeSpan interval,
        int confirm,
        CancellationToken token)
    {
        var start = DateTime.UtcNow;
        var count = 0;
        while (DateTime.UtcNow - start < timeout)
        {
            token.ThrowIfCancellationRequested();
            await Task.Delay(interval, token);
            if (condition())
            {
                count++;
                if (count >= confirm)
                {
                    return;
                }
            }
            else
            {
                count = 0;
            }
        }

        throw new TimeoutException("等待界面加载超时。");
    }

    private static int CurrentOcrBacklog(Counters counters)
    {
        return Math.Max(
            0,
            Volatile.Read(ref counters.Queued)
            - Volatile.Read(ref counters.Completed)
            - Volatile.Read(ref counters.Failed));
    }


    private static void Report(IProgress<ScanProgress> progress, Counters counters, string message, DriveDiscExport? item = null, Bitmap? debugImage = null)
    {
        progress.Report(new ScanProgress
        {
            Message = string.IsNullOrWhiteSpace(message) ? "" : $"[{DateTime.Now:HH:mm:ss}] {message}",
            Item = item,
            DebugImage = debugImage,
            Visited = counters.Visited,
            Queued = counters.Queued,
            Completed = counters.Completed,
            Failed = counters.Failed
        });
    }


    private sealed record ScanRuntimeState(
        bool QuickPanelAcceptEnabled,
        bool AdaptiveTimingActive,
        AdaptiveTimingState? AdaptiveTiming,
        AdaptiveOcrThrottle? OcrThrottle,
        PanelStabilitySelector PanelStability,
        PanelProbeHealth PanelProbeHealth,
        ProfileHealthGate ProfileHealth,
        PanelAcceptMode PanelAcceptMode,
        PostScrollPanelAcceptMode PostScrollPanelAcceptMode,
        PanelFloorMode PanelFloorMode,
        int PanelMinAcceptFloorMs,
        int SameRowPanelMinAcceptFloorMs,
        int PostScrollPanelMinAcceptFloorMs,
        int EffectiveScrollTickDelayMs)
    {
        public string VisualProfileId { get; set; } = "";
    }


    private sealed class Counters
    {
        public int Visited;
        public readonly ScanTraversalEvidence Traversal = new();
        public int Queued;
        public int Completed;
        public int Failed;
        public int StopAfterIndex;
        public string? StopReason;
    }

}
