using System.Text.Json;

namespace ZZZScannerHelper;

internal static class DirectForkTaskOutput
{
    internal static string DirectoryFor(string outputRoot) => Path.Combine(outputRoot, "run");

    internal static string? FileFor(string outputRoot, string name)
    {
        var directory = DirectoryFor(outputRoot);
        if (!Directory.Exists(directory)) return null;
        if ((File.GetAttributes(outputRoot) & FileAttributes.ReparsePoint) != 0
            || (File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("direct_fork_output_reparse");
        var path = Path.Combine(directory, name);
        if (!File.Exists(path)) return null;
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("direct_fork_output_reparse");
        return path;
    }

    internal static bool MatchesTerminal(string outputRoot, JsonElement terminal)
    {
        if (!terminal.TryGetProperty("OutputDirectory", out var directory)
            || directory.ValueKind != JsonValueKind.String) return false;
        var value = directory.GetString();
        return !string.IsNullOrWhiteSpace(value) && Path.IsPathFullyQualified(value)
            && Path.GetFullPath(value).Equals(Path.GetFullPath(DirectoryFor(outputRoot)), StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsCancellation(JsonElement terminal) =>
        (terminal.TryGetProperty("Status", out var status) && status.ValueKind == JsonValueKind.String &&
            status.GetString() is "canceled" or "cancelled") ||
        (terminal.TryGetProperty("ErrorCode", out var code) && code.ValueKind == JsonValueKind.String &&
            code.GetString() == "scan_escape");

    internal static bool IsEscapeStop(JsonElement terminal) =>
        terminal.TryGetProperty("Success", out var success) && success.ValueKind == JsonValueKind.False &&
        terminal.TryGetProperty("Status", out var status) && status.ValueKind == JsonValueKind.String && status.GetString() == "canceled" &&
        terminal.TryGetProperty("ErrorCode", out var code) && code.ValueKind == JsonValueKind.String && code.GetString() == "scan_escape" &&
        terminal.TryGetProperty("ExportFile", out var export) && export.ValueKind == JsonValueKind.String && export.GetString() == "" &&
        terminal.TryGetProperty("Items", out var items) && items.TryGetBoundedInteger(0, out _) &&
        terminal.TryGetProperty("Completed", out var completed) && completed.TryGetBoundedInteger(100000, out _) &&
        terminal.TryGetProperty("Failed", out var failed) && failed.TryGetBoundedInteger(100000, out _);
}
