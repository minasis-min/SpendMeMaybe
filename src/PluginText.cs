using System.Globalization;
using System.Resources;

namespace SpendMeMaybe;

internal static class PluginText
{
    private static readonly ResourceManager Japanese = new("SpendMeMaybe.UiTextJapanese", typeof(PluginText).Assembly);
    private static readonly ResourceManager English = new("SpendMeMaybe.UiTextEnglish", typeof(PluginText).Assembly);

    internal static bool IsEnglish { get; private set; }

    internal static string? Normalize(string? language) => language is "ja" or "en" ? language : null;

    internal static void SetLanguage(string? preference, bool japaneseClient) =>
        IsEnglish = Normalize(preference) switch { "en" => true, "ja" => false, _ => !japaneseClient };

    internal static string Get(string key) =>
        (IsEnglish ? English.GetString(key, CultureInfo.InvariantCulture) : null)
        ?? Japanese.GetString(key, CultureInfo.InvariantCulture)
        ?? throw new MissingManifestResourceException(key);

    internal static string Format(string key, params object?[] args) =>
        string.Format(CultureInfo.InvariantCulture, Get(key), args);
}
