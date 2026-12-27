using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

internal sealed class IronmanWriter(IronmanJournal journal)
{
    private sealed record Work(IronmanJournal.Snapshot Snapshot, bool Force, List<TaskCompletionSource<bool>> Waiters);
    private readonly object _gate = new();
    private Work _waiting;
    private bool _busy;
    private TaskCompletionSource _idle;

    internal Task WaitForIdleAsync()
    {
        lock (_gate)
        {
            if (!_busy) return Task.CompletedTask;
            return (_idle ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
        }
    }
    private readonly Queue<IronmanJournal.Result> _results = new();

    internal bool Busy { get { lock (_gate) return _busy; } }

    internal Task<bool> Submit(IronmanJournal.Snapshot snapshot, bool force)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            var requests = _waiting?.Waiters ?? [];
            requests.Add(completion);
            _waiting = new Work(snapshot, force || _waiting?.Force == true, requests);
            if (!_busy)
            {
                _busy = true;
                _ = Task.Run(Drain);
            }
        }
        return completion.Task;
    }

    internal IronmanJournal.Result[] TakeResults()
    {
        lock (_gate)
        {
            var results = _results.ToArray();
            _results.Clear();
            return results;
        }
    }

    private void Drain()
    {
        Work work;
        lock (_gate)
        {
            work = _waiting;
            _waiting = null;
        }

        while (true)
        {
            IronmanJournal.Result result;
            try
            {
                result = journal.Save(work.Snapshot, work.Force);
            }
            catch (Exception error)
            {
                // Even an exception escaping journal cleanup must release this request.
                result = new(false, false, work.Snapshot.CaptureMs, 0, 0, error.Message, work.Snapshot.Tick);
            }

            lock (_gate)
            {
                _results.Enqueue(result);
                var next = _waiting;
                _waiting = null;
                if (next == null) _busy = false;
                foreach (var request in work.Waiters) request.SetResult(result.Ok);
                if (next == null)
                {
                    _idle?.SetResult();
                    _idle = null;
                    return;
                }
                work = next;
            }
        }
    }
}

internal sealed class IronmanSaveCadence
{
    // 数值稿 §9.1。序列化单独记录，调节阈值由快照和磁盘决定。
    private static readonly int[] Seconds = [1, 2, 3, 5, 8];
    private const double CaptureMs = 8, DiskMs = 150;
    private readonly Queue<IronmanJournal.Result> _recent = new();
    private int _level;
    private long? _lightSince;
    internal int Interval => Seconds[_level];

    internal void Record(IronmanJournal.Result sample, long now)
    {
        if (!sample.Wrote) return;
        if (_recent.Count == 20) _recent.Dequeue();
        _recent.Enqueue(sample);
        if (_recent.Count < 20) return;
        double[] capture = _recent.Select(s => s.CaptureMs).Order().ToArray();
        double[] disk = _recent.Select(s => s.DiskMs).Order().ToArray();
        double c = Median(capture), d = Median(disk);
        if (c > CaptureMs || d > DiskMs || capture[^3] > 3 * CaptureMs || disk[^3] > 3 * DiskMs)
        {
            _level = Math.Min(_level + 1, Seconds.Length - 1);
            _lightSince = null;
        }
        else if (_level > 0 && c < CaptureMs / 2 && d < DiskMs / 2)
        {
            _lightSince ??= now;
            if (Stopwatch.GetElapsedTime(_lightSince.Value, now).TotalSeconds >= 60)
            {
                _level--;
                _lightSince = now;
            }
        }
        else _lightSince = null;
    }

    internal void NoteIdle() => _lightSince = null;
    private static double Median(double[] values) => (values[9] + values[10]) / 2;
}
