using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

// SplitMix64. Save the position in each named stream, including draws rejected by range sampling.
// The ordinal UTF-8 stream names and the mixing constants are part of save format 1.
public sealed class IndustryReplayState : IJsonOnDeserialized
{
    [JsonRequired] public int Version { get; set; } = 1;
    [JsonRequired] public ulong Seed { get; set; }
    [JsonRequired] public Dictionary<string, ulong> Positions { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> StudioKeys { get; set; } = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Stream> streams = new(StringComparer.Ordinal);

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Version != 1 || Positions == null || Positions.ContainsKey("") || StudioKeys == null || StudioKeys.ContainsKey("") ||
            new HashSet<string>(StudioKeys.Values, StringComparer.Ordinal).Count != StudioKeys.Count || StudioKeys.ContainsValue(null)) throw new JsonException("Invalid replay streams");
    }

    internal static ulong Mix(ulong value)
    {
        unchecked {
            value = (value ^ (value >> 30)) * 0xbf58476d1ce4e5b9UL;
            value = (value ^ (value >> 27)) * 0x94d049bb133111ebUL;
            return value ^ (value >> 31);
        }
    }

    internal ulong DomainSeed(string name) => DomainSeedBytes(Encoding.UTF8.GetBytes(name));

    internal ulong DomainSeedBytes(ReadOnlySpan<byte> name)
    {
        ulong key = 14695981039346656037UL;
        foreach (byte b in name) key = unchecked((key ^ b) * 1099511628211UL);
        return Mix(key ^ Seed);
    }

    internal Stream Get(string name)
    {
        if (streams.TryGetValue(name, out var stream)) return stream;
        return streams[name] = new Stream(this, name, DomainSeed(name));
    }

    internal sealed class Stream(IndustryReplayState owner, string name, ulong origin) : Random(0)
    {
        internal ulong Word()
        {
            ulong position = unchecked(owner.Positions.GetValueOrDefault(name) + 1);
            owner.Positions[name] = position;
            return Mix(unchecked(origin + 0x9e3779b97f4a7c15UL * position));
        }
        private ulong Below(ulong exclusive)
        {
            if (exclusive <= 1) return 0;
            ulong threshold = unchecked(0UL - exclusive) % exclusive;
            ulong word;
            do { word = Word(); } while (word < threshold);
            return word % exclusive;
        }
        public override int Next() => Next(int.MaxValue);
        public override int Next(int maxValue) => Next(0, maxValue);
        public override int Next(int minValue, int maxValue)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(maxValue, minValue);
            return (int)(minValue + (long)Below((ulong)((long)maxValue - minValue)));
        }
        public override long NextInt64() => NextInt64(long.MaxValue);
        public override long NextInt64(long maxValue) => NextInt64(0, maxValue);
        public override long NextInt64(long minValue, long maxValue)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(maxValue, minValue);
            return unchecked((long)((ulong)minValue + Below((ulong)maxValue - (ulong)minValue)));
        }
        protected override double Sample() => NextDouble();
        public override double NextDouble() => (Word() >> 11) * (1.0 / 9007199254740992.0);
        public override float NextSingle() => (Word() >> 40) * (1f / 16777216f);
        public override void NextBytes(byte[] buffer) { ArgumentNullException.ThrowIfNull(buffer); NextBytes(buffer.AsSpan()); }
        public override void NextBytes(Span<byte> buffer)
        {
            while (buffer.Length >= 8) {
                BinaryPrimitives.WriteUInt64LittleEndian(buffer, Word());
                buffer = buffer[8..];
            }
            if (buffer.IsEmpty) return;
            ulong tail = Word();
            for (int i = 0; i < buffer.Length; i++, tail >>= 8) buffer[i] = (byte)tail;
        }
    }
}
