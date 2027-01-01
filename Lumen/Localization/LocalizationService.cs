using System;
using System.Collections.Generic;
using System.IO;
using Lumen.Component;

namespace Lumen.Localization;

public sealed class LocalizationService
{
    readonly Dictionary<GameLanguage, Dictionary<string, string>> _tables = new();
    readonly List<string> _loadedFiles = new();

    public GameLanguage CurrentLanguage { get; set; } = GameLanguage.English;

    public IReadOnlyList<string> LoadedFiles => _loadedFiles;

    public int LoadFromDirectory(string rootDirectory)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory))
            throw new ArgumentException("Root directory cannot be empty.", nameof(rootDirectory));

        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootDirectory));

        var staged = new Dictionary<GameLanguage, Dictionary<string, string>>();
        var loaded = new List<string>();

        if (Directory.Exists(root))
        {
            foreach (string file in EnumerateLsdFiles(root))
            {
                if (!TryGetLanguage(root, file, out GameLanguage language))
                    continue;

                try
                {
                    Dictionary<string, string> entries = LanguageLsdParser.ParseFile(file);

                    if (!staged.TryGetValue(language, out Dictionary<string, string>? table))
                    {
                        table = new Dictionary<string, string>(StringComparer.Ordinal);
                        staged.Add(language, table);
                    }

                    foreach (KeyValuePair<string, string> pair in entries)
                        table[pair.Key] = pair.Value;

                    loaded.Add(Path.GetRelativePath(root, file));
                }
                catch (Exception ex)
                {
                    SafeLogError($"Failed to load language file '{file}'.", ex);
                }
            }
        }

        _tables.Clear();
        foreach (KeyValuePair<GameLanguage, Dictionary<string, string>> pair in staged)
            _tables.Add(pair.Key, pair.Value);

        _loadedFiles.Clear();
        _loadedFiles.AddRange(loaded);

        return loaded.Count;
    }

    public bool TryGet(GameLanguage language, string key, out string value)
    {
        value = string.Empty;

        if (key is null)
            return false;

        return _tables.TryGetValue(language, out Dictionary<string, string>? table) &&
               table.TryGetValue(key, out value!);
    }

    public bool TryTranslate(string key, out string value)
    {
        if (TryGet(CurrentLanguage, key, out value))
            return true;

        if (CurrentLanguage != GameLanguage.English && TryGet(GameLanguage.English, key, out value))
            return true;

        value = string.Empty;
        return false;
    }

    public string Translate(string key, string? fallback = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        return TryTranslate(key, out string value) ? value : fallback ?? key;
    }

    public string GetString(string key, string? fallback = null) => Translate(key, fallback);

    public void Clear()
    {
        _tables.Clear();
        _loadedFiles.Clear();
    }

    static bool TryGetLanguage(string root, string file, out GameLanguage language)
    {
        string? directory = Path.GetDirectoryName(file);

        while (!string.IsNullOrEmpty(directory))
        {
            if (GameLanguageNames.TryParse(Path.GetFileName(directory), out language))
                return true;

            if (string.Equals(Path.TrimEndingDirectorySeparator(directory), root, StringComparison.OrdinalIgnoreCase))
                break;

            directory = Path.GetDirectoryName(directory);
        }

        return GameLanguageNames.TryParse(Path.GetFileNameWithoutExtension(file), out language);
    }

    static List<string> EnumerateLsdFiles(string root)
    {
        var files = new List<string>();
        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            string directory = pending.Pop();

            try
            {
                foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly))
                {
                    if (string.Equals(Path.GetExtension(file), ".lsd", StringComparison.OrdinalIgnoreCase))
                        files.Add(Path.GetFullPath(file));
                }

                foreach (string subdirectory in Directory.EnumerateDirectories(directory, "*", SearchOption.TopDirectoryOnly))
                {
                    try
                    {
                        if ((File.GetAttributes(subdirectory) & FileAttributes.ReparsePoint) != 0)
                            continue;
                    }
                    catch
                    {
                        continue;
                    }

                    pending.Push(subdirectory);
                }
            }
            catch (Exception ex)
            {
                SafeLogError($"Failed to scan language directory '{directory}'.", ex);
            }
        }

        files.Sort(StringComparer.Ordinal);
        return files;
    }

    static void SafeLogError(string message, Exception ex)
    {
        try
        {
            LumenLog.Error(message, ex);
        }
        catch
        {
        }
    }
}
