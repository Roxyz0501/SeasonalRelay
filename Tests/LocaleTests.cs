using System.Text.Json;
using System.Text.RegularExpressions;
using Dalamud.Game;
using Roxyz0501.Dalamud.CommonUi;
using SeasonalRelay;

internal static class LocaleTests
{
    private static readonly string[] Codes = ["ja", "en", "de", "fr", "ko", "zh-Hans", "zh-Hant"];
    private static readonly string[] Required =
    [
        "Settings", "Language", "LanguageHelp", "Support", "SupportHeading", "SupportBody",
        "Recipient", "SupportButton", "ConfigSaveStopped", "ConfigRecovered", "ConfigDamaged",
        "ConfigSaveFailed", "ConfigUnsupported", "Retry", "Command", "Relay", "Event", "Refresh",
        "NoSeason", "UnknownFestival", "AwaitFestival", "NoRoster", "Available", "Order", "All", "Clear", "Search", "Start", "Stop",
        "Hint", "NoPath", "QuestMinutes", "SkipLocked", "NotifyOnFinish", "Safety", "CancelHint",
        "ArPurpose", "QPurpose", "LsPurpose", "QNote", "Idle", "Waiting", "Switching", "Running",
        "Finished", "Partial", "Already", "Skipped", "Cancelled", "Login", "Multi", "Busy", "Missing",
        "Wrong", "Timeout", "SwitchError", "Unavailable", "Locked", "Rejected", "Interrupted",
        "DrawError", "Confirm", "SelectHint", "CommandToggle", "CommandStop",
    ];

    public static int Run()
    {
        var checks = 0;
        void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException("Locale test failed: " + name);
            checks++;
        }

        Check(Loc.Codes.SequenceEqual(Codes), "resource column order");
        Check(StandardPluginTabs.Languages.Select(x => x.Code).SequenceEqual(Codes), "selector order");
        string[] names = ["日本語", "English", "Deutsch", "Français", "한국어", "简体中文", "繁體中文"];
        Check(StandardPluginTabs.Languages.Select(x => x.SelfName).SequenceEqual(names), "language names");

        // Check the original JSON too, before duplicate properties are collapsed into a dictionary.
        using var stream = typeof(Loc).Assembly.GetManifestResourceStream("SeasonalRelay.Locales.json")!;
        using var json = JsonDocument.Parse(stream);
        Check(json.RootElement.EnumerateObject().Count() == Loc.Messages.Count, "unique keys");
        foreach (var key in Required)
            Check(Loc.Messages.ContainsKey(key), "missing " + key);
        foreach (var (key, row) in Loc.Messages)
        {
            Check(row.Length == Codes.Length, key + " language count");
            for (int i = 0; i < Codes.Length; i++)
            {
                var text = row[i];
                // Every current label is displayed verbatim. No format arguments are supplied.
                Check(!string.IsNullOrWhiteSpace(text) && !text.Contains('\uFFFD') &&
                    !Regex.IsMatch(text, @"[{}]|%[sdif]|\b(?:TODO|TBD)\b"), $"{key} [{Codes[i]}] content");
                Check(Loc.Get(Codes[i], key) == text, $"{key} [{Codes[i]}] lookup");
            }
            Check(Loc.Get(null, key) == row[1] && Loc.Get("xx", key) == row[1], key + " English fallback");
        }
        Check(Loc.Get("ja", "UnknownKey") == "UnknownKey", "unknown key fallback");

        (string? Raw, string? Code)[] aliases =
        [
            (" ja-JP ", "ja"), ("en-US", "en"), ("EN_gb", "en"), ("de-DE", "de"), ("fr_FR", "fr"),
            ("ko-KR", "ko"), ("zh-CN", "zh-Hans"), ("zh_sg", "zh-Hans"), ("zh-TW", "zh-Hant"),
            ("ZH_HK", "zh-Hant"), ("zh-MO", "zh-Hant"), ("zh-Hant-CN", "zh-Hant"),
            ("zh_Hans_TW", "zh-Hans"), ("zh", null), ("zh-XX", null), ("auto", null),
            ("es", null), ("", null), (" ", null), (null, null),
        ];
        foreach (var (raw, code) in aliases)
        {
            Check(Loc.Normalize(raw) == code, $"normalize '{raw}'");
            Check(Loc.Resolve(null, null, raw) == (code ?? "en"), $"UI fallback '{raw}'");
        }
        Check(Loc.Resolve(null, ClientLanguage.Japanese, "en") == "ja", "Japanese game priority");
        Check(Loc.Resolve("auto", ClientLanguage.English, "de") == "en", "English game priority");
        Check(Loc.Resolve("zh", ClientLanguage.German, "ko") == "de", "German game priority");
        Check(Loc.Resolve("xx", ClientLanguage.French, "ja") == "fr", "French game priority");
        Check(Loc.Resolve(null, (ClientLanguage)99, "zh_HK") == "zh-Hant", "unknown game language");

        string[] settings = ["設定", "Settings", "Einstellungen", "Paramètres", "설정", "设置", "設定"];
        string[] titles = ["情報", "Information", "Information", "Informations", "정보", "信息", "資訊"];
        int[] faces = [0, 0, 0, 0, 1, 2, 3];
        foreach (var i in new[] { 0, 4, 2, 5, 1, 6, 3, 0 })
        {
            var code = Loc.Resolve(Codes[i], ClientLanguage.English, "ko");
            Check(code == Codes[i], "preserve saved " + Codes[i]);
            Check(Loc.Get(code, "Settings") == settings[i] && StandardPluginInfo.Title(code) == titles[i],
                "switch settings and information to " + code);
            Check(LocalizedFonts.Face(code) == faces[i], "font face for " + code);
            Check(Loc.Get(code, "Command").Contains("/seasonalrelay stop", StringComparison.Ordinal) &&
                Loc.Get(code, "QNote").Contains("HasQuestPath", StringComparison.Ordinal), "identifiers for " + code);
        }

        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "SeasonalRelay", "StandardPluginInfo.cs")))
            root = root.Parent;
        if (root == null) throw new DirectoryNotFoundException("Missing Seasonal Relay source directory.");
        var source = Path.Combine(root.FullName, "SeasonalRelay");
        foreach (var file in Directory.EnumerateFiles(source, "*.cs"))
        {
            foreach (Match match in Regex.Matches(File.ReadAllText(file), """\b(?:T|Purpose)\("([^"]+)"\)"""))
                Check(Loc.Messages.ContainsKey(match.Groups[1].Value), Path.GetFileName(file) + " " + match.Value);
        }
        var canonical = File.ReadAllText(Path.Combine(source, "StandardPluginInfo.cs"));
        var glyphs = (Loc.FontText + Loc.InfoGlyphs).ToHashSet();
        var missing = canonical.Where(c => c > 127 && !glyphs.Contains(c)).Distinct().ToArray();
        Check(missing.Length == 0, "missing dependency glyphs " + new string(missing));
        return checks;
    }
}
