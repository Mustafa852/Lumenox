using System.Collections.ObjectModel;
using ControlCenter.Core;
using ControlCenter.Core.Models;
using ControlCenter.Core.Settings;
using ControlCenter.Core.SystemTools;

namespace ControlCenter.Presentation.Pages;

/// <summary>A monitor setting with a range. Changes are written shortly after the slider stops moving.</summary>
public sealed class SliderSetting : ObservableObject
{
    private readonly Func<int, Task> _apply;
    private readonly Action<Exception> _onError;
    private CancellationTokenSource? _pending;
    private double _value;

    public SliderSetting(string label, string icon, int minimum, int maximum, int value, Func<int, Task> apply, Action<Exception> onError)
    {
        Label = label;
        Icon = icon;
        Minimum = minimum;
        Maximum = maximum;
        _value = value;
        _apply = apply;
        _onError = onError;
    }

    public string Label { get; }

    public string Icon { get; }

    public int Minimum { get; }

    public int Maximum { get; }

    public double Value
    {
        get => _value;
        set
        {
            var clamped = Math.Clamp(Math.Round(value), Minimum, Maximum);
            if (Set(ref _value, clamped))
            {
                Schedule((int)clamped);
            }
        }
    }

    /// <summary>Moves the slider after the value was already written elsewhere.</summary>
    public void Reflect(int value)
    {
        _pending?.Cancel();
        Set(ref _value, value, nameof(Value));
    }

    private async void Schedule(int value)
    {
        _pending?.Cancel();
        var current = _pending = new CancellationTokenSource();
        try
        {
            // DDC/CI writes are slow, so only the position the user settles on is sent.
            await Task.Delay(250, current.Token);
            await _apply(value);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            _onError(exception);
        }
    }
}

public sealed record Choice(int Value, string Label)
{
    public override string ToString() => Label;
}

public sealed class DisplayItem : ObservableObject
{
    private Choice? _refreshRate;
    private Choice? _colorPreset;
    private Choice? _inputSource;
    private bool _hdr;

    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Summary { get; init; }
    public required string Connection { get; init; }
    public bool HasConnection => Connection != "Unknown";
    public List<SliderSetting> Sliders { get; } = new();
    public SliderSetting? Brightness { get; set; }
    public List<Choice> RefreshRates { get; } = new();
    public List<Choice> ColorPresets { get; } = new();
    public List<Choice> InputSources { get; } = new();
    public bool HasRefreshRates => RefreshRates.Count > 1;
    public bool HasColorPresets => ColorPresets.Count > 1;
    public bool HasInputSources => InputSources.Count > 1;
    public bool SupportsHdr { get; init; }
    public bool HasNoControls => Sliders.Count == 0;

    public Func<DisplayItem, Choice, Task>? RefreshRateChosen { get; init; }
    public Func<DisplayItem, Choice, Task>? ColorPresetChosen { get; init; }
    public Func<DisplayItem, Choice, Task>? InputSourceChosen { get; init; }
    public Func<DisplayItem, bool, Task>? HdrChosen { get; init; }

    public Choice? RefreshRate
    {
        get => _refreshRate;
        set
        {
            if (value is not null && Set(ref _refreshRate, value))
            {
                _ = RefreshRateChosen?.Invoke(this, value);
            }
        }
    }

    public Choice? ColorPreset
    {
        get => _colorPreset;
        set
        {
            if (value is not null && Set(ref _colorPreset, value))
            {
                _ = ColorPresetChosen?.Invoke(this, value);
            }
        }
    }

    public Choice? InputSource
    {
        get => _inputSource;
        set
        {
            if (value is not null && Set(ref _inputSource, value))
            {
                _ = InputSourceChosen?.Invoke(this, value);
            }
        }
    }

    public bool Hdr
    {
        get => _hdr;
        set
        {
            if (Set(ref _hdr, value))
            {
                _ = HdrChosen?.Invoke(this, value);
            }
        }
    }

