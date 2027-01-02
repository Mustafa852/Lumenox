using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using ControlCenter.Core.Abstractions;

namespace ControlCenter.App.Platform;

public sealed class ShellService(Action requestExit) : IShellService
{
    private readonly Lazy<bool> _isAdministrator = new(() =>
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    });

    public bool IsAdministrator => _isAdministrator.Value;

    public void Open(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();

    public void ShowInFolder(string path) => Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false })?.Dispose();

    public bool RestartAsAdministrator()
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
        start.Arguments = $"--advanced-sensors --wait-pid {Environment.ProcessId}";
        try
        {
            Process.Start(start)?.Dispose();
        }
        catch (Win32Exception)
        {
            // The user declined the permission prompt.
            return false;
        }

        requestExit();
        return true;
    }

    public void RequestExit() => requestExit();

    public void CopyText(string text) => System.Windows.Clipboard.SetDataObject(text, copy: true);

    public bool SaveTextFile(string suggestedName, string content)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { FileName = suggestedName, Filter = "Text|*.txt", AddExtension = true };
        if (dialog.ShowDialog() != true)
        {
            return false;
        }

        File.WriteAllText(dialog.FileName, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return true;
    }

    public async Task FlushDnsAsync(CancellationToken cancellationToken = default)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ipconfig.exe"), "/flushdns")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var process = Process.Start(start) ?? throw new InvalidOperationException("ipconfig could not be started.");
        await process.WaitForExitAsync(cancellationToken);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"ipconfig exited with code {process.ExitCode}.");
        }
    }
}
