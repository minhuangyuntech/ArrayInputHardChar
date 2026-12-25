using System.Text;

namespace ArrayInputHardChar.Core;

public sealed class ArrayLookupService
{
    private readonly Dictionary<string, List<CodeEntry>> _standardByChar = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<CodeEntry>> _specialByChar = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<CodeEntry>> _short1ByChar = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<CodeEntry>> _short2ByChar = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<CodeEntry>> _symbolByChar = new(StringComparer.Ordinal);

    public int UniqueCharacterCount { get; private set; }
    public int TotalEntryCount { get; private set; }

    public static ArrayLookupService LoadFromDirectory(string dataDirectory)
    {
        string mainPath = Path.Combine(dataDirectory, "array30-OpenVanilla-big.cin");
        string shortPath = Path.Combine(dataDirectory, "array-shortcode.cin");
        string specialPath = Path.Combine(dataDirectory, "array-special.cin");

        if (!File.Exists(mainPath))
        {
            throw new FileNotFoundException("找不到行列30主鍵碼表 array30-OpenVanilla-big.cin", mainPath);
        }

        var mainEntries = CinParser.ParseFile(mainPath);
        var shortEntries = File.Exists(shortPath) ? CinParser.ParseFile(shortPath) : new List<CinRawEntry>();
        var specialEntries = File.Exists(specialPath) ? CinParser.ParseFile(specialPath) : new List<CinRawEntry>();

        return Build(mainEntries, shortEntries, specialEntries);
    }

    public static ArrayLookupService Build(
        IReadOnlyList<CinRawEntry> mainEntries,
        IReadOnlyList<CinRawEntry> shortEntries,
        IReadOnlyList<CinRawEntry> specialEntries)
    {
        var service = new ArrayLookupService();
        service.Populate(mainEntries, shortEntries, specialEntries);
        return service;
    }

    private void Populate(
        IReadOnlyList<CinRawEntry> mainEntries,
        IReadOnlyList<CinRawEntry> shortEntries,
        IReadOnlyList<CinRawEntry> specialEntries)
    {
        var uniqueChars = new HashSet<string>(StringComparer.Ordinal);
        var specialPairs = new HashSet<(string Code, string Char)>();

        // 1. Special codes (2-key official special codes)
        foreach (var entry in specialEntries)
        {
            specialPairs.Add((entry.Code, entry.Character));
            AddUniqueCode(_specialByChar, entry.Character, CreateEntry(entry.Code, CodeKind.Special, 1, 1));
            uniqueChars.Add(entry.Character);
        }

        // 2. Main table: count candidates per code first so we can report CandidateOrder / CandidateCount
        var mainCodeTotals = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var entry in mainEntries)
        {
            mainCodeTotals[entry.Code] = mainCodeTotals.TryGetValue(entry.Code, out int c) ? c + 1 : 1;
        }

