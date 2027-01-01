using ControlCenter.Core.Abstractions;

namespace ControlCenter.Core.Tweaks;

public enum TweakCategory
{
    Appearance,
    Taskbar,
    Explorer,
    Privacy,
    Gaming,
    Input,
    System
}

public enum TweakKind
{
    Registry,
    TaskbarEffect
}

public enum TweakRisk
{
    Low,

    /// <summary>Has a side effect the user can run into; the text names it.</summary>
    Medium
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
    bool AbsentMeansActive = false)
{
    /// <summary>A value that goes further than <see cref="Value"/>, so it counts as switched on and is left alone.</summary>
    public RegistryData? Stricter { get; init; }
}

public sealed record TweakDefinition(
    string Id,
    TweakCategory Category,
    string Icon,
    IReadOnlyList<RegistryChange> Changes)
{
    public TweakKind Kind { get; init; } = TweakKind.Registry;
    public int MinimumBuild { get; init; }
    public int MaximumBuild { get; init; } = int.MaxValue;
    public TweakRisk Risk { get; init; }

    /// <summary>Left out of the simple view: few people need it, or it costs something they might not expect.</summary>
    public bool IsExpert { get; init; }
    public bool NotifiesShell { get; init; } = true;
    public bool NeedsSignOut { get; init; }
    public bool NeedsRestart { get; init; }

    /// <summary>Windows deletes something when this is switched on, and undoing the setting does not bring it back.</summary>
    public bool DeletesData { get; init; }
    public bool UpdatesMouse { get; init; }

    /// <summary>Applies to every user of the computer, so Windows asks for permission each time.</summary>
    public bool RequiresAdministrator { get; init; }

    public RegistryRoot Root => RequiresAdministrator ? RegistryRoot.LocalMachine : RegistryRoot.CurrentUser;
}
