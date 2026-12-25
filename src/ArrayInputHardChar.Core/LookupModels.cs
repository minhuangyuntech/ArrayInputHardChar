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
    public string CandidateHint => GetCandidateHint(simplified: false);

    public string GetCandidateHint(bool simplified)
    {
        if (Kind is CodeKind.ShortCode1 or CodeKind.ShortCode2)
        {
            string sel = ArrayKeyMap.FormatCandidateKey(CandidateOrder);
            return simplified ? $"第 {CandidateOrder} 字（按 {sel}）" : $"第 {CandidateOrder} 字（按 {sel}）";
        }

        if (Kind == CodeKind.Special)
        {
            return simplified ? "特别码直出" : "特別碼直出";
        }

        if (CandidateCount <= 1)
        {
            return simplified ? "唯一候选" : "唯一候選";
        }

        return simplified ? $"候选 {CandidateOrder}/{CandidateCount}" : $"候選 {CandidateOrder}/{CandidateCount}";
    }

    public string KindLabel => GetKindLabel(simplified: false);

    public string GetKindLabel(bool simplified) => Kind switch
    {
        CodeKind.Standard => simplified ? "标准拆码" : "標準拆碼",
        CodeKind.Special => simplified ? "特别码" : "特別碼",
        CodeKind.ShortCode1 => simplified ? "一级简码" : "一級簡碼",
        CodeKind.ShortCode2 => simplified ? "二级简码" : "二級簡碼",
        CodeKind.Symbol => simplified ? "符号表" : "符號表",
        _ => simplified ? "编码" : "編碼"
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

public sealed record VariantCodeReference(
    string CounterpartChar,
    bool IsTraditionalCounterpart,
    CodeEntry PrimaryCode);

public sealed record CharLookupResult(
    string Character,
    string UnicodeHex,
    bool Found,
    IReadOnlyList<CodeEntry> StandardCodes,
    IReadOnlyList<CodeEntry> SpecialCodes,
    IReadOnlyList<CodeEntry> ShortCodes1,
    IReadOnlyList<CodeEntry> ShortCodes2,
    IReadOnlyList<CodeEntry> SymbolCodes,
    IReadOnlyList<VariantCodeReference>? CounterpartReferences = null,
    string? SourceCharacter = null)
{
    public IReadOnlyList<VariantCodeReference> Counterparts =>
        CounterpartReferences ?? Array.Empty<VariantCodeReference>();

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

    public string FormatCopyText(bool simplified = false)
    {
        if (!Found)
        {
            return simplified
                ? $"{Character}（{UnicodeHex}）：查无行列30字根"
                : $"{Character}（{UnicodeHex}）：查無行列30字根";
        }

        var parts = new List<string>();
        if (StandardCodes.Count > 0)
        {
            parts.Add((simplified ? "标准 " : "標準 ") + string.Join(" / ", StandardCodes.Select(c => $"{c.ArrayNotation}({c.KeyCaps})")));
        }
        if (SpecialCodes.Count > 0)
        {
            parts.Add((simplified ? "特别码 " : "特別碼 ") + string.Join(" / ", SpecialCodes.Select(c => $"{c.ArrayNotation}({c.KeyCaps})")));
        }
        if (ShortCodes1.Count > 0)
        {
            parts.Add((simplified ? "一级简码 " : "一級簡碼 ") + string.Join(" / ", ShortCodes1.Select(c => $"{c.ArrayNotation}({c.KeyCaps})#{c.CandidateOrder}")));
        }
        if (ShortCodes2.Count > 0)
        {
            parts.Add((simplified ? "二级简码 " : "二級簡碼 ") + string.Join(" / ", ShortCodes2.Select(c => $"{c.ArrayNotation}({c.KeyCaps})#{c.CandidateOrder}")));
        }
        if (SymbolCodes.Count > 0)
        {
            parts.Add((simplified ? "符号 " : "符號 ") + string.Join(" / ", SymbolCodes.Select(c => $"{c.ArrayNotation}({c.KeyCaps})")));
        }
        foreach (var cp in Counterparts)
        {
            string tag = cp.IsTraditionalCounterpart
                ? (simplified ? $"繁码({cp.CounterpartChar}) " : $"對應繁體({cp.CounterpartChar}) ")
                : (simplified ? $"简形({cp.CounterpartChar}) " : $"對應簡體({cp.CounterpartChar}) ");
            parts.Add($"{tag}{cp.PrimaryCode.ArrayNotation}({cp.PrimaryCode.KeyCaps})");
        }

        return $"{Character}：{string.Join(" ｜ ", parts)}";
    }
}
