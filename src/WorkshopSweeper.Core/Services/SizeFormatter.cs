using System.Globalization;

namespace WorkshopSweeper.Core.Services;

public static class SizeFormatter
{
    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0)
            return "0 B";

        if (bytes < 1024)
            return string.Create(CultureInfo.InvariantCulture, $"{bytes} B");

        var kb = bytes / 1024d;
        if (kb < 1024)
            return kb < 10
                ? string.Create(CultureInfo.InvariantCulture, $"{kb:0.#} KB")
                : string.Create(CultureInfo.InvariantCulture, $"{kb:0} KB");

        var mb = kb / 1024d;
        if (mb < 1024)
            return mb < 100
                ? string.Create(CultureInfo.InvariantCulture, $"{mb:0.##} MB")
                : string.Create(CultureInfo.InvariantCulture, $"{mb:0.#} MB");

        var gb = mb / 1024d;
        return gb < 100
            ? string.Create(CultureInfo.InvariantCulture, $"{gb:0.##} GB")
            : string.Create(CultureInfo.InvariantCulture, $"{gb:0.#} GB");
    }

    public static string FormatCount(long count)
        => count.ToString("N0", CultureInfo.InvariantCulture);
}
