using System.Drawing.Drawing2D;
using System.Reflection;
using Forms = System.Windows.Forms;

namespace TwoTone.App;

/// <summary>
/// The app's only permanent UI: a tray icon with status, the mode switch, settings and quit.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly System.Drawing.Icon _image;
    private readonly nint _imageHandle;
    private readonly Forms.ToolStripMenuItem _detectionItem;
    private readonly Dictionary<AppMode, Forms.ToolStripMenuItem> _modeItems = new();

    public TrayIcon()
    {
        (_image, _imageHandle) = CreateImage();

        _detectionItem = new Forms.ToolStripMenuItem("Detection on", null, (_, _) => ToggleDetectionRequested?.Invoke());

        var modeMenu = new Forms.ToolStripMenuItem("Mode");
        AddMode(modeMenu, AppMode.Advisory, "Mode 1: advisory");
        AddMode(modeMenu, AppMode.OnKey, "Mode 2: on my key");
        AddMode(modeMenu, AppMode.Instant, "Mode 2: instant");

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(new Forms.ToolStripMenuItem($"TwoTone {Version}") { Enabled = false });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_detectionItem);
        menu.Items.Add(modeMenu);
        menu.Items.Add(new Forms.ToolStripMenuItem("Settings…", null, (_, _) => SettingsRequested?.Invoke()));
        menu.Items.Add(new Forms.ToolStripMenuItem("Open data folder", null, (_, _) => OpenFolderRequested?.Invoke()));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(new Forms.ToolStripMenuItem("Quit", null, (_, _) => QuitRequested?.Invoke()));

        _icon = new Forms.NotifyIcon { Icon = _image, ContextMenuStrip = menu, Text = "TwoTone", Visible = true };
        _icon.DoubleClick += (_, _) => SettingsRequested?.Invoke();
    }

    public event Action? ToggleDetectionRequested;

    public event Action<AppMode>? ModeRequested;

    public event Action? SettingsRequested;

    public event Action? OpenFolderRequested;

    public event Action? QuitRequested;

    public static string Version { get; } =
        Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "dev";

    public void Update(bool detectionOn, AppMode mode, string status)
    {
        _detectionItem.Checked = detectionOn;
        foreach ((AppMode itemMode, Forms.ToolStripMenuItem item) in _modeItems) item.Checked = itemMode == mode;

        // NotifyIcon.Text is limited to 127 characters.
        string text = $"TwoTone {Version}\n{status}";
        _icon.Text = text.Length > 127 ? text[..127] : text;
    }

    public void ShowBalloon(string title, string message) => _icon.ShowBalloonTip(5000, title, message, Forms.ToolTipIcon.Warning);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _image.Dispose();
        Native.NativeMethods.DestroyIcon(_imageHandle);
    }

    private void AddMode(Forms.ToolStripMenuItem parent, AppMode mode, string label)
    {
        var item = new Forms.ToolStripMenuItem(label, null, (_, _) => ModeRequested?.Invoke(mode));
        _modeItems[mode] = item;
        parent.DropDownItems.Add(item);
    }

    // Drawn at runtime (a red and a cyan diamond) so the repo needs no binary icon file.
    private static (System.Drawing.Icon Icon, nint Handle) CreateImage()
    {
        using var bitmap = new System.Drawing.Bitmap(32, 32);
        using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(System.Drawing.Color.Transparent);
            using var red = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(0xE2, 0x5A, 0x55));
            using var cyan = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(0x6F, 0xD3, 0xDF));
            graphics.FillPolygon(red, new System.Drawing.Point[] { new(9, 4), new(17, 16), new(9, 28), new(1, 16) });
            graphics.FillPolygon(cyan, new System.Drawing.Point[] { new(23, 4), new(31, 16), new(23, 28), new(15, 16) });
        }

        nint handle = bitmap.GetHicon();
        return (System.Drawing.Icon.FromHandle(handle), handle);
    }
}
