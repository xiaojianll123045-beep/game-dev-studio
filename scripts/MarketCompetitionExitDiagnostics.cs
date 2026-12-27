#if DEBUG
using System;
using System.Diagnostics;

internal sealed class MarketCompetitionExitDiagnostics
{
    internal const int MaxRuns = 12;
    private static readonly bool Enabled = Environment.GetEnvironmentVariable("GDT_MARKET_EXIT_TRACE") == "1";

    private readonly Action<string> _write;
    private readonly int _month, _run, _companies;
    private readonly long _started = Stopwatch.GetTimestamp();
    private long _phaseStarted;
    private int _callbacks;

    internal static MarketCompetitionExitDiagnostics Begin(ref int runs, int month, int companies, MarketCompetitionExitState state,
        Action<string> sink = null)
    {
        if (!Enabled || runs >= MaxRuns) return null;
        return new(++runs, month, companies, state, sink ?? (text => Godot.GD.Print(text)));
    }

    private MarketCompetitionExitDiagnostics(int run, int month, int companies, MarketCompetitionExitState state, Action<string> write)
    {
        _month = month;
        _run = run;
        _companies = companies;
        _write = write;
        _phaseStarted = _started;
        Log("begin", state);
    }

    internal void CandidatesReady(MarketCompetitionExitState state) => Log("candidates", state);
    internal void ReadyToDeliver(MarketCompetitionExitState state) => Log("queued", state);
    internal void CallbackStarted() => _callbacks++;
    internal void Finish(MarketCompetitionExitState state, bool completed) => Log(completed ? "complete" : "failed", state);

    private void Log(string stage, MarketCompetitionExitState state)
    {
        long now = Stopwatch.GetTimestamp();
        double phaseMs = Stopwatch.GetElapsedTime(_phaseStarted, now).TotalMilliseconds;
        double totalMs = Stopwatch.GetElapsedTime(_started, now).TotalMilliseconds;
        _write(FormattableString.Invariant($"MARKET_EXIT_TRACE month={_month} run={_run} limit={MaxRuns} stage={stage} companies={_companies} pending={state.Pending.Count} delivered={state.Delivered.Count} callbacks={_callbacks} phase_ms={phaseMs:F3} total_ms={totalMs:F3}"));
        _phaseStarted = Stopwatch.GetTimestamp();
    }
}
#endif
