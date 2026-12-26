using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ArrayInputHardChar.Core;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Orientation = System.Windows.Controls.Orientation;

namespace ArrayInputHardChar.App;

public partial class MainWindow : Window
{
    private const int HotkeyId = 0x51A0;
    private static readonly string[] CircledNumbers = ["", "①", "②", "③", "④", "⑤", "⑥"];
    private static readonly string[] DefaultHardCharSamples = ["鬱", "龜", "囊", "饕", "餮", "凹", "凸", "鼎", "肅", "承"];
    private static readonly (string Digit, string Stroke)[] BasicStrokeLegend =
    [
        ("1", "一"), ("2", "乙"), ("3", "丨"), ("4", "十"), ("5", "┐"),
        ("6", "丶"), ("7", "ㄇ"), ("8", "八"), ("9", "丿"), ("0", "口")
    ];

    private readonly ArrayLookupService _lookupService;
    private readonly UserDataStore _userDataStore;
    private readonly AppUserState _state;
    private readonly string? _initialQuery;
    private readonly string? _screenshotPath;
    private readonly string? _initialTab;
    private readonly string? _seedHardChars;
    private readonly string? _initialHardFilter;
    private readonly string? _practiceSubmitInput;
    private readonly Dictionary<char, KeyTileElements> _keyboardTiles = new();
    private readonly HashSet<string> _expandedAlternates = new(StringComparer.Ordinal);
    private readonly PracticeDeck _practiceDeck = new();

    private TrayIconManager? _trayManager;
    private HwndSource? _hwndSource;
    private bool _hotkeyRegistered;
    private bool _clipboardListenerAttached;
    private bool _isExiting;
    private bool _suppressQueryEvent;
    private string _lastClipboardText = string.Empty;
    private IReadOnlyList<CharLookupResult> _currentDisplayedResults = Array.Empty<CharLookupResult>();
    private string? _selectedCharacter;
    private CodeEntry? _selectedCode;
    private string? _selectedCodeContextLabel;
    private System.Windows.Controls.TextBox? _practiceInputBox;
    private WrapPanel? _practiceLiveEchoPanel;
    private string _practiceFeedbackText = string.Empty;
    private bool? _practiceFeedbackIsCorrect;
    private bool _practiceShuffle;

    private bool IsSimplified => _state.UseSimplifiedChinese;
    private string T(string trad, string simp) => IsSimplified ? simp : trad;

    private sealed record KeyTileElements(
        Border Border,
        TextBlock OrderBadge,
        TextBlock KeyCapText,
        TextBlock ArrayNotationText);

    public MainWindow(
        ArrayLookupService lookupService,
        UserDataStore userDataStore,
        string? initialQuery = null,
        string? screenshotPath = null,
        string? initialTab = null,
        string? seedHardChars = null,
        string? initialHardFilter = null,
        bool? forceSimplified = null,
        string? practiceSubmitInput = null)
    {
        InitializeComponent();

        _lookupService = lookupService;
        _userDataStore = userDataStore;
        _state = userDataStore.Load();
        _initialQuery = initialQuery;
        _screenshotPath = screenshotPath;
        _initialTab = initialTab;
        _seedHardChars = seedHardChars;
        _initialHardFilter = initialHardFilter;
        _practiceSubmitInput = practiceSubmitInput;

        if (forceSimplified.HasValue)
        {
            _state.UseSimplifiedChinese = forceSimplified.Value;
        }

        if (Math.Abs(_state.WindowWidth - 440) < 1 && Math.Abs(_state.WindowHeight - 600) < 1)
        {
            _state.WindowWidth = 520;
            _state.WindowHeight = 700;
        }

        if (!string.IsNullOrWhiteSpace(_seedHardChars) && !string.IsNullOrWhiteSpace(_screenshotPath))
        {
            var chars = _seedHardChars.EnumerateRunes().Select(r => r.ToString());
            UserDataStore.AddFavorites(_state, chars);
        }

        BuildMiniKeyboard();
        ApplySavedState();

        SourceInitialized += MainWindow_SourceInitialized;
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
    }

    private void ApplySavedState()
    {
        Width = _state.WindowWidth;
        Height = _state.WindowHeight;
        if (_state.WindowLeft.HasValue && _state.WindowTop.HasValue && IsWithinVirtualScreen(_state.WindowLeft.Value, _state.WindowTop.Value))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = _state.WindowLeft.Value;
            Top = _state.WindowTop.Value;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            var work = SystemParameters.WorkArea;
            Left = Math.Max(work.Left + 24, work.Right - Width - 28);
            Top = Math.Max(work.Top + 24, work.Bottom - Height - 36);
        }

        Topmost = _state.Topmost;
        Opacity = _state.WindowOpacity;
        SimplifiedToggle.IsChecked = _state.UseSimplifiedChinese;
        PinToggle.IsChecked = _state.Topmost;
        WatchToggle.IsChecked = _state.ClipboardWatchEnabled;
        KeyboardToggle.IsChecked = _state.ShowKeyboard;
        DedupToggle.IsChecked = _state.DeduplicateChars;
        QuickModeToggle.IsChecked = _state.HardCharQuickMode;
        KeyboardContainer.Visibility = _state.ShowKeyboard ? Visibility.Visible : Visibility.Collapsed;
        OpacityButton.Content = $"{(int)Math.Round(_state.WindowOpacity * 100)}%";

