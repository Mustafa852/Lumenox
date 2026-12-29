using ControlCenter.Core.Abstractions;
using Microsoft.Win32;

namespace ControlCenter.Infrastructure;

/// <summary>The 64-bit registry view, so a path means the same thing Task Manager and Settings mean.</summary>
public sealed class WindowsRegistryStore : IRegistryStore
{
    public bool KeyExists(RegistryRoot root, string keyPath)
    {
        using var hive = Open(root);
        using var key = hive.OpenSubKey(keyPath, writable: false);
        return key is not null;
    }

    public RegistryData? Read(RegistryRoot root, string keyPath, string valueName)
    {
        using var hive = Open(root);
        using var key = hive.OpenSubKey(keyPath, writable: false);
        var value = key?.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return value is null ? null : new RegistryData(value, FromNative(key!.GetValueKind(valueName)));
    }

    public IReadOnlyList<string> ValueNames(RegistryRoot root, string keyPath)
    {
        using var hive = Open(root);
        using var key = hive.OpenSubKey(keyPath, writable: false);
        return key?.GetValueNames() ?? Array.Empty<string>();
    }

    public void Write(RegistryRoot root, string keyPath, string valueName, RegistryData data)
    {
        using var hive = Open(root);
        using var key = hive.CreateSubKey(keyPath, writable: true)
            ?? throw new InvalidOperationException($"Windows did not open the registry key: {keyPath}");
        key.SetValue(valueName, data.Data, ToNative(data.Kind));
    }

    public void DeleteValue(RegistryRoot root, string keyPath, string valueName)
    {
        using var hive = Open(root);
        using var key = hive.OpenSubKey(keyPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    public void DeleteKeyTree(RegistryRoot root, string keyPath)
    {
        using var hive = Open(root);
        hive.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
    }

    private static RegistryKey Open(RegistryRoot root) => RegistryKey.OpenBaseKey(
        root == RegistryRoot.LocalMachine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser,
        RegistryView.Registry64);

    private static RegistryDataKind FromNative(RegistryValueKind kind) => kind switch
    {
        RegistryValueKind.String => RegistryDataKind.String,
        RegistryValueKind.ExpandString => RegistryDataKind.ExpandString,
        RegistryValueKind.DWord => RegistryDataKind.DWord,
        RegistryValueKind.QWord => RegistryDataKind.QWord,
        RegistryValueKind.MultiString => RegistryDataKind.MultiString,
        RegistryValueKind.Binary => RegistryDataKind.Binary,
        _ => RegistryDataKind.None
    };

    private static RegistryValueKind ToNative(RegistryDataKind kind) => kind switch
    {
        RegistryDataKind.String => RegistryValueKind.String,
        RegistryDataKind.ExpandString => RegistryValueKind.ExpandString,
        RegistryDataKind.DWord => RegistryValueKind.DWord,
        RegistryDataKind.QWord => RegistryValueKind.QWord,
        RegistryDataKind.MultiString => RegistryValueKind.MultiString,
        RegistryDataKind.Binary => RegistryValueKind.Binary,
        _ => throw new NotSupportedException($"Unsupported registry value kind: {kind}")
    };
}
