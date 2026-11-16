using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Timer = System.Threading.Timer;

namespace ControlCenter.App.Services;

public enum PowerPlanChoice
{
    HighPerformance,
    UltimatePerformance
}

public interface IWindowsTweakService
{
    bool HasBackup(string tweakId);
    bool IsAcrylicSupported { get; }
    bool IsAcrylicActive { get; }
    bool IsTweakActive(string tweakId);
    Task<WindowsOptimizationStatus> GetOptimizationStatusAsync(CancellationToken cancellationToken = default);
    Task ApplyTaskbarAcrylicAsync(CancellationToken cancellationToken = default);
    Task RestoreTweakAsync(string tweakId, CancellationToken cancellationToken = default);
    Task RestoreTaskbarAcrylicAsync(CancellationToken cancellationToken = default);
    Task HideTaskbarSearchAsync(CancellationToken cancellationToken = default);
    Task ApplyClassicContextMenuAsync(CancellationToken cancellationToken = default);
    Task ShowExplorerExtensionsAndHiddenFilesAsync(CancellationToken cancellationToken = default);
    Task EnableGameModeAsync(CancellationToken cancellationToken = default);
    Task ActivatePowerPlanAsync(PowerPlanChoice choice, CancellationToken cancellationToken = default);
    Task RestoreAllAsync(CancellationToken cancellationToken = default);
}

public sealed record WindowsOptimizationStatus(bool GameModeEnabled, bool PerformancePlanActive);

/// <summary>Applies individual, current-user Windows settings after the UI has asked for confirmation.</summary>
public sealed class WindowsTweakService : IWindowsTweakService, IDisposable
{
    public const string AcrylicId = "taskbar-acrylic";
    public const string SearchId = "taskbar-search";
    public const string ContextMenuId = "classic-context-menu";
    public const string ExplorerId = "explorer-visibility";
    public const string GameModeId = "game-mode";
    public const string PowerPlanId = "power-plan";

    private const string SearchKey = @"Software\Microsoft\Windows\CurrentVersion\Search";
    private const string ExplorerKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string GameBarKey = @"Software\Microsoft\GameBar";
    private const string ClassicMenuKey = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32";
    private const string HighPerformanceTemplate = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    private const string UltimatePerformanceTemplate = "e9a42b02-d5df-448d-aa00-03f14749eb61";
    private const uint WindowCompositionAttributeAccentPolicy = 19;
    private const int AccentEnableAcrylicBlurBehind = 4;
    private const int AccentFlagsDrawAllBorders = 2;
    private const int MinimumAcrylicBuild = 18362;
    private const int MinimumSystemBackdropBuild = 22621;
    private const uint DwmAttributeSystemBackdropType = 38;
    private const int DwmBackdropAuto = 0;
    private const int DwmBackdropTransientAcrylic = 3;
    private const uint AcrylicGradientColor = 0xCC131A25;
    private static readonly TimeSpan AcrylicRefreshInterval = TimeSpan.FromSeconds(1.5);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _backupPath;
    private readonly object _gate = new();
    private BackupDocument _backup;
    private Timer? _acrylicRefreshTimer;
    private int _acrylicRefreshRunning;

