using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using WinForms = System.Windows.Forms;

namespace ArrayInputHardChar.App;

internal sealed class TrayIconManager : IDisposable
{
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly Icon _icon;
    private readonly WinForms.ToolStripMenuItem _showItem;
    private readonly WinForms.ToolStripMenuItem _pasteItem;
    private readonly WinForms.ToolStripMenuItem _topmostItem;
    private readonly WinForms.ToolStripMenuItem _watchItem;
    private readonly WinForms.ToolStripMenuItem _simplifiedItem;
    private readonly WinForms.ToolStripMenuItem _exitItem;
    private bool _disposed;

    public event Action? ToggleWindowRequested;
    public event Action? PasteAndQueryRequested;
    public event Action? ToggleTopmostRequested;
    public event Action? ToggleClipboardWatchRequested;
    public event Action? ToggleSimplifiedRequested;
    public event Action? ExitRequested;

    public TrayIconManager(bool topmost, bool watchClipboard, bool simplified)
    {
        _icon = CreateTrayIcon();

        var menu = new WinForms.ContextMenuStrip();
        _showItem = new WinForms.ToolStripMenuItem();
        _showItem.Click += (_, _) => ToggleWindowRequested?.Invoke();

        _pasteItem = new WinForms.ToolStripMenuItem();
        _pasteItem.Click += (_, _) => PasteAndQueryRequested?.Invoke();

        _topmostItem = new WinForms.ToolStripMenuItem { Checked = topmost };
        _topmostItem.Click += (_, _) => ToggleTopmostRequested?.Invoke();

        _watchItem = new WinForms.ToolStripMenuItem { Checked = watchClipboard };
        _watchItem.Click += (_, _) => ToggleClipboardWatchRequested?.Invoke();

        _simplifiedItem = new WinForms.ToolStripMenuItem { Checked = simplified };
        _simplifiedItem.Click += (_, _) => ToggleSimplifiedRequested?.Invoke();

        _exitItem = new WinForms.ToolStripMenuItem();
        _exitItem.Click += (_, _) => ExitRequested?.Invoke();

        menu.Items.Add(_showItem);
        menu.Items.Add(_pasteItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(_topmostItem);
        menu.Items.Add(_watchItem);
        menu.Items.Add(_simplifiedItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(_exitItem);

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _icon,
            ContextMenuStrip = menu,
            Visible = true
        };

        UpdateStates(topmost, watchClipboard, simplified);

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left)
            {
                ToggleWindowRequested?.Invoke();
            }
        };
    }

    public void UpdateStates(bool topmost, bool watchClipboard, bool simplified)
    {
        _topmostItem.Checked = topmost;
        _watchItem.Checked = watchClipboard;
        _simplifiedItem.Checked = simplified;

        _notifyIcon.Text = simplified ? "行列30 字根快查（Ctrl+Alt+A）" : "行列30 字根快查（Ctrl+Alt+A）";
        _showItem.Text = simplified ? "显示 / 隐藏窗口 (Ctrl+Alt+A)" : "顯示 / 隱藏視窗 (Ctrl+Alt+A)";
        _pasteItem.Text = simplified ? "粘贴剪贴板并查询" : "貼上剪貼簿並查詢";
        _topmostItem.Text = simplified ? "窗口置顶" : "視窗置頂";
        _watchItem.Text = simplified ? "自动监听剪贴板" : "自動監聽剪貼簿";
        _simplifiedItem.Text = simplified ? "简体中文模式" : "簡體中文模式";
        _exitItem.Text = simplified ? "退出程序" : "結束程式";
    }

    private static Icon CreateTrayIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);

            using var path = CreateRoundedRect(new Rectangle(1, 1, 30, 30), 7);
            using var bgBrush = new LinearGradientBrush(
                new Rectangle(0, 0, 32, 32),
                Color.FromArgb(15, 118, 110),
                Color.FromArgb(14, 165, 233),
                45f);
            g.FillPath(bgBrush, path);

            using var pen = new Pen(Color.FromArgb(165, 243, 252), 1.4f);
            g.DrawPath(pen, path);

            using var font = new Font("Microsoft JhengHei UI", 14.5f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var sf = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center
            };
            g.DrawString("行", font, Brushes.White, new RectangleF(0, 1, 32, 31), sf);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(hIcon).Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
    {
        int diameter = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _icon.Dispose();
    }
}
