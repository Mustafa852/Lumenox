using System.Text.Json.Serialization;
using ControlCenter.Core.Abstractions;

namespace ControlCenter.Core.Tweaks;

/// <summary>The on-disk record of every change. It is written before the change itself.</summary>
public sealed class BackupDocument
{
    /// <summary>Backups written by 1.x and 2.x. They are turned into <see cref="History"/> entries when read.</summary>
    public Dictionary<string, TweakBackup> Tweaks { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Oldest first.</summary>
    public List<ChangeEntry> History { get; set; } = new();

    /// <summary>Which entries were made together, so a package can be taken back in one step. Oldest first.</summary>
    public List<AppliedPackage> Packages { get; set; } = new();
}

public sealed class AppliedPackage
{
    public string Package { get; set; } = string.Empty;
    public DateTimeOffset Time { get; set; }
    public List<string> EntryIds { get; set; } = new();
}

/// <summary>One change Lumenox made: what was there before, and what it wrote.</summary>
public sealed class ChangeEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string TweakId { get; set; } = string.Empty;

    /// <summary>Whether the setting was switched on or off.</summary>
    public bool Enabled { get; set; }

    /// <summary>Null for changes made by a version that did not record the time.</summary>
    public DateTimeOffset? Time { get; set; }

    public DateTimeOffset? UndoneAt { get; set; }

    /// <summary>False when Lumenox stopped in the middle of the change. It can still be undone.</summary>
    public bool IsComplete { get; set; }

    /// <summary>Converted from an old backup, so what was written afterwards is not known for certain.</summary>
    public bool IsImported { get; set; }

    public List<RegistryValueBackup> Before { get; set; } = new();
    public List<RegistryValueBackup> After { get; set; } = new();
    public TaskbarSnapshot? Taskbar { get; set; }
    public PowerChange? Power { get; set; }

    [JsonIgnore]
    public bool IsLive => UndoneAt is null;
}

public sealed class PowerChange
{
    public string BeforeId { get; set; } = string.Empty;
    public string? BeforeName { get; set; }
    public string? AfterId { get; set; }
    public string? AfterName { get; set; }

    /// <summary>Plans Lumenox added to Windows for this change; they are removed when it is undone.</summary>
    public List<string> CreatedIds { get; set; } = new();
}

/// <summary>The 1.x and 2.x backup format.</summary>
public sealed class TweakBackup
{
    public List<RegistryValueBackup> RegistryValues { get; set; } = new();
    public int Order { get; set; }
    public string? PowerPlanId { get; set; }
    public string? SelectedPowerPlanId { get; set; }
    public List<string>? CreatedPowerPlanIds { get; set; }
    public Dictionary<string, AccentPolicyBackup> AccentPolicies { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> DwmBackdropPolicies { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class RegistryValueBackup
{
    public string KeyPath { get; set; } = string.Empty;
    public string ValueName { get; set; } = string.Empty;
    public bool KeyExisted { get; set; }
    public bool ValueExisted { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string? StringValue { get; set; }
    public long? NumberValue { get; set; }
    public string[]? StringArrayValue { get; set; }
    public byte[]? BinaryValue { get; set; }

    public static RegistryValueBackup From(string keyPath, string valueName, RegistryData? data, bool keyExisted = true) => new()
    {
        KeyPath = keyPath,
        ValueName = valueName,
        KeyExisted = keyExisted,
        ValueExisted = data is not null,
        Kind = (data?.Kind ?? RegistryDataKind.None).ToString(),
        StringValue = data?.Data as string,
        NumberValue = data?.Data switch { int number => number, long number => number, _ => null },
        StringArrayValue = data?.Data as string[],
        BinaryValue = data?.Data as byte[]
    };

    public bool IsSameValue(string keyPath, string valueName) =>
        KeyPath.Equals(keyPath, StringComparison.OrdinalIgnoreCase) &&
        ValueName.Equals(valueName, StringComparison.OrdinalIgnoreCase);

    /// <summary>The saved data, or null when the value did not exist or its type is unknown.</summary>
    public RegistryData? ToData()
    {
        if (!ValueExisted || !Enum.TryParse<RegistryDataKind>(Kind, out var kind))
        {
            return null;
        }

        object? data = kind switch
        {
            RegistryDataKind.String or RegistryDataKind.ExpandString => StringValue ?? string.Empty,
            RegistryDataKind.DWord => unchecked((int)(NumberValue ?? 0)),
            RegistryDataKind.QWord => NumberValue ?? 0L,
            RegistryDataKind.MultiString => StringArrayValue ?? Array.Empty<string>(),
            RegistryDataKind.Binary => BinaryValue ?? Array.Empty<byte>(),
            _ => null
        };
        return data is null ? null : new RegistryData(data, kind);
    }

    /// <summary>The value as it is shown in the history; null when it did not exist.</summary>
    public string? Display() => ToData()?.Data switch
    {
        null => null,
        string text => $"\"{text}\"",
        string[] lines => string.Join(", ", lines),
        byte[] bytes => Convert.ToHexString(bytes),
        var other => other.ToString()
    };
}

public sealed record AccentPolicyBackup(int AccentState, int AccentFlags, uint GradientColor, int AnimationId);

public sealed record TaskbarSnapshot(
    Dictionary<string, AccentPolicyBackup> AccentPolicies,
    Dictionary<string, int> DwmBackdropPolicies);
