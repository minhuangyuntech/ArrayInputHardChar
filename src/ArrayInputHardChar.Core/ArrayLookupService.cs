using System.Text;

namespace ArrayInputHardChar.Core;

public sealed class ArrayLookupService
{
    private readonly Dictionary<string, List<CodeEntry>> _standardByChar = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<CodeEntry>> _specialByChar = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<CodeEntry>> _short1ByChar = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<CodeEntry>> _short2ByChar = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<CodeEntry>> _symbolByChar = new(StringComparer.Ordinal);

    public ChineseVariantConverter VariantConverter { get; private set; } = ChineseVariantConverter.Empty;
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
        var converter = ChineseVariantConverter.LoadFromDirectory(dataDirectory);

        return Build(mainEntries, shortEntries, specialEntries, converter);
    }

    public static ArrayLookupService Build(
        IReadOnlyList<CinRawEntry> mainEntries,
        IReadOnlyList<CinRawEntry> shortEntries,
        IReadOnlyList<CinRawEntry> specialEntries,
        ChineseVariantConverter? variantConverter = null)
    {
        var service = new ArrayLookupService
        {
            VariantConverter = variantConverter ?? ChineseVariantConverter.Empty
        };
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

        foreach (var entry in specialEntries)
        {
            specialPairs.Add((entry.Code, entry.Character));
            AddUniqueCode(_specialByChar, entry.Character, CreateEntry(entry.Code, CodeKind.Special, 1, 1));
            uniqueChars.Add(entry.Character);
        }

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

            if (specialPairs.Contains((entry.Code, entry.Character)))
            {
                continue;
            }

            if (entry.Code == "t" && entry.Character == "的")
            {
                AddUniqueCode(_specialByChar, entry.Character, CreateEntry(entry.Code, CodeKind.Special, 1, 1));
                continue;
            }

            if (IsSymbolTableCode(entry.Code))
            {
                AddUniqueCode(_symbolByChar, entry.Character, CreateEntry(entry.Code, CodeKind.Symbol, order, total));
            }
            else
            {
                AddUniqueCode(_standardByChar, entry.Character, CreateEntry(entry.Code, CodeKind.Standard, order, total));
            }
        }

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

    public CharLookupResult LookupChar(string singleCharacter, bool simplifiedMode = false)
    {
        string targetChar = simplifiedMode
            ? VariantConverter.ToSimplifiedChar(singleCharacter)
            : singleCharacter;

        string? sourceChar = !string.Equals(targetChar, singleCharacter, StringComparison.Ordinal)
            ? singleCharacter
            : null;

        var raw = LookupCharExact(targetChar);
        var counterparts = BuildCounterpartReferences(targetChar, sourceChar, raw.PrimaryCode, simplifiedMode);

        return raw with
        {
            CounterpartReferences = counterparts,
            SourceCharacter = sourceChar
        };
    }

    private CharLookupResult LookupCharExact(string ch)
    {
        var standard = GetList(_standardByChar, ch);
        var special = GetList(_specialByChar, ch);
        var short1 = GetList(_short1ByChar, ch);
        var short2 = GetList(_short2ByChar, ch);
        var symbol = GetList(_symbolByChar, ch);

        bool found = standard.Count > 0 || special.Count > 0 || short1.Count > 0 || short2.Count > 0 || symbol.Count > 0;
        string unicodeHex = FormatUnicodeHex(ch);

        return new CharLookupResult(
            ch,
            unicodeHex,
            found,
            standard,
            special,
            short1,
            short2,
            symbol);
    }

    private IReadOnlyList<VariantCodeReference> BuildCounterpartReferences(
        string displayedChar,
        string? sourceChar,
        CodeEntry? displayedPrimaryCode,
        bool simplifiedMode)
    {
        var refs = new List<VariantCodeReference>();
        var seen = new HashSet<string>(StringComparer.Ordinal) { displayedChar };

        void TryAddCounterpart(string candidateChar, bool isTraditional)
        {
            if (refs.Count >= 2 || !seen.Add(candidateChar))
            {
                return;
            }

            var candidateResult = LookupCharExact(candidateChar);
            var primary = candidateResult.PrimaryCode;
            if (primary is null)
            {
                return;
            }

            // Skip redundant reference if both forms have identical primary code
            if (displayedPrimaryCode is not null &&
                string.Equals(primary.RawCode, displayedPrimaryCode.RawCode, StringComparison.Ordinal))
            {
                return;
            }

            refs.Add(new VariantCodeReference(candidateChar, isTraditional, primary));
        }

        if (simplifiedMode)
        {
            // In Simplified mode, always prioritize the Traditional counterpart (繁碼打簡 reference).
            if (sourceChar is not null)
            {
                TryAddCounterpart(sourceChar, isTraditional: true);
            }
            foreach (string trad in VariantConverter.GetTraditionalCounterparts(displayedChar))
            {
                TryAddCounterpart(trad, isTraditional: true);
            }
        }
        else
        {
            // In Traditional mode:
            // If user pasted a Simplified char (e.g. 国 / 体 / 龟), show its Traditional counterpart(s) as 繁碼 reference.
            foreach (string trad in VariantConverter.GetTraditionalCounterparts(displayedChar))
            {
                TryAddCounterpart(trad, isTraditional: true);
            }
        }

        return refs;
    }

    public IReadOnlyList<CharLookupResult> LookupText(
        string? inputText,
        bool deduplicate = true,
        int maxChars = 120,
        bool simplifiedMode = false)
    {
        if (string.IsNullOrWhiteSpace(inputText))
        {
            return Array.Empty<CharLookupResult>();
        }

        var results = new List<CharLookupResult>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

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

            if (rune.Value <= 0x7F && Rune.IsLetterOrDigit(rune))
            {
                continue;
            }

            string ch = rune.ToString();
            string dedupKey = simplifiedMode ? VariantConverter.ToSimplifiedChar(ch) : ch;
            if (deduplicate && !seen.Add(dedupKey))
            {
                continue;
            }

            results.Add(LookupChar(ch, simplifiedMode));
            if (results.Count >= maxChars)
            {
                break;
            }
        }

        return results;
    }

    public IReadOnlyList<CharLookupResult> FilterHardChars(
        IReadOnlyList<string> hardChars,
        string? filterQuery,
        bool simplifiedMode = false)
    {
        if (hardChars.Count == 0)
        {
            return Array.Empty<CharLookupResult>();
        }

        var allResults = hardChars.Select(ch => LookupChar(ch, simplifiedMode)).ToList();
        if (string.IsNullOrWhiteSpace(filterQuery))
        {
            return allResults;
        }

        string trimmed = filterQuery.Trim();
        string normalizedQuery = NormalizeSearchToken(trimmed);
        var queryRunes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rune in trimmed.EnumerateRunes())
        {
            string s = rune.ToString();
            queryRunes.Add(s);
            queryRunes.Add(VariantConverter.ToSimplifiedChar(s));
            foreach (string trad in VariantConverter.GetTraditionalCounterparts(s))
            {
                queryRunes.Add(trad);
            }
        }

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

        if (item.SourceCharacter is not null && queryRunes.Contains(item.SourceCharacter))
        {
            return true;
        }

        if (item.Counterparts.Any(cp => queryRunes.Contains(cp.CounterpartChar)))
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

        IEnumerable<CodeEntry> searchableCodes = item.AllCodes
            .Concat(item.Counterparts.Select(cp => cp.PrimaryCode));

        foreach (var code in searchableCodes)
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
