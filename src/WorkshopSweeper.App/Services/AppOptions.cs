namespace WorkshopSweeper.App.Services;

public sealed class AppOptions
{
    public string? SteamRoot { get; private set; }
    public string? DataDirectory { get; private set; }

    public static AppOptions Parse(string[] args)
    {
        var options = new AppOptions();
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.Equals("--steam-root", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                options.SteamRoot = args[++i];
            }
            else if (arg.StartsWith("--steam-root=", StringComparison.OrdinalIgnoreCase))
            {
                options.SteamRoot = arg["--steam-root=".Length..];
            }
            else if (arg.Equals("--data-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                options.DataDirectory = args[++i];
            }
            else if (arg.StartsWith("--data-dir=", StringComparison.OrdinalIgnoreCase))
            {
                options.DataDirectory = arg["--data-dir=".Length..];
            }
        }

        return options;
    }
}
