using System;
using System.Collections.Generic;

namespace Lumen.Localization;

public static class Language
{
    static readonly LocalizationService Service = new();

    public static GameLanguage CurrentLanguage
    {
        get => Service.CurrentLanguage;
        set => Service.CurrentLanguage = value;
    }

    public static IReadOnlyList<string> LoadedFiles => Service.LoadedFiles;

    public static int LoadFromDirectory(string rootDirectory) => Service.LoadFromDirectory(rootDirectory);

    public static bool TryGet(GameLanguage language, string key, out string value) => Service.TryGet(language, key, out value);

    public static bool TryTranslate(string key, out string value) => Service.TryTranslate(key, out value);

    public static string Translate(string key, string? fallback = null) => Service.Translate(key, fallback);

    public static string GetString(string key, string? fallback = null) => Service.GetString(key, fallback);

    public static void Clear() => Service.Clear();
}
