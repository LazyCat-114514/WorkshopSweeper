using System.Text;
using WorkshopSweeper.Core.Models;
using WorkshopSweeper.Core.Services;

namespace WorkshopSweeper.Tests;

internal static class Program
{
    private static int _passed;
    private static readonly List<string> Failures = new();

    public static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        if (args.Contains("--real", StringComparer.OrdinalIgnoreCase))
        {
            DumpRealScan();
            return 0;
        }

        Run("VDF: nested values, escapes, comments and unquoted atoms", TestVdfParsing);
        Run("VDF: malformed input is rejected", TestVdfErrors);
        Run("Size formatter", TestSizeFormatter);
        Run("Steam path normalization", TestRootNormalization);
        Run("Steam discovery: invalid custom root is surfaced, not silently replaced", TestInvalidCustomRoot);
        Run("Content path safety validation", TestPathValidation);
        Run("Fixture scan: full detection semantics", TestFixtureScan);

        Console.WriteLine();
        Console.WriteLine($"Passed: {_passed}, Failed: {Failures.Count}");
        if (Failures.Count > 0)
        {
            Console.WriteLine("FAILURES:");
            foreach (var failure in Failures)
                Console.WriteLine("  - " + failure);
            return 1;
        }

        Console.WriteLine("All core tests passed.");
        return 0;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine($"PASS  {name}");
        }
        catch (Exception ex)
        {
            Failures.Add($"{name}: {ex.Message}");
            Console.WriteLine($"FAIL  {name}");
            Console.WriteLine("      " + ex.Message.Replace("\n", "\n      "));
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }

    private static void AssertEqual<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{what}: expected <{expected}>, got <{actual}>");
    }

    private static void TestVdfParsing()
    {
        const string text = """
            // A comment before the root
            "root"
            {
                "plain"    "value"
                "path"     "D:\\SteamLibrary\\steamapps"
                "quote"    "say \"hi\""
                "nested"
                {
                    "0" { "publishedfileid" "111" }
                    "1" { "publishedfileid" "222" }
                }
                "unquoted" atom
                /* block comment */
            }
            """;

        var root = VdfParser.Parse(text);
        var value = VdfParser.GetObject(root, "root")!;
        AssertEqual("value", VdfParser.GetString(value, "plain"), "plain value");
        AssertEqual(@"D:\SteamLibrary\steamapps", VdfParser.GetString(value, "path"), "escaped backslashes");
        AssertEqual("say \"hi\"", VdfParser.GetString(value, "quote"), "escaped quote");
        AssertEqual("atom", VdfParser.GetString(value, "unquoted"), "unquoted atom");
        var nested = VdfParser.GetObject(value, "nested")!;
        AssertEqual("222", VdfParser.GetString(VdfParser.GetObject(nested, "1")!, "publishedfileid"), "nested entry");
    }

    private static void TestVdfErrors()
    {
        foreach (var bad in new[]
                 {
                     "\"root\" { \"a\" \"b\" ",
                     "\"root\" { \"a\" }",
                     "\"root\" { \"a\" \"unterminated }",
                     "}"
                 })
        {
            var threw = false;
            try { VdfParser.Parse(bad); }
            catch (VdfParseException) { threw = true; }
            Assert(threw, $"Should reject malformed VDF: {bad}");
        }
    }

    private static void TestSizeFormatter()
    {
        AssertEqual("0 B", SizeFormatter.FormatBytes(0), "zero");
        AssertEqual("1023 B", SizeFormatter.FormatBytes(1023), "bytes");
        AssertEqual("1.5 KB", SizeFormatter.FormatBytes(1536), "small KB");
        AssertEqual("10 KB", SizeFormatter.FormatBytes(10 * 1024), "ten KB");
        AssertEqual("5 MB", SizeFormatter.FormatBytes(5L * 1024 * 1024), "five MB");
        AssertEqual("58.73 MB", SizeFormatter.FormatBytes((long)(58.73 * 1024 * 1024)), "fractional MB");
        AssertEqual("700.2 MB", SizeFormatter.FormatBytes((long)(700.17 * 1024 * 1024)), "large MB");
        AssertEqual("2.24 GB", SizeFormatter.FormatBytes(2291L * 1024 * 1024), "GB");
        AssertEqual("1,024", SizeFormatter.FormatCount(1024), "count formatting");
        AssertEqual("0 B", SizeFormatter.FormatBytes(-1), "negative clamps to zero");
    }

    private static void TestRootNormalization()
    {
        var root = Path.Combine(TestWorkspace.Base, "normalize-root");
        Directory.CreateDirectory(Path.Combine(root, "steamapps", "workshop", "content"));
        try
        {
            AssertEqual(root, SteamDiscovery.NormalizeCandidateRoot(root), "root itself");
            AssertEqual(root, SteamDiscovery.NormalizeCandidateRoot(Path.Combine(root, "steamapps")), "steamapps path");
            AssertEqual(root, SteamDiscovery.NormalizeCandidateRoot(Path.Combine(root, "steamapps", "workshop")), "workshop path");
            AssertEqual(root, SteamDiscovery.NormalizeCandidateRoot(Path.Combine(root, "steamapps", "workshop", "content")), "content path");
            AssertEqual(root, SteamDiscovery.NormalizeCandidateRoot('"' + root + '"'), "quoted path");
            Assert(SteamDiscovery.NormalizeCandidateRoot(Path.Combine(root, "missing")) == null, "nonexistent folder rejected");
            Assert(SteamDiscovery.NormalizeCandidateRoot(Path.GetTempPath()) == null, "folder without steamapps rejected");
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static void TestPathValidation()
    {
        var root = Path.Combine(TestWorkspace.Base, "path-validation");
        var contentRoot = Path.Combine(root, "steamapps", "workshop", "content", "100");
        var mod = Path.Combine(contentRoot, "444");
        Directory.CreateDirectory(mod);
        try
        {
            var ok = ContentPathValidator.Validate(mod, contentRoot, "100", "444");
            Assert(ok.IsSafe, "normal workshop folder must validate: " + ok.Error);

            var wrongApp = ContentPathValidator.Validate(mod, contentRoot, "999", "444");
            Assert(!wrongApp.IsSafe && !wrongApp.IsMissing, "wrong app id must be rejected");

            var wrongRoot = ContentPathValidator.Validate(mod, Path.Combine(root, "elsewhere"), "100", "444");
            Assert(!wrongRoot.IsSafe, "unexpected content root must be rejected");

            var traversal = ContentPathValidator.Validate(Path.Combine(mod, "..", "555"), contentRoot, "100", "555");
            Assert(!traversal.IsSafe && traversal.IsMissing, "missing target is reported separately");

            var overreach = ContentPathValidator.Validate(contentRoot, contentRoot, "100", "100");
            Assert(!overreach.IsSafe && !overreach.IsMissing, "content root itself must be rejected");

            var nonNumeric = Path.Combine(contentRoot, "not-a-mod");
            Directory.CreateDirectory(nonNumeric);
            var rejected = ContentPathValidator.Validate(nonNumeric, contentRoot, "100", "not-a-mod");
            Assert(!rejected.IsSafe, "non-numeric mod id must be rejected");
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static void TestInvalidCustomRoot()
    {
        var missing = Path.Combine(TestWorkspace.Base, "no-such-steam-root-" + Guid.NewGuid().ToString("N"));
        var env = SteamDiscovery.Discover(missing);
        Assert(!env.FoundSteam, "invalid custom root should not be treated as a Steam installation");
        Assert(env.IsCustomRoot, "user-selected root should stay marked as custom");
        AssertEqual(missing, env.CustomRoot, "custom root should be reported for display");
        AssertEqual(0, env.Libraries.Count, "no libraries should be scanned");
        AssertEqual(0, env.UserDataRoots.Count, "no userdata should be scanned");
        Assert(env.Warnings.Count > 0, "a warning should explain the invalid root");

        var result = new SteamScanner().Scan(env);
        AssertEqual(0, result.Items.Count, "invalid custom root produces no leftovers");
        AssertEqual(0, result.LibrariesScanned, "libraries scanned is zero");
    }

    private static void TestFixtureScan()
    {
        var workspace = Path.Combine(TestWorkspace.Base, "fixture-scan");
        TryDelete(workspace);
        var main = Path.Combine(workspace, "steam-main");
        var lib2 = Path.Combine(workspace, "steam-library-2");
        Directory.CreateDirectory(main);
        Directory.CreateDirectory(lib2);

        try
        {
            BuildFixture(main, lib2);
            var env = SteamDiscovery.Discover(main);
            Assert(env.FoundSteam, "fixture should be found");
            Assert(env.IsCustomRoot, "fixture should use custom root");
            AssertEqual(2, env.Libraries.Count, "two libraries should be discovered");
            AssertEqual(main, env.PrimaryRoot, "primary root");
            Assert(env.Libraries.Contains(main) && env.Libraries.Contains(lib2), "libraries should include both roots");
            Assert(env.UserDataRoots.Count == 1 && env.UserDataRoots[0] == main, "userdata should come from main root");

            var result = new SteamScanner().Scan(env);

            var ids = result.Items.Select(i => i.ModId).ToHashSet();
            var expectedIds = new HashSet<string> { "444", "555", "888", "999", "1300", "1301" };
            Assert(ids.SetEquals(expectedIds), "flagged ids: " + string.Join(",", ids.OrderBy(x => x)));

            var descriptorBytes = new FileInfo(Path.Combine(main, "steamapps", "workshop", "content", "100", "444", "descriptor.mod")).Length;
            var projectBytes = new FileInfo(Path.Combine(main, "steamapps", "workshop", "content", "100", "555", "project.json")).Length;
            var expectedTotalBytes = 4096L + 2000L + descriptorBytes + projectBytes + 50L + 80L;

            AssertEqual(6, result.Items.Count, "item count");
            AssertEqual(expectedTotalBytes, result.TotalBytes, "total bytes");
            AssertEqual(2, result.LibrariesScanned, "libraries scanned");
            AssertEqual(8, result.AppsScanned, "apps scanned");
            AssertEqual(8, result.ContentAppsCount, "content apps");
            AssertEqual(17, result.ContentFoldersChecked, "numeric folders checked");
            AssertEqual(5, result.SubscriptionCachesRead, "subscription caches read");
            AssertEqual(3, result.ManifestsRead, "manifests read");
            AssertEqual(1, result.FallbackAppsCount, "apps using manifest fallback");
            AssertEqual(1, result.IgnoredSystemApps, "ignored system apps");
            AssertEqual(4, result.Warnings.Count, "warning count: " + string.Join(" | ", result.Warnings));
            Assert(result.HasWorkshopContent, "has workshop content");
            Assert(result.HasWarnings, "has warnings");

            // The largest item is the manifest-fallback orphan from the second library.
            AssertEqual("888", result.Items[0].ModId, "sorted by size: first");
            AssertEqual("Second Game", result.Items[0].GameName, "fallback app name");
            AssertEqual("工坊项目 888", result.Items[0].DisplayTitle, "fallback title");
            Assert(!result.Items[0].HasLocalTitle, "no local title");
            AssertEqual(4096L, result.Items[0].SizeBytes, "888 bytes");
            AssertEqual(2, result.Items[0].FileCount, "888 file count");
            AssertEqual(Path.Combine(lib2, "steamapps", "workshop", "content", "200"), result.Items[0].ContentRootPath, "888 content root");
            AssertEqual(lib2, result.Items[0].LibraryPath, "888 library path");

            var item444 = result.Items.Single(i => i.ModId == "444");
            AssertEqual("Test Game", item444.GameName, "appmanifest name");
            AssertEqual("Cleanup Candidate", item444.LocalTitle, "descriptor.mod title");
            AssertEqual("Cleanup Candidate", item444.DisplayTitle, "display title");
            AssertEqual(2000L + descriptorBytes, item444.SizeBytes, "444 bytes");
            AssertEqual(3, item444.FileCount, "444 file count");
            AssertEqual(main, item444.LibraryPath, "444 library path");

            var item555 = result.Items.Single(i => i.ModId == "555");
            AssertEqual("Empty Project", item555.LocalTitle, "project.json title");
            AssertEqual(projectBytes, item555.SizeBytes, "project.json bytes");
            AssertEqual(1, item555.FileCount, "project.json file count");

            var item1301 = result.Items.Single(i => i.ModId == "1301");
            AssertEqual(0L, item1301.SizeBytes, "empty size");
            AssertEqual(0, item1301.FileCount, "empty file count");
            AssertEqual("工坊项目 1301", item1301.DisplayTitle, "empty fallback title");

            var item999 = result.Items.Single(i => i.ModId == "999");
            AssertEqual("Empty Subs Game", item999.GameName, "empty cache app still scanned");
            AssertEqual(50L, item999.SizeBytes, "999 bytes");

            var item1300 = result.Items.Single(i => i.ModId == "1300");
            AssertEqual("Two Accounts", item1300.GameName, "multi-account app name");
            AssertEqual(80L, item1300.SizeBytes, "1300 bytes");

            // Subscription cache entries, manifest-only entries and stale manifest entries are all protected.
            foreach (var protectedId in new[] { "111", "222", "333", "666", "777", "1100", "1200", "1234", "1001", "1002", "1003", "1004" })
                Assert(!ids.Contains(protectedId), $"id {protectedId} must not be flagged");

            var warningText = string.Join("\n", result.Warnings);
            Assert(warningText.Contains("Corrupt Cache Game"), "corrupt cache warning names app");
            Assert(warningText.Contains("Corrupt Manifest Game"), "corrupt manifest warning names app");
            Assert(warningText.Contains("Cache With Corrupt ACF"), "corrupt ACF warning names app");
            Assert(warningText.Contains("No Metadata Game"), "missing metadata warning names app");

            // A second scan is deterministic and read-only.
            var result2 = new SteamScanner().Scan(env);
            Assert(ids.SetEquals(result2.Items.Select(i => i.ModId)), "second scan deterministic");
            Assert(Directory.Exists(Path.Combine(main, "steamapps", "workshop", "content", "100", "444")), "scan must not modify files");
        }
        finally
        {
            TryDelete(workspace);
        }
    }

    private static void BuildFixture(string main, string lib2)
    {
        void Write(string relativePath, string content)
        {
            var full = Path.Combine(main, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content, new UTF8Encoding(false));
        }

        void WriteLib2(string relativePath, string content)
        {
            var full = Path.Combine(lib2, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content, new UTF8Encoding(false));
        }

        string Esc(string path) => path.Replace("\\", "\\\\");

        // libraryfolders.vdf in the main installation points at both libraries.
        Write("steamapps/libraryfolders.vdf", $$"""
            "libraryfolders"
            {
                "0"
                {
                    "path" "{{Esc(main)}}"
                    "label" ""
                    "apps" { "100" "1" }
                }
                "1"
                {
                    "path" "{{Esc(lib2)}}"
                    "label" ""
                    "apps" { "200" "1" }
                }
            }
            """);

        // Application names from appmanifest files.
        Write("steamapps/appmanifest_100.acf", """
            "AppState"
            {
                "appid" "100"
                "name" "Test Game"
            }
            """);
        WriteLib2("steamapps/appmanifest_200.acf", """
            "AppState"
            {
                "appid" "200"
                "name" "Second Game"
            }
            """);
        WriteLib2("steamapps/appmanifest_300.acf", """
            "AppState"
            {
                "appid" "300"
                "name" "Empty Subs Game"
            }
            """);
        Write("steamapps/appmanifest_900.acf", """
            "AppState"
            {
                "appid" "900"
                "name" "Two Accounts"
            }
            """);
        Write("steamapps/appmanifest_400.acf", """
            "AppState"
            {
                "appid" "400"
                "name" "Corrupt Cache Game"
            }
            """);
        Write("steamapps/appmanifest_500.acf", """
            "AppState"
            {
                "appid" "500"
                "name" "Corrupt Manifest Game"
            }
            """);
        Write("steamapps/appmanifest_600.acf", """
            "AppState"
            {
                "appid" "600"
                "name" "Cache With Corrupt ACF"
            }
            """);
        Write("steamapps/appmanifest_700.acf", """
            "AppState"
            {
                "appid" "700"
                "name" "No Metadata Game"
            }
            """);

        // Subscription caches: two accounts for app 900; one cache for 100 and an empty one for 300.
        Write("userdata/123/ugc/100_subscriptions.vdf", """
            "subscribedfiles"
            {
                "appid" "100"
                "time_last_updated" "1780000000"
                "0" { "publishedfileid" "111" "time_subscribed" "1700000000" "disabled_locally" "0" }
                "1" { "publishedfileid" "222" "time_subscribed" "1700000001" "disabled_locally" "1" }
            }
            """);
        Write("userdata/123/ugc/300_subscriptions.vdf", """
            "subscribedfiles"
            {
                "appid" "300"
                "time_last_updated" "1780000000"
            }
            """);
        Write("userdata/123/ugc/900_subscriptions.vdf", """
            "subscribedfiles"
            {
                "appid" "900"
                "0" { "publishedfileid" "1100" }
            }
            """);
        Write("userdata/456/ugc/900_subscriptions.vdf", """
            "subscribedfiles"
            {
                "appid" "900"
                "0" { "publishedfileid" "1200" }
            }
            """);
        Write("userdata/123/ugc/400_subscriptions.vdf", "\"subscribedfiles\" { \"0\" { \"publishedfileid\" ");
        Write("userdata/123/ugc/600_subscriptions.vdf", """
            "subscribedfiles"
            {
                "0" { "publishedfileid" "1003" }
            }
            """);

        // App 100: cache protects 111/222, manifest protects 111/333/666. Only 444 and 555 are leftovers.
        Write("steamapps/workshop/appworkshop_100.acf", """
            "AppWorkshop"
            {
                "appid" "100"
                "SizeOnDisk" "1234"
                "WorkshopItemsInstalled"
                {
                    "111" { "size" "10" "timeupdated" "1700000000" "manifest" "1" }
                    "333" { "size" "10" "timeupdated" "1700000000" "manifest" "1" }
                    "666" { "size" "10" "timeupdated" "1700000000" "manifest" "1" }
                }
                "WorkshopItemDetails"
                {
                    "333" { "manifest" "1" "subscribedby" "123" }
                    "666" { "manifest" "1" "subscribedby" "123" }
                }
            }
            """);
        Write("steamapps/workshop/appworkshop_400.acf", """
            "AppWorkshop" { "appid" "400" "WorkshopItemsInstalled" { } }
            """);
        Write("steamapps/workshop/appworkshop_500.acf", "\"AppWorkshop\" { \"appid\" \"500\" ");
        Write("steamapps/workshop/appworkshop_600.acf", "\"AppWorkshop\" { \"appid\" \"600\" ");

        var c100 = Path.Combine(main, "steamapps", "workshop", "content", "100");
        foreach (var id in new[] { "111", "222", "333", "444", "555", "666" })
            Directory.CreateDirectory(Path.Combine(c100, id));
        Directory.CreateDirectory(Path.Combine(c100, "not-an-id"));

        File.WriteAllBytes(Path.Combine(c100, "444", "data.bin"), new byte[1500]);
        Directory.CreateDirectory(Path.Combine(c100, "444", "nested"));
        File.WriteAllBytes(Path.Combine(c100, "444", "nested", "more.bin"), new byte[500]);
        Write("steamapps/workshop/content/100/444/descriptor.mod", "version=\"1.0\"\nname=\"Cleanup Candidate\"\n");
        Write("steamapps/workshop/content/100/555/project.json", "{\"title\": \"Empty Project\", \"type\": \"scene\"}");
        Write("steamapps/workshop/content/100/666/data.bin", "protected by manifest only");

        // App 200 exists only in the second library; no subscription cache -> manifest fallback.
        WriteLib2("steamapps/workshop/appworkshop_200.acf", """
            "AppWorkshop"
            {
                "appid" "200"
                "WorkshopItemsInstalled"
                {
                    "777" { "size" "10" "timeupdated" "1700000000" "manifest" "1" }
                }
                "WorkshopItemDetails" { }
            }
            """);
        var c200 = Path.Combine(lib2, "steamapps", "workshop", "content", "200");
        Directory.CreateDirectory(Path.Combine(c200, "777"));
        Directory.CreateDirectory(Path.Combine(c200, "888"));
        File.WriteAllBytes(Path.Combine(c200, "888", "big.bin"), new byte[4000]);
        Directory.CreateDirectory(Path.Combine(c200, "888", "more"));
        File.WriteAllBytes(Path.Combine(c200, "888", "more", "bytes.bin"), new byte[96]);

        // App 300 has an explicitly empty subscription cache and no ACF.
        var c300 = Path.Combine(lib2, "steamapps", "workshop", "content", "300");
        Directory.CreateDirectory(Path.Combine(c300, "999"));
        File.WriteAllBytes(Path.Combine(c300, "999", "file.bin"), new byte[50]);

        // App 400: corrupt cache -> skipped. App 500: corrupt manifest, no cache -> skipped.
        Directory.CreateDirectory(Path.Combine(main, "steamapps", "workshop", "content", "400", "1001"));
        Directory.CreateDirectory(Path.Combine(main, "steamapps", "workshop", "content", "500", "1002"));

        // App 600: corrupt manifest + valid cache -> skipped conservatively.
        Directory.CreateDirectory(Path.Combine(main, "steamapps", "workshop", "content", "600", "1003"));

        // App 700: content exists but no cache and no manifest -> skipped with warning.
        Directory.CreateDirectory(Path.Combine(main, "steamapps", "workshop", "content", "700", "1004"));

        // App 900: subscriptions spread over two accounts; 1300 is not subscribed anywhere.
        var c900 = Path.Combine(main, "steamapps", "workshop", "content", "900");
        Directory.CreateDirectory(Path.Combine(c900, "1100"));
        Directory.CreateDirectory(Path.Combine(c900, "1200"));
        Directory.CreateDirectory(Path.Combine(c900, "1300"));
        File.WriteAllBytes(Path.Combine(c900, "1300", "orphan.bin"), new byte[80]);
        Directory.CreateDirectory(Path.Combine(c900, "1301"));

        // System app (Steam Input Configs): must be ignored even when a folder has no subscription.
        Directory.CreateDirectory(Path.Combine(main, "steamapps", "workshop", "content", "241100", "1234"));
    }

    private static void DumpRealScan()
    {
        var env = SteamDiscovery.Discover();
        Console.WriteLine("FoundSteam=" + env.FoundSteam);
        Console.WriteLine("PrimaryRoot=" + env.PrimaryRoot);
        Console.WriteLine("Libraries:");
        foreach (var library in env.Libraries)
            Console.WriteLine("  " + library);
        Console.WriteLine("UserDataRoots: " + string.Join(" | ", env.UserDataRoots));
        Console.WriteLine("DiscoveryWarnings: " + string.Join(" | ", env.Warnings));

        var result = new SteamScanner().Scan(env);
        Console.WriteLine($"Counts: libs={result.LibrariesScanned} apps={result.AppsScanned} contentApps={result.ContentAppsCount} folders={result.ContentFoldersChecked} caches={result.SubscriptionCachesRead} manifests={result.ManifestsRead} fallback={result.FallbackAppsCount} ignored={result.IgnoredSystemApps} warnings={result.Warnings.Count} duration={result.Duration.TotalMilliseconds:0}ms");
        Console.WriteLine("Warnings: " + string.Join(" | ", result.Warnings));
        foreach (var item in result.Items)
        {
            Console.WriteLine($"{item.GameName}\t{item.ModId}\t{item.DisplayTitle}\t{SizeFormatter.FormatBytes(item.SizeBytes)}\t{item.FolderPath}");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Best-effort cleanup for test fixtures.
        }
    }
}

internal static class TestWorkspace
{
    public static string Base { get; } = CreateBase();

    private static string CreateBase()
    {
        var fromEnv = Environment.GetEnvironmentVariable("WORKSHOP_SWEEPER_TEST_DIR");
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(fromEnv))
            candidates.Add(fromEnv);
        candidates.Add(Path.Combine(Path.GetTempPath(), "WorkshopSweeperTests"));
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "test-temp"));

        foreach (var candidate in candidates)
        {
            try
            {
                Directory.CreateDirectory(candidate);
                return Path.GetFullPath(candidate);
            }
            catch
            {
                // Try the next writable location.
            }
        }

        throw new InvalidOperationException("No writable directory available for test fixtures.");
    }
}
