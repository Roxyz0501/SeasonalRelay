using System.Text.Json;
using Dalamud.Game;
using Roxyz0501.Dalamud.CommonUi;

namespace SeasonalRelay;

internal static class Loc
{
    // Additional glyphs used by the shared dependency table.
    public const string InfoGlyphs = "ÉÖäéü。きくけしすせたでなにはまみるをんイグプラン・件体作使依信入内再別利刷功効南単可启啟基報安導已开必态息情態所打指插操新无未本案機法済無状狀独獨理用确確立管能装裝要訊認认資赖重開需須가관그기내능니다단독동됨러로리미별보본불비사상설성수습안업없열용으은음인작정치태플필합확활";
    // Keep the resource columns in the canonical seven-language order.
    internal static readonly string[] Codes = ["ja", "en", "de", "fr", "ko", "zh-Hans", "zh-Hant"];
    internal static readonly IReadOnlyDictionary<string, string[]> Messages = Load();

    private static Dictionary<string, string[]> Load()
    {
        using var stream = typeof(Loc).Assembly.GetManifestResourceStream("SeasonalRelay.Locales.json")
            ?? throw new InvalidDataException("Missing Seasonal Relay language resources.");
        return JsonSerializer.Deserialize<Dictionary<string, string[]>>(stream)
            ?? throw new InvalidDataException("Empty Seasonal Relay language resources.");
    }

    public static string FontText => string.Concat(Messages.Values.SelectMany(row => row))
        + string.Concat(StandardPluginTabs.Languages.Select(lang => lang.SelfName))
        + string.Concat(Codes.Select(StandardPluginInfo.Title));

    public static string Get(string? code, string key)
    {
        if (!Messages.TryGetValue(key, out var translations)) return key;
        int index = Array.IndexOf(Codes, code);
        if ((uint)index < translations.Length && !string.IsNullOrWhiteSpace(translations[index]))
            return translations[index];
        return translations.Length > 1 && !string.IsNullOrWhiteSpace(translations[1]) ? translations[1] : key;
    }

    public static string? Normalize(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var parts = code.Trim().Replace('_', '-').ToLowerInvariant().Split('-');
        if (parts[0] != "zh")
            return parts[0] is "ja" or "en" or "de" or "fr" or "ko" ? parts[0] : null;
        if (parts.Length < 2) return null;
        return parts[1] switch
        {
            "hans" or "cn" or "sg" => "zh-Hans",
            "hant" or "tw" or "hk" or "mo" => "zh-Hant",
            _ => null,
        };
    }

    public static string Resolve(string? saved, ClientLanguage? game, string? ui) => Normalize(saved) ?? game switch
    {
        ClientLanguage.Japanese => "ja",
        ClientLanguage.English => "en",
        ClientLanguage.German => "de",
        ClientLanguage.French => "fr",
        _ => Normalize(ui) ?? "en",
    };
}
