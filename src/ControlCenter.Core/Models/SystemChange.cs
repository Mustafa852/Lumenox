namespace ControlCenter.Core.Models;

/// <summary>Describes a single, previewable system change; it is not a batch-optimization request.</summary>
public sealed record SystemChange(
    string Id,
    string DisplayName,
    string Target,
    string ProposedValue,
    string ImpactDescription);

public sealed record ChangeReceipt(
    string ChangeId,
    string BackupId,
    DateTimeOffset AppliedAtUtc);