        ApplyLocalization();
        StatusText.Text = T(
            $"已載入 {_lookupService.UniqueCharacterCount:N0} 字（Unicode 18.0 行列30大字集）",
            $"已载入 {_lookupService.UniqueCharacterCount:N0} 字（Unicode 18.0 行列30大字集）");
    }

    private void ApplyLocalization()
    {
        SimplifiedToggle.Content = IsSimplified ? "简" : "繁";
        SimplifiedToggle.ToolTip = T(
            "目前為繁體模式，點此切換為簡體介面與簡體字形對照（附繁碼打簡參考）",
            "当前为简体模式，点击切换为繁体界面与繁体字形");

        PinToggle.Content = T("置頂", "置顶");
        PinToggle.ToolTip = T("固定在所有視窗最上層", "固定在所有窗口最上层");
        WatchToggle.Content = T("監聽", "监听");
        WatchToggle.ToolTip = T("開啟後，任何視窗 Ctrl+C 複製中文就會自動查詢", "开启后，任意窗口 Ctrl+C 复制中文即可自动查询");
        KeyboardToggle.Content = T("鍵盤", "键盘");
        KeyboardToggle.ToolTip = T("顯示 / 收合行列30 迷你鍵盤示意圖", "显示 / 收起行列30 迷你键盘示意图");
        OpacityButton.ToolTip = T("切換視窗透明度（97% / 90% / 82%）", "切换窗口透明度（97% / 90% / 82%）");

        PlaceholderText.Text = T("貼上或輸入中文（支援多字）…", "粘贴或输入中文（支持多字，自动对照简体）…");
        PasteQueryButton.Content = T("貼上查詢", "粘贴查询");
        PasteQueryButton.ToolTip = T("讀取剪貼簿並立即查詢字根", "读取剪贴板并立即查询字根");

        ResultsTab.Content = T("查詢結果", "查询结果");
        PracticeTab.Content = T("練習", "练习");
        StartPracticeFromHardButton.Content = T("開始練習", "开始练习");
        StartPracticeFromHardButton.ToolTip = T("將難字表中的字進行行列拆碼拼寫練習", "将难字表中的字进行行列拆码拼写练习");
        DedupToggle.Content = T("去重複", "去重复");
        DedupToggle.ToolTip = T("自動過濾重複字元", "自动过滤重复字符");
        AddAllHardButton.Content = T("＋全加難字", "＋全加难字");
        AddAllHardButton.ToolTip = T("將目前查詢結果全部加入難字表", "将当前查询结果全部加入难字表");

        HardCharFilterPlaceholder.Text = T(
            "難字表速查：輸入字、鍵位(4↓/7-)或按鍵(vof)…",
            "难字表速查：输入字、键位(4↓/7-)或按键(vof)…");
        QuickModeToggle.Content = _state.HardCharQuickMode
            ? T("速查表", "速查表")
            : T("詳細卡", "详细卡");
        QuickModeToggle.ToolTip = T("切換緊湊速查表 / 完整詳細卡片", "切换紧凑速查表 / 完整详细卡片");

        HotkeyHintText.Text = _hotkeyRegistered
            ? T("熱鍵 Ctrl+Alt+A", "热键 Ctrl+Alt+A")
            : T("熱鍵 Ctrl+Alt+A", "热键 Ctrl+Alt+A");

        UpdateTabLabels();
        UpdateToolbarVisibility();
        _trayManager?.UpdateStates(_state.Topmost, _state.ClipboardWatchEnabled, _state.UseSimplifiedChinese);
    }

    private static bool IsWithinVirtualScreen(double left, double top)
    {
        double minX = SystemParameters.VirtualScreenLeft - 40;
        double maxX = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100;
        double minY = SystemParameters.VirtualScreenTop - 20;
        double maxY = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 80;
        return left >= minX && left <= maxX && top >= minY && top <= maxY;
    }

    private void MainWindow_SourceInitialized(object? sender, EventArgs e)
    {
        var helper = new WindowInteropHelper(this);
        NativeMethods.ApplyWindows11WindowStyling(helper.Handle);

        _hwndSource = HwndSource.FromHwnd(helper.Handle);
        _hwndSource?.AddHook(WndProc);

        if (string.IsNullOrWhiteSpace(_screenshotPath))
        {
            _hotkeyRegistered = NativeMethods.RegisterHotKey(
                helper.Handle,
                HotkeyId,
                NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT,
                NativeMethods.VK_A);

            HotkeyHintText.Text = _hotkeyRegistered
                ? T("熱鍵 Ctrl+Alt+A", "热键 Ctrl+Alt+A")
                : T("熱鍵已被佔用", "热键已被占用");

            if (_state.ClipboardWatchEnabled)
            {
                AttachClipboardListener();
            }

            InitTrayIcon();
        }
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_initialQuery))
        {
            SetQueryTextAndLookup(_initialQuery, recordHistory: string.IsNullOrWhiteSpace(_screenshotPath));
        }

        if (string.Equals(_initialTab, "hard", StringComparison.OrdinalIgnoreCase))
        {
            FavoritesTab.IsChecked = true;
            if (!string.IsNullOrWhiteSpace(_initialHardFilter))
            {
                HardCharFilterBox.Text = _initialHardFilter;
            }
            RenderCurrentView();
        }
        else if (string.Equals(_initialTab, "practice", StringComparison.OrdinalIgnoreCase))
        {
            PracticeTab.IsChecked = true;
            _practiceDeck.Reset(_state.Favorites, shuffle: _practiceShuffle);
            RenderCurrentView();
            if (!string.IsNullOrWhiteSpace(_practiceSubmitInput) && _practiceInputBox is not null)
            {
                _practiceInputBox.Text = _practiceSubmitInput;
                SubmitPracticeAnswer();
            }
        }
        else if (string.IsNullOrWhiteSpace(_initialQuery))
        {
            RenderCurrentView();
        }

        if (FavoritesTab.IsChecked == true)
        {
            HardCharFilterBox.Focus();
        }
        else if (PracticeTab.IsChecked == true)
        {
            _practiceInputBox?.Focus();
        }
        else
        {
            QueryTextBox.Focus();
        }

        if (!string.IsNullOrWhiteSpace(_screenshotPath))
        {
            await Task.Delay(350);
            CaptureWindowScreenshot(_screenshotPath);
            _isExiting = true;
            System.Windows.Application.Current.Shutdown(0);
        }
    }

    private void CaptureWindowScreenshot(string outputPath)
    {
        UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(this);
        int width = Math.Max(1, (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX));
        int height = Math.Max(1, (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY));

        var rtb = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        rtb.Render(this);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));

        string? dir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using var fs = File.Create(outputPath);
        encoder.Save(fs);
    }

    private void InitTrayIcon()
    {
        _trayManager = new TrayIconManager(_state.Topmost, _state.ClipboardWatchEnabled, _state.UseSimplifiedChinese);
        _trayManager.ToggleWindowRequested += () => Dispatcher.Invoke(ToggleVisibilityAndFocus);
        _trayManager.PasteAndQueryRequested += () => Dispatcher.Invoke(() =>
        {
            ShowAndFocus();
            PasteClipboardAndQuery();
        });
        _trayManager.ToggleTopmostRequested += () => Dispatcher.Invoke(() =>
        {
            PinToggle.IsChecked = !(PinToggle.IsChecked ?? false);
            PinToggle_Click(this, new RoutedEventArgs());
        });
        _trayManager.ToggleClipboardWatchRequested += () => Dispatcher.Invoke(() =>
        {
            WatchToggle.IsChecked = !(WatchToggle.IsChecked ?? false);
            WatchToggle_Click(this, new RoutedEventArgs());
        });
        _trayManager.ToggleSimplifiedRequested += () => Dispatcher.Invoke(() =>
        {
            SimplifiedToggle.IsChecked = !(SimplifiedToggle.IsChecked ?? false);
            SimplifiedToggle_Click(this, new RoutedEventArgs());
        });
        _trayManager.ExitRequested += () => Dispatcher.Invoke(ExitApplication);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            ToggleVisibilityAndFocus();
            handled = true;
        }
        else if (msg == NativeMethods.WM_CLIPBOARDUPDATE && _state.ClipboardWatchEnabled)
        {
            HandleClipboardChanged();
        }

        return IntPtr.Zero;
    }

    private void HandleClipboardChanged()
    {
        string? text = TryGetClipboardText();
        if (string.IsNullOrWhiteSpace(text) || text == _lastClipboardText)
        {
            return;
        }

        string trimmed = text.Trim();
        if (trimmed.Length > 60)
        {
            trimmed = trimmed[..60];
        }

        bool hasCjk = trimmed.EnumerateRunes().Any(r => r.Value > 0x7F && !System.Text.Rune.IsWhiteSpace(r));
        if (!hasCjk)
        {
            return;
        }

        _lastClipboardText = text;
        ResultsTab.IsChecked = true;
        SetQueryTextAndLookup(trimmed, recordHistory: true);
        StatusText.Text = T($"已從剪貼簿自動查詢 {trimmed.Length} 字", $"已从剪贴板自动查询 {trimmed.Length} 字");

        if (!IsVisible)
        {
            Show();
        }
    }

    private void AttachClipboardListener()
    {
        if (_clipboardListenerAttached)
        {
            return;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            _clipboardListenerAttached = NativeMethods.AddClipboardFormatListener(hwnd);
        }
    }

    private void DetachClipboardListener()
    {
        if (!_clipboardListenerAttached)
        {
            return;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.RemoveClipboardFormatListener(hwnd);
        }
        _clipboardListenerAttached = false;
    }

    private void ToggleVisibilityAndFocus()
    {
        if (IsVisible && WindowState != WindowState.Minimized && IsActive)
        {
            Hide();
            return;
        }

        ShowAndFocus();
    }

    private void ShowAndFocus()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        QueryTextBox.Focus();
        QueryTextBox.SelectAll();
    }

    private void BuildMiniKeyboard()
    {
        StrokeLegendGrid.Children.Clear();
        foreach (var (digit, stroke) in BasicStrokeLegend)
        {
            var tb = new TextBlock
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                FontSize = 12,
                Foreground = CreateBrush("#64748B"),
                Text = $"{digit}{stroke}"
            };
            StrokeLegendGrid.Children.Add(tb);
        }

        Grid[] rowGrids = [KeyRow0Grid, KeyRow1Grid, KeyRow2Grid];
        for (int row = 0; row < 3; row++)
        {
            Grid grid = rowGrids[row];
            grid.Children.Clear();
            grid.ColumnDefinitions.Clear();
            var keys = ArrayKeyMap.GetRow(row);

            for (int col = 0; col < keys.Count; col++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var keyInfo = keys[col];

                var tile = new Border
                {
                    Background = CreateBrush("#1C2538"),
                    BorderBrush = CreateBrush("#2B3954"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(5),
                    Margin = new Thickness(1.5),
                    Padding = new Thickness(2, 3, 2, 3),
                    ToolTip = keyInfo.TooltipText
                };

                var inner = new Grid();
                var orderBadge = new TextBlock
                {
                    Text = "",
                    FontSize = 10.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = CreateBrush("#0F172A"),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, -3, 0, 0),
                    Visibility = Visibility.Collapsed
                };

                var stack = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };

                var keyCap = new TextBlock
                {
                    Text = keyInfo.KeyCap,
                    FontSize = 13.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = CreateBrush("#CBD5E1"),
                    HorizontalAlignment = HorizontalAlignment.Center
                };

                var notation = new TextBlock
                {
                    Text = keyInfo.ArrayNotation,
                    FontSize = 11.5,
                    Foreground = CreateBrush("#64748B"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, -1, 0, 0)
                };

                stack.Children.Add(keyCap);
                stack.Children.Add(notation);
                inner.Children.Add(stack);
                inner.Children.Add(orderBadge);
                tile.Child = inner;

                Grid.SetColumn(tile, col);
                grid.Children.Add(tile);
                _keyboardTiles[keyInfo.RawKey] = new KeyTileElements(tile, orderBadge, keyCap, notation);
            }
        }
    }

    private void HighlightKeyboard(string? character, CodeEntry? code, string? contextLabel = null)
    {
        _selectedCharacter = character;
        _selectedCode = code;
        _selectedCodeContextLabel = contextLabel;

        foreach (var tile in _keyboardTiles.Values)
        {
            tile.Border.Background = CreateBrush("#1C2538");
            tile.Border.BorderBrush = CreateBrush("#2B3954");
            tile.KeyCapText.Foreground = CreateBrush("#CBD5E1");
            tile.KeyCapText.HorizontalAlignment = HorizontalAlignment.Center;
            tile.KeyCapText.Margin = new Thickness(0);
            tile.ArrayNotationText.Foreground = CreateBrush("#64748B");
            tile.OrderBadge.Text = "";
            tile.OrderBadge.Visibility = Visibility.Collapsed;
        }

        if (character is null || code is null)
        {
            KeyboardSummaryText.Text = T(
                "點選上方任一字元或編碼，於下方 30 鍵標示按鍵順序",
                "点击上方任意字符或编码，在下方 30 键标示按键顺序");
            return;
        }

        var ordersByKey = new Dictionary<char, List<int>>();
        foreach (var step in code.Steps)
        {
            if (!step.IsArrayKey)
            {
                continue;
            }

            if (!ordersByKey.TryGetValue(step.RawKey, out var list))
            {
                list = new List<int>();
                ordersByKey[step.RawKey] = list;
            }
            list.Add(step.StepNumber);
        }

        bool isVariantContext = !string.IsNullOrEmpty(contextLabel);
        (string bgHex, string borderHex, string fgHex, string subHex) = isVariantContext
            ? ("#E879F9", "#F5D0FE", "#2E1065", "#4A044E")
            : code.Kind switch
            {
                CodeKind.Special => ("#F59E0B", "#FDE68A", "#0F172A", "#451A03"),
                CodeKind.ShortCode1 => ("#818CF8", "#C7D2FE", "#0F172A", "#1E1B4B"),
                CodeKind.ShortCode2 => ("#60A5FA", "#BFDBFE", "#0F172A", "#172554"),
                _ => ("#14B8A6", "#99F6E4", "#042F2E", "#134E4A")
            };

        foreach (var (rawKey, orders) in ordersByKey)
        {
            if (_keyboardTiles.TryGetValue(rawKey, out var tile))
            {
                tile.Border.Background = CreateBrush(bgHex);
                tile.Border.BorderBrush = CreateBrush(borderHex);
                tile.KeyCapText.Foreground = CreateBrush(fgHex);
                tile.KeyCapText.HorizontalAlignment = HorizontalAlignment.Left;
                tile.KeyCapText.Margin = new Thickness(2, 0, 0, 0);
                tile.ArrayNotationText.Foreground = CreateBrush(subHex);
                tile.OrderBadge.Text = string.Concat(orders.Select(FormatStepNumber));
                tile.OrderBadge.Foreground = CreateBrush(fgHex);
                tile.OrderBadge.Visibility = Visibility.Visible;
            }
        }

        string stepBreakdown = string.Join(" → ", code.Steps.Select(s =>
            $"{FormatStepNumber(s.StepNumber)}{s.ArrayNotation}({s.KeyCap})"));
        string suffix = !isVariantContext && code.Kind is CodeKind.ShortCode1 or CodeKind.ShortCode2
            ? $" ＋ {code.GetCandidateHint(IsSimplified)}"
            : "";
        string label = contextLabel ?? code.GetKindLabel(IsSimplified);
        KeyboardSummaryText.Text = $"「{character}」{label}：{stepBreakdown}{suffix}";
    }

    private static string FormatStepNumber(int n) =>
        n >= 1 && n < CircledNumbers.Length ? CircledNumbers[n] : $"({n})";

    private void SetQueryTextAndLookup(string text, bool recordHistory)
    {
        _suppressQueryEvent = true;
        QueryTextBox.Text = text;
        QueryTextBox.CaretIndex = text.Length;
        _suppressQueryEvent = false;

        UpdateInputPlaceholders();
        ResultsTab.IsChecked = true;
        UpdateToolbarVisibility();
        RenderQueryResults(recordHistory);
    }

    private void UpdateInputPlaceholders()
    {
        bool empty = string.IsNullOrEmpty(QueryTextBox.Text);
        PlaceholderText.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ClearInputButton.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateHardFilterPlaceholders()
    {
        bool empty = string.IsNullOrEmpty(HardCharFilterBox.Text);
        HardCharFilterPlaceholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ClearHardFilterButton.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateToolbarVisibility()
    {
        bool isHardTab = FavoritesTab.IsChecked == true;
        bool isResultsTab = ResultsTab.IsChecked == true;
        bool isPracticeTab = PracticeTab.IsChecked == true;
        HardCharQuickBar.Visibility = isHardTab ? Visibility.Visible : Visibility.Collapsed;
        DedupToggle.Visibility = isResultsTab ? Visibility.Visible : Visibility.Collapsed;
        AddAllHardButton.Visibility = isResultsTab ? Visibility.Visible : Visibility.Collapsed;
        CopyAllButton.Visibility = isPracticeTab ? Visibility.Collapsed : Visibility.Visible;
        CopyAllButton.Content = isHardTab
            ? T("複製難字表", "复制难字表")
            : T("複製全部", "复制全部");
    }

    private void RenderCurrentView()
    {
        UpdateToolbarVisibility();

        if (PracticeTab.IsChecked == true)
        {
            RenderPracticeView();
        }
        else if (FavoritesTab.IsChecked == true)
        {
            RenderHardCharSheet();
        }
        else if (HistoryTab.IsChecked == true)
        {
            RenderCharacterList(
                _state.RecentHistory,
                T("尚無最近查詢紀錄。\n貼上或輸入中文後即會自動記錄。", "暂无最近查询记录。\n粘贴或输入中文后会自动记录。"));
        }
        else
        {
            RenderQueryResults(recordHistory: false);
        }
    }

    private void RenderQueryResults(bool recordHistory)
    {
        string text = QueryTextBox.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            _currentDisplayedResults = Array.Empty<CharLookupResult>();
            RenderEmptyGuide();
            HighlightKeyboard(null, null);
            return;
        }

        var results = _lookupService.LookupText(
            text,
            deduplicate: _state.DeduplicateChars,
            simplifiedMode: IsSimplified);
        _currentDisplayedResults = results;

        if (recordHistory && results.Count > 0)
        {
            UserDataStore.AddHistory(_state, results.Where(r => r.Found).Select(r => r.SourceCharacter ?? r.Character));
            UpdateTabLabels();
            SaveState();
        }

        RenderResultCards(
            results,
            T("未偵測到可查詢的中文字或符號。", "未检测到可查询的中文字或符号。"));
        StatusText.Text = T(
            $"查詢完成：共 {results.Count} 字（命中 {results.Count(r => r.Found)} 字）",
            $"查询完成：共 {results.Count} 字（命中 {results.Count(r => r.Found)} 字，简体模式）");
    }

    private void RenderHardCharSheet()
    {
        if (_state.Favorites.Count == 0)
        {
            _currentDisplayedResults = Array.Empty<CharLookupResult>();
            RenderEmptyHardCharGuide();
            HighlightKeyboard(null, null);
            StatusText.Text = T("難字表目前為空", "难字表当前为空");
            return;
        }

        string filter = HardCharFilterBox.Text;
        var filtered = _lookupService.FilterHardChars(_state.Favorites, filter, simplifiedMode: IsSimplified);
        _currentDisplayedResults = filtered;

        if (filtered.Count == 0)
        {
            ResultsPanel.Children.Clear();
            ResultsPanel.Children.Add(new TextBlock
            {
                Text = T(
                    $"難字表中找不到符合「{filter.Trim()}」的字。\n可輸入中文字、行列鍵位（如 4↓ 或 7-）或英數按鍵（如 vof）。",
                    $"难字表中找不到符合「{filter.Trim()}」的字。\n可输入中文字、行列键位（如 4↓ 或 7-）或英数按键（如 vof）。"),
                Foreground = CreateBrush("#94A3B8"),
                FontSize = 14.5,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(16, 36, 16, 16)
            });
            HighlightKeyboard(null, null);
            StatusText.Text = T($"難字表速查：0 / {_state.Favorites.Count} 字", $"难字表速查：0 / {_state.Favorites.Count} 字");
            return;
        }

        EnsureSelectionValid(filtered);

        ResultsPanel.Children.Clear();
        if (_state.HardCharQuickMode)
        {
            foreach (var item in filtered)
            {
                ResultsPanel.Children.Add(BuildQuickSheetRow(item));
            }
        }
        else
        {
            foreach (var item in filtered)
            {
                ResultsPanel.Children.Add(BuildResultCard(item));
            }
        }

        RefreshKeyboardForSelection();
        StatusText.Text = string.IsNullOrWhiteSpace(filter)
            ? T($"難字表速查：共 {filtered.Count} 字（點選任一列顯示按鍵順序）", $"难字表速查：共 {filtered.Count} 字（点击任意行显示按键顺序）")
            : T($"難字表速查：符合 {filtered.Count} / {_state.Favorites.Count} 字", $"难字表速查：符合 {filtered.Count} / {_state.Favorites.Count} 字");
    }

    private void RenderEmptyHardCharGuide()
    {
        ResultsPanel.Children.Clear();

        var card = new Border
        {
            Background = CreateBrush("#172033"),
            BorderBrush = CreateBrush("#25334D"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16),
            Margin = new Thickness(0, 6, 0, 0)
        };

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = T("尚無已加入的難字", "暂无已加入的难字"),
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = CreateBrush("#F1F5F9"),
            Margin = new Thickness(0, 0, 0, 8)
        });

        stack.Children.Add(new TextBlock
        {
            Text = T(
                "• 查字後按下卡片上的「＋ 難字表」即可收錄。\n• 難字表支援輸入字元、行列鍵位（如 4↓ / 7-）或按鍵（如 vof）即時速查。",
                "• 查字后点击卡片上的「＋ 难字表」即可收录。\n• 难字表支持输入字符、行列键位（如 4↓ / 7-）或按键（如 vof）即时速查。"),
            FontSize = 14,
            Foreground = CreateBrush("#94A3B8"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        });

        var sampleBtn = new Button
        {
            Style = (Style)FindResource("PrimaryButtonStyle"),
            Content = T(
                "一鍵匯入 10 個常見行列難字（鬱龜囊饕餮凹凸鼎肅承）",
                "一键导入 10 个常见行列难字（郁龟囊饕餮凹凸鼎肃承）"),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        sampleBtn.Click += (_, _) =>
        {
            int added = UserDataStore.AddFavorites(_state, DefaultHardCharSamples);
            UpdateTabLabels();
            SaveState();
            StatusText.Text = T($"已匯入 {added} 個常見行列難字至難字表", $"已导入 {added} 个常见行列难字至难字表");
            RenderHardCharSheet();
        };

        stack.Children.Add(sampleBtn);
        card.Child = stack;
        ResultsPanel.Children.Add(card);
    }

    // --- Hard-Char Spelling Practice View ---

    private void RenderPracticeView()
    {
        _practiceDeck.SyncWithFavorites(_state.Favorites);
        _practiceInputBox = null;
        _practiceLiveEchoPanel = null;
        ResultsPanel.Children.Clear();

        if (_practiceDeck.IsEmpty)
        {
            RenderEmptyPracticeGuide();
            HighlightKeyboard(null, null);
            StatusText.Text = _practiceDeck.MasteredRemovedCount > 0
                ? T("難字練習完成：所有難字已記住並移除！", "难字练习完成：所有难字已记住并移除！")
                : T("難字表目前為空，尚無可練習的字", "难字表当前为空，暂无可练习的字");
            return;
        }

        string rawChar = _practiceDeck.CurrentCharacter!;
        var target = _lookupService.LookupChar(rawChar, simplifiedMode: IsSimplified);
        _currentDisplayedResults = [target];

        // 1. Progress & Session Controls Bar
        var topBar = new Grid { Margin = new Thickness(0, 2, 0, 8) };
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var statsWrap = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        statsWrap.Children.Add(CreateStatPill(
            T($"第 {_practiceDeck.CurrentIndex + 1} / {_practiceDeck.Count} 題", $"第 {_practiceDeck.CurrentIndex + 1} / {_practiceDeck.Count} 题"),
            "#1E3A5F", "#7DD3FC"));
        statsWrap.Children.Add(CreateStatPill(
            T($"答對 {_practiceDeck.CorrectCount}", $"答对 {_practiceDeck.CorrectCount}"),
            "#134E4A", "#5EEAD4"));
        if (_practiceDeck.CurrentStreak > 0)
        {
            statsWrap.Children.Add(CreateStatPill(
                T($"連對 {_practiceDeck.CurrentStreak}", $"连对 {_practiceDeck.CurrentStreak}"),
                "#78350F", "#FDE68A"));
        }
        if (_practiceDeck.MasteredRemovedCount > 0)
        {
            statsWrap.Children.Add(CreateStatPill(
                T($"已記住移除 {_practiceDeck.MasteredRemovedCount}", $"已记住移除 {_practiceDeck.MasteredRemovedCount}"),
                "#14532D", "#86EFAC"));
        }
        Grid.SetColumn(statsWrap, 0);
        topBar.Children.Add(statsWrap);

        var sessionBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var shuffleToggle = new System.Windows.Controls.Primitives.ToggleButton
        {
            Style = (Style)FindResource("IconToggleStyle"),
            Content = T("隨機", "随机"),
            IsChecked = _practiceShuffle,
            ToolTip = T("隨機打亂練習順序", "随机打乱练习顺序")
        };
        shuffleToggle.Click += (_, _) =>
        {
            _practiceShuffle = shuffleToggle.IsChecked == true;
            _practiceDeck.Reset(_state.Favorites, shuffle: _practiceShuffle);
            ClearPracticeFeedback();
            RenderPracticeView();
        };

        var resetBtn = new Button
        {
            Style = (Style)FindResource("FlatButtonStyle"),
            Content = T("重練", "重练"),
            FontSize = 13,
            Padding = new Thickness(7, 4, 7, 4),
            ToolTip = T("重新開始本輪難字練習", "重新开始本轮难字练习")
        };
        resetBtn.Click += (_, _) =>
        {
            _practiceDeck.Reset(_state.Favorites, shuffle: _practiceShuffle);
            ClearPracticeFeedback();
            RenderPracticeView();
        };

        sessionBtns.Children.Add(shuffleToggle);
        sessionBtns.Children.Add(resetBtn);
        Grid.SetColumn(sessionBtns, 1);
        topBar.Children.Add(sessionBtns);
        ResultsPanel.Children.Add(topBar);

        // 2. Main Practice Card
        var card = new Border
        {
            Background = CreateBrush("#172033"),
            BorderBrush = CreateBrush(_practiceFeedbackIsCorrect == true
                ? "#10B981"
                : _practiceFeedbackIsCorrect == false
                    ? "#EF4444"
                    : "#2A3955"),
            BorderThickness = new Thickness(_practiceFeedbackIsCorrect.HasValue ? 1.6 : 1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 10, 14, 10)
        };

        var cardStack = new StackPanel();

        // Hero character + Unicode/Source
        var heroGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        heroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var charBox = new Border
        {
            Width = 78,
            Height = 78,
            Background = CreateBrush("#0D1320"),
            BorderBrush = CreateBrush("#334155"),
            BorderThickness = new Thickness(1.2),
            CornerRadius = new CornerRadius(11),
            Margin = new Thickness(0, 0, 12, 0)
        };
        charBox.Child = new TextBlock
        {
            Text = target.Character,
            FontSize = 48,
            FontWeight = FontWeights.SemiBold,
            Foreground = CreateBrush("#F8FAFC"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(charBox, 0);
        heroGrid.Children.Add(charBox);

        var promptStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        string metaText = target.SourceCharacter is not null
            ? $"{target.UnicodeHex} ｜ {T("原繁體", "原繁体")}：{target.SourceCharacter}"
            : target.UnicodeHex;
        promptStack.Children.Add(new TextBlock
        {
            Text = T("請輸入此字的行列30字根按鍵", "请输入此字的行列30字根按键"),
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = CreateBrush("#E2E8F0")
        });
        promptStack.Children.Add(new TextBlock
        {
            Text = metaText,
            FontSize = 12.5,
            Foreground = CreateBrush("#64748B"),
            Margin = new Thickness(0, 3, 0, 6)
        });

        // Live typed keycaps echo
        _practiceLiveEchoPanel = new WrapPanel { MinHeight = 30 };
        promptStack.Children.Add(_practiceLiveEchoPanel);

        Grid.SetColumn(promptStack, 1);
        heroGrid.Children.Add(promptStack);
        cardStack.Children.Add(heroGrid);

        // Input row (IME disabled so Array keys can be typed directly even when Chinese IME is active!)
        var inputGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        inputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        inputGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var inputBorder = new Border
        {
            Background = CreateBrush("#0D121D"),
            BorderBrush = CreateBrush("#38BDF8"),
            BorderThickness = new Thickness(1.2),
            CornerRadius = new CornerRadius(8)
        };

        var inputInner = new Grid();
        var inputBox = new System.Windows.Controls.TextBox
        {
            Background = System.Windows.Media.Brushes.Transparent,
            Foreground = CreateBrush("#F8FAFC"),
            CaretBrush = CreateBrush("#38BDF8"),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(11, 7, 11, 7),
            FontSize = 19,
            FontFamily = new System.Windows.Media.FontFamily("Consolas, Microsoft JhengHei UI"),
            MaxLength = 8,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        InputMethod.SetIsInputMethodEnabled(inputBox, false);
        _practiceInputBox = inputBox;

        var inputHint = new TextBlock
        {
            Text = T("直接打行列鍵（如 vof.），按 空白鍵 / Enter 送出", "直接打行列键（如 vof.），按 空格 / Enter 提交"),
            Foreground = CreateBrush("#64748B"),
            FontSize = 13.5,
            Margin = new Thickness(12, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };

        inputBox.TextChanged += (_, _) =>
        {
            inputHint.Visibility = string.IsNullOrEmpty(inputBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            UpdatePracticeLiveEcho(inputBox.Text);
        };

        inputBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter || e.Key == Key.Space)
            {
                e.Handled = true;
                if (_practiceDeck.CurrentAnsweredCorrectly)
                {
                    AdvanceToNextPracticeQuestion();
                }
                else
                {
                    SubmitPracticeAnswer();
                }
            }
            else if (e.Key == Key.Tab)
            {
                e.Handled = true;
                RevealNextPracticeHint(target);
            }
        };

        inputInner.Children.Add(inputBox);
        inputInner.Children.Add(inputHint);
        inputBorder.Child = inputInner;
        Grid.SetColumn(inputBorder, 0);
        inputGrid.Children.Add(inputBorder);

        var submitBtn = new Button
        {
            Style = (Style)FindResource("PrimaryButtonStyle"),
            Content = _practiceDeck.CurrentAnsweredCorrectly ? T("下一題 →", "下一题 →") : T("檢查", "检查"),
            Margin = new Thickness(8, 0, 0, 0),
            Padding = new Thickness(15, 7, 15, 7)
        };
        submitBtn.Click += (_, _) =>
        {
            if (_practiceDeck.CurrentAnsweredCorrectly)
            {
                AdvanceToNextPracticeQuestion();
            }
            else
            {
                SubmitPracticeAnswer();
            }
        };
        Grid.SetColumn(submitBtn, 1);
        inputGrid.Children.Add(submitBtn);
        cardStack.Children.Add(inputGrid);

        // Feedback or Hint / Revealed Answer box
        if (!string.IsNullOrEmpty(_practiceFeedbackText))
        {
            var fbBorder = new Border
            {
                Background = CreateBrush(_practiceFeedbackIsCorrect == true ? "#064E3B" : "#450A0A"),
                BorderBrush = CreateBrush(_practiceFeedbackIsCorrect == true ? "#10B981" : "#EF4444"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 7)
            };
            fbBorder.Child = new TextBlock
            {
                Text = _practiceFeedbackText,
                FontSize = 13.5,
                Foreground = CreateBrush(_practiceFeedbackIsCorrect == true ? "#A7F3D0" : "#FECACA"),
                TextWrapping = TextWrapping.Wrap
            };
            cardStack.Children.Add(fbBorder);
        }

        if (_practiceDeck.AnswerRevealed || _practiceDeck.CurrentAnsweredCorrectly)
        {
            var answerBox = new Border
            {
                Background = CreateBrush("#10192B"),
                BorderBrush = CreateBrush("#293855"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 5, 8, 3),
                Margin = new Thickness(0, 0, 0, 7)
            };
            var ansStack = new StackPanel();
            AddCodeGroup(ansStack, target.Character, T("標準", "标准"), "#0F766E", "#5EEAD4", target.StandardCodes);
            AddCodeGroup(ansStack, target.Character, T("特別", "特别"), "#92400E", "#FCD34D", target.SpecialCodes);
            foreach (var cp in target.Counterparts)
            {
                ansStack.Children.Add(BuildCounterpartRow(target.Character, cp));
            }
            answerBox.Child = ansStack;
            cardStack.Children.Add(answerBox);
        }
        else if (_practiceDeck.RevealedHintSteps > 0 && target.PrimaryCode is not null)
        {
            var revealedSteps = target.PrimaryCode.Steps.Take(_practiceDeck.RevealedHintSteps).ToList();
            var hintBox = new Border
            {
                Background = CreateBrush("#16233A"),
                BorderBrush = CreateBrush("#38BDF8"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(9, 6, 9, 6),
                Margin = new Thickness(0, 0, 0, 10)
            };
            var hintRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            hintRow.Children.Add(new TextBlock
            {
                Text = T($"前 {revealedSteps.Count} 碼提示：", $"前 {revealedSteps.Count} 码提示："),
                FontSize = 13.5,
                Foreground = CreateBrush("#7DD3FC"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            });
            foreach (var step in revealedSteps)
            {
                hintRow.Children.Add(BuildKeyCapPill(step, isHighlighted: true, notationSize: 14.5, keyCapSize: 13.5));
            }
            hintBox.Child = hintRow;
            cardStack.Children.Add(hintBox);
        }

        // Helper Controls Row (hide Hint/Reveal once already answered correctly so Mastery Removal stays above the fold!)
        if (!_practiceDeck.CurrentAnsweredCorrectly)
        {
            var controlsRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };

            var hintBtn = new Button
            {
                Style = (Style)FindResource("FlatButtonStyle"),
                Content = T("💡 提示下一碼 (Tab)", "💡 提示下一码 (Tab)"),
                Background = CreateBrush("#1C2942"),
                Foreground = CreateBrush("#7DD3FC"),
                Padding = new Thickness(9, 5, 9, 5),
                Margin = new Thickness(0, 0, 6, 4)
            };
            hintBtn.Click += (_, _) => RevealNextPracticeHint(target);

            var revealBtn = new Button
            {
                Style = (Style)FindResource("FlatButtonStyle"),
                Content = T("顯示答案", "显示答案"),
                Background = CreateBrush("#1E293B"),
                Foreground = CreateBrush("#CBD5E1"),
                Padding = new Thickness(9, 5, 9, 5),
                Margin = new Thickness(0, 0, 6, 4)
            };
            revealBtn.Click += (_, _) =>
            {
                _practiceDeck.AnswerRevealed = true;
                RenderPracticeView();
            };

            var prevBtn = new Button
            {
                Style = (Style)FindResource("FlatButtonStyle"),
                Content = T("← 上一題", "← 上一题"),
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 4, 4)
            };
            prevBtn.Click += (_, _) =>
            {
                _practiceDeck.MovePrevious();
                ClearPracticeFeedback();
                RenderPracticeView();
            };

            var skipBtn = new Button
            {
                Style = (Style)FindResource("FlatButtonStyle"),
                Content = T("跳過 →", "跳过 →"),
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 4)
            };
            skipBtn.Click += (_, _) => AdvanceToNextPracticeQuestion();

            controlsRow.Children.Add(hintBtn);
            controlsRow.Children.Add(revealBtn);
            controlsRow.Children.Add(prevBtn);
            controlsRow.Children.Add(skipBtn);
            cardStack.Children.Add(controlsRow);
        }

        // Dedicated Manual Mastery Removal Button
        var masteredBtn = new Button
        {
            Style = (Style)FindResource("FlatButtonStyle"),
            Content = T($"✓ 記住了，將「{target.Character}」移出難字表", $"✓ 记住了，将「{target.Character}」移出难字表"),
            Background = CreateBrush(_practiceDeck.CurrentAnsweredCorrectly ? "#065F46" : "#1B2538"),
            BorderBrush = CreateBrush(_practiceDeck.CurrentAnsweredCorrectly ? "#34D399" : "#334155"),
            Foreground = CreateBrush(_practiceDeck.CurrentAnsweredCorrectly ? "#ECFDF5" : "#CBD5E1"),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Padding = new Thickness(12, 8, 12, 8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ToolTip = T("確認已記住此字拆碼後，手動從難字表移除並進入下一題", "确认已记住此字拆码后，手动从难字表移除并进入下一题")
        };
        masteredBtn.Click += (_, _) => RemoveCurrentMasteredHardChar(target);
        cardStack.Children.Add(masteredBtn);

        card.Child = cardStack;
        ResultsPanel.Children.Add(card);

        UpdatePracticeKeyboardState(target);
        UpdatePracticeLiveEcho(string.Empty);
        StatusText.Text = T(
            $"難字拼寫練習：第 {_practiceDeck.CurrentIndex + 1}/{_practiceDeck.Count} 題（空白鍵 / Enter 送出，Tab 提示）",
            $"难字拼写练习：第 {_practiceDeck.CurrentIndex + 1}/{_practiceDeck.Count} 题（空格 / Enter 提交，Tab 提示）");

        Dispatcher.BeginInvoke(() => _practiceInputBox?.Focus());
    }

    private void RenderEmptyPracticeGuide()
    {
        var card = new Border
        {
            Background = CreateBrush("#172033"),
            BorderBrush = CreateBrush(_practiceDeck.MasteredRemovedCount > 0 ? "#10B981" : "#25334D"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16),
            Margin = new Thickness(0, 6, 0, 0)
        };

        var stack = new StackPanel();
        bool allMastered = _practiceDeck.MasteredRemovedCount > 0;
        stack.Children.Add(new TextBlock
        {
            Text = allMastered
                ? T("🎉 太棒了！難字表已全部記住並清空！", "🎉 太棒了！难字表已全部记住并清空！")
                : T("難字表目前沒有可練習的字", "难字表当前没有可练习的字"),
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = CreateBrush(allMastered ? "#6EE7B7" : "#F1F5F9"),
            Margin = new Thickness(0, 0, 0, 8)
        });

        stack.Children.Add(new TextBlock
        {
            Text = allMastered
                ? T($"本次練習共答對 {_practiceDeck.CorrectCount} 題，移除了 {_practiceDeck.MasteredRemovedCount} 個已記住的難字。之後查到新難字時再加入難字表即可繼續練習。",
                    $"本次练习共答对 {_practiceDeck.CorrectCount} 题，移除了 {_practiceDeck.MasteredRemovedCount} 个已记住的难字。之后查到新难字时再加入难字表即可继续练习。")
                : T("請先在「查詢結果」把忘記拆碼的字加入難字表，或先匯入常見行列難字立即體驗拼寫練習。",
                    "请先在「查询结果」把忘记拆码的字加入难字表，或先导入常见行列难字立即体验拼写练习。"),
            FontSize = 14,
            Foreground = CreateBrush("#94A3B8"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        });

        var sampleBtn = new Button
        {
            Style = (Style)FindResource("PrimaryButtonStyle"),
            Content = T("匯入 10 個常見難字並開始練習", "导入 10 个常见难字并开始练习"),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        sampleBtn.Click += (_, _) =>
        {
            UserDataStore.AddFavorites(_state, DefaultHardCharSamples);
            UpdateTabLabels();
            SaveState();
            _practiceDeck.Reset(_state.Favorites, shuffle: _practiceShuffle);
            ClearPracticeFeedback();
            RenderPracticeView();
        };
        stack.Children.Add(sampleBtn);

        card.Child = stack;
        ResultsPanel.Children.Add(card);
    }

    private Border CreateStatPill(string text, string bgHex, string fgHex)
    {
        var border = new Border
        {
            Background = CreateBrush(bgHex),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 3, 8, 3),
            Margin = new Thickness(0, 0, 5, 3)
        };
        border.Child = new TextBlock
        {
            Text = text,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = CreateBrush(fgHex)
        };
        return border;
    }

    private void UpdatePracticeLiveEcho(string rawInput)
    {
        if (_practiceLiveEchoPanel is null)
        {
            return;
        }

        _practiceLiveEchoPanel.Children.Clear();
        string normalized = ArrayPracticeEvaluator.NormalizeKeyInput(rawInput);
        if (normalized.Length == 0)
        {
            _practiceLiveEchoPanel.Children.Add(new TextBlock
            {
                Text = T("按鍵預覽：等待輸入…", "按键预览：等待输入…"),
                FontSize = 13,
                Foreground = CreateBrush("#64748B"),
                VerticalAlignment = VerticalAlignment.Center
            });
            return;
        }

        var steps = ArrayKeyMap.ParseSteps(normalized);
        foreach (var step in steps)
        {
            _practiceLiveEchoPanel.Children.Add(BuildKeyCapPill(step, isHighlighted: true, notationSize: 14, keyCapSize: 13));
        }
    }

    private void UpdatePracticeKeyboardState(CharLookupResult target)
    {
        if (_practiceDeck.CurrentAnsweredCorrectly || _practiceDeck.AnswerRevealed)
        {
            if (target.PrimaryCode is not null)
            {
                HighlightKeyboard(target.Character, target.PrimaryCode);
            }
            return;
        }

        if (_practiceDeck.RevealedHintSteps > 0 && target.PrimaryCode is not null)
        {
            var partialSteps = target.PrimaryCode.Steps.Take(_practiceDeck.RevealedHintSteps).ToList();
            string partialRaw = target.PrimaryCode.RawCode[..Math.Min(_practiceDeck.RevealedHintSteps, target.PrimaryCode.RawCode.Length)];
            var partialEntry = new CodeEntry(
                partialRaw,
                CodeKind.Standard,
                1,
                1,
                string.Join(" ", partialSteps.Select(s => s.ArrayNotation)),
                string.Join(" ", partialSteps.Select(s => s.KeyCap)),
                partialSteps);
            HighlightKeyboard(target.Character, partialEntry, T($"前 {partialSteps.Count} 碼提示", $"前 {partialSteps.Count} 码提示"));
            return;
        }

        HighlightKeyboard(null, null);
        KeyboardSummaryText.Text = T(
            "拼寫練習中（已隱藏答案，按 Tab 可逐碼提示）",
            "拼写练习中（已隐藏答案，按 Tab 可逐码提示）");
    }

    private void SubmitPracticeAnswer()
    {
        if (_practiceDeck.IsEmpty || _practiceInputBox is null)
        {
            return;
        }

        string rawChar = _practiceDeck.CurrentCharacter!;
        var target = _lookupService.LookupChar(rawChar, simplifiedMode: IsSimplified);
        var eval = ArrayPracticeEvaluator.Evaluate(target, _practiceInputBox.Text, simplifiedMode: IsSimplified);

        if (eval.NormalizedInput.Length == 0)
        {
            return;
        }

        _practiceDeck.RecordAttempt(eval.IsCorrect);
        if (eval.IsCorrect && eval.MatchedCode is not null)
        {
            _practiceFeedbackIsCorrect = true;
            _practiceFeedbackText = T(
                $"✓ 答對了（{eval.MatchedLabel}）！按 Enter / 空白鍵 進下一題，或點下方移除此難字。",
                $"✓ 答对了（{eval.MatchedLabel}）！按 Enter / 空格 进下一题，或点下方移除此难字。");
            RenderPracticeView();
            HighlightKeyboard(target.Character, eval.MatchedCode);
        }
        else
        {
            string typedNotation = ArrayKeyMap.FormatArrayNotation(eval.NormalizedInput);
            string typedCaps = ArrayKeyMap.FormatKeyCaps(eval.NormalizedInput);
            _practiceFeedbackIsCorrect = false;
            _practiceFeedbackText = T(
                $"✗ 拆碼不符（你輸入：{typedNotation} / {typedCaps}），請再試一次，或按「提示下一碼」查看提示。",
                $"✗ 拆码不符（你输入：{typedNotation} / {typedCaps}），请再试一次，或按「提示下一码」查看提示。");
            RenderPracticeView();
            if (_practiceInputBox is not null)
            {
                _practiceInputBox.Text = eval.NormalizedInput;
                _practiceInputBox.SelectAll();
                _practiceInputBox.Focus();
            }
        }
    }

    private void RevealNextPracticeHint(CharLookupResult target)
    {
        if (target.PrimaryCode is null)
        {
            return;
        }

        int totalSteps = target.PrimaryCode.Steps.Count;
        if (_practiceDeck.RevealedHintSteps < totalSteps)
        {
            _practiceDeck.RevealedHintSteps++;
            if (_practiceDeck.RevealedHintSteps >= totalSteps)
            {
                _practiceDeck.AnswerRevealed = true;
            }
        }
        else
        {
            _practiceDeck.AnswerRevealed = true;
        }

        RenderPracticeView();
    }

    private void AdvanceToNextPracticeQuestion()
    {
        _practiceDeck.MoveNext();
        ClearPracticeFeedback();
        RenderPracticeView();
    }

    private void RemoveCurrentMasteredHardChar(CharLookupResult target)
    {
        string? removedRaw = _practiceDeck.RemoveCurrentAsMastered();
        if (removedRaw is not null)
        {
            _state.Favorites.Remove(removedRaw);
        }
        _state.Favorites.Remove(target.Character);
        if (target.SourceCharacter is not null)
        {
            _state.Favorites.Remove(target.SourceCharacter);
        }

        UpdateTabLabels();
        SaveState();
        ClearPracticeFeedback();
        RenderPracticeView();
        StatusText.Text = T(
            $"已記住「{target.Character}」並從難字表移除（剩餘 {_state.Favorites.Count} 字）",
            $"已记住「{target.Character}」并从难字表移除（剩余 {_state.Favorites.Count} 字）");
    }

    private void ClearPracticeFeedback()
    {
        _practiceFeedbackText = string.Empty;
        _practiceFeedbackIsCorrect = null;
    }

    private void StartPracticeFromHardButton_Click(object sender, RoutedEventArgs e)
    {
        _practiceDeck.Reset(_state.Favorites, shuffle: _practiceShuffle);
        ClearPracticeFeedback();
        PracticeTab.IsChecked = true;
    }

    private void RenderCharacterList(IReadOnlyList<string> chars, string emptyMessage)
    {
        var results = chars.Select(ch => _lookupService.LookupChar(ch, simplifiedMode: IsSimplified)).ToList();
        _currentDisplayedResults = results;
        RenderResultCards(results, emptyMessage);
    }

    private void RenderEmptyGuide()
    {
        ResultsPanel.Children.Clear();

        var guideCard = new Border
        {
            Background = CreateBrush("#172033"),
            BorderBrush = CreateBrush("#25334D"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16),
            Margin = new Thickness(0, 6, 0, 0)
        };

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = T("快速查字根", "快速查字根"),
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = CreateBrush("#E2E8F0"),
            Margin = new Thickness(0, 0, 0, 8)
        });

        string[] tips = IsSimplified
            ?
            [
                "• 直接按 Ctrl+V 粘贴文字，或点右上「粘贴查询」立即拆码。",
                "• 当前为简体模式：同时显示简体字形拆码与「繁码打简」对照码。",
                "• 点击卡片上的「＋ 难字表」，建立专属难字表随时速查。",
                "• 全局热键 Ctrl+Alt+A 可随时从任意程序唤出或隐藏本小窗。"
            ]
            :
            [
                "• 直接按 Ctrl+V 貼上文字，或點右上「貼上查詢」立即拆碼。",
                "• 點選上方「繁／简」可即時切換繁體／簡體介面與簡體字形對照。",
                "• 點選卡片上的「＋ 難字表」，建立專屬難字表隨時速查。",
                "• 全域熱鍵 Ctrl+Alt+A 可隨時從任何程式喚出或隱藏本小窗。"
            ];

        foreach (string tip in tips)
        {
            stack.Children.Add(new TextBlock
            {
                Text = tip,
                FontSize = 14,
                Foreground = CreateBrush("#94A3B8"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6)
            });
        }

        var demoRow = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        demoRow.Children.Add(new TextBlock
        {
            Text = T("試查難字：", "试查难字："),
            FontSize = 14,
            Foreground = CreateBrush("#64748B"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 4)
        });

        string[] samples = IsSimplified
            ? ["郁", "龟", "国", "饕餮", "凹凸", "行列输入法"]
            : ["鬱", "龜", "囊", "饕餮", "凹凸", "行列輸入法"];

        foreach (string sample in samples)
        {
            var btn = new Button
            {
                Style = (Style)FindResource("FlatButtonStyle"),
                Content = sample,
                Background = CreateBrush("#1F2B42"),
                Foreground = CreateBrush("#7DD3FC"),
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(0, 0, 6, 5),
                FontSize = 14
            };
            btn.Click += (_, _) => SetQueryTextAndLookup(sample, recordHistory: true);
            demoRow.Children.Add(btn);
        }

        stack.Children.Add(demoRow);
        guideCard.Child = stack;
        ResultsPanel.Children.Add(guideCard);
    }

    private void EnsureSelectionValid(IReadOnlyList<CharLookupResult> results)
    {
        CharLookupResult? firstWithCode = results.FirstOrDefault(r => r.PrimaryCode is not null);
        if (_selectedCharacter is null || !results.Any(r => r.Character == _selectedCharacter))
        {
            _selectedCharacter = firstWithCode?.Character;
            _selectedCode = firstWithCode?.PrimaryCode;
            _selectedCodeContextLabel = null;
        }
    }

    private void RefreshKeyboardForSelection()
    {
        if (_selectedCharacter is not null && _selectedCode is not null)
        {
            HighlightKeyboard(_selectedCharacter, _selectedCode, _selectedCodeContextLabel);
        }
        else
        {
            HighlightKeyboard(null, null);
        }
    }

    private void RenderResultCards(IReadOnlyList<CharLookupResult> results, string emptyMessage)
    {
        ResultsPanel.Children.Clear();

        if (results.Count == 0)
        {
            ResultsPanel.Children.Add(new TextBlock
            {
                Text = emptyMessage,
                Foreground = CreateBrush("#64748B"),
                FontSize = 14.5,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(16, 40, 16, 16)
            });
            HighlightKeyboard(null, null);
            return;
        }

        EnsureSelectionValid(results);

        foreach (var item in results)
        {
            ResultsPanel.Children.Add(BuildResultCard(item));
        }

        RefreshKeyboardForSelection();
    }

    private bool IsInHardList(CharLookupResult result)
    {
        if (_state.Favorites.Contains(result.Character))
        {
            return true;
        }
        if (result.SourceCharacter is not null && _state.Favorites.Contains(result.SourceCharacter))
        {
            return true;
        }
        return result.Counterparts.Any(cp => _state.Favorites.Contains(cp.CounterpartChar));
    }

    private bool ToggleHardList(CharLookupResult result)
    {
        bool removedAny = _state.Favorites.Remove(result.Character);
        if (result.SourceCharacter is not null)
        {
            removedAny |= _state.Favorites.Remove(result.SourceCharacter);
        }
        foreach (var cp in result.Counterparts)
        {
            removedAny |= _state.Favorites.Remove(cp.CounterpartChar);
        }

        if (removedAny)
        {
            return false;
        }

        _state.Favorites.Insert(0, result.SourceCharacter ?? result.Character);
        return true;
    }

    private Border BuildQuickSheetRow(CharLookupResult result)
    {
        bool isSelected = result.Character == _selectedCharacter;

        var row = new Border
        {
            Background = CreateBrush(isSelected ? "#1D2C46" : "#182133"),
            BorderBrush = CreateBrush(isSelected ? "#38BDF8" : "#26334D"),
            BorderThickness = new Thickness(isSelected ? 1.4 : 1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 7, 8, 7),
            Margin = new Thickness(0, 0, 0, 5),
            Cursor = Cursors.Hand
        };

        row.MouseLeftButtonUp += (_, _) =>
        {
            if (result.PrimaryCode is not null)
            {
                SelectCharacterCode(result.Character, result.PrimaryCode);
            }
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var charBox = new Border
        {
            Width = 38,
            Height = 38,
            Background = CreateBrush("#0F1624"),
            BorderBrush = CreateBrush("#2A3A57"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        charBox.Child = new TextBlock
        {
            Text = result.Character,
            FontSize = 24,
            FontWeight = FontWeights.SemiBold,
            Foreground = CreateBrush("#F8FAFC"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(charBox, 0);
        grid.Children.Add(charBox);

        var codeWrap = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        if (result.PrimaryCode is not null)
        {
            foreach (var step in result.PrimaryCode.Steps)
            {
                codeWrap.Children.Add(BuildKeyCapPill(step, isSelected && _selectedCode == result.PrimaryCode, notationSize: 14.5, keyCapSize: 13.5));
            }
        }

        // In Simplified mode, show Traditional counterpart code badge (繁码打简) right inline!
        var tradCounterpart = result.Counterparts.FirstOrDefault(c => c.IsTraditionalCounterpart);
        if (tradCounterpart is not null)
        {
            var tradBadge = new Border
            {
                Background = CreateBrush("#4A1D6E"),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(4, 2, 0, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                ToolTip = T(
                    $"點擊於鍵盤顯示繁體「{tradCounterpart.CounterpartChar}」的拆碼",
                    $"点击在键盘显示繁体「{tradCounterpart.CounterpartChar}」的繁码打简按键")
            };
            tradBadge.Child = new TextBlock
            {
                Text = $"{T("繁碼", "繁码")}{tradCounterpart.CounterpartChar} {tradCounterpart.PrimaryCode.ArrayNotation}({tradCounterpart.PrimaryCode.KeyCaps})",
                FontSize = 12.5,
                Foreground = CreateBrush("#F5D0FE")
            };
            tradBadge.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                SelectCharacterCode(
                    result.Character,
                    tradCounterpart.PrimaryCode,
                    $"{T("繁碼", "繁码")}「{tradCounterpart.CounterpartChar}」");
            };
            codeWrap.Children.Add(tradBadge);
        }
        else
        {
            CodeEntry? fastCode = result.SpecialCodes.FirstOrDefault()
                ?? result.ShortCodes1.FirstOrDefault()
                ?? result.ShortCodes2.FirstOrDefault();
            if (fastCode is not null && fastCode != result.PrimaryCode)
            {
                string fastBg = fastCode.Kind == CodeKind.Special ? "#78350F" : "#1E3A8A";
                string fastFg = fastCode.Kind == CodeKind.Special ? "#FDE68A" : "#BFDBFE";
                string fastText = fastCode.Kind == CodeKind.Special
                    ? $"{T("特別", "特别")} {fastCode.ArrayNotation}({fastCode.KeyCaps})"
                    : $"{(fastCode.Kind == CodeKind.ShortCode1 ? T("一簡", "一简") : T("二簡", "二简"))} {fastCode.ArrayNotation}({fastCode.KeyCaps})#{fastCode.CandidateOrder}";

                var fastBadge = new Border
                {
                    Background = CreateBrush(fastBg),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(6, 2, 6, 2),
                    Margin = new Thickness(4, 2, 0, 2),
                    VerticalAlignment = VerticalAlignment.Center,
                    Cursor = Cursors.Hand,
                    ToolTip = T("點選在鍵盤顯示此特別碼 / 簡碼", "点击在键盘显示此特别码 / 简码")
                };
                fastBadge.Child = new TextBlock
                {
                    Text = fastText,
                    FontSize = 12.5,
                    Foreground = CreateBrush(fastFg)
                };
                fastBadge.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    SelectCharacterCode(result.Character, fastCode);
                };
                codeWrap.Children.Add(fastBadge);
            }
        }

        Grid.SetColumn(codeWrap, 1);
        grid.Children.Add(codeWrap);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 0, 0)
        };

        var copyBtn = new Button
        {
            Style = (Style)FindResource("FlatButtonStyle"),
            Content = T("複製", "复制"),
            FontSize = 12.5,
            Padding = new Thickness(6, 3, 6, 3),
            ToolTip = T("複製此字字根", "复制此字字根")
        };
        copyBtn.Click += (_, e) =>
        {
            e.Handled = true;
            CopyToClipboard(result.FormatCopyText(IsSimplified), T($"已複製「{result.Character}」字根", $"已复制「{result.Character}」字根"));
        };

        var removeBtn = new Button
        {
            Style = (Style)FindResource("FlatButtonStyle"),
            Content = "✕",
            FontSize = 12.5,
            Foreground = CreateBrush("#94A3B8"),
            Padding = new Thickness(6, 3, 6, 3),
            ToolTip = T("從難字表移除", "从难字表移除")
        };
        removeBtn.Click += (_, e) =>
        {
            e.Handled = true;
            ToggleHardList(result);
            UpdateTabLabels();
            SaveState();
            StatusText.Text = T($"已將「{result.Character}」從難字表移除", $"已将「{result.Character}」从难字表移除");
            RenderHardCharSheet();
        };

        actions.Children.Add(copyBtn);
        actions.Children.Add(removeBtn);
        Grid.SetColumn(actions, 2);
        grid.Children.Add(actions);

        row.Child = grid;
        return row;
    }

    private Border BuildResultCard(CharLookupResult result)
    {
        bool isSelectedCard = result.Character == _selectedCharacter;
        bool isInHardList = IsInHardList(result);

        var card = new Border
        {
            Background = CreateBrush(isSelectedCard ? "#1D2A42" : "#182133"),
            BorderBrush = CreateBrush(isSelectedCard ? "#38BDF8" : "#26334D"),
            BorderThickness = new Thickness(isSelectedCard ? 1.5 : 1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 8),
            Cursor = Cursors.Hand
        };

        card.MouseLeftButtonUp += (_, _) =>
        {
            if (result.PrimaryCode is not null)
            {
                SelectCharacterCode(result.Character, result.PrimaryCode);
            }
        };

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var leftStack = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 10, 0)
        };

        var charBox = new Border
        {
            Width = 64,
            Height = 64,
            Background = CreateBrush("#0F1624"),
            BorderBrush = CreateBrush("#2A3A57"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9)
        };
        charBox.Child = new TextBlock
        {
            Text = result.Character,
            FontSize = 38,
            FontWeight = FontWeights.SemiBold,
            Foreground = CreateBrush("#F8FAFC"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        leftStack.Children.Add(charBox);
        string subLabel = result.SourceCharacter is not null
            ? $"{result.UnicodeHex} ({result.SourceCharacter})"
            : result.UnicodeHex;
        leftStack.Children.Add(new TextBlock
        {
            Text = subLabel,
            FontSize = 11.5,
            Foreground = CreateBrush("#64748B"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 5)
        });

        var hardBtn = new Button
        {
            Style = (Style)FindResource("FlatButtonStyle"),
            Content = isInHardList ? T("✓ 已加難字", "✓ 已加难字") : T("＋ 難字表", "＋ 难字表"),
            Background = CreateBrush(isInHardList ? "#422006" : "#1B2A42"),
            BorderBrush = CreateBrush(isInHardList ? "#F59E0B" : "#334155"),
            Foreground = CreateBrush(isInHardList ? "#FCD34D" : "#7DD3FC"),
            Padding = new Thickness(6, 3, 6, 3),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4),
            ToolTip = isInHardList
                ? T("點此移出難字表", "点击移出难字表")
                : T("將此字加入難字表以便日後速查", "将此字加入难字表以便日后速查")
        };
        hardBtn.Click += (_, e) =>
        {
            e.Handled = true;
            bool added = ToggleHardList(result);
            UpdateTabLabels();
            SaveState();
            StatusText.Text = added
                ? T($"已將「{result.Character}」加入難字表", $"已将「{result.Character}」加入难字表")
                : T($"已將「{result.Character}」移出難字表", $"已将「{result.Character}」移出难字表");
            RenderCurrentView();
        };

        var copyBtn = new Button
        {
            Style = (Style)FindResource("FlatButtonStyle"),
            Content = T("複製字根", "复制字根"),
            Foreground = CreateBrush("#94A3B8"),
            Padding = new Thickness(6, 2, 6, 2),
            FontSize = 12,
            ToolTip = T("複製此字的行列字根", "复制此字的行列字根")
        };
        copyBtn.Click += (_, e) =>
        {
            e.Handled = true;
            CopyToClipboard(result.FormatCopyText(IsSimplified), T($"已複製「{result.Character}」字根", $"已复制「{result.Character}」字根"));
        };

        leftStack.Children.Add(hardBtn);
        leftStack.Children.Add(copyBtn);

        Grid.SetColumn(leftStack, 0);
        root.Children.Add(leftStack);

        var rightStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

        if (!result.Found)
        {
            rightStack.Children.Add(new TextBlock
            {
                Text = T("查無行列30字根", "查无行列30字根"),
                FontSize = 15,
                Foreground = CreateBrush("#F87171"),
                FontWeight = FontWeights.SemiBold
            });
            rightStack.Children.Add(new TextBlock
            {
                Text = T("此字元未收錄於行列30鍵碼表中。", "此字符未收录于行列30键码表中。"),
                FontSize = 13.5,
                Foreground = CreateBrush("#64748B"),
                Margin = new Thickness(0, 4, 0, 0)
            });
        }
        else
        {
            AddCodeGroup(rightStack, result.Character, T("標準", "标准"), "#0F766E", "#5EEAD4", result.StandardCodes);
            AddCodeGroup(rightStack, result.Character, T("特別", "特别"), "#92400E", "#FCD34D", result.SpecialCodes);
            AddCodeGroup(rightStack, result.Character, T("一簡", "一简"), "#4338CA", "#C7D2FE", result.ShortCodes1);
            AddCodeGroup(rightStack, result.Character, T("二簡", "二简"), "#1D4ED8", "#BAE6FD", result.ShortCodes2);
            AddCodeGroup(rightStack, result.Character, T("符號", "符号"), "#334155", "#CBD5E1", result.SymbolCodes);

            foreach (var cp in result.Counterparts)
            {
                rightStack.Children.Add(BuildCounterpartRow(result.Character, cp));
            }
        }

        Grid.SetColumn(rightStack, 1);
        root.Children.Add(rightStack);

        card.Child = root;
        return card;
    }

    private Border BuildCounterpartRow(string displayedCharacter, VariantCodeReference counterpart)
    {
        string contextLabel = $"{T("繁碼", "繁码")}「{counterpart.CounterpartChar}」";
        bool isHighlighted = displayedCharacter == _selectedCharacter
            && _selectedCode == counterpart.PrimaryCode
            && _selectedCodeContextLabel == contextLabel;

        var rowBorder = new Border
        {
            Background = CreateBrush(isHighlighted ? "#3B1D54" : "Transparent"),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(5, 4, 5, 4),
            Margin = new Thickness(0, 2, 0, 2),
            Cursor = Cursors.Hand,
            ToolTip = T(
                $"繁碼打簡參考（原繁體「{counterpart.CounterpartChar}」拆碼），點選可於鍵盤標示",
                $"繁码打简参考（原繁体「{counterpart.CounterpartChar}」拆码），点击可在键盘标示")
        };

        rowBorder.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            SelectCharacterCode(displayedCharacter, counterpart.PrimaryCode, contextLabel);
        };

        var rowPanel = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

        var tag = new Border
        {
            Background = CreateBrush("#581C87"),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(0, 1, 7, 1),
            VerticalAlignment = VerticalAlignment.Center
        };
        tag.Child = new TextBlock
        {
            Text = $"{T("繁碼", "繁码")} {counterpart.CounterpartChar}",
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = CreateBrush("#F5D0FE")
        };
        rowPanel.Children.Add(tag);

        foreach (var step in counterpart.PrimaryCode.Steps)
        {
            rowPanel.Children.Add(BuildKeyCapPill(step, isHighlighted, notationSize: 15, keyCapSize: 14));
        }

        rowBorder.Child = rowPanel;
        return rowBorder;
    }

    private void AddCodeGroup(
        StackPanel container,
        string character,
        string badgeText,
        string badgeBgHex,
        string badgeFgHex,
        IReadOnlyList<CodeEntry> entries)
    {
        if (entries.Count == 0)
        {
            return;
        }

        bool canCollapse = entries[0].Kind == CodeKind.Standard && entries.Count > 2;
        bool isExpanded = _expandedAlternates.Contains(character);
        int visibleCount = (canCollapse && !isExpanded) ? 1 : entries.Count;

        for (int i = 0; i < visibleCount; i++)
        {
            var entry = entries[i];
            container.Children.Add(BuildCodeRow(character, entry, i, badgeText, badgeBgHex, badgeFgHex));
        }

        if (canCollapse)
        {
            int hiddenCount = entries.Count - 1;
            var toggleAltBtn = new Button
            {
                Style = (Style)FindResource("FlatButtonStyle"),
                Content = isExpanded
                    ? T("收合容錯拆碼 ▲", "收起容错拆码 ▲")
                    : T($"展開另 {hiddenCount} 組容錯拆碼 ▼", $"展开另 {hiddenCount} 组容错拆码 ▼"),
                FontSize = 12.5,
                Foreground = CreateBrush("#7DD3FC"),
                Padding = new Thickness(7, 3, 7, 3),
                Margin = new Thickness(0, 1, 0, 4),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            toggleAltBtn.Click += (_, e) =>
            {
                e.Handled = true;
                if (!_expandedAlternates.Remove(character))
                {
                    _expandedAlternates.Add(character);
                }
                RenderCurrentView();
            };
            container.Children.Add(toggleAltBtn);
        }
    }

    private Border BuildCodeRow(
        string character,
        CodeEntry entry,
        int indexInGroup,
        string badgeText,
        string badgeBgHex,
        string badgeFgHex)
    {
        bool isHighlightedCode = character == _selectedCharacter
            && _selectedCode == entry
            && _selectedCodeContextLabel is null;

        var rowBorder = new Border
        {
            Background = CreateBrush(isHighlightedCode ? "#243554" : "Transparent"),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(5, 4, 5, 4),
            Margin = new Thickness(0, 0, 0, 4),
            Cursor = Cursors.Hand,
            ToolTip = T("點選可在下方鍵盤標示此組編碼的按鍵位置", "点击可在下方键盘标示此组编码的按键位置")
        };

        rowBorder.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            SelectCharacterCode(character, entry);
        };

        var rowPanel = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

        string label = (indexInGroup > 0 && entry.Kind == CodeKind.Standard) ? T("容錯", "容错") : badgeText;
        var tag = new Border
        {
            Background = CreateBrush(indexInGroup > 0 && entry.Kind == CodeKind.Standard ? "#1E293B" : badgeBgHex),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(0, 1, 7, 1),
            VerticalAlignment = VerticalAlignment.Center
        };
        tag.Child = new TextBlock
        {
            Text = label,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = CreateBrush(indexInGroup > 0 && entry.Kind == CodeKind.Standard ? "#94A3B8" : badgeFgHex)
        };
        rowPanel.Children.Add(tag);

        foreach (var step in entry.Steps)
        {
            rowPanel.Children.Add(BuildKeyCapPill(step, isHighlightedCode, notationSize: 15, keyCapSize: 14));
        }

        if (entry.Kind is CodeKind.ShortCode1 or CodeKind.ShortCode2 ||
            (entry.Kind == CodeKind.Standard && entry.CandidateCount > 1) ||
            entry.Kind == CodeKind.Special)
        {
            rowPanel.Children.Add(new TextBlock
            {
                Text = entry.GetCandidateHint(IsSimplified),
                FontSize = 13,
                Foreground = CreateBrush(entry.Kind == CodeKind.Special ? "#FBBF24" : "#94A3B8"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0)
            });
        }

        rowBorder.Child = rowPanel;
        return rowBorder;
    }

    private static Border BuildKeyCapPill(KeyStep step, bool isHighlighted, double notationSize, double keyCapSize)
    {
        var pill = new Border
        {
            Background = CreateBrush("#0F172A"),
            BorderBrush = CreateBrush(isHighlighted ? "#38BDF8" : "#334155"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(0, 1, 5, 1),
            ToolTip = step.IsArrayKey
                ? $"第 {step.StepNumber} 碼：鍵盤 {step.KeyCap} ＝ 行列 {step.ArrayNotation}（{step.BasicStroke}）\n代表字根：{step.SampleRadicals}"
                : $"第 {step.StepNumber} 碼：按鍵 {step.KeyCap}"
        };

        var pillContent = new StackPanel { Orientation = Orientation.Horizontal };
        pillContent.Children.Add(new TextBlock
        {
            Text = step.ArrayNotation,
            FontSize = notationSize,
            FontWeight = FontWeights.Bold,
            Foreground = CreateBrush("#F8FAFC"),
            VerticalAlignment = VerticalAlignment.Center
        });

        if (step.IsArrayKey)
        {
            pillContent.Children.Add(new TextBlock
            {
                Text = step.KeyCap,
                FontSize = keyCapSize,
                FontWeight = FontWeights.SemiBold,
                Foreground = CreateBrush("#38BDF8"),
                Margin = new Thickness(4, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
        }

        pill.Child = pillContent;
        return pill;
    }

    private void SelectCharacterCode(string character, CodeEntry code, string? contextLabel = null)
    {
        _selectedCharacter = character;
        _selectedCode = code;
        _selectedCodeContextLabel = contextLabel;
        RenderCurrentView();
        HighlightKeyboard(character, code, contextLabel);
    }

    private void UpdateTabLabels()
    {
        FavoritesTab.Content = $"{T("難字表", "难字表")} ({_state.Favorites.Count})";
        HistoryTab.Content = $"最近 ({_state.RecentHistory.Count})";
    }

    private void CopyToClipboard(string text, string statusMessage)
    {
        try
        {
            _lastClipboardText = text;
            System.Windows.Clipboard.SetText(text);
            StatusText.Text = statusMessage;
        }
        catch
        {
            StatusText.Text = T("剪貼簿目前被其他程式鎖定，請稍後再試", "剪贴板当前被其他程序锁定，请稍后再试");
        }
    }

    private static string? TryGetClipboardText()
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                if (System.Windows.Clipboard.ContainsText())
                {
                    return System.Windows.Clipboard.GetText();
                }
                return null;
            }
            catch
            {
                Thread.Sleep(25);
            }
        }
        return null;
    }

    private void PasteClipboardAndQuery()
    {
        string? text = TryGetClipboardText();
        if (string.IsNullOrWhiteSpace(text))
        {
            StatusText.Text = T("剪貼簿中沒有文字", "剪贴板中没有文字");
            return;
        }

        string cleaned = text.Trim();
        _lastClipboardText = text;
        SetQueryTextAndLookup(cleaned, recordHistory: true);
    }

    private void SaveState()
    {
        if (!string.IsNullOrWhiteSpace(_screenshotPath))
        {
            return;
        }

        if (WindowState == WindowState.Normal)
        {
            _state.WindowLeft = Left;
            _state.WindowTop = Top;
            _state.WindowWidth = Width;
            _state.WindowHeight = Height;
        }

        _userDataStore.Save(_state);
    }

    private void ExitApplication()
    {
        _isExiting = true;
        SaveState();
        CleanupResources();
        System.Windows.Application.Current.Shutdown();
    }

    private void CleanupResources()
    {
        DetachClipboardListener();
        if (_hotkeyRegistered)
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                NativeMethods.UnregisterHotKey(hwnd, HotkeyId);
            }
            _hotkeyRegistered = false;
        }

        _hwndSource?.RemoveHook(WndProc);
        _trayManager?.Dispose();
        _trayManager = null;
    }

    private static SolidColorBrush CreateBrush(string hex)
    {
        var brush = new SolidColorBrush((Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    // --- UI Event Handlers ---

    private void SimplifiedToggle_Click(object sender, RoutedEventArgs e)
    {
        _state.UseSimplifiedChinese = SimplifiedToggle.IsChecked == true;
        _selectedCharacter = null;
        _selectedCode = null;
        _selectedCodeContextLabel = null;
        ApplyLocalization();
        SaveState();
        RenderCurrentView();
        StatusText.Text = IsSimplified
            ? "已切换为简体模式（同时显示简体字形拆码与繁码打简参考）"
            : "已切換為繁體模式";
    }

    private void QueryTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressQueryEvent)
        {
            return;
        }

        UpdateInputPlaceholders();
        ResultsTab.IsChecked = true;
        UpdateToolbarVisibility();
        RenderQueryResults(recordHistory: true);
    }

    private void QueryTextBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        QueryTextBox.SelectAll();
    }

    private void HardCharFilterBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateHardFilterPlaceholders();
        if (FavoritesTab.IsChecked == true)
        {
            RenderHardCharSheet();
        }
    }

    private void ClearHardFilterButton_Click(object sender, RoutedEventArgs e)
    {
        HardCharFilterBox.Clear();
        HardCharFilterBox.Focus();
    }

    private void QuickModeToggle_Click(object sender, RoutedEventArgs e)
    {
        _state.HardCharQuickMode = QuickModeToggle.IsChecked == true;
        QuickModeToggle.Content = _state.HardCharQuickMode
            ? T("速查表", "速查表")
            : T("詳細卡", "详细卡");
        SaveState();
        RenderHardCharSheet();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (PracticeTab.IsChecked == true && _practiceInputBox is not null && !string.IsNullOrEmpty(_practiceInputBox.Text))
            {
                _practiceInputBox.Clear();
                _practiceInputBox.Focus();
            }
            else if (FavoritesTab.IsChecked == true && !string.IsNullOrEmpty(HardCharFilterBox.Text))
            {
                HardCharFilterBox.Clear();
                HardCharFilterBox.Focus();
            }
            else if (!string.IsNullOrEmpty(QueryTextBox.Text))
            {
                QueryTextBox.Clear();
                QueryTextBox.Focus();
            }
            else
            {
                Hide();
            }
            e.Handled = true;
        }
        else if (e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            if (!QueryTextBox.IsKeyboardFocusWithin && !HardCharFilterBox.IsKeyboardFocusWithin &&
                (_practiceInputBox is null || !_practiceInputBox.IsKeyboardFocusWithin))
            {
                PasteClipboardAndQuery();
                e.Handled = true;
            }
        }
    }

    private void PasteQueryButton_Click(object sender, RoutedEventArgs e) => PasteClipboardAndQuery();

    private void ClearInputButton_Click(object sender, RoutedEventArgs e)
    {
        QueryTextBox.Clear();
        QueryTextBox.Focus();
    }

    private void PinToggle_Click(object sender, RoutedEventArgs e)
    {
        bool pinned = PinToggle.IsChecked == true;
        Topmost = pinned;
        _state.Topmost = pinned;
        _trayManager?.UpdateStates(_state.Topmost, _state.ClipboardWatchEnabled, _state.UseSimplifiedChinese);
        SaveState();
        StatusText.Text = pinned
            ? T("已釘選於所有視窗最上層", "已固定在所有窗口最上层")
            : T("已取消視窗置頂", "已取消窗口置顶");
    }

    private void WatchToggle_Click(object sender, RoutedEventArgs e)
    {
        bool watch = WatchToggle.IsChecked == true;
        _state.ClipboardWatchEnabled = watch;
        if (watch)
        {
            _lastClipboardText = TryGetClipboardText() ?? string.Empty;
            AttachClipboardListener();
            StatusText.Text = T("已開啟剪貼簿監聽：複製中文即可自動查詢", "已开启剪贴板监听：复制中文即可自动查询");
        }
        else
        {
            DetachClipboardListener();
            StatusText.Text = T("已關閉剪貼簿自動監聽", "已关闭剪贴板自动监听");
        }

        _trayManager?.UpdateStates(_state.Topmost, _state.ClipboardWatchEnabled, _state.UseSimplifiedChinese);
        SaveState();
    }

    private void KeyboardToggle_Click(object sender, RoutedEventArgs e)
    {
        bool show = KeyboardToggle.IsChecked == true;
        _state.ShowKeyboard = show;
        KeyboardContainer.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        SaveState();
    }

    private void OpacityButton_Click(object sender, RoutedEventArgs e)
    {
        double next = _state.WindowOpacity switch
        {
            >= 0.95 => 0.90,
            >= 0.85 => 0.82,
            _ => 0.97
        };
        _state.WindowOpacity = next;
        Opacity = next;
        OpacityButton.Content = $"{(int)Math.Round(next * 100)}%";
        SaveState();
    }

    private void DedupToggle_Click(object sender, RoutedEventArgs e)
    {
        _state.DeduplicateChars = DedupToggle.IsChecked == true;
        SaveState();
        RenderCurrentView();
    }

    private void AddAllHardButton_Click(object sender, RoutedEventArgs e)
    {
        var foundChars = _currentDisplayedResults
            .Where(r => r.Found)
            .Select(r => r.SourceCharacter ?? r.Character)
            .ToList();
        if (foundChars.Count == 0)
        {
            StatusText.Text = T("目前沒有可加入難字表的字", "当前没有可加入难字表的字");
            return;
        }

        int added = UserDataStore.AddFavorites(_state, foundChars);
        UpdateTabLabels();
        SaveState();
        StatusText.Text = added > 0
            ? T($"已新增 {added} 字至難字表（共 {_state.Favorites.Count} 字）", $"已新增 {added} 字至难字表（共 {_state.Favorites.Count} 字）")
            : T("目前顯示的字皆已在難字表中", "当前显示的字均已在难字表中");
        RenderCurrentView();
    }

    private void CopyAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentDisplayedResults.Count == 0)
        {
            StatusText.Text = T("目前沒有可複製的資料", "当前没有可复制的数据");
            return;
        }

        string all = string.Join(Environment.NewLine, _currentDisplayedResults.Select(r => r.FormatCopyText(IsSimplified)));
        string label = FavoritesTab.IsChecked == true ? T("難字表", "难字表") : T("字根摘要", "字根摘要");
        CopyToClipboard(all, T($"已複製 {_currentDisplayedResults.Count} 筆{label}", $"已复制 {_currentDisplayedResults.Count} 条{label}"));
    }

    private void ViewTab_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        if (PracticeTab.IsChecked == true && _practiceDeck.IsEmpty && _state.Favorites.Count > 0)
        {
            _practiceDeck.Reset(_state.Favorites, shuffle: _practiceShuffle);
            ClearPracticeFeedback();
        }

        RenderCurrentView();
        if (FavoritesTab.IsChecked == true)
        {
            HardCharFilterBox.Focus();
        }
        else if (PracticeTab.IsChecked == true)
        {
            _practiceInputBox?.Focus();
        }
    }

    private void MinimizeToTray_Click(object sender, RoutedEventArgs e)
    {
        SaveState();
        Hide();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => ExitApplication();

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_isExiting)
        {
            SaveState();
            CleanupResources();
            System.Windows.Application.Current.Shutdown();
        }
    }
}
