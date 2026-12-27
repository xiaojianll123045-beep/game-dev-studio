#if DEBUG
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

public partial class GameManager
{
    private sealed class SoftwareQuoteDiagnostics(string company, int month) : IDisposable
    {
        private readonly bool _timing = RivalCloseSample != null;
        private readonly bool _trace = SoftwareCandidateSample != null;
        private readonly Dictionary<string, (int Calls, long Ticks, long Bytes)> _measures = new(StringComparer.Ordinal);
        private readonly SortedDictionary<string, int> _gates = new(StringComparer.Ordinal);
        private readonly IncrementalHash _systems = SoftwareCandidateSample == null ? null : IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private readonly IncrementalHash _candidates = SoftwareCandidateSample == null ? null : IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private bool _skippedRoutes;

        internal void Count(string gate)
        {
            if (_trace) _gates[gate] = _gates.GetValueOrDefault(gate) + 1;
        }

        internal void SkipRoutes() => _skippedRoutes = true;
        internal SoftwareQuoteTimer Measure(string stage) => new(this, stage, _timing);

        internal void Sample(FormattableString row)
        {
            if (!_trace) return;
            var hash = row.Format.StartsWith("system|", StringComparison.Ordinal) ? _systems : _candidates;
            hash.AppendData(Encoding.UTF8.GetBytes(row.ToString(CultureInfo.InvariantCulture) + "\n"));
            SoftwareCandidateSample?.Invoke(row);
        }

        public void Dispose()
        {
            foreach (var (stage, result) in _measures)
                RivalCloseSample?.Invoke(month, stage, result.Ticks * 1000d / Stopwatch.Frequency, result.Bytes);
            if (!_trace) return;
            string timings = string.Join(",", _measures.Select(row => row.Key + "=" + row.Value.Calls.ToString(CultureInfo.InvariantCulture)));
            string gates = string.Join(",", _gates.Select(row => row.Key + "=" + row.Value.ToString(CultureInfo.InvariantCulture)));
            string systemHash = Convert.ToHexString(_systems.GetHashAndReset());
            string candidateHash = Convert.ToHexString(_candidates.GetHashAndReset());
            Godot.GD.Print(FormattableString.Invariant($"SOFTWARE_QUOTE_SUMMARY month={month} company={company} reference={SoftwareCandidateReference} routesSkipped={_skippedRoutes} systems={systemHash} orderedCandidatesAndWinner={candidateHash} calls={timings} gates={gates}"));
            _systems.Dispose();
            _candidates.Dispose();
        }

        internal readonly struct SoftwareQuoteTimer(SoftwareQuoteDiagnostics owner, string stage, bool enabled) : IDisposable
        {
            private readonly long _start = enabled ? Stopwatch.GetTimestamp() : 0;
            private readonly long _bytes = enabled ? GC.GetAllocatedBytesForCurrentThread() : 0;

            public void Dispose()
            {
                if (_start == 0) return;
                var result = owner._measures.GetValueOrDefault(stage);
                owner._measures[stage] = (result.Calls + 1, result.Ticks + Stopwatch.GetTimestamp() - _start,
                    result.Bytes + GC.GetAllocatedBytesForCurrentThread() - _bytes);
            }
        }
    }
}
#endif
