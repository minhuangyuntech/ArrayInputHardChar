using System.IO;
using System.Windows;
using ArrayInputHardChar.Core;

namespace ArrayInputHardChar.App;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        string? initialQuery = null;
        string? screenshotPath = null;
        string? initialTab = null;
        string? seedHardChars = null;
        string? initialHardFilter = null;
        bool? forceSimplified = null;
        string? practiceSubmitInput = null;

        for (int i = 0; i < e.Args.Length; i++)
        {
            if (e.Args[i].Equals("--query", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                initialQuery = e.Args[++i];
            }
            else if (e.Args[i].Equals("--screenshot", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                screenshotPath = e.Args[++i];
            }
            else if (e.Args[i].Equals("--tab", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                initialTab = e.Args[++i];
            }
            else if (e.Args[i].Equals("--seed-hard", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                seedHardChars = e.Args[++i];
            }
            else if (e.Args[i].Equals("--hard-filter", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                initialHardFilter = e.Args[++i];
            }
            else if (e.Args[i].Equals("--simplified", StringComparison.OrdinalIgnoreCase))
            {
                forceSimplified = true;
            }
            else if (e.Args[i].Equals("--practice-submit", StringComparison.OrdinalIgnoreCase) && i + 1 < e.Args.Length)
            {
                practiceSubmitInput = e.Args[++i];
            }
        }

        bool isHeadlessCapture = !string.IsNullOrWhiteSpace(screenshotPath);
        if (!isHeadlessCapture)
        {
            _singleInstanceMutex = new Mutex(true, "Local\\ArrayInputHardChar_SingleInstance_v1", out bool createdNew);
            if (!createdNew)
            {
                System.Windows.MessageBox.Show(
                    "「行列30 字根快查」已在背景執行中。\n可按 Ctrl+Alt+A 或點選系統匣圖示喚出視窗。",
                    "行列30 字根快查",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                Shutdown();
                return;
            }
        }

        string? dataDir = ResolveDataDirectory();
        if (dataDir is null)
        {
            System.Windows.MessageBox.Show(
                "找不到行列30鍵碼表目錄（data\\array30-OpenVanilla-big.cin）。\n請確認 data 資料夾與執行檔位於正確位置。",
                "行列30 字根快查 — 啟動錯誤",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        ArrayLookupService lookupService;
        try
        {
            lookupService = ArrayLookupService.LoadFromDirectory(dataDir);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"載入行列30鍵碼表失敗：\n{ex.Message}",
                "行列30 字根快查 — 載入錯誤",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        // During automated screenshot capture, use an isolated temp state file so user data is never touched.
        var store = isHeadlessCapture
            ? new UserDataStore(Path.Combine(Path.GetTempPath(), $"ArrayInputHardChar_capture_{Guid.NewGuid():N}.json"))
            : new UserDataStore();

        var window = new MainWindow(
            lookupService,
            store,
            initialQuery,
            screenshotPath,
            initialTab,
            seedHardChars,
            initialHardFilter,
            forceSimplified,
            practiceSubmitInput);
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }

    private static string? ResolveDataDirectory()
    {
        string baseDir = AppContext.BaseDirectory;
        string[] candidates =
        [
            Path.Combine(baseDir, "data"),
            Path.Combine(Directory.GetCurrentDirectory(), "data"),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "..", "data"))
        ];

        foreach (string dir in candidates)
        {
            if (File.Exists(Path.Combine(dir, "array30-OpenVanilla-big.cin")))
            {
                return dir;
            }
        }

        return null;
    }
}
