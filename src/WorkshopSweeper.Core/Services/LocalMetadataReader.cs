using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WorkshopSweeper.Core.Services;

/// <summary>
/// Best-effort local title lookup. Workshop folders carry no universal metadata, so this
/// understands two common layouts: Paradox descriptor.mod and Wallpaper Engine project.json.
/// </summary>
public static class LocalMetadataReader
{
    private const int MaxTitleLength = 86;
    private static readonly Regex DescriptorName = new(
        "(?im)^\\s*name\\s*=\\s*\"((?:[^\"\\\\]|\\\\.)*)\"",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string? TryReadTitle(string folderPath)
    {
        var descriptorTitle = TryReadDescriptor(folderPath);
        if (!string.IsNullOrWhiteSpace(descriptorTitle))
            return descriptorTitle;

        return TryReadProject(folderPath);
    }

    private static string? TryReadDescriptor(string folderPath)
    {
        try
        {
            var path = Path.Combine(folderPath, "descriptor.mod");
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > 512 * 1024)
                return null;

            var text = ReadPrefix(path, 64 * 1024);
            var match = DescriptorName.Match(text);
            if (!match.Success)
                return null;

            return CleanTitle(Unescape(match.Groups[1].Value));
        }
        catch
        {
            return null;
        }
    }

    private static string? TryReadProject(string folderPath)
    {
        try
        {
            var path = Path.Combine(folderPath, "project.json");
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > 2 * 1024 * 1024)
                return null;

            var text = File.ReadAllText(path, Encoding.UTF8);
            using var document = JsonDocument.Parse(text, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            });

            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return null;

            if (document.RootElement.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String)
                return CleanTitle(title.GetString());
            if (document.RootElement.TryGetProperty("Title", out var titleUpper) && titleUpper.ValueKind == JsonValueKind.String)
                return CleanTitle(titleUpper.GetString());
        }
        catch
        {
            // Metadata is optional; malformed files simply produce a fallback title.
        }

        return null;
    }

    private static string ReadPrefix(string path, int maxChars)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[maxChars];
        var read = reader.ReadBlock(buffer, 0, buffer.Length);
        return new string(buffer, 0, read);
    }

    private static string Unescape(string value)
    {
        if (!value.Contains('\\'))
            return value;

        var sb = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c == '\\' && i + 1 < value.Length)
            {
                var next = value[++i];
                sb.Append(next switch { 'n' => '\n', 'r' => '\r', 't' => '\t', _ => next });
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    private static string? CleanTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
            return null;

        var sb = new StringBuilder(title.Length);
        var pendingSpace = false;
        foreach (var c in title.Trim())
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c))
            {
                pendingSpace = sb.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                sb.Append(' ');
                pendingSpace = false;
            }

            sb.Append(c);
        }

        var cleaned = sb.ToString().Trim();
        if (cleaned.Length == 0)
            return null;
        if (cleaned.Length > MaxTitleLength)
            cleaned = cleaned[..(MaxTitleLength - 1)].TrimEnd() + "…";
        return cleaned;
    }
}
