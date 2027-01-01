using System;

namespace Lumen.Localization;

public enum GameLanguage
{
    English,
    SChinese,
}

internal static class GameLanguageNames
{
    public static bool TryParse(string? name, out GameLanguage language)
    {
        if (string.Equals(name, nameof(GameLanguage.English), StringComparison.OrdinalIgnoreCase))
        {
            language = GameLanguage.English;
            return true;
        }

        if (string.Equals(name, nameof(GameLanguage.SChinese), StringComparison.OrdinalIgnoreCase))
        {
            language = GameLanguage.SChinese;
            return true;
        }

        language = default;
        return false;
    }
}
