using ControlCenter.Core.Abstractions;

namespace ControlCenter.Core.Tweaks;

public enum TweakCategory
{
    Appearance,
    Taskbar,
    Explorer,
    Privacy,
    Gaming,
    Input
}

public enum TweakKind
{
    Registry,
    TaskbarEffect
}

/// <summary>
/// One registry value. <see cref="WindowsDefault"/> is written when the user switches off a setting
/// that was already on before Lumenox touched it; null removes the value.
/// </summary>
public sealed record RegistryChange(
    string KeyPath,
    string ValueName,
    RegistryData Value,
    RegistryData? WindowsDefault,
    bool AbsentMeansActive = false);

public sealed record TweakDefinition(
    string Id,
    TweakCategory Category,
    string Icon,
    IReadOnlyList<RegistryChange> Changes)
{
    public TweakKind Kind { get; init; } = TweakKind.Registry;
    public int MinimumBuild { get; init; }
    public bool NotifiesShell { get; init; } = true;
    public bool NeedsSignOut { get; init; }
    public bool UpdatesMouse { get; init; }
}
