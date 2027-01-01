using System.ComponentModel;
using System.Diagnostics;
using ControlCenter.Core.Abstractions;

namespace ControlCenter.Infrastructure;

/// <summary>Processes grouped by name, with CPU use measured between two samples.</summary>
public sealed class ProcessService : IProcessService
{
    private Dictionary<int, TimeSpan> _previous = new();
    private long _previousTimestamp;

    public Task<IReadOnlyList<ProcessGroup>> SampleAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => Sample(cancellationToken), cancellationToken);

    public Task<int> EndAsync(IReadOnlyList<int> processIds, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            var ended = 0;
            var session = Process.GetCurrentProcess().SessionId;
            foreach (var id in processIds)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (id <= 4 || id == Environment.ProcessId)
                {
                    continue;
                }

                try
                {
                    using var process = Process.GetProcessById(id);
                    // Services run in another session; ending them is not a task for this list.
                    if (process.SessionId != session)
                    {
                        continue;
                    }

                    process.Kill();
                    ended++;
                }
                catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
                {
                    // Already gone, or Windows does not allow it.
                }
            }

            return ended;
        }, cancellationToken);

    private IReadOnlyList<ProcessGroup> Sample(CancellationToken cancellationToken)
    {
        lock (this)
        {
            var now = Stopwatch.GetTimestamp();
            var elapsed = _previousTimestamp == 0 ? 0 : Stopwatch.GetElapsedTime(_previousTimestamp, now).TotalMilliseconds;
            var current = new Dictionary<int, TimeSpan>();
            var groups = new Dictionary<string, (List<int> Ids, long Memory, double Cpu, bool InSession)>(StringComparer.OrdinalIgnoreCase);
            int session;
            using (var self = Process.GetCurrentProcess())
            {
                session = self.SessionId;
            }


            foreach (var process in Process.GetProcesses())
            {
                using (process)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (process.Id <= 4)
                    {
                        continue;
                    }

                    try
                    {
                        var name = process.ProcessName;
                        var memory = process.WorkingSet64;
                        double cpu = 0;
                        try
                        {
                            var time = process.TotalProcessorTime;
                            current[process.Id] = time;
                            if (elapsed > 0 && _previous.TryGetValue(process.Id, out var before) && time > before)
                            {
                                cpu = (time - before).TotalMilliseconds / elapsed / Environment.ProcessorCount * 100;
                            }
                        }
                        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
                        {
                            // Protected processes hide their CPU time but still report memory.
                        }

                        if (!groups.TryGetValue(name, out var group))
                        {
                            group = (new List<int>(), 0, 0, false);
                        }

                        group.Ids.Add(process.Id);
                        groups[name] = (group.Ids, group.Memory + memory, group.Cpu + cpu,
                            group.InSession || process.SessionId == session);
                    }
                    catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
                    {
                    }
                }
            }

            _previous = current;
            _previousTimestamp = now;
            return groups
                .Select(pair => new ProcessGroup(pair.Key, pair.Value.Ids, pair.Value.Memory, Math.Clamp(pair.Value.Cpu, 0, 100),
                    pair.Value.InSession))
                .ToArray();
        }
    }
}