    /// <summary>Sets current values without triggering writes to the hardware.</summary>
    public void Initialize(Choice? refreshRate, Choice? colorPreset, Choice? inputSource, bool hdr)
    {
        _refreshRate = refreshRate;
        _colorPreset = colorPreset;
        _inputSource = inputSource;
        _hdr = hdr;
        RaiseAll();
    }
}

public sealed record ProfileResult(bool Applied, string Message);

public sealed class MonitorsViewModel : PageViewModel
{
    private const int RevertSeconds = 15;
    private Task _load = Task.CompletedTask;
    private bool _loading;
    private bool _isEmpty;

    public MonitorsViewModel(Shell shell) : base(shell, "Monitors", "Desktop24")
    {
        RefreshCommand = Command(LoadAsync);
        ProfileCommand = Command(parameter => ApplyProfileAsync(parameter as string ?? "Standard"));
        SaveProfileCommand = Command(SaveProfileAsync);
        SyncCommand = Command(SyncAsync);
        NightLightCommand = new RelayCommand(() => Services.Shell.Open("ms-settings:nightlight"));
    }

    public AsyncCommand RefreshCommand { get; }

    public AsyncCommand ProfileCommand { get; }

    public AsyncCommand SaveProfileCommand { get; }

    public AsyncCommand SyncCommand { get; }

    public RelayCommand NightLightCommand { get; }

    public ObservableCollection<DisplayItem> Displays { get; } = new();

    public bool IsLoading
    {
        get => _loading;
        private set => Set(ref _loading, value);
    }

    public bool IsEmpty
    {
        get => _isEmpty;
        private set => Set(ref _isEmpty, value);
    }

    public bool HasCustomProfile => Services.Settings.Current.CustomDisplayPreset.Count > 0;

    public override Task ActivateAsync() => Displays.Count == 0 ? LoadAsync() : Task.CompletedTask;

    public override void OnLanguageChanged()
    {
        Displays.Clear();
        base.OnLanguageChanged();
        if (IsSelected)
        {
            _ = LoadAsync();
        }
    }

    private Task LoadAsync() => _load.IsCompleted ? _load = DiscoverAsync() : _load;

    private async Task DiscoverAsync()
    {
        IsLoading = true;
        IsEmpty = false;
        try
        {
            var found = await Services.Displays.DiscoverAsync();
            Replace(Displays, found.Select(Create));
            IsEmpty = Displays.Count == 0;
        }
        finally
        {
            IsLoading = false;
        }
    }

    private DisplayItem Create(DisplayDescriptor display)
    {
        var resolution = display.Width is { } width && display.Height is { } height ? $"{width} × {height}" : "—";
        var rate = display.RefreshRateHz is { } hertz ? $"{hertz:0.##} Hz" : "—";
        var item = new DisplayItem
        {
            Id = display.DeviceId,
            Name = display.FriendlyName,
            Summary = $"{resolution}  ·  {rate}",
            Connection = display.ConnectionType,
            SupportsHdr = display.SupportsHdr == true,
            RefreshRateChosen = ApplyRefreshRateAsync,
            ColorPresetChosen = (target, choice) => ApplyFeatureAsync(target, Mccs.ColorPreset, choice.Value),
            InputSourceChosen = ApplyInputAsync,
            HdrChosen = ApplyHdrAsync
        };

        if (display is { SupportsBrightness: true, Brightness: { } brightness, MinimumBrightness: { } minimum, MaximumBrightness: { } maximum } && maximum > minimum)
        {
            item.Brightness = new SliderSetting(T["Monitors.Brightness"], "BrightnessHigh24", minimum, maximum, brightness,
                value => Services.Displays.SetBrightnessAsync(display.DeviceId, value), Shell.Toasts.Error);
            item.Sliders.Add(item.Brightness);
        }

        if (display is { SupportsContrast: true, Contrast: { } contrast, MinimumContrast: { } low, MaximumContrast: { } high } && high > low)
        {
            item.Sliders.Add(new SliderSetting(T["Monitors.Contrast"], "CircleHalfFill24", low, high, contrast,
                value => Services.Displays.SetFeatureAsync(display.DeviceId, Mccs.Contrast, value), Shell.Toasts.Error));
        }

        foreach (var feature in display.Features)
        {
            if (feature.Code is Mccs.Sharpness or Mccs.Volume && feature.Maximum > 0)
            {
                var (label, icon) = feature.Code == Mccs.Sharpness
                    ? (T["Monitors.Sharpness"], "Diamond24")
                    : (T["Monitors.Volume"], "Speaker224");
                item.Sliders.Add(new SliderSetting(label, icon, 0, feature.Maximum, feature.Current,
                    value => Services.Displays.SetFeatureAsync(display.DeviceId, feature.Code, value), Shell.Toasts.Error));
            }
        }

        item.RefreshRates.AddRange(display.SupportedRefreshRatesHz.Select(value => new Choice((int)Math.Round(value), $"{value:0.##} Hz")));
        var preset = display.Features.FirstOrDefault(feature => feature.Code == Mccs.ColorPreset);
        if (preset is not null)
        {
            item.ColorPresets.AddRange(preset.Options.Select(value => new Choice(value, Mccs.ColorPresetName(value))));
        }

        var input = display.Features.FirstOrDefault(feature => feature.Code == Mccs.InputSource);
        if (input is not null)
        {
            item.InputSources.AddRange(input.Options.Select(value => new Choice(value, Mccs.InputSourceName(value))));
        }

        item.Initialize(
            item.RefreshRates.FirstOrDefault(choice => display.RefreshRateHz is { } current && Math.Abs(choice.Value - current) < 1),
            item.ColorPresets.FirstOrDefault(choice => choice.Value == preset?.Current),
            item.InputSources.FirstOrDefault(choice => choice.Value == input?.Current),
            display.HdrEnabled == true);
        return item;
    }

