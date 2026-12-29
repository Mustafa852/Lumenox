using ControlCenter.Core.Abstractions;

namespace ControlCenter.Core.SystemTools;

public enum StartupSource
{
    UserRegistry,
    MachineRegistry,
    MachineRegistry32,
    UserFolder,
    CommonFolder
}

public sealed record StartupEntry(string Name, string Command, StartupSource Source, bool Enabled)
{
    /// <summary>Entries that apply to every user can only be changed by an administrator.</summary>
    public bool IsMachineWide => Source is StartupSource.MachineRegistry or StartupSource.MachineRegistry32 or StartupSource.CommonFolder;
}

/// <summary>
/// Lists sign-in programs and switches them with the same StartupApproved flags Task Manager uses,
/// so nothing is deleted and every switch can be flipped back.
/// </summary>
public sealed class StartupManager
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Run32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";

    private readonly IRegistryStore _registry;
    private readonly string _userFolder;
    private readonly string _commonFolder;

    public StartupManager(IRegistryStore registry, string userFolder, string commonFolder)
    {
        _registry = registry;
        _userFolder = userFolder;
        _commonFolder = commonFolder;
    }

    public IReadOnlyList<StartupEntry> List()
    {
        var entries = new List<StartupEntry>();
        AddRegistry(entries, RegistryRoot.CurrentUser, Run, StartupSource.UserRegistry);
        AddRegistry(entries, RegistryRoot.LocalMachine, Run, StartupSource.MachineRegistry);
        AddRegistry(entries, RegistryRoot.LocalMachine, Run32, StartupSource.MachineRegistry32);
        AddFolder(entries, _userFolder, StartupSource.UserFolder);
        AddFolder(entries, _commonFolder, StartupSource.CommonFolder);
        return entries.OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public void SetEnabled(StartupEntry entry, bool enabled)
    {
        var (root, key) = ApprovedLocation(entry.Source);
        var state = new byte[12];
        state[0] = enabled ? (byte)0x02 : (byte)0x03;
        if (!enabled)
        {
            BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(state, 4);
        }

        _registry.Write(root, key, entry.Name, RegistryData.Binary(state));
    }

    private void AddRegistry(List<StartupEntry> entries, RegistryRoot root, string key, StartupSource source)
    {
        try
        {
            foreach (var name in _registry.ValueNames(root, key))
            {
                if (name.Length == 0 || _registry.Read(root, key, name)?.Data is not string command)
                {
                    continue;
                }

                entries.Add(new StartupEntry(name, command, source, IsEnabled(source, name)));
            }
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            // A protected key is skipped; the rest of the list is still useful.
        }
    }

    private void AddFolder(List<StartupEntry> entries, string folder, StartupSource source)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            return;
        }

        try
        {
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var name = Path.GetFileName(file);
                if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                entries.Add(new StartupEntry(name, file, source, IsEnabled(source, name)));
            }
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
        }
    }

    private bool IsEnabled(StartupSource source, string name)
    {
        var (root, key) = ApprovedLocation(source);
        // An odd first byte (0x03, 0x07) means disabled; a missing value means enabled.
        return _registry.Read(root, key, name)?.Data is not byte[] { Length: > 0 } state || (state[0] & 1) == 0;
    }

    private static (RegistryRoot Root, string Key) ApprovedLocation(StartupSource source) => source switch
    {
        StartupSource.UserRegistry => (RegistryRoot.CurrentUser, Approved + @"\Run"),
        StartupSource.MachineRegistry => (RegistryRoot.LocalMachine, Approved + @"\Run"),
        StartupSource.MachineRegistry32 => (RegistryRoot.LocalMachine, Approved + @"\Run32"),
        StartupSource.UserFolder => (RegistryRoot.CurrentUser, Approved + @"\StartupFolder"),
        _ => (RegistryRoot.LocalMachine, Approved + @"\StartupFolder")
    };
}

/// <summary>Controls whether Lumenox itself starts with Windows.</summary>
public sealed class AutostartSetting(IRegistryStore registry, string executablePath)
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string Name = "Lumenox";

    public bool IsEnabled =>
        registry.Read(RegistryRoot.CurrentUser, Run, Name) is not null &&
        (registry.Read(RegistryRoot.CurrentUser, Approved, Name)?.Data is not byte[] { Length: > 0 } state || (state[0] & 1) == 0);

    public void Set(bool enabled)
    {
        if (enabled)
        {
            registry.Write(RegistryRoot.CurrentUser, Run, Name, RegistryData.Text($"\"{executablePath}\" --minimized"));
        }
        else
        {
            registry.DeleteValue(RegistryRoot.CurrentUser, Run, Name);
        }

        // Clear a "disabled in Task Manager" flag so the switch means what it says.
        registry.DeleteValue(RegistryRoot.CurrentUser, Approved, Name);
    }
}
