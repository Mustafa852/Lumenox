namespace ControlCenter.Core.Tweaks;

public enum PackageKind
{
    Balanced,
    Game,
    Privacy
}

/// <param name="Preselected">False for settings with a side effect many people would notice; they are offered, not assumed.</param>
public sealed record PackageItem(string TweakId, bool Preselected = true);

/// <summary>Named selections from the catalog. A package can do nothing a single switch could not.</summary>
public static class TweakPackages
{
    public static IReadOnlyList<PackageItem> Items(PackageKind package) => package switch
    {
        PackageKind.Balanced =>
        [
            new(TweakCatalog.GameModeId),
            new("sticky-keys-prompt-off"),
            new("taskbar-end-task"),
            new("privacy-ad-id"),
            new("privacy-suggestions"),
            new("privacy-tailored")
        ],
        PackageKind.Game =>
        [
            new(TweakCatalog.GameModeId),
            new("game-dvr-off"),
            new("mouse-precision-off"),
            new("sticky-keys-prompt-off"),
            new(TweakCatalog.GpuSchedulingId),
            new("widgets-off"),
            new("power-throttling-off", false),
            new("background-apps-off", false)
        ],
        _ =>
        [
            new("privacy-ad-id"),
            new("privacy-suggestions"),
            new("privacy-tailored"),
            new("privacy-web-search"),
            new("telemetry-minimum"),
            new("activity-history-off"),
            new("copilot-button-off"),
            new("widgets-off", false),
            new("recall-off", false)
        ]
    };
}
