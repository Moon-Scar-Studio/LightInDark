using System;
using System.IO;
using System.Text;
using Lumen.Localization;

namespace TestEnv;

internal static class LocalizationTests
{
    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("Localization test failed: " + message);
        Console.WriteLine("[PASS] " + message);
    }

    private static void Throws<T>(Action action, string message) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            Console.WriteLine("[PASS] " + message);
            return;
        }

        throw new InvalidOperationException("Localization test failed: " + message);
    }

    private static System.Collections.Generic.Dictionary<string, string> ParseText(string text)
    {
        using var reader = new StringReader(text);
        return LanguageLsdParser.Parse(reader, "memory.lsd");
    }

    private static void TestParser()
    {
        string text = string.Join("\n", new[]
        {
            "\uFEFF# full-line comment",
            "   # indented comment",
            "\"plain\" : \"value\"",
            "\"chinese\" : \"你好，世界\"   # 行尾注释",
            "\"hash.value\" : \"#FF8800\" # 值里的井号保留",
            "\"colon.comma\" : \"a:b,c\"",
            "\"escaped\" : \"say \\\"hi\\\" \\\\ path\\nnext\\t\\u4E2D\"",
            "\"empty\" : \"\"",
            "\"duplicate\" : \"first\"",
            "\"duplicate\" : \"second\"",
            "\"no.space\" : \"v\"#comment",
            "",
            "   ",
        });

        var parsed = ParseText(text);

        Check(parsed["plain"] == "value", "parses plain key value without comma");
        Check(parsed["chinese"] == "你好，世界", "keeps UTF-8 text and strips trailing comment");
        Check(parsed["hash.value"] == "#FF8800", "hash inside quoted value is not a comment");
        Check(parsed["colon.comma"] == "a:b,c", "value may contain colons and commas");
        Check(parsed["escaped"] == "say \"hi\" \\ path\nnext\t中", "supports quoted escapes and unicode escape");
        Check(parsed["empty"] == "", "supports empty value");
        Check(parsed["duplicate"] == "second", "later duplicate key in one file wins");
        Check(parsed["no.space"] == "v", "inline comment may follow closing quote directly");
        Check(!parsed.ContainsKey("full-line comment"), "comment lines are not entries");

        Throws<FormatException>(() => ParseText("\"key\" \"value\""), "missing colon is rejected");
        Throws<FormatException>(() => ParseText("\"key\" : value"), "unquoted value is rejected");
        Throws<FormatException>(() => ParseText("\"key\" : \"value\","), "trailing comma is rejected");
        Throws<FormatException>(() => ParseText("\"key\" : \"unterminated"), "unterminated value is rejected");
        Throws<FormatException>(() => ParseText("\"unterminated : \"value\""), "unterminated key is rejected");
        Throws<FormatException>(() => ParseText("\"key\" : \"bad\\q\""), "unknown escape is rejected");
        Throws<FormatException>(() => ParseText("\"key\" : \"\\u12\""), "short unicode escape is rejected");
        Throws<FormatException>(() => ParseText("\"\" : \"value\""), "empty key is rejected");
        Throws<FormatException>(() => ParseText("notQuoted : \"value\""), "unquoted key is rejected");
    }

    private static void WriteFile(string root, string relativePath, string content, bool bom = false)
    {
        string path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: bom));
    }

    private static void TestDirectoryScanAndLookup()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "lumen-localization-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            WriteFile(root, "English/role.lsd", string.Join("\n", new[]
            {
                "\"role.sheriff.name\" : \"Sheriff\"",
                "\"only.english\" : \"English Only\"",
            }), bom: true);

            WriteFile(root, "English/Nested/deep.lsd", "\"deep.key\" : \"Deep # value\" # comment");
            WriteFile(root, "English.lsd", "\"direct.root.english\" : \"Root Direct\"");
            WriteFile(root, "English/notes.txt", "\"ignored.txt\" : \"should not load\"");

            WriteFile(root, "SChinese/role.lsd", string.Join("\n", new[]
            {
                "# 文件注释",
                "\"role.sheriff.name\" : \"警长\" # 职业名",
                "\"only.chinese\" : \"只有中文\"",
            }));

            WriteFile(root, "SChinese/Nested/deep.lsd", "\"deep.key\" : \"深处 # 也是值\" # 注释");
            WriteFile(root, "SChinese/uppercase.LSD", "\"upper.ext\" : \"OK\" # 大写扩展名");
            WriteFile(root, "SChinese/a.lsd", "\"shared.key\" : \"先加载\"");
            WriteFile(root, "SChinese/z.lsd", "\"shared.key\" : \"后加载\"");
            WriteFile(root, "SChinese/broken.lsd", "\"broken.key\" : \"missing closing quote");
            WriteFile(root, "Pack/SChinese/Extra/nested.lsd", "\"extra.pack\" : \"包内中文\"");
            WriteFile(root, "misc/English.lsd", "\"direct.english\" : \"Direct English\"");
            WriteFile(root, "misc/not-a-language.lsd", "\"ignored.misc\" : \"ignored\"");
            WriteFile(root, "French/ignored.lsd", "\"ignored.french\" : \"ignored\"");

            var service = new LocalizationService();
            int loaded = service.LoadFromDirectory(root);

            Check(loaded == 10, "recursively loads every supported .lsd file and skips broken or unrelated files");
            Check(service.LoadedFiles.Count == 10, "LoadedFiles lists every accepted file");
            Check(!ContainsFile(service, "not-a-language.lsd") && !ContainsFile(service, "French"),
                "lsd file outside language folder or language-named file is ignored");
            Check(!ContainsFile(service, "notes.txt") && !ContainsFile(service, "broken.lsd"),
                "wrong extension and malformed files are not listed as loaded");

            service.CurrentLanguage = GameLanguage.SChinese;

            Check(service.Translate("role.sheriff.name") == "警长", "current language SChinese lookup works");
            Check(service.Translate("deep.key") == "深处 # 也是值", "nested SChinese file loaded recursively with hash in value");
            Check(service.Translate("upper.ext") == "OK", "uppercase .LSD extension is accepted");
            Check(service.Translate("shared.key") == "后加载", "later file in deterministic path order overrides earlier key");
            Check(service.Translate("extra.pack") == "包内中文", "SChinese folder nested below another directory is found");
            Check(service.Translate("direct.english") == "Direct English", "file named English.lsd is assigned to English");
            Check(service.Translate("direct.root.english") == "Root Direct", "language-named lsd directly under root is loaded");
            Check(service.Translate("only.chinese") == "只有中文", "SChinese-only key resolves");
            Check(service.Translate("only.english") == "English Only", "missing SChinese key falls back to English");
            Check(service.Translate("missing.key", "fallback-value") == "fallback-value", "explicit fallback is returned when key missing");
            Check(service.Translate("missing.key") == "missing.key", "key itself is returned when no fallback exists");
            Check(service.TryTranslate("only.english", out string fallbackValue) && fallbackValue == "English Only",
                "TryTranslate uses current language then English fallback");
            Check(!service.TryTranslate("missing.key", out _), "TryTranslate returns false for missing key");
            Check(service.TryGet(GameLanguage.SChinese, "role.sheriff.name", out string zh) && zh == "警长",
                "TryGet reads a specific language table");

            service.CurrentLanguage = GameLanguage.English;
            Check(service.Translate("role.sheriff.name") == "Sheriff", "switching to English changes lookup");
            Check(service.Translate("only.chinese") == "only.chinese", "SChinese-only key is not visible from English");
            Check(!service.TryTranslate("only.chinese", out _), "English lookup does not fall back to SChinese");

            var rootIsLanguage = new LocalizationService();
            int onlyChinese = rootIsLanguage.LoadFromDirectory(Path.Combine(root, "SChinese"));
            Check(onlyChinese == 5, "passing SChinese directory itself as root finds its recursive files");
            Check(rootIsLanguage.TryGet(GameLanguage.SChinese, "role.sheriff.name", out string directName) && directName == "警长",
                "files under a root named SChinese are assigned to SChinese");

            var missingDir = new LocalizationService();
            Check(missingDir.LoadFromDirectory(Path.Combine(root, "DoesNotExist")) == 0,
                "missing root directory yields zero loaded files");

            Language.Clear();
            Language.CurrentLanguage = GameLanguage.SChinese;
            Check(Language.LoadFromDirectory(root) == 10, "static Language facade can load directory");
            Check(Language.GetString("role.sheriff.name") == "警长", "static Language facade translates current language");
            Language.Clear();
            Check(Language.Translate("role.sheriff.name") == "role.sheriff.name", "static Language Clear removes tables");
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    private static bool ContainsFile(LocalizationService service, string fragment)
    {
        foreach (string file in service.LoadedFiles)
        {
            if (file.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }

        return false;
    }

    public static void Run()
    {
        TestParser();
        TestDirectoryScanAndLookup();
        Console.WriteLine("[PASS] Localization tests all passed");
    }
}
