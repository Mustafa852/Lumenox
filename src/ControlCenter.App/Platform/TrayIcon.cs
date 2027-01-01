using System.Drawing;
using System.IO;
using System.Windows.Forms;
using ControlCenter.Core;
using ControlCenter.Core.Localization;
using ControlCenter.Presentation;

namespace ControlCenter.App.Platform;

/// <summary>The notification-area icon with the actions people want without opening the window.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Shell _shell;
    private readonly Action _show;
    private readonly NotifyIcon _icon;
    private readonly Icon? _image;
    private Action? _onClick;

    public TrayIcon(Shell shell, Action show)
    {
        _shell = shell;
        _show = show;
        var path = Path.Combine(AppContext.BaseDirectory, "Lumenox.ico");
        _image = File.Exists(path) ? new Icon(path) : null;
        _icon = new NotifyIcon { Icon = _image ?? SystemIcons.Application, Text = "Lumenox", Visible = true };
        _icon.MouseClick += (_, args) =>
        {
            if (args.Button == MouseButtons.Left)
            {
                _show();
            }
        };
        _icon.BalloonTipClicked += (_, _) => (_onClick ?? _show)();
        T.LanguageChanged += OnLanguageChanged;
        Build();
    }

    private Localizer T => _shell.Services.Text;

    public void Dispose()
    {
        T.LanguageChanged -= OnLanguageChanged;
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
        _image?.Dispose();
    }

    private void OnLanguageChanged(object? sender, EventArgs e) => Build();

    private void Build()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(T["Tray.Open"], null, (_, _) => _show());
        var profiles = new ToolStripMenuItem(T["Tray.Profiles"]);
        foreach (var profile in new[] { "Game", "Night", "Standard", "Custom" })
        {
            profiles.DropDownItems.Add(T["Monitors.Profile." + profile], null,
                async (_, _) => await RunAsync(async () =>
                {
                    // The window may be hidden, so the answer has to show up next to the clock.
                    var result = await _shell.Monitors.ApplyProfileAsync(profile);
                    Balloon(result.Message, result.Applied ? ToolTipIcon.Info : ToolTipIcon.Warning);
                }));
        }

        menu.Items.Add(profiles);
        menu.Items.Add(T["Dashboard.FreeMemory"], null, async (_, _) => await RunAsync(async () =>
        {
            var result = await _shell.Services.Memory.RelieveAsync();
            Balloon(T.Format("Memory.Result", Formatting.Bytes(result.AvailableMemoryIncrease), result.TrimmedProcesses), ToolTipIcon.Info);
        }));
        menu.Items.Add(T["Update.Check"], null, (_, _) =>
        {
            _show();
            _ = _shell.NavigateAsync(_shell.Settings);
            _shell.Updates.CheckCommand.Execute(null);
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(T["Tray.Exit"], null, (_, _) => _shell.Services.Shell.RequestExit());

        var previous = _icon.ContextMenuStrip;
        _icon.ContextMenuStrip = menu;
        previous?.Dispose();
    }

    private async Task RunAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            Balloon(exception.Message, ToolTipIcon.Warning);
        }
    }

    /// <param name="onClick">Runs when the user clicks the message.</param>
    public void Tell(string message, Action onClick)
    {
        Balloon(message, ToolTipIcon.Warning);
        _onClick = onClick;
    }

    private void Balloon(string message, ToolTipIcon icon)
    {
        _onClick = null;
        _icon.ShowBalloonTip(4000, "Lumenox", message, icon);
    }
}
