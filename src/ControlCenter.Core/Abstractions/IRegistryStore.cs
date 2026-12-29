namespace ControlCenter.Core.Abstractions;

public enum RegistryRoot
{
    CurrentUser,
    LocalMachine
}

public enum RegistryDataKind
{
    None,
    String,
    ExpandString,
    DWord,
    QWord,
    MultiString,
    Binary
}

/// <summary>A registry value. <see cref="Data"/> is string, int, long, string[] or byte[] depending on the kind.</summary>
public sealed record RegistryData(object Data, RegistryDataKind Kind)
{
    public static RegistryData DWord(int value) => new(value, RegistryDataKind.DWord);

    public static RegistryData Text(string value) => new(value, RegistryDataKind.String);

    public static RegistryData Binary(byte[] value) => new(value, RegistryDataKind.Binary);
}

/// <summary>The narrow registry surface Lumenox needs, so that change logic can be tested without Windows.</summary>
public interface IRegistryStore
{
    bool KeyExists(RegistryRoot root, string keyPath);

    RegistryData? Read(RegistryRoot root, string keyPath, string valueName);

    IReadOnlyList<string> ValueNames(RegistryRoot root, string keyPath);

    void Write(RegistryRoot root, string keyPath, string valueName, RegistryData data);

    void DeleteValue(RegistryRoot root, string keyPath, string valueName);

    void DeleteKeyTree(RegistryRoot root, string keyPath);
}
