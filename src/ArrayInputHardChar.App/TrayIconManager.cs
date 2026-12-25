using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using WinForms = System.Windows.Forms;

namespace ArrayInputHardChar.App;

internal sealed class TrayIconManager : IDisposable
{
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly Icon _icon;
    private readonly WinForms.ToolStripMenuItem _topmostItem;
    private readonly WinForms.ToolStripMenuItem _watchItem;
    private bool _disposed;

    public event Action? ToggleWindowRequested;
    public event Action? PasteAndQueryRequested;
    public event Action? ToggleTopmostRequested;
    public event Action? ToggleClipboardWatchRequested;
    public event Action? ExitRequested;

    public TrayIconManager(bool topmost, bool watchClipboard)
    {
        _icon = CreateTrayIcon();

        var menu = new WinForms.ContextMenuStrip();
        var showItem = new WinForms.ToolStripMenuItem("顯示 / 隱藏視窗 (Ctrl+Alt+A)");
        showItem.Click += (_, _) => ToggleWindowRequested?.Invoke();

        var pasteItem = new WinForms.ToolStripMenuItem("貼上剪貼簿並查詢");
        pasteItem.Click += (_, _) => PasteAndQueryRequested?.Invoke();

        _topmostItem = new WinForms.ToolStripMenuItem("視窗置頂") { Checked = topmost };
        _topmostItem.Click += (_, _) => ToggleTopmostRequested?.Invoke();

        _watchItem = new WinForms.ToolStripMenuItem("自動監聽剪貼簿") { Checked = watchClipboard };
        _watchItem.Click += (_, _) => ToggleClipboardWatchRequested?.Invoke();

        var exitItem = new WinForms.ToolStripMenuItem("結束程式");
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        menu.Items.Add(showItem);
        menu.Items.Add(pasteItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(_topmostItem);
        menu.Items.Add(_watchItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _icon,
            Text = "行列30 字根快查（Ctrl+Alt+A）",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left)
            {
                ToggleWindowRequested?.Invoke();
            }
        };
    }

    public void UpdateStates(bool topmost, bool watchClipboard)
    {
        _topmostItem.Checked = topmost;
        _watchItem.Checked = watchClipboard;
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
