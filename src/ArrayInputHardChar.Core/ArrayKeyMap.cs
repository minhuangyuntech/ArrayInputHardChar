namespace ArrayInputHardChar.Core;

public sealed record ArrayKeyInfo(
    char RawKey,
    string KeyCap,
    int RowIndex,
    int ColIndex,
    string ColumnDigit,
    string RowArrow,
    string ArrayNotation,
    string BasicStroke,
    string SampleRadicals)
{
    public string TooltipText =>
        $"鍵盤 {KeyCap} ＝ 行列 {ArrayNotation}（基本筆形 {ColumnDigit}:{BasicStroke}）\n代表字根：{SampleRadicals}";
}

public sealed record KeyStep(
    int StepNumber,
    char RawKey,
    string KeyCap,
    string ArrayNotation,
    string BasicStroke,
    string SampleRadicals,
    bool IsArrayKey);

public static class ArrayKeyMap
{
    private static readonly ArrayKeyInfo[] AllKeysInternal =
    [
        // Row 0: 上排 (↑)
        new('q', "Q", 0, 0, "1", "↑", "1↑", "一 橫", "工 七 車"),
        new('w', "W", 0, 1, "2", "↑", "2↑", "乙 逆", "女"),
        new('e', "E", 0, 2, "3", "↑", "3↑", "丨 直", "門 止 鬥"),
        new('r', "R", 0, 3, "4", "↑", "4↑", "十 正交", "土 士 廿"),
        new('t', "T", 0, 4, "5", "↑", "5↑", "┐ 順彎", "（單鍵：的）"),
        new('y', "Y", 0, 5, "6", "↑", "6↑", "丶 點", "立 言"),
        new('u', "U", 0, 6, "7", "↑", "7↑", "ㄇ 蓋", "月 皿"),
        new('i', "I", 0, 7, "8", "↑", "8↑", "八 八人", "金 半"),
        new('o', "O", 0, 8, "9", "↑", "9↑", "丿 撇", "手 斤 臼"),
        new('p', "P", 0, 9, "0", "↑", "0↑", "口 方框", "日 曰 田"),

        // Row 1: 中排 (‐)
        new('a', "A", 1, 0, "1", "‐", "1‐", "一 橫", "一"),
        new('s', "S", 1, 1, "2", "‐", "2‐", "乙 逆", "乙"),
        new('d', "D", 1, 2, "3", "‐", "3‐", "丨 直", "山 片"),
        new('f', "F", 1, 3, "4", "‐", "4‐", "十 正交", "十"),
        new('g', "G", 1, 4, "5", "‐", "5‐", "┐ 順彎", "石 戶"),
        new('h', "H", 1, 5, "6", "‐", "6‐", "丶 點", "方"),
        new('j', "J", 1, 6, "7", "‐", "7‐", "ㄇ 蓋", "目 刀 角"),
        new('k', "K", 1, 7, "8", "‐", "8‐", "八 八人", "人 入 八"),
        new('l', "L", 1, 8, "9", "‐", "9‐", "丿 撇", "竹"),
        new(';', ";", 1, 9, "0", "‐", "0‐", "口 方框", "口"),

        // Row 2: 下排 (↓)
        new('z', "Z", 2, 0, "1", "↓", "1↓", "一 橫", "雨 大 夫"),
        new('x', "X", 2, 1, "2", "↓", "2↓", "乙 逆", "風 糸"),
        new('c', "C", 2, 2, "3", "↓", "3↓", "丨 直", "小 卜 水"),
        new('v', "V", 2, 3, "4", "↓", "4↓", "十 正交", "木"),
        new('b', "B", 2, 4, "5", "↓", "5↓", "┐ 順彎", "又 力"),
        new('n', "N", 2, 5, "6", "↓", "6↓", "丶 點", "之 心"),
        new('m', "M", 2, 6, "7", "↓", "7↓", "ㄇ 蓋", "貝 夕"),
        new(',', ",", 2, 7, "8", "↓", "8↓", "八 八人", "火 米"),
        new('.', ".", 2, 8, "9", "↓", "9↓", "丿 撇", "身"),
        new('/', "/", 2, 9, "0", "↓", "0↓", "口 方框", "四 虫"),
    ];

    private static readonly Dictionary<char, ArrayKeyInfo> KeyByRaw =
        AllKeysInternal.ToDictionary(k => k.RawKey);

    public static IReadOnlyList<ArrayKeyInfo> AllKeys => AllKeysInternal;

    public static IReadOnlyList<ArrayKeyInfo> GetRow(int rowIndex) =>
        AllKeysInternal.Where(k => k.RowIndex == rowIndex).ToArray();

    public static bool TryGetKey(char rawKey, out ArrayKeyInfo info) =>
        KeyByRaw.TryGetValue(char.ToLowerInvariant(rawKey), out info!);

    public static IReadOnlyList<KeyStep> ParseSteps(string rawCode)
    {
        if (string.IsNullOrEmpty(rawCode))
        {
            return Array.Empty<KeyStep>();
        }

        var steps = new List<KeyStep>(rawCode.Length);
        int idx = 1;
        foreach (char c in rawCode)
        {
            char lower = char.ToLowerInvariant(c);
            if (KeyByRaw.TryGetValue(lower, out var info))
            {
                steps.Add(new KeyStep(
                    idx++,
                    info.RawKey,
                    info.KeyCap,
                    info.ArrayNotation,
                    info.BasicStroke,
                    info.SampleRadicals,
                    true));
            }
            else
            {
                string upper = c.ToString().ToUpperInvariant();
                steps.Add(new KeyStep(
                    idx++,
                    lower,
                    upper,
                    upper,
                    "數字/符號鍵",
                    upper,
                    false));
            }
        }

        return steps;
    }

    public static string FormatArrayNotation(string rawCode) =>
        string.Join(" ", ParseSteps(rawCode).Select(s => s.ArrayNotation));

    public static string FormatKeyCaps(string rawCode) =>
        string.Join(" ", ParseSteps(rawCode).Select(s => s.KeyCap));

    public static string FormatCandidateKey(int candidateOrder)
    {
        if (candidateOrder <= 0)
        {
            return "";
        }

        return candidateOrder == 10 ? "0" : candidateOrder.ToString();
    }
}
