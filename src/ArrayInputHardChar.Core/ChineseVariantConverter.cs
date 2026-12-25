using System.Text;

namespace ArrayInputHardChar.Core;

public sealed class ChineseVariantConverter
{
    private readonly Dictionary<string, List<string>> _t2s = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _s2t = new(StringComparer.Ordinal);

    public static ChineseVariantConverter Empty { get; } = new();

    public int TraditionalToSimplifiedCount => _t2s.Count;
    public int SimplifiedToTraditionalCount => _s2t.Count;

    public static ChineseVariantConverter LoadFromDirectory(string dataDirectory)
    {
        var converter = new ChineseVariantConverter();
        string t2sPath = Path.Combine(dataDirectory, "TSCharacters.txt");
        string s2tPath = Path.Combine(dataDirectory, "STCharacters.txt");

        if (File.Exists(t2sPath))
        {
            ParseDictionaryFile(t2sPath, converter._t2s);
        }

        if (File.Exists(s2tPath))
        {
            ParseDictionaryFile(s2tPath, converter._s2t);
        }

        return converter;
    }

    public string ToSimplifiedChar(string singleChar)
    {
        if (_t2s.TryGetValue(singleChar, out var targets) && targets.Count > 0)
        {
            return targets[0];
        }
        return singleChar;
    }

    public IReadOnlyList<string> GetTraditionalCounterparts(string singleChar)
    {
        if (!_s2t.TryGetValue(singleChar, out var targets) || targets.Count == 0)
        {
            return Array.Empty<string>();
        }

        return targets.Where(t => !string.Equals(t, singleChar, StringComparison.Ordinal)).Distinct(StringComparer.Ordinal).ToList();
    }

    public IReadOnlyList<string> GetSimplifiedCounterparts(string singleChar)
    {
        if (!_t2s.TryGetValue(singleChar, out var targets) || targets.Count == 0)
        {
            return Array.Empty<string>();
        }

        return targets.Where(t => !string.Equals(t, singleChar, StringComparison.Ordinal)).Distinct(StringComparer.Ordinal).ToList();
    }

    public string ToSimplifiedText(string text)
    {
        if (string.IsNullOrEmpty(text) || _t2s.Count == 0)
        {
            return text;
        }

        var sb = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            string s = rune.ToString();
            sb.Append(ToSimplifiedChar(s));
        }
        return sb.ToString();
    }

    public string ToTraditionalText(string text)
    {
        if (string.IsNullOrEmpty(text) || _s2t.Count == 0)
        {
            return text;
        }

        var sb = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            string s = rune.ToString();
            if (_s2t.TryGetValue(s, out var targets) && targets.Count > 0)
            {
                sb.Append(targets[0]);
            }
            else
            {
                sb.Append(s);
            }
        }
        return sb.ToString();
    }

    private static void ParseDictionaryFile(string path, Dictionary<string, List<string>> map)
    {
        using var reader = new StreamReader(path, Encoding.UTF8);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            string trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed[0] == '#')
            {
                continue;
            }

            int commentIdx = trimmed.IndexOf('#');
            if (commentIdx >= 0)
            {
                trimmed = trimmed[..commentIdx].TrimEnd();
                if (trimmed.Length == 0)
                {
                    continue;
                }
            }

            int tabIdx = trimmed.IndexOf('\t');
            if (tabIdx <= 0 || tabIdx >= trimmed.Length - 1)
            {
                continue;
            }

            string key = trimmed[..tabIdx].Trim();
            string valuesPart = trimmed[(tabIdx + 1)..].Trim();
            if (key.Length == 0 || valuesPart.Length == 0)
            {
                continue;
            }

            string[] rawValues = valuesPart.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var list = new List<string>(rawValues.Length);
            foreach (string val in rawValues)
            {
                if (!val.StartsWith('@'))
                {
                    list.Add(val);
                }
            }

            if (list.Count > 0)
            {
                map[key] = list;
            }
        }
    }
}