        var mainCodeSeen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var entry in mainEntries)
        {
            int order = mainCodeSeen.TryGetValue(entry.Code, out int prev) ? prev + 1 : 1;
            mainCodeSeen[entry.Code] = order;
            int total = mainCodeTotals[entry.Code];
            uniqueChars.Add(entry.Character);

            // Already registered in special codes table -> don't duplicate under StandardCodes
            if (specialPairs.Contains((entry.Code, entry.Character)))
            {
                continue;
            }

            // Well-known 1-key special code: 't' -> '的'
            if (entry.Code == "t" && entry.Character == "的")
            {
                AddUniqueCode(_specialByChar, entry.Character, CreateEntry(entry.Code, CodeKind.Special, 1, 1));
                continue;
            }

            bool isSymbolCode = IsSymbolTableCode(entry.Code);
            if (isSymbolCode)
            {
                AddUniqueCode(_symbolByChar, entry.Character, CreateEntry(entry.Code, CodeKind.Symbol, order, total));
            }
            else
            {
                AddUniqueCode(_standardByChar, entry.Character, CreateEntry(entry.Code, CodeKind.Standard, order, total));
            }
        }

        // 3. Shortcodes (1-key and 2-key with 1..10 candidate order)
        var shortCodeSeen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var entry in shortEntries)
        {
            int order = shortCodeSeen.TryGetValue(entry.Code, out int prev) ? prev + 1 : 1;
            shortCodeSeen[entry.Code] = order;
            uniqueChars.Add(entry.Character);

            if (entry.Code.Length == 1)
            {
                AddUniqueCode(_short1ByChar, entry.Character, CreateEntry(entry.Code, CodeKind.ShortCode1, order, 10));
            }
            else if (entry.Code.Length == 2)
            {
                AddUniqueCode(_short2ByChar, entry.Character, CreateEntry(entry.Code, CodeKind.ShortCode2, order, 10));
            }
        }

        UniqueCharacterCount = uniqueChars.Count;
        TotalEntryCount = mainEntries.Count + shortEntries.Count + specialEntries.Count;
    }

    public CharLookupResult LookupChar(string singleCharacter)
    {
        var standard = GetList(_standardByChar, singleCharacter);
        var special = GetList(_specialByChar, singleCharacter);
        var short1 = GetList(_short1ByChar, singleCharacter);
        var short2 = GetList(_short2ByChar, singleCharacter);
        var symbol = GetList(_symbolByChar, singleCharacter);

        bool found = standard.Count > 0 || special.Count > 0 || short1.Count > 0 || short2.Count > 0 || symbol.Count > 0;
        string unicodeHex = FormatUnicodeHex(singleCharacter);

        return new CharLookupResult(
            singleCharacter,
            unicodeHex,
            found,
            standard,
            special,
            short1,
            short2,
            symbol);
    }

    public IReadOnlyList<CharLookupResult> LookupText(string? inputText, bool deduplicate = true, int maxChars = 120)
    {
        if (string.IsNullOrWhiteSpace(inputText))
        {
            return Array.Empty<CharLookupResult>();
        }

        var results = new List<CharLookupResult>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        // Determine if the text contains any non-ASCII lookupable character.
        // If someone pastes a sentence like "Hello 鬱悶 2026", we skip plain ASCII letters/digits/punctuation.
        bool hasNonAscii = false;
        foreach (var rune in inputText.EnumerateRunes())
        {
            if (rune.Value > 0x7F && !Rune.IsWhiteSpace(rune))
            {
                hasNonAscii = true;
                break;
            }
        }

        foreach (var rune in inputText.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune) || Rune.IsControl(rune))
            {
                continue;
            }

            if (hasNonAscii && rune.Value <= 0x7F)
            {
                continue;
            }

            // Even if purely ASCII, skip plain letters/digits (not Array30 Chinese targets), allow symbols if present in table
            if (rune.Value <= 0x7F && (Rune.IsLetterOrDigit(rune)))
            {
                continue;
            }

            string ch = rune.ToString();
            if (deduplicate && !seen.Add(ch))
            {
                continue;
            }

            results.Add(LookupChar(ch));
            if (results.Count >= maxChars)
            {
                break;
            }
        }

        return results;
    }

    public IReadOnlyList<CharLookupResult> FilterHardChars(IReadOnlyList<string> hardChars, string? filterQuery)
    {
        if (hardChars.Count == 0)
        {
            return Array.Empty<CharLookupResult>();
        }

        var allResults = hardChars.Select(LookupChar).ToList();
        if (string.IsNullOrWhiteSpace(filterQuery))
        {
            return allResults;
        }

        string trimmed = filterQuery.Trim();
        string normalizedQuery = NormalizeSearchToken(trimmed);
        var queryRunes = new HashSet<string>(trimmed.EnumerateRunes().Select(r => r.ToString()), StringComparer.Ordinal);

        return allResults
            .Where(item => MatchesHardCharFilter(item, queryRunes, normalizedQuery))
            .ToList();
    }

    private static bool MatchesHardCharFilter(
        CharLookupResult item,
        HashSet<string> queryRunes,
        string normalizedQuery)
    {
        if (queryRunes.Contains(item.Character))
        {
            return true;
        }

        if (normalizedQuery.Length == 0)
        {
            return false;
        }

        if (item.UnicodeHex.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (var code in item.AllCodes)
        {
            if (code.RawCode.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string compactNotation = NormalizeSearchToken(code.ArrayNotation);
            if (compactNotation.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string compactCaps = NormalizeSearchToken(code.KeyCaps);
            if (compactCaps.Contains(normalizedQuery, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeSearchToken(string input)
    {
        var sb = new StringBuilder(input.Length);
        foreach (char c in input)
        {
            if (char.IsWhiteSpace(c))
            {
                continue;
            }

            // Unify ASCII hyphen, Unicode hyphen (‐), and fullwidth minus for easy Array notation search (e.g. "7-" matches "7‐")
            if (c is '‐' or '−' or '－' or '–')
            {
                sb.Append('-');
            }
            else
            {
                sb.Append(char.ToLowerInvariant(c));
            }
        }
        return sb.ToString();
    }

    private static bool IsSymbolTableCode(string code)
    {
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] is >= '0' and <= '9')
            {
                return true;
            }
        }
        return false;
    }

    private static CodeEntry CreateEntry(string rawCode, CodeKind kind, int order, int total)
    {
        var steps = ArrayKeyMap.ParseSteps(rawCode);
        return new CodeEntry(
            rawCode,
            kind,
            order,
            total,
            string.Join(" ", steps.Select(s => s.ArrayNotation)),
            string.Join(" ", steps.Select(s => s.KeyCap)),
            steps);
    }

    private static void AddUniqueCode(Dictionary<string, List<CodeEntry>> map, string ch, CodeEntry entry)
    {
        if (!map.TryGetValue(ch, out var list))
        {
            list = new List<CodeEntry>(2);
            map[ch] = list;
        }

        if (!list.Any(e => e.RawCode == entry.RawCode && e.Kind == entry.Kind))
        {
            list.Add(entry);
        }
    }

    private static IReadOnlyList<CodeEntry> GetList(Dictionary<string, List<CodeEntry>> map, string ch) =>
        map.TryGetValue(ch, out var list) ? list : Array.Empty<CodeEntry>();

    private static string FormatUnicodeHex(string ch)
    {
        if (string.IsNullOrEmpty(ch))
        {
            return "";
        }

        var enumerator = ch.EnumerateRunes();
        if (enumerator.MoveNext())
        {
            return $"U+{enumerator.Current.Value:X4}";
        }

        return "";
    }
}
