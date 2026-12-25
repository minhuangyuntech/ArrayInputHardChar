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
    private readonly Dictionary<char, KeyTileElements> _keyboardTiles = new();
    private readonly HashSet<string> _expandedAlternates = new(StringComparer.Ordinal);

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
        string? initialHardFilter = null)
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

        // Upgrade legacy small default window size to fit enlarged fonts cleanly.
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
        PinToggle.IsChecked = _state.Topmost;
        WatchToggle.IsChecked = _state.ClipboardWatchEnabled;
        KeyboardToggle.IsChecked = _state.ShowKeyboard;
        DedupToggle.IsChecked = _state.DeduplicateChars;
        QuickModeToggle.IsChecked = _state.HardCharQuickMode;
        KeyboardContainer.Visibility = _state.ShowKeyboard ? Visibility.Visible : Visibility.Collapsed;
        OpacityButton.Content = $"{(int)Math.Round(_state.WindowOpacity * 100)}%";

        UpdateTabLabels();
        UpdateToolbarVisibility();
        StatusText.Text = $"已載入 {_lookupService.UniqueCharacterCount:N0} 字（Unicode 18.0 行列30大字集）";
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

            HotkeyHintText.Text = _hotkeyRegistered ? "熱鍵 Ctrl+Alt+A" : "熱鍵已被佔用";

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
        else if (string.IsNullOrWhiteSpace(_initialQuery))
        {
            RenderCurrentView();
        }

        if (FavoritesTab.IsChecked == true)
        {
            HardCharFilterBox.Focus();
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
        _trayManager = new TrayIconManager(_state.Topmost, _state.ClipboardWatchEnabled);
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
        StatusText.Text = $"已從剪貼簿自動查詢 {trimmed.Length} 字";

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

    private void HighlightKeyboard(string? character, CodeEntry? code)
    {
        _selectedCharacter = character;
        _selectedCode = code;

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
            KeyboardSummaryText.Text = "點選上方任一字元或編碼，於下方 30 鍵標示按鍵順序";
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

        (string bgHex, string borderHex, string fgHex, string subHex) = code.Kind switch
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
        string suffix = code.Kind is CodeKind.ShortCode1 or CodeKind.ShortCode2
            ? $" ＋ {code.CandidateHint}"
            : "";
        KeyboardSummaryText.Text = $"「{character}」{code.KindLabel}：{stepBreakdown}{suffix}";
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
        HardCharQuickBar.Visibility = isHardTab ? Visibility.Visible : Visibility.Collapsed;
        DedupToggle.Visibility = isResultsTab ? Visibility.Visible : Visibility.Collapsed;
        AddAllHardButton.Visibility = isResultsTab ? Visibility.Visible : Visibility.Collapsed;
        CopyAllButton.Content = isHardTab ? "複製難字表" : "複製全部";
    }

    private void RenderCurrentView()
    {
        UpdateToolbarVisibility();

        if (FavoritesTab.IsChecked == true)
        {
            RenderHardCharSheet();
        }
        else if (HistoryTab.IsChecked == true)
        {
            RenderCharacterList(_state.RecentHistory, "尚無最近查詢紀錄。\n貼上或輸入中文後即會自動記錄。");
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

        var results = _lookupService.LookupText(text, deduplicate: _state.DeduplicateChars);
        _currentDisplayedResults = results;

        if (recordHistory && results.Count > 0)
        {
            UserDataStore.AddHistory(_state, results.Where(r => r.Found).Select(r => r.Character));
            UpdateTabLabels();
            SaveState();
        }

        RenderResultCards(results, "未偵測到可查詢的中文字或符號。");
        StatusText.Text = $"查詢完成：共 {results.Count} 字（命中 {results.Count(r => r.Found)} 字）";
    }

    private void RenderHardCharSheet()
    {
        if (_state.Favorites.Count == 0)
        {
            _currentDisplayedResults = Array.Empty<CharLookupResult>();
            RenderEmptyHardCharGuide();
            HighlightKeyboard(null, null);
            StatusText.Text = "難字表目前為空";
            return;
        }

        string filter = HardCharFilterBox.Text;
        var filtered = _lookupService.FilterHardChars(_state.Favorites, filter);
        _currentDisplayedResults = filtered;

        if (filtered.Count == 0)
        {
            ResultsPanel.Children.Clear();
            ResultsPanel.Children.Add(new TextBlock
            {
                Text = $"難字表中找不到符合「{filter.Trim()}」的字。\n可輸入中文字、行列鍵位（如 4↓ 或 7-）或英數按鍵（如 vof）。",
                Foreground = CreateBrush("#94A3B8"),
                FontSize = 14.5,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(16, 36, 16, 16)
            });
            HighlightKeyboard(null, null);
            StatusText.Text = $"難字表速查：0 / {_state.Favorites.Count} 字";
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
            ? $"難字表速查：共 {filtered.Count} 字（點選任一列顯示按鍵順序）"
            : $"難字表速查：符合 {filtered.Count} / {_state.Favorites.Count} 字";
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
            Text = "尚無已加入的難字",
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = CreateBrush("#F1F5F9"),
            Margin = new Thickness(0, 0, 0, 8)
        });

        stack.Children.Add(new TextBlock
        {
            Text = "• 查字後按下卡片上的「＋ 加入難字表」即可收錄。\n• 難字表支援輸入字元、行列鍵位（如 4↓ / 7-）或按鍵（如 vof）即時速查。",
            FontSize = 14,
            Foreground = CreateBrush("#94A3B8"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        });

        var sampleBtn = new Button
        {
            Style = (Style)FindResource("PrimaryButtonStyle"),
            Content = "一鍵匯入 10 個常見行列難字（鬱龜囊饕餮凹凸鼎肅承）",
            HorizontalAlignment = HorizontalAlignment.Left
        };
        sampleBtn.Click += (_, _) =>
        {
            int added = UserDataStore.AddFavorites(_state, DefaultHardCharSamples);
            UpdateTabLabels();
            SaveState();
            StatusText.Text = $"已匯入 {added} 個常見行列難字至難字表";
            RenderHardCharSheet();
        };

        stack.Children.Add(sampleBtn);
        card.Child = stack;
        ResultsPanel.Children.Add(card);
    }

    private void RenderCharacterList(IReadOnlyList<string> chars, string emptyMessage)
    {
        var results = chars.Select(_lookupService.LookupChar).ToList();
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
            Text = "快速查字根",
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = CreateBrush("#E2E8F0"),
            Margin = new Thickness(0, 0, 0, 8)
        });

        string[] tips =
        [
            "• 直接按 Ctrl+V 貼上文字，或點右上「貼上查詢」立即拆碼。",
            "• 點選卡片上的「＋ 加入難字表」，建立專屬難字表隨時速查。",
            "• 開啟上方「監聽」後，在任何視窗 Ctrl+C 複製中文就會自動查詢。",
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
            Text = "試查難字：",
            FontSize = 14,
            Foreground = CreateBrush("#64748B"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 4)
        });

        foreach (string sample in new[] { "鬱", "龜", "囊", "饕餮", "凹凸", "行列輸入法" })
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
        }
    }

    private void RefreshKeyboardForSelection()
    {
        if (_selectedCharacter is not null && _selectedCode is not null)
        {
            HighlightKeyboard(_selectedCharacter, _selectedCode);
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

        // Big character badge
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

        // Compact codes (Primary standard + quick special/shortcode hint)
        var codeWrap = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        if (result.PrimaryCode is not null)
        {
            foreach (var step in result.PrimaryCode.Steps)
            {
                codeWrap.Children.Add(BuildKeyCapPill(step, isSelected, notationSize: 14.5, keyCapSize: 13.5));
            }
        }

        // Show compact special / shortcode badge if present
        CodeEntry? fastCode = result.SpecialCodes.FirstOrDefault()
            ?? result.ShortCodes1.FirstOrDefault()
            ?? result.ShortCodes2.FirstOrDefault();
        if (fastCode is not null && fastCode != result.PrimaryCode)
        {
            string fastBg = fastCode.Kind == CodeKind.Special ? "#78350F" : "#1E3A8A";
            string fastFg = fastCode.Kind == CodeKind.Special ? "#FDE68A" : "#BFDBFE";
            string fastText = fastCode.Kind == CodeKind.Special
                ? $"特別 {fastCode.ArrayNotation}({fastCode.KeyCaps})"
                : $"{(fastCode.Kind == CodeKind.ShortCode1 ? "一簡" : "二簡")} {fastCode.ArrayNotation}({fastCode.KeyCaps})#{fastCode.CandidateOrder}";

            var fastBadge = new Border
            {
                Background = CreateBrush(fastBg),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(4, 2, 0, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                ToolTip = "點選在鍵盤顯示此特別碼 / 簡碼"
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

        Grid.SetColumn(codeWrap, 1);
        grid.Children.Add(codeWrap);

        // Quick actions: Copy + Remove
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 0, 0)
        };

        var copyBtn = new Button
        {
            Style = (Style)FindResource("FlatButtonStyle"),
            Content = "複製",
            FontSize = 12.5,
            Padding = new Thickness(6, 3, 6, 3),
            ToolTip = "複製此字字根"
        };
        copyBtn.Click += (_, e) =>
        {
            e.Handled = true;
            CopyToClipboard(result.FormatCopyText(), $"已複製「{result.Character}」字根");
        };

        var removeBtn = new Button
        {
            Style = (Style)FindResource("FlatButtonStyle"),
            Content = "✕",
            FontSize = 12.5,
            Foreground = CreateBrush("#94A3B8"),
            Padding = new Thickness(6, 3, 6, 3),
            ToolTip = "從難字表移除"
        };
        removeBtn.Click += (_, e) =>
        {
            e.Handled = true;
            _state.Favorites.Remove(result.Character);
            UpdateTabLabels();
            SaveState();
            StatusText.Text = $"已將「{result.Character}」從難字表移除";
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
        bool isInHardList = _state.Favorites.Contains(result.Character);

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

        // Left: Character Hero + Unicode + Add-to-Hard-List + Copy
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
        leftStack.Children.Add(new TextBlock
        {
            Text = result.UnicodeHex,
            FontSize = 11.5,
            Foreground = CreateBrush("#64748B"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 5)
        });

        var hardBtn = new Button
        {
            Style = (Style)FindResource("FlatButtonStyle"),
            Content = isInHardList ? "✓ 已加難字" : "＋ 難字表",
            Background = CreateBrush(isInHardList ? "#422006" : "#1B2A42"),
            BorderBrush = CreateBrush(isInHardList ? "#F59E0B" : "#334155"),
            Foreground = CreateBrush(isInHardList ? "#FCD34D" : "#7DD3FC"),
            Padding = new Thickness(6, 3, 6, 3),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4),
            ToolTip = isInHardList ? "點此移出難字表" : "將此字加入難字表以便日後速查"
        };
        hardBtn.Click += (_, e) =>
        {
            e.Handled = true;
            bool added = UserDataStore.ToggleFavorite(_state, result.Character);
            UpdateTabLabels();
            SaveState();
            StatusText.Text = added ? $"已將「{result.Character}」加入難字表" : $"已將「{result.Character}」移出難字表";
            RenderCurrentView();
        };

        var copyBtn = new Button
        {
            Style = (Style)FindResource("FlatButtonStyle"),
            Content = "複製字根",
            Foreground = CreateBrush("#94A3B8"),
            Padding = new Thickness(6, 2, 6, 2),
            FontSize = 12,
            ToolTip = "複製此字的行列字根"
        };
        copyBtn.Click += (_, e) =>
        {
            e.Handled = true;
            CopyToClipboard(result.FormatCopyText(), $"已複製「{result.Character}」字根");
        };

        leftStack.Children.Add(hardBtn);
        leftStack.Children.Add(copyBtn);

        Grid.SetColumn(leftStack, 0);
        root.Children.Add(leftStack);

        // Right: Codes breakdown
        var rightStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

        if (!result.Found)
        {
            rightStack.Children.Add(new TextBlock
            {
                Text = "查無行列30字根",
                FontSize = 15,
                Foreground = CreateBrush("#F87171"),
                FontWeight = FontWeights.SemiBold
            });
            rightStack.Children.Add(new TextBlock
            {
                Text = "此字元未收錄於行列30鍵碼表中。",
                FontSize = 13.5,
                Foreground = CreateBrush("#64748B"),
                Margin = new Thickness(0, 4, 0, 0)
            });
        }
        else
        {
            AddCodeGroup(rightStack, result.Character, "標準", "#0F766E", "#5EEAD4", result.StandardCodes);
            AddCodeGroup(rightStack, result.Character, "特別", "#92400E", "#FCD34D", result.SpecialCodes);
            AddCodeGroup(rightStack, result.Character, "一簡", "#4338CA", "#C7D2FE", result.ShortCodes1);
            AddCodeGroup(rightStack, result.Character, "二簡", "#1D4ED8", "#BAE6FD", result.ShortCodes2);
            AddCodeGroup(rightStack, result.Character, "符號", "#334155", "#CBD5E1", result.SymbolCodes);
        }

        Grid.SetColumn(rightStack, 1);
        root.Children.Add(rightStack);

        card.Child = root;
        return card;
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
                Content = isExpanded ? "收合容錯拆碼 ▲" : $"展開另 {hiddenCount} 組容錯拆碼 ▼",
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
        bool isHighlightedCode = character == _selectedCharacter && _selectedCode == entry;

        var rowBorder = new Border
        {
            Background = CreateBrush(isHighlightedCode ? "#243554" : "Transparent"),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(5, 4, 5, 4),
            Margin = new Thickness(0, 0, 0, 4),
            Cursor = Cursors.Hand,
            ToolTip = "點選可在下方鍵盤標示此組編碼的按鍵位置"
        };

        rowBorder.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            SelectCharacterCode(character, entry);
        };

        var rowPanel = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

        string label = (indexInGroup > 0 && entry.Kind == CodeKind.Standard) ? "容錯" : badgeText;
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
                Text = entry.CandidateHint,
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

    private void SelectCharacterCode(string character, CodeEntry code)
    {
        _selectedCharacter = character;
        _selectedCode = code;
        RenderCurrentView();
        HighlightKeyboard(character, code);
    }

    private void UpdateTabLabels()
    {
        FavoritesTab.Content = $"難字表 ({_state.Favorites.Count})";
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
            StatusText.Text = "剪貼簿目前被其他程式鎖定，請稍後再試";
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
            StatusText.Text = "剪貼簿中沒有文字";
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
        QuickModeToggle.Content = _state.HardCharQuickMode ? "速查表" : "詳細卡";
        SaveState();
        RenderHardCharSheet();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (FavoritesTab.IsChecked == true && !string.IsNullOrEmpty(HardCharFilterBox.Text))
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
            if (!QueryTextBox.IsKeyboardFocusWithin && !HardCharFilterBox.IsKeyboardFocusWithin)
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
        _trayManager?.UpdateStates(_state.Topmost, _state.ClipboardWatchEnabled);
        SaveState();
        StatusText.Text = pinned ? "已釘選於所有視窗最上層" : "已取消視窗置頂";
    }

    private void WatchToggle_Click(object sender, RoutedEventArgs e)
    {
        bool watch = WatchToggle.IsChecked == true;
        _state.ClipboardWatchEnabled = watch;
        if (watch)
        {
            _lastClipboardText = TryGetClipboardText() ?? string.Empty;
            AttachClipboardListener();
            StatusText.Text = "已開啟剪貼簿監聽：複製中文即可自動查詢";
        }
        else
        {
            DetachClipboardListener();
            StatusText.Text = "已關閉剪貼簿自動監聽";
        }

        _trayManager?.UpdateStates(_state.Topmost, _state.ClipboardWatchEnabled);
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
        var foundChars = _currentDisplayedResults.Where(r => r.Found).Select(r => r.Character).ToList();
        if (foundChars.Count == 0)
        {
            StatusText.Text = "目前沒有可加入難字表的字";
            return;
        }

        int added = UserDataStore.AddFavorites(_state, foundChars);
        UpdateTabLabels();
        SaveState();
        StatusText.Text = added > 0
            ? $"已新增 {added} 字至難字表（共 {_state.Favorites.Count} 字）"
            : "目前顯示的字皆已在難字表中";
        RenderCurrentView();
    }

    private void CopyAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (_currentDisplayedResults.Count == 0)
        {
            StatusText.Text = "目前沒有可複製的資料";
            return;
        }

        string all = string.Join(Environment.NewLine, _currentDisplayedResults.Select(r => r.FormatCopyText()));
        string label = FavoritesTab.IsChecked == true ? "難字表" : "字根摘要";
        CopyToClipboard(all, $"已複製 {_currentDisplayedResults.Count} 筆{label}");
    }

    private void ViewTab_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        RenderCurrentView();
        if (FavoritesTab.IsChecked == true)
        {
            HardCharFilterBox.Focus();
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