    public WindowsTweakService()
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Lumenox");
        Directory.CreateDirectory(directory);
        _backupPath = Path.Combine(directory, "windows-tweak-backup.json");
        _backup = LoadBackup(_backupPath);
        if (_backup.Tweaks.ContainsKey(AcrylicId))
        {
            _acrylicRefreshTimer = new Timer(RefreshTaskbarAcrylic, null, AcrylicRefreshInterval, AcrylicRefreshInterval);
        }
    }

    public void Dispose()
    {
        Timer? timer;
        lock (_gate)
        {
            timer = _acrylicRefreshTimer;
            _acrylicRefreshTimer = null;
            timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        timer?.Dispose();
    }

    public bool IsAcrylicSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, MinimumAcrylicBuild);

    public bool IsAcrylicActive
    {
        get
        {
            lock (_gate)
            {
                return _acrylicRefreshTimer is not null && _backup.Tweaks.ContainsKey(AcrylicId);
            }
        }
    }

    public Task<WindowsOptimizationStatus> GetOptimizationStatusAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => GetOptimizationStatus(cancellationToken), cancellationToken);

    public bool HasBackup(string tweakId)
    {
        lock (_gate)
        {
            return _backup.Tweaks.ContainsKey(tweakId);
        }
    }

    public bool IsTweakActive(string tweakId)
    {
        try
        {
            return tweakId switch
            {
                AcrylicId => IsAcrylicActive,
                SearchId => ReadDword(Registry.CurrentUser, SearchKey, "SearchboxTaskbarMode") == 0,
                ContextMenuId => RegistryKeyExists(Registry.CurrentUser, ClassicMenuKey),
                ExplorerId => ReadDword(Registry.CurrentUser, ExplorerKey, "HideFileExt") == 0
                    && ReadDword(Registry.CurrentUser, ExplorerKey, "Hidden") == 1,
                GameModeId => ReadDword(Registry.CurrentUser, GameBarKey, "AllowAutoGameMode") == 1
                    && ReadDword(Registry.CurrentUser, GameBarKey, "AutoGameModeEnabled") == 1,
                _ => false
            };
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public Task ApplyTaskbarAcrylicAsync(CancellationToken cancellationToken = default) => Task.Run(() => ApplyTaskbarAcrylic(cancellationToken), cancellationToken);
    public async Task RestoreTaskbarAcrylicAsync(CancellationToken cancellationToken = default)
        => await RestoreTweakAsync(AcrylicId, cancellationToken);

    public async Task RestoreTweakAsync(string tweakId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tweakId == AcrylicId)
        {
            await StopAcrylicRefreshAsync();
        }

        await Task.Run(() => RestoreTweak(tweakId, cancellationToken), cancellationToken);
    }
    public Task HideTaskbarSearchAsync(CancellationToken cancellationToken = default) => Task.Run(() => ApplyRegistryTweak(SearchId, cancellationToken, new RegistryWrite(SearchKey, "SearchboxTaskbarMode", 0, RegistryValueKind.DWord)), cancellationToken);
    public Task ApplyClassicContextMenuAsync(CancellationToken cancellationToken = default) => Task.Run(() => ApplyClassicMenu(cancellationToken), cancellationToken);
    public Task ShowExplorerExtensionsAndHiddenFilesAsync(CancellationToken cancellationToken = default) => Task.Run(() => ApplyRegistryTweak(
        ExplorerId,
        cancellationToken,
        new RegistryWrite(ExplorerKey, "HideFileExt", 0, RegistryValueKind.DWord),
        new RegistryWrite(ExplorerKey, "Hidden", 1, RegistryValueKind.DWord)), cancellationToken);
    public Task EnableGameModeAsync(CancellationToken cancellationToken = default) => Task.Run(() => ApplyRegistryTweak(
        GameModeId,
        cancellationToken,
        new RegistryWrite(GameBarKey, "AllowAutoGameMode", 1, RegistryValueKind.DWord),
        new RegistryWrite(GameBarKey, "AutoGameModeEnabled", 1, RegistryValueKind.DWord)), cancellationToken);
    public Task ActivatePowerPlanAsync(PowerPlanChoice choice, CancellationToken cancellationToken = default) => Task.Run(() => ActivatePowerPlan(choice, cancellationToken), cancellationToken);
    public async Task RestoreAllAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await StopAcrylicRefreshAsync();
        await Task.Run(() => RestoreAll(cancellationToken), cancellationToken);
    }

    private async Task StopAcrylicRefreshAsync()
    {
        Timer? timer;
        lock (_gate)
        {
            timer = _acrylicRefreshTimer;
            _acrylicRefreshTimer = null;
            timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        if (timer is not null)
        {
            await timer.DisposeAsync();
        }
    }

    private void ApplyTaskbarAcrylic(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsAcrylicSupported)
        {
            throw new NotSupportedException("Taskbar acrylic requires Windows 10 build 18362 or later.");
        }

        var taskbars = FindTaskbars();
        if (taskbars.Count == 0)
        {
            throw new InvalidOperationException("Windows Explorer's taskbar window could not be found.");
        }

        var dwmTargets = FindTaskbarDwmTargets(taskbars);
        var originalDwmPolicies = new List<DwmPolicyChange>();
        var originalTransparency = CaptureRegistryValue(PersonalizeKey, "EnableTransparency");
        var originalColorPrevalence = CaptureRegistryValue(PersonalizeKey, "ColorPrevalence");

        lock (_gate)
        {
            if (!_backup.Tweaks.TryGetValue(AcrylicId, out var acrylicBackup))
            {
                acrylicBackup = new TweakBackup();
                _backup.Tweaks[AcrylicId] = acrylicBackup;
            }

            if (!acrylicBackup.RegistryValues.Any(value =>
                    string.Equals(value.KeyPath, PersonalizeKey, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(value.ValueName, "EnableTransparency", StringComparison.OrdinalIgnoreCase)))
            {
                acrylicBackup.RegistryValues.Add(originalTransparency);
                SaveBackup();
            }

            if (!acrylicBackup.RegistryValues.Any(value =>
                    string.Equals(value.KeyPath, PersonalizeKey, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(value.ValueName, "ColorPrevalence", StringComparison.OrdinalIgnoreCase)))
            {
                acrylicBackup.RegistryValues.Add(originalColorPrevalence);
                SaveBackup();
            }

            foreach (var (taskbar, backupKey) in GetTaskbarsWithBackupKeys(taskbars))
            {
                if (acrylicBackup.AccentPolicies.ContainsKey(backupKey)
                    || acrylicBackup.AccentPolicies.ContainsKey(taskbar.ClassName))
                {
                    continue;
                }

                if (!TryGetAccentPolicy(taskbar.Handle, out var policy))
                {
                    if (acrylicBackup.AccentPolicies.Count == 0)
                    {
                        _backup.Tweaks.Remove(AcrylicId);
                    }

                    throw new NotSupportedException("Windows did not expose the current taskbar composition policy, so the change was not made.");
                }

                acrylicBackup.AccentPolicies[backupKey] = new AccentPolicyBackup(policy.AccentState, policy.AccentFlags, policy.GradientColor, policy.AnimationId);
                SaveBackup();
            }

            foreach (var target in dwmTargets)
            {
                if (acrylicBackup.DwmBackdropPolicies.ContainsKey(target.BackupKey))
                {
                    continue;
                }

                if (TryGetDwmBackdrop(target.Handle, out var originalBackdrop))
                {
                    acrylicBackup.DwmBackdropPolicies[target.BackupKey] = originalBackdrop;
                    originalDwmPolicies.Add(new DwmPolicyChange(target, originalBackdrop));
                    SaveBackup();
                }
            }
        }

        var applied = new List<(IntPtr Handle, AccentPolicy Original)>();
        try
        {
            foreach (var taskbar in taskbars)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!TryGetAccentPolicy(taskbar.Handle, out var original))
                {
                    throw new InvalidOperationException("The current taskbar composition policy could not be read.");
                }

                applied.Add((taskbar.Handle, original));
                var acrylic = CreateAcrylicPolicy();
                if (!TrySetAccentPolicy(taskbar.Handle, acrylic))
                {
                    throw new InvalidOperationException("Windows Explorer did not accept the acrylic taskbar setting.");
                }
            }

            SetTaskbarTransparencyEnabled();
            DisableTaskbarColorPrevalence();
            foreach (var target in dwmTargets)
            {
                if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, MinimumSystemBackdropBuild)
                    && TryGetDwmBackdrop(target.Handle, out var previousBackdrop))
                {
                    if (TrySetDwmBackdrop(target.Handle, DwmBackdropTransientAcrylic))
                    {
                        originalDwmPolicies.Add(new DwmPolicyChange(target, previousBackdrop));
                    }
                }
            }
        }
        catch
        {
            foreach (var item in applied)
            {
                TrySetAccentPolicy(item.Handle, item.Original);
            }

            foreach (var item in originalDwmPolicies.DistinctBy(change => change.Target.Handle))
            {
                TrySetDwmBackdrop(item.Target.Handle, item.OriginalValue);
            }

            RestoreRegistryValue(originalTransparency);
            RestoreRegistryValue(originalColorPrevalence);
            BroadcastExplorerSettingsChanged();
            lock (_gate)
            {
                _backup.Tweaks.Remove(AcrylicId);
                SaveBackup();
            }

            throw;
        }

        lock (_gate)
        {
            _acrylicRefreshTimer ??= new Timer(
                RefreshTaskbarAcrylic,
                null,
                AcrylicRefreshInterval,
                AcrylicRefreshInterval);
        }

        BroadcastExplorerSettingsChanged();
    }

    private void RefreshTaskbarAcrylic(object? state)
    {
        if (Interlocked.Exchange(ref _acrylicRefreshRunning, 1) != 0)
        {
            return;
        }

        try
        {
            lock (_gate)
            {
                if (!_backup.Tweaks.TryGetValue(AcrylicId, out var backup))
                {
                    return;
                }

                var taskbars = FindTaskbars();
                var backupChanged = false;
                foreach (var (taskbar, backupKey) in GetTaskbarsWithBackupKeys(taskbars))
                {
                    if (!backup.AccentPolicies.ContainsKey(backupKey)
                        && !backup.AccentPolicies.ContainsKey(taskbar.ClassName)
                        && TryGetAccentPolicy(taskbar.Handle, out var original))
                    {
                        backup.AccentPolicies[backupKey] = new AccentPolicyBackup(original.AccentState, original.AccentFlags, original.GradientColor, original.AnimationId);
                        backupChanged = true;
                    }

                    if (TryGetAccentPolicy(taskbar.Handle, out var current) && !IsAcrylicPolicy(current))
                    {
                        TrySetAccentPolicy(taskbar.Handle, CreateAcrylicPolicy());
                    }
                }

                if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, MinimumSystemBackdropBuild))
                {
                    foreach (var target in FindTaskbarDwmTargets(taskbars))
                    {
                        if (!backup.DwmBackdropPolicies.ContainsKey(target.BackupKey)
                            && TryGetDwmBackdrop(target.Handle, out var originalBackdrop))
                        {
                            backup.DwmBackdropPolicies[target.BackupKey] = originalBackdrop;
                            backupChanged = true;
                        }

                        if (TryGetDwmBackdrop(target.Handle, out var currentBackdrop)
                            && currentBackdrop != DwmBackdropTransientAcrylic)
                        {
                            TrySetDwmBackdrop(target.Handle, DwmBackdropTransientAcrylic);
                        }
                    }
                }

                if (backupChanged)
                {
                    SaveBackup();
                }
            }
        }
        catch
        {
            // Taskbar windows can temporarily disappear during an Explorer restart; retry on the next tick.
        }
        finally
        {
            Volatile.Write(ref _acrylicRefreshRunning, 0);
        }
    }

    private static AccentPolicy CreateAcrylicPolicy() => new(
        AccentEnableAcrylicBlurBehind,
        AccentFlagsDrawAllBorders,
        AcrylicGradientColor,
        0);

    private static bool IsAcrylicPolicy(AccentPolicy policy) =>
        policy.AccentState == AccentEnableAcrylicBlurBehind
        && policy.AccentFlags == AccentFlagsDrawAllBorders
        && policy.GradientColor == AcrylicGradientColor;

    private void RestoreTweak(string tweakId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_backup.Tweaks.TryGetValue(tweakId, out var backup))
            {
                return;
            }

            foreach (var value in backup.RegistryValues)
            {
                cancellationToken.ThrowIfCancellationRequested();
                RestoreRegistryValue(value);
            }

            if (tweakId == PowerPlanId && !string.IsNullOrWhiteSpace(backup.PowerPlanId))
            {
                RunPowerCfg("/setactive", backup.PowerPlanId);
                foreach (var createdPlan in backup.CreatedPowerPlanIds ?? new List<string>())
                {
                    RunPowerCfg("/delete", createdPlan);
                }
            }

            if (tweakId == AcrylicId)
            {
                RestoreAccentPolicies(backup.AccentPolicies);
                RestoreDwmBackdropPolicies(backup.DwmBackdropPolicies);
            }

            _backup.Tweaks.Remove(tweakId);
            if (_backup.Tweaks.Count == 0)
            {
                if (File.Exists(_backupPath)) File.Delete(_backupPath);
            }
            else
            {
                SaveBackup();
            }
        }

        BroadcastExplorerSettingsChanged();
    }

    private void ApplyClassicMenu(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            CaptureRegistryValues(ContextMenuId, new RegistryWrite(ClassicMenuKey, string.Empty, string.Empty, RegistryValueKind.String));
            using var key = Registry.CurrentUser.CreateSubKey(ClassicMenuKey, writable: true)
                ?? throw new InvalidOperationException("The current-user registry key could not be created.");
            key.SetValue(string.Empty, string.Empty, RegistryValueKind.String);
            SaveBackup();
        }

        BroadcastExplorerSettingsChanged();
    }

    private void ApplyRegistryTweak(string tweakId, CancellationToken cancellationToken, params RegistryWrite[] writes)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            CaptureRegistryValues(tweakId, writes);
            foreach (var write in writes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var key = Registry.CurrentUser.CreateSubKey(write.KeyPath, writable: true)
                    ?? throw new InvalidOperationException($"The current-user registry key could not be opened: {write.KeyPath}");
                key.SetValue(write.ValueName, write.Value, write.Kind);
            }

            SaveBackup();
        }

        if (tweakId is SearchId or ExplorerId)
        {
            BroadcastExplorerSettingsChanged();
        }
    }

    private void ActivatePowerPlan(PowerPlanChoice choice, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var originalPlan = GetActivePowerPlan();
        var template = choice == PowerPlanChoice.HighPerformance ? HighPerformanceTemplate : UltimatePerformanceTemplate;
        var selectedPlan = FindPowerPlan(template);

        lock (_gate)
        {
            if (!_backup.Tweaks.TryGetValue(PowerPlanId, out var backup))
            {
                backup = new TweakBackup { PowerPlanId = originalPlan };
                _backup.Tweaks[PowerPlanId] = backup;
                SaveBackup();
            }

            if (selectedPlan is null)
            {
                var duplicateOutput = RunPowerCfg("/duplicatescheme", template);
                selectedPlan = FindGuid(duplicateOutput);
                if (selectedPlan is null)
                {
                    throw new InvalidOperationException("Windows could not create the requested power plan.");
                }

                backup.CreatedPowerPlanIds ??= new List<string>();
                if (!backup.CreatedPowerPlanIds.Contains(selectedPlan, StringComparer.OrdinalIgnoreCase))
                {
                    backup.CreatedPowerPlanIds.Add(selectedPlan);
                }
            }

            backup!.SelectedPowerPlanId = selectedPlan;
            SaveBackup();
        }

        cancellationToken.ThrowIfCancellationRequested();
        RunPowerCfg("/setactive", selectedPlan);
    }

    private WindowsOptimizationStatus GetOptimizationStatus(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var gameMode = false;
        using (var key = Registry.CurrentUser.OpenSubKey(GameBarKey, writable: false))
        {
            var automatic = key?.GetValue("AllowAutoGameMode");
            var enabled = key?.GetValue("AutoGameModeEnabled");
            gameMode = automatic is int autoMode && autoMode == 1 && enabled is int gameModeEnabled && gameModeEnabled == 1;
        }

        var activePlan = GetActivePowerPlan();
        string? selectedPlan;
        lock (_gate)
        {
            _backup.Tweaks.TryGetValue(PowerPlanId, out var savedPlan);
            selectedPlan = savedPlan?.SelectedPowerPlanId;
        }

        var highPlanActive = string.Equals(activePlan, HighPerformanceTemplate, StringComparison.OrdinalIgnoreCase)
            || string.Equals(activePlan, UltimatePerformanceTemplate, StringComparison.OrdinalIgnoreCase)
            || string.Equals(activePlan, selectedPlan, StringComparison.OrdinalIgnoreCase);
        return new WindowsOptimizationStatus(gameMode, highPlanActive);
    }

    private void RestoreAll(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            foreach (var (tweakId, backup) in _backup.Tweaks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (var value in backup.RegistryValues)
                {
                    RestoreRegistryValue(value);
                }

                if (tweakId == PowerPlanId && !string.IsNullOrWhiteSpace(backup.PowerPlanId))
                {
                    RunPowerCfg("/setactive", backup.PowerPlanId);
                    foreach (var createdPlan in backup.CreatedPowerPlanIds ?? new List<string>())
                    {
                        RunPowerCfg("/delete", createdPlan);
                    }
                }

                if (tweakId == AcrylicId)
                {
                    RestoreAccentPolicies(backup.AccentPolicies);
                    RestoreDwmBackdropPolicies(backup.DwmBackdropPolicies);
                }
            }

            _backup = new BackupDocument();
            if (File.Exists(_backupPath))
            {
                File.Delete(_backupPath);
            }
        }

        BroadcastExplorerSettingsChanged();
    }

    private void CaptureRegistryValues(string tweakId, params RegistryWrite[] values)
    {
        if (_backup.Tweaks.ContainsKey(tweakId))
        {
            return;
        }

        var backup = new TweakBackup();
        foreach (var value in values)
        {
            backup.RegistryValues.Add(CaptureRegistryValue(value.KeyPath, value.ValueName));
        }

        _backup.Tweaks[tweakId] = backup;
        SaveBackup();
    }

    private static RegistryValueBackup CaptureRegistryValue(string keyPath, string valueName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(keyPath, writable: false);
        var keyExisted = key is not null;
        var actualValueName = valueName.Length == 0 ? null : valueName;
        var valueNames = key?.GetValueNames() ?? Array.Empty<string>();
        var valueExisted = keyExisted && valueNames.Contains(valueName, StringComparer.OrdinalIgnoreCase);
        var kind = valueExisted ? key!.GetValueKind(actualValueName) : RegistryValueKind.None;
        var rawValue = valueExisted ? key!.GetValue(actualValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) : null;
        var result = new RegistryValueBackup
        {
            KeyPath = keyPath,
            ValueName = valueName,
            KeyExisted = keyExisted,
            ValueExisted = valueExisted,
            Kind = kind.ToString()
        };

        switch (kind)
        {
            case RegistryValueKind.String:
            case RegistryValueKind.ExpandString:
                result.StringValue = rawValue as string;
                break;
            case RegistryValueKind.DWord:
                result.NumberValue = rawValue is int dword ? dword : null;
                break;
            case RegistryValueKind.QWord:
                result.NumberValue = rawValue is long qword ? qword : null;
                break;
            case RegistryValueKind.MultiString:
                result.StringArrayValue = rawValue as string[];
                break;
            case RegistryValueKind.Binary:
                result.BinaryValue = rawValue as byte[];
                break;
        }

        return result;
    }

    private static void RestoreRegistryValue(RegistryValueBackup value)
    {
        if (!value.KeyExisted)
        {
            Registry.CurrentUser.DeleteSubKeyTree(value.KeyPath, throwOnMissingSubKey: false);
            return;
        }

        using var key = Registry.CurrentUser.OpenSubKey(value.KeyPath, writable: true)
            ?? Registry.CurrentUser.CreateSubKey(value.KeyPath, writable: true);
        if (key is null)
        {
            throw new InvalidOperationException($"Could not restore registry key: {value.KeyPath}");
        }

        var name = value.ValueName.Length == 0 ? string.Empty : value.ValueName;
        if (!value.ValueExisted)
        {
            key.DeleteValue(name, throwOnMissingValue: false);
            return;
        }

        if (!Enum.TryParse<RegistryValueKind>(value.Kind, out var kind))
        {
            throw new InvalidDataException($"Unknown saved registry value type: {value.Kind}");
        }

        object data = kind switch
        {
            RegistryValueKind.String or RegistryValueKind.ExpandString => value.StringValue ?? string.Empty,
            RegistryValueKind.DWord => checked((int)(value.NumberValue ?? 0)),
            RegistryValueKind.QWord => value.NumberValue ?? 0,
            RegistryValueKind.MultiString => value.StringArrayValue ?? Array.Empty<string>(),
            RegistryValueKind.Binary => value.BinaryValue ?? Array.Empty<byte>(),
            _ => throw new InvalidDataException($"Unsupported saved registry type: {kind}")
        };
        key.SetValue(name, data, kind);
    }

    private void SaveBackup()
    {
        var temporaryPath = _backupPath + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(_backup, JsonOptions));
        if (File.Exists(_backupPath))
        {
            File.Replace(temporaryPath, _backupPath, null, ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(temporaryPath, _backupPath);
        }
    }

    private static BackupDocument LoadBackup(string path)
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<BackupDocument>(File.ReadAllText(path)) ?? new BackupDocument()
                : new BackupDocument();
        }
        catch (JsonException) { return new BackupDocument(); }
        catch (IOException) { return new BackupDocument(); }
        catch (UnauthorizedAccessException) { return new BackupDocument(); }
    }

    private static string GetActivePowerPlan()
    {
        var output = RunPowerCfg("/getactivescheme");
        return FindGuid(output) ?? throw new InvalidOperationException("Windows did not return the currently active power plan.");
    }

    private static string? FindPowerPlan(string guid)
    {
        var output = RunPowerCfg("/list");
        return Regex.IsMatch(output, Regex.Escape(guid), RegexOptions.IgnoreCase) ? guid : null;
    }

    private static string RunPowerCfg(params string[] arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo("powercfg.exe")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }
        };
        foreach (var argument in arguments)
        {
            process.StartInfo.ArgumentList.Add(argument);
        }

        if (!process.Start())
        {
            throw new InvalidOperationException("Windows power configuration utility could not be started.");
        }

        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(15000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException("Windows power configuration did not finish in time.");
        }

        Task.WaitAll(outputTask, errorTask);
        var output = outputTask.Result + Environment.NewLine + errorTask.Result;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(output)
                ? $"powercfg exited with code {process.ExitCode}."
                : output.Trim());
        }

        return output;
    }

    private static string? FindGuid(string output)
    {
        var match = Regex.Match(output, "[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}");
        return match.Success ? match.Value : null;
    }

    private static List<TaskbarWindow> FindTaskbars()
    {
        var windows = new List<TaskbarWindow>();
        EnumWindows((handle, _) =>
        {
            var className = new StringBuilder(128);
            GetClassName(handle, className, className.Capacity);
            var name = className.ToString();
            if (name is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            {
                windows.Add(new TaskbarWindow(handle, name));
            }

            return true;
        }, IntPtr.Zero);
        return windows;
    }

    private static List<DwmWindowTarget> FindTaskbarDwmTargets(IReadOnlyList<TaskbarWindow> taskbars)
    {
        var targets = new List<DwmWindowTarget>();
        foreach (var (taskbar, taskbarKey) in GetTaskbarsWithBackupKeys(taskbars))
        {
            targets.Add(new DwmWindowTarget(taskbar.Handle, taskbarKey));
            var ordinals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            EnumChildWindows(taskbar.Handle, (handle, _) =>
            {
                var className = new StringBuilder(128);
                GetClassName(handle, className, className.Capacity);
                var name = className.ToString();
                if (name.Contains("Xaml", StringComparison.OrdinalIgnoreCase)
                    || name.Contains("Composition", StringComparison.OrdinalIgnoreCase))
                {
                    ordinals.TryGetValue(name, out var ordinal);
                    ordinals[name] = ordinal + 1;
                    targets.Add(new DwmWindowTarget(handle, $"{taskbarKey}|{name}#{ordinal}"));
                }

                return true;
            }, IntPtr.Zero);
        }

        return targets;
    }

    private static bool TryGetDwmBackdrop(IntPtr window, out int backdropType)
    {
        backdropType = DwmBackdropAuto;
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, MinimumSystemBackdropBuild))
        {
            return false;
        }

        return DwmGetWindowAttribute(window, DwmAttributeSystemBackdropType, out backdropType, sizeof(int)) >= 0;
    }

    private static bool TrySetDwmBackdrop(IntPtr window, int backdropType) =>
        DwmSetWindowAttribute(window, DwmAttributeSystemBackdropType, ref backdropType, sizeof(int)) >= 0;

    private static void SetTaskbarTransparencyEnabled()
    {
        using var key = Registry.CurrentUser.CreateSubKey(PersonalizeKey, writable: true)
            ?? throw new InvalidOperationException("The current user's Windows personalization setting could not be opened.");
        if (key.GetValue("EnableTransparency") is not int enabled || enabled != 1)
        {
            key.SetValue("EnableTransparency", 1, RegistryValueKind.DWord);
        }
    }

    private static void DisableTaskbarColorPrevalence()
    {
        using var key = Registry.CurrentUser.CreateSubKey(PersonalizeKey, writable: true)
            ?? throw new InvalidOperationException("The current user's Windows personalization setting could not be opened.");
        if (key.GetValue("ColorPrevalence") is not int enabled || enabled != 0)
        {
            key.SetValue("ColorPrevalence", 0, RegistryValueKind.DWord);
        }
    }

    private static int? ReadDword(RegistryKey root, string keyPath, string valueName)
    {
        using var key = root.OpenSubKey(keyPath, writable: false);
        return key?.GetValue(valueName) is int value ? value : null;
    }

    private static bool RegistryKeyExists(RegistryKey root, string keyPath)
    {
        using var key = root.OpenSubKey(keyPath, writable: false);
        return key is not null;
    }

    private static bool TryGetAccentPolicy(IntPtr window, out AccentPolicy policy)
    {
        policy = default;
        var size = Marshal.SizeOf<AccentPolicy>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            var data = new WindowCompositionAttributeData
            {
                Attribute = WindowCompositionAttributeAccentPolicy,
                Data = buffer,
                SizeOfData = size
            };
            if (!GetWindowCompositionAttribute(window, ref data))
            {
                return false;
            }

            policy = Marshal.PtrToStructure<AccentPolicy>(buffer);
            return true;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static bool TrySetAccentPolicy(IntPtr window, AccentPolicy policy)
    {
        var size = Marshal.SizeOf<AccentPolicy>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(policy, buffer, false);
            var data = new WindowCompositionAttributeData
            {
                Attribute = WindowCompositionAttributeAccentPolicy,
                Data = buffer,
                SizeOfData = size
            };
            return SetWindowCompositionAttribute(window, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static IEnumerable<(TaskbarWindow Window, string BackupKey)> GetTaskbarsWithBackupKeys(IReadOnlyList<TaskbarWindow> taskbars)
    {
        var classOrdinals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var taskbar in taskbars)
        {
            classOrdinals.TryGetValue(taskbar.ClassName, out var ordinal);
            classOrdinals[taskbar.ClassName] = ordinal + 1;
            yield return (taskbar, $"{taskbar.ClassName}#{ordinal}");
        }
    }

    private static void RestoreAccentPolicies(IReadOnlyDictionary<string, AccentPolicyBackup> savedPolicies)
    {
        foreach (var (taskbar, backupKey) in GetTaskbarsWithBackupKeys(FindTaskbars()))
        {
            // Fall back to the pre-index format so backups created by earlier builds remain restorable.
            if (savedPolicies.TryGetValue(backupKey, out var saved) || savedPolicies.TryGetValue(taskbar.ClassName, out saved))
            {
                TrySetAccentPolicy(taskbar.Handle, new AccentPolicy(saved.AccentState, saved.AccentFlags, saved.GradientColor, saved.AnimationId));
            }
        }
    }

    private static void RestoreDwmBackdropPolicies(IReadOnlyDictionary<string, int> savedPolicies)
    {
        if (savedPolicies.Count == 0)
        {
            return;
        }

        foreach (var target in FindTaskbarDwmTargets(FindTaskbars()))
        {
            if (savedPolicies.TryGetValue(target.BackupKey, out var saved))
            {
                TrySetDwmBackdrop(target.Handle, saved);
            }
        }
    }

    private static void BroadcastExplorerSettingsChanged()
    {
        SendMessageTimeout(new IntPtr(0xFFFF), 0x001A, IntPtr.Zero, IntPtr.Zero, 0x0002, 5000, out _);
    }

    private sealed record RegistryWrite(string KeyPath, string ValueName, object Value, RegistryValueKind Kind);
    private sealed record TaskbarWindow(IntPtr Handle, string ClassName);
    private sealed record DwmWindowTarget(IntPtr Handle, string BackupKey);
    private sealed record DwmPolicyChange(DwmWindowTarget Target, int OriginalValue);

    private sealed class BackupDocument
    {
        public Dictionary<string, TweakBackup> Tweaks { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class TweakBackup
    {
        public List<RegistryValueBackup> RegistryValues { get; set; } = new();
        public string? PowerPlanId { get; set; }
        public string? SelectedPowerPlanId { get; set; }
        public List<string>? CreatedPowerPlanIds { get; set; }
        public Dictionary<string, AccentPolicyBackup> AccentPolicies { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> DwmBackdropPolicies { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class RegistryValueBackup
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

    private sealed record AccentPolicyBackup(int AccentState, int AccentFlags, uint GradientColor, int AnimationId);

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public AccentPolicy(int accentState, int accentFlags, uint gradientColor, int animationId)
        {
            AccentState = accentState;
            AccentFlags = accentFlags;
            GradientColor = gradientColor;
            AnimationId = animationId;
        }

        public int AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public uint Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetClassName(IntPtr window, StringBuilder className, int maxCount);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowCompositionAttribute(IntPtr window, ref WindowCompositionAttributeData data);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowCompositionAttribute(IntPtr window, ref WindowCompositionAttributeData data);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out int value, int valueSize);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr window, uint attribute, ref int value, int valueSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);
}
