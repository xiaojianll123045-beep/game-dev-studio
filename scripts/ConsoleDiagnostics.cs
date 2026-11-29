using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

// Godot can call both callbacks from worker threads. Never log from inside a logger.
internal sealed partial class ConsoleDiagnostics : Logger
{
    internal sealed record Entry(long seq, DateTime utc, string level, string message, string file, int line, string function);
    private readonly object _gate = new();
    private readonly Queue<Entry> _entries = new();
    private long _sequence;

    private static string Clip(string value, int size) => (value ?? "").Length > size ? value[..size] : value ?? "";

    public override void _LogError(string function, string file, int line, string code, string rationale,
        bool editorNotify, int errorType, Godot.Collections.Array<ScriptBacktrace> scriptBacktraces)
    {
        Add((ErrorType)errorType == ErrorType.Warning ? "warning" : "error",
            string.IsNullOrEmpty(rationale) ? code : rationale, file, line, function);
    }

    public override void _LogMessage(string message, bool error)
    {
        if (error) Add("error", message.TrimEnd(), "", 0, "");
    }

    private void Add(string level, string message, string file, int line, string function)
    {
        lock (_gate)
        {
            if (_entries.Count == 512) _entries.Dequeue();
            _entries.Enqueue(new(++_sequence, DateTime.UtcNow, level, Clip(message, 2048), Clip(file, 512), line, Clip(function, 256)));
        }
    }

    internal Entry[] Recent(string level, int limit)
    {
        lock (_gate) return _entries.Where(e => level == "all" || e.level == level).TakeLast(limit).ToArray();
    }
}
