namespace ArrayInputHardChar.Core;

public sealed record PracticeEvaluationResult(
    bool IsCorrect,
    string MatchedLabel,
    CodeEntry? MatchedCode,
    string NormalizedInput);

public static class ArrayPracticeEvaluator
{
    public static PracticeEvaluationResult Evaluate(
        CharLookupResult target,
        string? rawUserInput,
        bool simplifiedMode = false)
    {
        string normalized = NormalizeKeyInput(rawUserInput);
        if (normalized.Length == 0 || !target.Found)
        {
            return new PracticeEvaluationResult(false, string.Empty, null, normalized);
        }

        // 1. Standard codes (primary or alternate/容錯)
        for (int i = 0; i < target.StandardCodes.Count; i++)
        {
            var code = target.StandardCodes[i];
            if (string.Equals(code.RawCode, normalized, StringComparison.OrdinalIgnoreCase))
            {
                string label = i == 0
                    ? (simplifiedMode ? "标准拆码" : "標準拆碼")
                    : (simplifiedMode ? "容错拆码" : "容錯拆碼");
                return new PracticeEvaluationResult(true, label, code, normalized);
            }
        }

        // 2. Special codes
        foreach (var code in target.SpecialCodes)
        {
            if (string.Equals(code.RawCode, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return new PracticeEvaluationResult(
                    true,
                    simplifiedMode ? "特别码" : "特別碼",
                    code,
                    normalized);
            }
        }

        // 3. Symbol codes
        foreach (var code in target.SymbolCodes)
        {
            if (string.Equals(code.RawCode, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return new PracticeEvaluationResult(
                    true,
                    simplifiedMode ? "符号码" : "符號碼",
                    code,
                    normalized);
            }
        }

        // 4. Counterpart Traditional codes (繁碼打簡)
        foreach (var cp in target.Counterparts)
        {
            if (string.Equals(cp.PrimaryCode.RawCode, normalized, StringComparison.OrdinalIgnoreCase))
            {
                string label = simplifiedMode
                    ? $"繁码打简（{cp.CounterpartChar}）"
                    : $"對應繁體（{cp.CounterpartChar}）";
                return new PracticeEvaluationResult(true, label, cp.PrimaryCode, normalized);
            }
        }

        return new PracticeEvaluationResult(false, string.Empty, null, normalized);
    }

    public static string NormalizeKeyInput(string? rawInput)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return string.Empty;
        }

        // Strip spaces/newlines and map fullwidth punctuation occasionally typed by mistake
        var chars = new List<char>(rawInput.Length);
        foreach (char c in rawInput)
        {
            if (char.IsWhiteSpace(c))
            {
                continue;
            }

            char mapped = c switch
            {
                '；' => ';',
                '，' => ',',
                '。' => '.',
                '／' => '/',
                _ => char.ToLowerInvariant(c)
            };
            chars.Add(mapped);
        }

        return new string(chars.ToArray());
    }
}

public sealed class PracticeDeck
{
    private readonly List<string> _queue = new();
    private int _currentIndex;

    public IReadOnlyList<string> Queue => _queue;
    public int Count => _queue.Count;
    public int CurrentIndex => _queue.Count == 0 ? -1 : _currentIndex;
    public string? CurrentCharacter => (_currentIndex >= 0 && _currentIndex < _queue.Count) ? _queue[_currentIndex] : null;
    public bool IsEmpty => _queue.Count == 0;

    public int CorrectCount { get; private set; }
    public int AttemptCount { get; private set; }
    public int CurrentStreak { get; private set; }
    public int MasteredRemovedCount { get; private set; }
    public bool ShuffleEnabled { get; private set; }

    public int RevealedHintSteps { get; set; }
    public bool AnswerRevealed { get; set; }
    public bool CurrentAnsweredCorrectly { get; set; }

    public void Reset(IEnumerable<string> characters, bool shuffle, Random? rng = null)
    {
        ShuffleEnabled = shuffle;
        _queue.Clear();
        foreach (string ch in characters)
        {
            if (!string.IsNullOrWhiteSpace(ch) && !_queue.Contains(ch))
            {
                _queue.Add(ch);
            }
        }

        if (shuffle && _queue.Count > 1)
        {
            rng ??= Random.Shared;
            for (int i = _queue.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (_queue[i], _queue[j]) = (_queue[j], _queue[i]);
            }
        }

        _currentIndex = 0;
        CorrectCount = 0;
        AttemptCount = 0;
        CurrentStreak = 0;
        MasteredRemovedCount = 0;
        ResetQuestionState();
    }

    public void SyncWithFavorites(IReadOnlyList<string> favorites)
    {
        var favSet = new HashSet<string>(favorites, StringComparer.Ordinal);
        string? previousChar = CurrentCharacter;

        _queue.RemoveAll(c => !favSet.Contains(c));
        foreach (string ch in favorites)
        {
            if (!_queue.Contains(ch))
            {
                _queue.Add(ch);
            }
        }

        if (_queue.Count == 0)
        {
            _currentIndex = 0;
            ResetQuestionState();
            return;
        }

        if (previousChar is not null)
        {
            int idx = _queue.IndexOf(previousChar);
            if (idx >= 0)
            {
                _currentIndex = idx;
                return;
            }
        }

        if (_currentIndex >= _queue.Count)
        {
            _currentIndex = 0;
        }
        ResetQuestionState();
    }

    public void RecordAttempt(bool isCorrect)
    {
        AttemptCount++;
        if (isCorrect)
        {
            if (!CurrentAnsweredCorrectly)
            {
                CorrectCount++;
                CurrentStreak++;
            }
            CurrentAnsweredCorrectly = true;
        }
        else
        {
            CurrentStreak = 0;
        }
    }

    public bool MoveNext()
    {
        if (_queue.Count == 0)
        {
            return false;
        }

        _currentIndex = (_currentIndex + 1) % _queue.Count;
        ResetQuestionState();
        return true;
    }

    public bool MovePrevious()
    {
        if (_queue.Count == 0)
        {
            return false;
        }

        _currentIndex = (_currentIndex - 1 + _queue.Count) % _queue.Count;
        ResetQuestionState();
        return true;
    }

    public string? RemoveCurrentAsMastered()
    {
        if (CurrentCharacter is null)
        {
            return null;
        }

        string removed = _queue[_currentIndex];
        _queue.RemoveAt(_currentIndex);
        MasteredRemovedCount++;

        if (_queue.Count == 0)
        {
            _currentIndex = 0;
        }
        else if (_currentIndex >= _queue.Count)
        {
            _currentIndex = 0;
        }

        ResetQuestionState();
        return removed;
    }

    public void ResetQuestionState()
    {
        RevealedHintSteps = 0;
        AnswerRevealed = false;
        CurrentAnsweredCorrectly = false;
    }
}
