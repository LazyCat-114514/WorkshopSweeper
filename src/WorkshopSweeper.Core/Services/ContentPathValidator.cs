namespace WorkshopSweeper.Core.Services;

public readonly record struct PathSafetyResult(bool IsSafe, bool IsMissing, string Error)
{
    public static PathSafetyResult Safe => new(true, false, string.Empty);
    public static PathSafetyResult Missing => new(false, true, string.Empty);
    public static PathSafetyResult Invalid(string error) => new(false, false, error);
}

/// <summary>
/// Last-line-of-defence validation before a folder is handed to the Recycle Bin. A folder must
/// be exactly <c>...\steamapps\workshop\content\&lt;appid&gt;\&lt;modid&gt;</c> and must not be a
/// symlink/junction.
/// </summary>
public static class ContentPathValidator
{
    public static PathSafetyResult Validate(
        string folderPath,
        string expectedContentRootPath,
        string expectedAppId,
        string expectedModId)
    {
        if (string.IsNullOrWhiteSpace(folderPath)
            || string.IsNullOrWhiteSpace(expectedContentRootPath)
            || string.IsNullOrWhiteSpace(expectedAppId)
            || string.IsNullOrWhiteSpace(expectedModId))
        {
            return PathSafetyResult.Invalid("路径信息不完整。");
        }

        if (!IsDigits(expectedAppId) || !IsDigits(expectedModId))
            return PathSafetyResult.Invalid("工坊 ID 不是纯数字。");

        string full;
        string contentRoot;
        try
        {
            full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderPath));
            contentRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(expectedContentRootPath));
        }
        catch
        {
            return PathSafetyResult.Invalid("路径格式无效。");
        }

        var parent = Path.GetDirectoryName(full);
        if (parent == null || !parent.Equals(contentRoot, StringComparison.OrdinalIgnoreCase))
            return PathSafetyResult.Invalid("目标不在预期的工坊内容目录中。");

        var parts = full.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 6
            || !parts[^5].Equals("steamapps", StringComparison.OrdinalIgnoreCase)
            || !parts[^4].Equals("workshop", StringComparison.OrdinalIgnoreCase)
            || !parts[^3].Equals("content", StringComparison.OrdinalIgnoreCase)
            || !parts[^2].Equals(expectedAppId, StringComparison.Ordinal)
            || !parts[^1].Equals(expectedModId, StringComparison.Ordinal))
        {
            return PathSafetyResult.Invalid("目标路径不符合 Steam 工坊目录结构。");
        }

        try
        {
            if (!Directory.Exists(full))
                return File.Exists(full) ? PathSafetyResult.Invalid("目标不是文件夹。") : PathSafetyResult.Missing;

            var attributes = File.GetAttributes(full);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                return PathSafetyResult.Invalid("目标是指向别处的链接，已出于安全考虑跳过。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return PathSafetyResult.Invalid($"无法检查目标目录：{ex.Message}");
        }

        return PathSafetyResult.Safe;
    }

    public static bool IsDigits(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return false;
        foreach (var c in value)
        {
            if (c < '0' || c > '9')
                return false;
        }
        return true;
    }
}
