using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Models;

namespace ControlCenter.Presentation;

/// <summary>Polls sensors once for every page and keeps a short history for the charts.</summary>
public sealed class TelemetryService
{
    public const int HistoryLength = 60;
    private readonly IHardwareMonitorService _monitor;
    private bool _busy;

    public TelemetryService(IHardwareMonitorService monitor) => _monitor = monitor;

    public HardwareSnapshot? Latest { get; private set; }

    public History Cpu { get; } = new();

    public History Memory { get; } = new();

    public History Gpu { get; } = new();

    /// <summary>How many reads have been started, to tell whether a page already made one.</summary>
    public int PollCount { get; private set; }

    public History CpuTemperature { get; } = new();

    public History GpuTemperature { get; } = new();

    public async Task PollAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        PollCount++;
        try
        {
            var snapshot = await _monitor.CaptureAsync();
            Latest = snapshot;
            Cpu.Add(snapshot.CpuUsagePercent);
            Memory.Add(snapshot.MemoryPercent);
            Gpu.Add(snapshot.GpuLoad);
            CpuTemperature.Add(snapshot.CpuTemperature);
            GpuTemperature.Add(snapshot.GpuTemperature);
        }
        finally
        {
            _busy = false;
        }
    }

    public sealed class History
    {
        private readonly Queue<double> _values = new();

        /// <summary>A new array on every change, so bound charts notice and redraw.</summary>
        public IReadOnlyList<double> Values { get; private set; } = Array.Empty<double>();

        public void Add(double? value)
        {
            if (value is not { } actual)
            {
                return;
            }

            _values.Enqueue(actual);
            while (_values.Count > HistoryLength)
            {
                _values.Dequeue();
            }

            Values = _values.ToArray();
        }
    }
}
