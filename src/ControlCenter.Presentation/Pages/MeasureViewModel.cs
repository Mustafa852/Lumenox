using System.Collections.ObjectModel;
using ControlCenter.Core.SystemTools;

namespace ControlCenter.Presentation.Pages;

public sealed record MeasureItem(MeasureKind Kind, string Icon, string Title, string Body, string Before, string After, string Verdict, string StateColor);

/// <summary>Shows whether anything really changed, instead of promising that it did.</summary>
public sealed class MeasureViewModel : GameSection
{
    private bool _isMeasuring;

    public MeasureViewModel(Shell shell) : base(shell, "Measure", "ArrowTrendingLines24")
    {
        BeforeCommand = Command(() => TakeAsync(false));
        AfterCommand = Command(() => TakeAsync(true));
        ClearCommand = Command(ClearAsync);
    }

    public AsyncCommand BeforeCommand { get; }

    public AsyncCommand AfterCommand { get; }

    public AsyncCommand ClearCommand { get; }

    public ObservableCollection<MeasureItem> Items { get; } = new();

    public bool IsMeasuring
    {
        get => _isMeasuring;
        private set
        {
            if (Set(ref _isMeasuring, value))
            {
                Raise(nameof(CanMeasure));
                Raise(nameof(CanMeasureAfter));
            }
        }
    }

    public bool CanMeasure => !IsMeasuring;

    public bool HasBefore => Services.Measurer.Pair.Before is not null;

    public bool CanMeasureAfter => CanMeasure && HasBefore;

    public string MeasuringText => T.Format("Game.Measure.Running", Math.Ceiling(Services.Measurer.Duration.TotalSeconds));

    public string BeforeTime => Time(Services.Measurer.Pair.Before);

    public string AfterTime => Time(Services.Measurer.Pair.After);

    public override Task ActivateAsync()
    {
        Build();
        return Task.CompletedTask;
    }

    public override void OnLanguageChanged()
    {
        Build();
        base.OnLanguageChanged();
    }

    private string Time(Measurement? measurement) => measurement is null ? T["Game.Measure.NotYet"] : Shell.History.Moment(measurement.Time);

    private async Task TakeAsync(bool after)
    {
        if (IsMeasuring || after && !HasBefore)
        {
            return;
        }

        // The old pair would be gone.
        if (!after && Services.Measurer.Pair.After is not null &&
            !await Shell.Dialog.ConfirmAsync(T["Game.Measure.Before"], T["Game.Measure.ReplaceMessage"]))
        {
            return;
        }

        IsMeasuring = true;
        try
        {
            await Services.Measurer.TakeAsync(after);
        }
        finally
        {
            IsMeasuring = false;
            Build();
        }
    }

    private async Task ClearAsync()
    {
        if (await Shell.Dialog.ConfirmAsync(T["Game.Measure.Clear"], T["Game.Measure.ClearMessage"]))
        {
            Services.Measurer.Clear();
            Build();
        }
    }

    private void Build()
    {
        Replace(Items, Services.Measurer.Pair.Compare().Select(line => new MeasureItem(
            line.Kind,
            line.Kind switch
            {
                MeasureKind.Ping or MeasureKind.PacketLoss => "Router24",
                MeasureKind.MouseRate => "CursorClick24",
                MeasureKind.Firmware => "Power24",
                _ => "Clock24"
            },
            T[$"Game.Measure.{line.Kind}.Title"],
            T[$"Game.Measure.{line.Kind}.Body"],
            Value(line.Kind, line.Before, Services.Measurer.Pair.Before),
            Value(line.Kind, line.After, Services.Measurer.Pair.After),
            line.Verdict == MeasureVerdict.Incomplete ? string.Empty : T["Game.Measure.Verdict." + line.Verdict],
            line.Verdict switch { MeasureVerdict.Better => "Success", MeasureVerdict.Worse => "Warning", _ => "Muted" })));
        Raise(nameof(HasBefore));
        Raise(nameof(CanMeasureAfter));
        Raise(nameof(BeforeTime));
        Raise(nameof(AfterTime));
    }

    private string Value(MeasureKind kind, double? value, Measurement? taken) =>
        taken is null ? "—"
        : value is not { } number ? T[kind == MeasureKind.MouseRate ? "Game.Measure.MouseStill"
            : kind == MeasureKind.Ping ? "Game.Measure.NoReply" : "Game.Measure.Unreadable"]
        : kind switch
        {
            MeasureKind.Ping => T.Format("Game.Measure.Milliseconds", Math.Round(number)),
            MeasureKind.PacketLoss => T.Format("Game.Measure.Percent", Math.Round(number)),
            MeasureKind.MouseRate => $"{Math.Round(number / 5) * 5:0} Hz",
            _ => T.Format("Game.Measure.Seconds", Math.Round(number, 1))
        };
}
