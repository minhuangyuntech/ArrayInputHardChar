using System.Diagnostics;
using ArrayInputHardChar.Core;

int passed = 0;
int failed = 0;

void Assert(bool condition, string message)
{
    if (!condition)
    {
        throw new Exception(message);
    }
}

void RunTest(string name, Action test)
{
    try
    {
        test();
        passed++;
        Console.WriteLine($"[PASS] {name}");
    }
    catch (Exception ex)
    {
        failed++;
        Console.WriteLine($"[FAIL] {name}: {ex.Message}");
    }
}

string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
string dataDir = Path.Combine(repoRoot, "data");

var sw = Stopwatch.StartNew();
var service = ArrayLookupService.LoadFromDirectory(dataDir);
sw.Stop();
Console.WriteLine($"Loaded {service.UniqueCharacterCount:N0} chars / {service.TotalEntryCount:N0} entries in {sw.ElapsedMilliseconds} ms.");

RunTest("KeyMap_HasExactly30KeysAndValidNotations", () =>
{
    Assert(ArrayKeyMap.AllKeys.Count == 30, $"Expected 30 keys, got {ArrayKeyMap.AllKeys.Count}");
    Assert(ArrayKeyMap.FormatArrayNotation("vof.") == "4↓ 9↑ 4‐ 9↓", $"Unexpected notation: {ArrayKeyMap.FormatArrayNotation("vof.")}");
    Assert(ArrayKeyMap.FormatKeyCaps("vof.") == "V O F .", $"Unexpected keycaps: {ArrayKeyMap.FormatKeyCaps("vof.")}");
    Assert(ArrayKeyMap.FormatArrayNotation("w1") == "2↑ 1", $"Unexpected symbol notation: {ArrayKeyMap.FormatArrayNotation("w1")}");
    Assert(ArrayKeyMap.FormatCandidateKey(10) == "0", "Candidate 10 should map to key '0'");
});

RunTest("Dictionary_CoversFullUnicode18BigDataset", () =>
{
    Assert(service.UniqueCharacterCount > 100_000, $"Expected > 100,000 chars, got {service.UniqueCharacterCount}");
    Assert(sw.ElapsedMilliseconds < 5000, $"Loading took too long: {sw.ElapsedMilliseconds} ms");
});

RunTest("HardChar_Yu_StandardCodeCorrect", () =>
{
    var res = service.LookupChar("鬱");
    Assert(res.Found, "鬱 should be found");
    Assert(res.UnicodeHex == "U+9B31", $"Unexpected unicode: {res.UnicodeHex}");
    Assert(res.StandardCodes.Any(c => c.RawCode == "vof."), "鬱 should have standard code vof.");
    Assert(res.PrimaryCode?.ArrayNotation == "4↓ 9↑ 4‐ 9↓", $"Unexpected primary notation: {res.PrimaryCode?.ArrayNotation}");
});

RunTest("HardChar_Gui_HasPrimaryAndAlternates", () =>
{
    var res = service.LookupChar("龜");
    Assert(res.Found, "龜 should be found");
    Assert(res.StandardCodes.Count >= 2, $"Expected alternates for 龜, got {res.StandardCodes.Count}");
    Assert(res.StandardCodes[0].RawCode == "jja.", $"Unexpected primary code for 龜: {res.StandardCodes[0].RawCode}");
    Assert(res.ShortCodes2.Any(c => c.RawCode == "jj"), "龜 should have 2-key shortcode jj");
});

RunTest("CommonChar_De_SeparatesStandardSpecialShortcode", () =>
{
    var res = service.LookupChar("的");
    Assert(res.StandardCodes.Any(c => c.RawCode == "lplh"), "的 should have standard code lplh");
    Assert(res.SpecialCodes.Any(c => c.RawCode == "t"), "的 should have special code t");
    Assert(!res.StandardCodes.Any(c => c.RawCode == "t"), "Special code t should not be duplicated in StandardCodes");
    Assert(res.ShortCodes1.Any(c => c.RawCode == "l" && c.CandidateOrder >= 1), "的 should have 1-key shortcode l");
});

RunTest("CommonChar_Zai_SeparatesSpecialAndShortcodes", () =>
{
    var res = service.LookupChar("在");
    Assert(res.StandardCodes.Any(c => c.RawCode == "zdr"), "在 should have standard code zdr");
    Assert(res.SpecialCodes.Any(c => c.RawCode == "dr"), "在 should have special code dr");
    Assert(!res.StandardCodes.Any(c => c.RawCode == "dr"), "Special code dr should not be duplicated in StandardCodes");
    Assert(res.ShortCodes1.Any(c => c.RawCode == "z"), "在 should have 1-key shortcode z");
    Assert(res.ShortCodes2.Any(c => c.RawCode == "zd"), "在 should have 2-key shortcode zd");
});

RunTest("SimplifiedChar_SupportedInBigTable", () =>
{
    var res = service.LookupChar("体");
    Assert(res.Found, "簡體字 体 should be found");
    Assert(res.StandardCodes.Any(c => c.RawCode == "kva"), "体 should have code kva");
});

