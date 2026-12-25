using System.Text;

namespace ArrayInputHardChar.Core;

public sealed record CinRawEntry(string Code, string Character);

public static class CinParser
{
    public static List<CinRawEntry> ParseFile(string path)
    {
        using var reader = new StreamReader(path, Encoding.UTF8);
        return Parse(reader);
    }

    public static List<CinRawEntry> Parse(TextReader reader)
    {
        var entries = new List<CinRawEntry>(1024);
        bool inCharDef = false;
        string? line;

        while ((line = reader.ReadLine()) is not null)
        {
            string trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed[0] == '#')
            {
                continue;
            }

            if (trimmed.StartsWith("%chardef", StringComparison.OrdinalIgnoreCase))
            {
                if (trimmed.Contains("begin", StringComparison.OrdinalIgnoreCase))
                {
                    inCharDef = true;
                }
                else if (trimmed.Contains("end", StringComparison.OrdinalIgnoreCase))
                {
                    inCharDef = false;
                }
                continue;
            }

            if (!inCharDef)
            {
                continue;
            }

            int splitIdx = FindWhitespaceIndex(trimmed);
            if (splitIdx <= 0)
            {
                continue;
            }

            string code = trimmed[..splitIdx].ToLowerInvariant();
            string rest = trimmed[(splitIdx + 1)..].TrimStart();
            if (rest.Length == 0)
            {
                continue;
            }

            int secondSplit = FindWhitespaceIndex(rest);
            string ch = secondSplit > 0 ? rest[..secondSplit] : rest;
            if (ch.Length > 0)
            {
                entries.Add(new CinRawEntry(code, ch));
            }
        }

        return entries;
    }

    private static int FindWhitespaceIndex(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                return i;
            }
        }
        return -1;
    }
}