    private async Task ApplyFeatureAsync(DisplayItem item, byte code, int value)
    {
        try
        {
            await Services.Displays.SetFeatureAsync(item.Id, code, value);
        }
        catch (Exception exception)
        {
            Shell.Toasts.Error(exception);
            await ReloadAsync();
        }
    }

    private async Task ApplyRefreshRateAsync(DisplayItem item, Choice choice)
    {
        try
        {
            var before = (await Services.Displays.DiscoverAsync())
                .FirstOrDefault(display => display.DeviceId == item.Id)?.RefreshRateHz
                ?? throw new InvalidOperationException(T["Error.DisplayRead"]);

            // Not saved yet: if the picture is gone and the PC is switched off, the old rate returns.
            await Services.Displays.SetRefreshRateAsync(item.Id, choice.Value, permanent: false);
            var keep = await KeepAsync(T.Format("Monitors.KeepMessage", item.Name, choice.Label));
            await Services.Displays.SetRefreshRateAsync(item.Id, keep ? choice.Value : (int)Math.Round(before), permanent: true);
        }
        catch (Exception exception)
        {
            Shell.Toasts.Error(exception);
        }

        await ReloadAsync();
    }

    private async Task ApplyInputAsync(DisplayItem item, Choice choice)
    {
        if (await Shell.Dialog.ConfirmAsync(T["Confirm.Title"], T.Format("Monitors.ConfirmInput", item.Name, choice.Label), isDanger: true))
        {
            await ApplyFeatureAsync(item, Mccs.InputSource, choice.Value);
        }
        else
        {
            await ReloadAsync();
        }
    }

    private async Task ApplyHdrAsync(DisplayItem item, bool enabled)
    {
        try
        {
            if (await ConfirmChangeAsync(T.Format(enabled ? "Monitors.ConfirmHdrOn" : "Monitors.ConfirmHdrOff", item.Name)))
            {
                await Services.Displays.SetHdrEnabledAsync(item.Id, enabled);
                if (!await KeepAsync(T.Format(enabled ? "Monitors.KeepHdrOn" : "Monitors.KeepHdrOff", item.Name)))
                {
                    await Services.Displays.SetHdrEnabledAsync(item.Id, !enabled);
                }
            }
        }
        catch (Exception exception)
        {
            Shell.Toasts.Error(exception);
        }

        await ReloadAsync();
    }

