using System.Drawing;
using ZZZScannerNext.Cleaning;
using ZZZScannerNext.Ocr;

namespace ZZZScannerNext.Scanning;

public sealed partial class ScanController
{
    // A damaged leading digit can stick to a short label when the entire line
    // is read at once. Require both halves from the original pixels to agree
    // with the visible prefix/suffix. The normal cleaner still checks the level.
    internal static IReadOnlyList<OcrResult>? RereadEnglishFixedMain(
        DriveDiscParseDiagnostic issue, IReadOnlyList<OcrResult> fields,
        Rectangle row, Func<IReadOnlyList<Rectangle>, IReadOnlyList<OcrResult>> read)
    {
        if (issue is not { Code: "stat_domain_ambiguous", FieldKind: "main", Slot: >= 1 and <= 3 }
            || fields.Count != 12 || row.Width < 2) return null;
        var expected = issue.Slot switch { 1 => "HP", 2 => "ATK", _ => "DEF" };
        string label = fields[2].Text, suffix = fields[3].Text;
        if (label.Length != expected.Length + 1 || !label.StartsWith(expected, StringComparison.OrdinalIgnoreCase)
            || !char.IsAsciiLetter(label[^1]) || suffix.Length is < 1 or > 3 || !suffix.All(char.IsAsciiDigit))
            return null;

        var middle = row.Left + row.Width / 2;
        var pair = read([Rectangle.FromLTRB(row.Left, row.Top, middle, row.Bottom),
                         Rectangle.FromLTRB(middle, row.Top, row.Right, row.Bottom)]);
        if (pair.Count != 2 || pair.Any(r => r.Score < 0.90f)
            || !expected.Equals(pair[0].Text, StringComparison.OrdinalIgnoreCase)
            || pair[1].Text.Length != suffix.Length + 1 || !pair[1].Text.All(char.IsAsciiDigit)
            || !pair[1].Text.EndsWith(suffix, StringComparison.Ordinal)) return null;
        var result = fields.ToArray();
        result[2] = pair[0];
        result[3] = pair[1];
        return result;
    }
}