RunTest("SurrogatePair_ExtBChar_HandledByRune", () =>
{
    var results = service.LookupText("測試𨑨字");
    Assert(results.Count == 4, $"Expected 4 runes, got {results.Count}");
    var extChar = results[2];
    Assert(extChar.Character == "𨑨", $"Expected 𨑨, got {extChar.Character}");
    Assert(extChar.UnicodeHex == "U+28468", $"Expected U+28468, got {extChar.UnicodeHex}");
    Assert(extChar.Found && extChar.StandardCodes.Any(c => c.RawCode == "pni"), "𨑨 should map to pni");
});

RunTest("LookupText_FiltersAsciiAndSupportsDedupToggle", () =>
{
    var deduped = service.LookupText("Hello 鬱鬱寡歡 2026!", deduplicate: true);
    Assert(deduped.Count == 3, $"Expected 3 deduped chars, got {deduped.Count}");
    Assert(string.Concat(deduped.Select(r => r.Character)) == "鬱寡歡", "Unexpected deduped sequence");

    var raw = service.LookupText("鬱鬱寡歡", deduplicate: false);
    Assert(raw.Count == 4, $"Expected 4 non-deduped chars, got {raw.Count}");
});

RunTest("UnknownChar_ReturnsNotFoundCleanly", () =>
{
    var res = service.LookupChar("🚀");
    Assert(!res.Found, "Emoji 🚀 should not be found");
    Assert(res.UnicodeHex == "U+1F680", $"Unexpected unicode: {res.UnicodeHex}");
    Assert(res.FormatCopyText().Contains("查無行列30字根"), "Copy text should clearly indicate not found");
});

RunTest("UserDataStore_SaveLoadFavoritesAndHistory", () =>
{
    string tempFile = Path.Combine(Path.GetTempPath(), $"array_test_{Guid.NewGuid():N}.json");
    try
    {
        var store = new UserDataStore(tempFile);
        var state = store.Load();
        Assert(state.Topmost, "Default Topmost should be true");
        Assert(!state.ClipboardWatchEnabled, "Default ClipboardWatchEnabled should be false");

        Assert(UserDataStore.ToggleFavorite(state, "鬱"), "First toggle should add favorite");
        Assert(!UserDataStore.ToggleFavorite(state, "鬱"), "Second toggle should remove favorite");
        UserDataStore.ToggleFavorite(state, "龜");
        UserDataStore.AddHistory(state, ["鬱", "龜", "囊"]);
        UserDataStore.AddHistory(state, ["鬱"]);

        state.WindowWidth = 480;
        store.Save(state);

        var reloaded = store.Load();
        Assert(reloaded.WindowWidth == 480, "Width should persist");
        Assert(reloaded.Favorites.SequenceEqual(["龜"]), "Favorites should persist");
        Assert(reloaded.RecentHistory.SequenceEqual(["鬱", "龜", "囊"]), $"Unexpected history order: {string.Join(",", reloaded.RecentHistory)}");

        int addedCount = UserDataStore.AddFavorites(reloaded, ["鬱", "龜", "囊"]);
        Assert(addedCount == 2, $"Expected 2 new favorites added, got {addedCount}");
        Assert(reloaded.Favorites.SequenceEqual(["鬱", "囊", "龜"]), "Batch add should prepend new chars without duplicates");
    }
    finally
    {
        if (File.Exists(tempFile)) File.Delete(tempFile);
    }
});

RunTest("HardCharQuickSearch_MatchesByCharKeyCapAndArrayNotation", () =>
{
    var hardList = new[] { "鬱", "龜", "囊", "在", "的" };

    // Empty filter returns all
    Assert(service.FilterHardChars(hardList, "").Count == 5, "Empty filter should return all 5 hard chars");

    // Filter by Chinese character
    var byChar = service.FilterHardChars(hardList, "鬱");
    Assert(byChar.Count == 1 && byChar[0].Character == "鬱", "Should match 鬱 directly");

    // Filter by keyboard letters (case-insensitive)
    var byKey = service.FilterHardChars(hardList, "VOF");
    Assert(byKey.Count == 1 && byKey[0].Character == "鬱", "Should match 鬱 by keycaps VOF");

    // Filter by Array notation using ASCII hyphen '7-' matching Unicode '7‐'
    var byNotation = service.FilterHardChars(hardList, "7-7-");
    Assert(byNotation.Any(r => r.Character == "龜"), "Should match 龜 by Array notation 7-7-");

    // Filter by special code
    var bySpecial = service.FilterHardChars(hardList, "dr");
    Assert(bySpecial.Any(r => r.Character == "在"), "Should match 在 by special code dr");
});

