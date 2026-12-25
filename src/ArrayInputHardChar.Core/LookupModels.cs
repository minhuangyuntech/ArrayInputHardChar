namespace ArrayInputHardChar.Core;

public enum CodeKind
{
    Standard,
    Special,
    ShortCode1,
    ShortCode2,
    Symbol
}

public sealed record CodeEntry(
    string RawCode,
    CodeKind Kind,
    int CandidateOrder,
    int CandidateCount,
    string ArrayNotation,
    string KeyCaps,
    IReadOnlyList<KeyStep> Steps)
{
    public string CandidateHint
    {
        get
        {
            if (Kind is CodeKind.ShortCode1 or CodeKind.ShortCode2)
            {
                string sel = ArrayKeyMap.FormatCandidateKey(CandidateOrder);
                return $"第 {CandidateOrder} 字（按 {sel}）";
            }

            if (Kind == CodeKind.Special)
            {
                return "特別碼直出";
            }

            if (CandidateCount <= 1)
            {
                return "唯一候選";
            }

            return $"候選 {CandidateOrder}/{CandidateCount}";
        }
    }

    public string KindLabel => Kind switch
    {
        CodeKind.Standard => "標準拆碼",
        CodeKind.Special => "特別碼",
        CodeKind.ShortCode1 => "一級簡碼",
        CodeKind.ShortCode2 => "二級簡碼",
        CodeKind.Symbol => "符號表",
        _ => "編碼"
    };

    public string SummaryLine => Kind switch
    {
        CodeKind.ShortCode1 or CodeKind.ShortCode2 =>
            $"{KindLabel}：{ArrayNotation}（{KeyCaps}）{CandidateHint}",
        CodeKind.Special =>
            $"{KindLabel}：{ArrayNotation}（{KeyCaps}）",
        _ =>
            CandidateCount > 1
                ? $"{KindLabel}：{ArrayNotation}（{KeyCaps}，候選 {CandidateOrder}/{CandidateCount}）"
                : $"{KindLabel}：{ArrayNotation}（{KeyCaps}）"
    };
}

public sealed record CharLookupResult(
    string Character,
    string UnicodeHex,
    bool Found,
    IReadOnlyList<CodeEntry> StandardCodes,
    IReadOnlyList<CodeEntry> SpecialCodes,
    IReadOnlyList<CodeEntry> ShortCodes1,
    IReadOnlyList<CodeEntry> ShortCodes2,
    IReadOnlyList<CodeEntry> SymbolCodes)
{
    public CodeEntry? PrimaryCode =>
        StandardCodes.FirstOrDefault()
        ?? SpecialCodes.FirstOrDefault()
        ?? SymbolCodes.FirstOrDefault()
        ?? ShortCodes1.FirstOrDefault()
        ?? ShortCodes2.FirstOrDefault();

    public IEnumerable<CodeEntry> AllCodes =>
        StandardCodes
            .Concat(SpecialCodes)
            .Concat(ShortCodes1)
            .Concat(ShortCodes2)
            .Concat(SymbolCodes);

    public string FormatCopyText()
    {
        if (!Found)
        {
            return $"{Character}（{UnicodeHex}）：查無行列30字根";
        }

        var parts = new List<string>();
        if (StandardCodes.Count > 0)
        {
            parts.Add("標準 " + string.Join(" / ", StandardCodes.Select(c => $"{c.ArrayNotation}({c.KeyCaps})")));
        }
        if (SpecialCodes.Count > 0)
        {
            parts.Add("特別碼 " + string.Join(" / ", SpecialCodes.Select(c => $"{c.ArrayNotation}({c.KeyCaps})")));
        }
        if (ShortCodes1.Count > 0)
        {
            parts.Add("一級簡碼 " + string.Join(" / ", ShortCodes1.Select(c => $"{c.ArrayNotation}({c.KeyCaps})#{c.CandidateOrder}")));
        }
        if (ShortCodes2.Count > 0)
        {
            parts.Add("二級簡碼 " + string.Join(" / ", ShortCodes2.Select(c => $"{c.ArrayNotation}({c.KeyCaps})#{c.CandidateOrder}")));
        }
        if (SymbolCodes.Count > 0)
        {
            parts.Add("符號 " + string.Join(" / ", SymbolCodes.Select(c => $"{c.ArrayNotation}({c.KeyCaps})")));
        }

        return $"{Character}：{string.Join(" ｜ ", parts)}";
    }
}
