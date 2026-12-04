using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace IconGrid.Helpers;

/// <summary>
/// Owns the notification-area ("tray") icon that represents IconGrid while the launcher is
/// minimised. Windows 11 parks new tray icons in the hidden-icons flyout next to the clock,
/// which is where users look for a minimised launcher.
///
/// <para>Uses <see cref="NotifyIcon"/> (WinForms is already referenced by the app) instead of
/// raw <c>Shell_NotifyIcon</c>: the WPF UI thread already pumps the messages it needs.</para>
/// </summary>
internal sealed class TrayIconController : IDisposable
{
    private const int MaxTooltipLength = 63; // NotifyIcon throws above this

    private readonly Action<string> _log;
    private NotifyIcon? _notifyIcon;
    private Icon? _icon;
    private bool _ownsIcon;
    private ToolStripMenuItem? _openItem;
    private ToolStripMenuItem? _settingsItem;
    private ToolStripMenuItem? _exitItem;

    public TrayIconController(Action<string> log)
    {
        _log = log;
    }

    /// <summary>Raised on a left click or the "open" menu item.</summary>
    public event EventHandler? RestoreRequested;

    /// <summary>Raised from the "settings" menu item.</summary>
    public event EventHandler? SettingsRequested;

    /// <summary>Raised from the "exit" menu item.</summary>
    public event EventHandler? ExitRequested;

    public bool IsVisible => _notifyIcon?.Visible == true;

    /// <summary>
    /// Shows (or updates) the tray icon. The labels are passed in so a language switch is
    /// picked up the next time the launcher is minimised.
    /// </summary>
    public void Show(string tooltip, string openText, string settingsText, string exitText)
    {
        try
        {
            EnsureCreated();
            if (_notifyIcon == null)
            {
                return;
            }

            _notifyIcon.Text = Truncate(tooltip, MaxTooltipLength);
            if (_openItem != null)
            {
                _openItem.Text = openText;
            }

            if (_settingsItem != null)
            {
                _settingsItem.Text = settingsText;
            }

            if (_exitItem != null)
            {
                _exitItem.Text = exitText;
            }

            _notifyIcon.Visible = true;
        }
        catch (Exception ex)
        {
            _log($"Tray icon could not be shown: {ex.Message}");
        }
    }

    public void Hide()
    {
        if (_notifyIcon == null)
        {
            return;
        }

        try
        {
            _notifyIcon.Visible = false;
        }
        catch (Exception ex)
        {
            _log($"Tray icon could not be hidden: {ex.Message}");
        }
    }

    public void Dispose()
    {
        try
        {
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
            }
        }
        catch
        {
            // Best-effort cleanup on shutdown.
        }

        _notifyIcon = null;

        try
        {
            if (_ownsIcon)
            {
                _icon?.Dispose();
            }
        }
        catch
        {
        }

        _icon = null;
        _ownsIcon = false;
    }

    private void EnsureCreated()
    {
        if (_notifyIcon != null)
        {
            return;
        }

        _icon = LoadIcon();

        var menu = new ContextMenuStrip();
        var menuFont = SystemFonts.MenuFont ?? Control.DefaultFont;
        _openItem = new ToolStripMenuItem { Font = new Font(menuFont, FontStyle.Bold) };
        _openItem.Click += (_, _) => RestoreRequested?.Invoke(this, EventArgs.Empty);

        _settingsItem = new ToolStripMenuItem();
        _settingsItem.Click += (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty);

        _exitItem = new ToolStripMenuItem();
        _exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        menu.Items.Add(_openItem);
        menu.Items.Add(_settingsItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = _icon,
            Text = "IconGrid",
            ContextMenuStrip = menu,
            Visible = false
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                RestoreRequested?.Invoke(this, EventArgs.Empty);
            }
        };
    }

    private Icon LoadIcon()
    {
        try
        {
            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                var extracted = Icon.ExtractAssociatedIcon(exePath);
                if (extracted != null)
                {
                    _ownsIcon = true;
                    return extracted;
                }
            }
        }
        catch (Exception ex)
        {
            _log($"Tray icon could not be loaded from the executable: {ex.Message}");
        }

        _ownsIcon = false;
        return SystemIcons.Application;
    }

    private static string Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "IconGrid";
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
