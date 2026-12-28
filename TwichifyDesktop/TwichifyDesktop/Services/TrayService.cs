using System.Diagnostics;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace TwichifyDesktop.Services;

/// <summary>Icône de la zone de notification : rouvrir, lancer avec Windows, quitter.</summary>
public sealed class TrayService : IDisposable
{
    public const string StartHiddenArgument = "--tray";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Twichify Desktop";

    private readonly Forms.NotifyIcon _icon;

    public TrayService(Action open, Action quit)
    {
        var startup = new Forms.ToolStripMenuItem("Lancer avec Windows") { Checked = IsStartupEnabled() };
        startup.Click += (_, _) =>
        {
            SetStartup(!startup.Checked);
            startup.Checked = IsStartupEnabled();
        };

        var menu = new Forms.ContextMenuStrip();
        menu.Opening += (_, _) => startup.Checked = IsStartupEnabled();
        menu.Items.Add("Ouvrir Twichify", null, (_, _) => open());
        menu.Items.Add(startup);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quitter", null, (_, _) => quit());

        _icon = new Forms.NotifyIcon
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
            Text = "Twichify Desktop",
            ContextMenuStrip = menu,
            Visible = true
        };
        _icon.DoubleClick += (_, _) => open();
    }

    public static bool IsStartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string;
    }

    public static void SetStartup(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);

            if (enabled)
                key.SetValue(ValueName, $"\"{Environment.ProcessPath}\" {StartHiddenArgument}");
            else
                key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            Debug.WriteLine("Lancement avec Windows non modifié : " + ex.Message);
        }
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