RunTest("SimplifiedMode_ConvertsAndProvidesTraditionalCounterpartCode", () =>
{
    Assert(service.VariantConverter.TraditionalToSimplifiedCount > 4000, "OpenCC TSCharacters should be loaded");
    Assert(service.VariantConverter.SimplifiedToTraditionalCount > 3000, "OpenCC STCharacters should be loaded");

    // Traditional input '龜' in Simplified mode -> displays '龟' with simplified code AND Traditional '龜' counterpart code
    var gui = service.LookupChar("龜", simplifiedMode: true);
    Assert(gui.Character == "龟", $"Expected 龟, got {gui.Character}");
    Assert(gui.SourceCharacter == "龜", $"Expected SourceCharacter 龜, got {gui.SourceCharacter}");
    Assert(gui.Found && gui.PrimaryCode is not null, "龟 should have simplified Array30 code");
    Assert(gui.Counterparts.Any(c => c.CounterpartChar == "龜" && c.PrimaryCode.RawCode == "jja."),
        "Simplified 龟 should include Traditional 龜 (jja.) counterpart reference");

    // Simplified input '国' in Traditional mode -> also shows Traditional '國' counterpart reference
    var guoTradMode = service.LookupChar("国", simplifiedMode: false);
    Assert(guoTradMode.Character == "国", "Traditional mode keeps entered char");
    Assert(guoTradMode.Counterparts.Any(c => c.CounterpartChar == "國"), "Simplified input in Trad mode should show 國 counterpart");

    // Hard-char quick search works across T/S forms (searching '龟' finds '龜' in hard list and vice versa)
    var hardList = new[] { "鬱", "龜", "國" };
    var foundBySimp = service.FilterHardChars(hardList, "龟", simplifiedMode: true);
    Assert(foundBySimp.Count == 1 && foundBySimp[0].Character == "龟", "Searching 龟 should find 龜 in hard list");
    var foundByTradCode = service.FilterHardChars(hardList, "jja", simplifiedMode: true);
    Assert(foundByTradCode.Count == 1 && foundByTradCode[0].Character == "龟", "Searching Traditional code jja should find 龟 in Simplified mode");
});

RunTest("PracticeEvaluator_ValidatesStandardAlternateSpecialAndCounterpart", () =>
{
    var yu = service.LookupChar("鬱");
    var okYu = ArrayPracticeEvaluator.Evaluate(yu, "VOF.");
    Assert(okYu.IsCorrect && okYu.MatchedCode?.RawCode == "vof.", "Upper-case VOF. should pass for 鬱");

    var fullwidthPunct = ArrayPracticeEvaluator.Evaluate(yu, "vof。");
    Assert(fullwidthPunct.IsCorrect, "Fullwidth 。 should normalize to . and pass for 鬱");

    var wrongYu = ArrayPracticeEvaluator.Evaluate(yu, "vofa");
    Assert(!wrongYu.IsCorrect, "Wrong code vofa should fail for 鬱");

    var gui = service.LookupChar("龜");
    var altGui = ArrayPracticeEvaluator.Evaluate(gui, "jjat");
    Assert(altGui.IsCorrect && altGui.MatchedLabel.Contains("容錯"), "Alternate code jjat should pass as 容錯拆碼");

    var zai = service.LookupChar("在");
    var specZai = ArrayPracticeEvaluator.Evaluate(zai, "dr");
    Assert(specZai.IsCorrect && specZai.MatchedLabel.Contains("特別"), "Special code dr should pass for 在");

    var guiSimp = service.LookupChar("龜", simplifiedMode: true);
    var tradInSimp = ArrayPracticeEvaluator.Evaluate(guiSimp, "jja.", simplifiedMode: true);
    Assert(tradInSimp.IsCorrect && tradInSimp.MatchedLabel.Contains("繁码打简"), "Traditional code jja. should pass for 龟 in Simplified mode");
});

RunTest("PracticeDeck_NavigationStreakAndMasteredRemoval", () =>
{
    var deck = new PracticeDeck();
    deck.Reset(["鬱", "龜", "囊"], shuffle: false);
    Assert(deck.Count == 3 && deck.CurrentCharacter == "鬱", "Initial deck should start at 鬱");

    deck.RecordAttempt(false);
    Assert(deck.AttemptCount == 1 && deck.CurrentStreak == 0, "Wrong attempt resets streak");

    deck.RecordAttempt(true);
    Assert(deck.CorrectCount == 1 && deck.CurrentStreak == 1 && deck.CurrentAnsweredCorrectly, "Correct attempt increments score and streak");

    string? removed = deck.RemoveCurrentAsMastered();
    Assert(removed == "鬱", "Should remove 鬱");
    Assert(deck.Count == 2 && deck.CurrentCharacter == "龜" && deck.MasteredRemovedCount == 1, "Deck should advance cleanly to 龜");

    deck.MoveNext();
    Assert(deck.CurrentCharacter == "囊", "MoveNext should advance to 囊");

    deck.MoveNext();
    Assert(deck.CurrentCharacter == "龜", "MoveNext should wrap around to 龜");
});

Console.WriteLine();
Console.WriteLine($"Summary: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;
