namespace ControlCenter.Core.Tweaks;

/// <summary>The on-disk backup format. Property names match the 1.x releases so old backups restore.</summary>
public sealed class BackupDocument
{
    public Dictionary<string, TweakBackup> Tweaks { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class TweakBackup
{
    public List<RegistryValueBackup> RegistryValues { get; set; } = new();
    /// <summary>When this was first changed, relative to the others. Restore all goes newest first.</summary>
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
}

public sealed record AccentPolicyBackup(int AccentState, int AccentFlags, uint GradientColor, int AnimationId);

public sealed record TaskbarSnapshot(
    Dictionary<string, AccentPolicyBackup> AccentPolicies,
    Dictionary<string, int> DwmBackdropPolicies);
