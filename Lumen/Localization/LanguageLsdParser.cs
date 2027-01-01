using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Lumen.Localization;

public static class LanguageLsdParser
{
    public static Dictionary<string, string> ParseFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return Parse(reader, path);
    }

    public static Dictionary<string, string> Parse(TextReader reader, string sourceName = "<memory>")
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(sourceName);

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        string? line;
        int lineNumber = 0;

        while ((line = reader.ReadLine()) != null)
        {
            lineNumber++;
            int index = 0;

            if (line.Length > 0 && line[0] == '\uFEFF')
                index++;

            SkipWhitespace(line, ref index);

            if (index >= line.Length || line[index] == '#')
                continue;

            string key = ReadQuoted(line, ref index, sourceName, lineNumber);
            if (key.Length == 0)
                throw Error(sourceName, lineNumber, "Key cannot be empty.");

            SkipWhitespace(line, ref index);

            if (index >= line.Length || line[index] != ':')
                throw Error(sourceName, lineNumber, "Expected ':' after the key.");

            index++;
            SkipWhitespace(line, ref index);

            string value = ReadQuoted(line, ref index, sourceName, lineNumber);

            SkipWhitespace(line, ref index);

            if (index < line.Length && line[index] != '#')
                throw Error(sourceName, lineNumber, $"Unexpected character '{line[index]}' after the value.");

            result[key] = value;
        }

        return result;
    }

    static string ReadQuoted(string line, ref int index, string sourceName, int lineNumber)
    {
        if (index >= line.Length || line[index] != '"')
            throw Error(sourceName, lineNumber, "Expected a double-quoted string.");

        index++;
        var value = new StringBuilder();

        while (index < line.Length)
        {
            char current = line[index++];

            if (current == '"')
                return value.ToString();

            if (current != '\\')
            {
                value.Append(current);
                continue;
            }

            if (index >= line.Length)
                throw Error(sourceName, lineNumber, "Unfinished escape sequence.");

            char escaped = line[index++];
            switch (escaped)
            {
                case '"':
                    value.Append('"');
                    break;
                case '\\':
                    value.Append('\\');
                    break;
                case 'n':
                    value.Append('\n');
                    break;
                case 'r':
                    value.Append('\r');
                    break;
                case 't':
                    value.Append('\t');
                    break;
                case 'u':
                    if (index + 4 > line.Length ||
                        !int.TryParse(line.AsSpan(index, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code))
                    {
                        throw Error(sourceName, lineNumber, "Expected four hexadecimal digits after \\u.");
                    }

                    value.Append((char)code);
                    index += 4;
                    break;
                default:
                    throw Error(sourceName, lineNumber, $"Unknown escape sequence '\\{escaped}'.");
            }
        }

        throw Error(sourceName, lineNumber, "Unterminated string.");
    }

    static void SkipWhitespace(string line, ref int index)
    {
        while (index < line.Length && char.IsWhiteSpace(line[index]))
            index++;
    }

    static FormatException Error(string sourceName, int lineNumber, string message)
    {
        return new FormatException($"{sourceName}:{lineNumber}: {message}");
    }
}
