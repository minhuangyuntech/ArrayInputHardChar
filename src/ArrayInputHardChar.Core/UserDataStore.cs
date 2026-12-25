using System.Text.Json;

namespace ArrayInputHardChar.Core;

public sealed class AppUserState
{
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double WindowWidth { get; set; } = 520;
    public double WindowHeight { get; set; } = 700;
    public bool Topmost { get; set; } = true;
    public double WindowOpacity { get; set; } = 0.97;
    public bool ClipboardWatchEnabled { get; set; } = false;
    public bool ShowKeyboard { get; set; } = true;
    public bool DeduplicateChars { get; set; } = true;
    public bool HardCharQuickMode { get; set; } = true;
    public bool UseSimplifiedChinese { get; set; } = false;
    public List<string> Favorites { get; set; } = new();
    public List<string> RecentHistory { get; set; } = new();
}

public sealed class UserDataStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public string FilePath { get; }

    public UserDataStore(string? customFilePath = null)
    {
        if (!string.IsNullOrWhiteSpace(customFilePath))
        {
            FilePath = customFilePath;
        }
        else
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ArrayInputHardChar");
            FilePath = Path.Combine(dir, "state.json");
        }
    }

    public AppUserState Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                string json = File.ReadAllText(FilePath);
                var state = JsonSerializer.Deserialize<AppUserState>(json, JsonOptions);
                if (state is not null)
                {
                    state.Favorites ??= new List<string>();
                    state.RecentHistory ??= new List<string>();
                    state.WindowWidth = Math.Clamp(state.WindowWidth, 430, 1280);
                    state.WindowHeight = Math.Clamp(state.WindowHeight, 460, 1400);
                    state.WindowOpacity = Math.Clamp(state.WindowOpacity, 0.65, 1.0);
                    return state;
                }
            }
        }
        catch
        {
            // Fall back to clean defaults if state file is corrupt.
        }

        return new AppUserState();
    }

    public void Save(AppUserState state)
    {
        try
        {
            string? dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonSerializer.Serialize(state, JsonOptions);
            File.WriteAllText(FilePath, json);
        }
        catch
        {
            // Best-effort persistence.
        }
    }

    public static void AddHistory(AppUserState state, IEnumerable<string> characters, int maxItems = 36)
    {
        foreach (string ch in characters.Reverse())
        {
            if (string.IsNullOrWhiteSpace(ch))
            {
                continue;
            }

            state.RecentHistory.Remove(ch);
            state.RecentHistory.Insert(0, ch);
        }

        if (state.RecentHistory.Count > maxItems)
        {
            state.RecentHistory.RemoveRange(maxItems, state.RecentHistory.Count - maxItems);
        }
    }

    public static bool ToggleFavorite(AppUserState state, string character)
    {
        if (state.Favorites.Remove(character))
        {
            return false;
        }

        state.Favorites.Insert(0, character);
        return true;
    }

    public static int AddFavorites(AppUserState state, IEnumerable<string> characters)
    {
        int added = 0;
        foreach (string ch in characters.Reverse())
        {
            if (string.IsNullOrWhiteSpace(ch) || state.Favorites.Contains(ch))
            {
                continue;
            }

            state.Favorites.Insert(0, ch);
            added++;
        }
        return added;
    }
}