    /// <summary>Like Windows, keeps a new picture only if the user can still see it and says so.</summary>
    private Task<bool> KeepAsync(string message) => Shell.Dialog.ConfirmAsync(
        T["Monitors.KeepTitle"], message, T["Monitors.Keep"], timeoutSeconds: RevertSeconds, cancelText: T["Common.Undo"]);

    private Task ReloadAsync()
    {
        Displays.Clear();
        return LoadAsync();
    }

    /// <summary>Applies a brightness profile. Also used by the tray menu, so displays load on demand.</summary>
    public async Task<ProfileResult> ApplyProfileAsync(string profile)
    {
        if (Displays.Count == 0)
        {
            await LoadAsync();
        }

        var targets = Displays.Where(display => display.Brightness is not null).ToArray();
        if (targets.Length == 0)
        {
            return Report(false, T["Monitors.NoBrightness"]);
        }

        var applied = 0;
        foreach (var display in targets)
        {
            var slider = display.Brightness!;
            int? contrast = null;
            int value;
            if (profile == "Custom")
            {
                var saved = Services.Settings.Current.CustomDisplayPreset.FirstOrDefault(item => item.DeviceId == display.Id);
                if (saved is null)
                {
                    continue;
                }

                value = saved.Brightness;
                contrast = saved.Contrast;
            }
            else
            {
                var percent = profile switch { "Game" => 90, "Night" => 30, _ => 60 };
                value = slider.Minimum + (int)Math.Round((slider.Maximum - slider.Minimum) * percent / 100d);
            }

            value = Math.Clamp(value, slider.Minimum, slider.Maximum);
            await Services.Displays.SetBrightnessAsync(display.Id, value);
            slider.Reflect(value);
            var contrastSlider = display.Sliders.FirstOrDefault(item => item.Icon == "CircleHalfFill24");
            if (contrast is { } level && contrastSlider is not null)
            {
                await Services.Displays.SetFeatureAsync(display.Id, Mccs.Contrast, level);
                contrastSlider.Reflect(level);
            }

            applied++;
        }

        // Only "Custom" can skip every screen: nothing has been saved for the ones connected now.
        return applied == 0
            ? Report(false, T["Monitors.NoCustomProfile"])
            : Report(true, T.Format("Monitors.ProfileApplied", T["Monitors.Profile." + profile]));
    }

    private ProfileResult Report(bool applied, string message)
    {
        if (applied)
        {
            Shell.Toasts.Success(message);
        }
        else
        {
            Shell.Toasts.Error(message);
        }

        return new ProfileResult(applied, message);
    }

    private Task SaveProfileAsync()
    {
        Services.Settings.Current.CustomDisplayPreset = Displays
            .Where(display => display.Brightness is not null)
            .Select(display => new DisplayPreset(
                display.Id,
                (int)display.Brightness!.Value,
                display.Sliders.FirstOrDefault(item => item.Icon == "CircleHalfFill24") is { } contrast ? (int)contrast.Value : null))
            .ToList();
        if (Services.Settings.Current.CustomDisplayPreset.Count == 0)
        {
            Shell.Toasts.Error(T["Monitors.NoBrightness"]);
        }
        else if (Services.Settings.Save())
        {
            Shell.Toasts.Success(T["Monitors.ProfileSaved"]);
        }

        Raise(nameof(HasCustomProfile));
        return Task.CompletedTask;
    }

    private async Task SyncAsync()
    {
        var targets = Displays.Where(display => display.Brightness is not null).ToArray();
        if (targets.Length < 2)
        {
            Shell.Toasts.Info(T["Monitors.SyncNeedsTwo"]);
            return;
        }

        var source = targets[0].Brightness!;
        var ratio = (source.Value - source.Minimum) / (source.Maximum - source.Minimum);
        foreach (var display in targets.Skip(1))
        {
            var slider = display.Brightness!;
            var value = slider.Minimum + (int)Math.Round((slider.Maximum - slider.Minimum) * ratio);
            await Services.Displays.SetBrightnessAsync(display.Id, value);
            slider.Reflect(value);
        }

        Shell.Toasts.Success(T["Monitors.Synced"]);
    }
}
