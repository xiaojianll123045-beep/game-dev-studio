using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

internal static class SavePayload
{
    // Leave room for the initial JsonDocument metadata row beyond the payload length.
    internal static readonly int MaxPayloadBytes = Array.MaxLength - 16;
    private const int TrailerSize = 8;
    private const int SmallBufferLimit = 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

    internal static void Write(Stream stream, string json)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(json);
        if (json.Length > MaxPayloadBytes || Utf8.GetByteCount(json.AsSpan()) > MaxPayloadBytes)
            throw TooLarge();
        if (json.Length == 0)
        {
            // .NET emits no gzip member if nothing is written to the compressor.
            // This is the gzip header, an empty final DEFLATE block, and a zero trailer.
            stream.Write(stackalloc byte[] { 31, 139, 8, 0, 0, 0, 0, 0, 4, 255, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
            return;
        }

        using var gzip = new GZipStream(stream, CompressionLevel.Optimal, leaveOpen: true);
        using var writer = new StreamWriter(gzip, Utf8, 4096, leaveOpen: true);
        writer.Write(json);
    }

    internal static Stream OpenPayload(Stream stream) => new PayloadStream(stream, MaxPayloadBytes);

    // Index selected object members without materializing their values or scanning a child twice.
    // Absolute ranges can be copied or deserialized from the same seekable UTF-8 snapshot.
    internal readonly record struct Range(long Offset, long Length, JsonTokenType Kind);
    internal readonly record struct Member(string Name, Range Value, List<Member> Children = null);

    internal sealed class IndexPlan(string[] fields = null, params (string Name, IndexPlan Plan)[] children)
    {
        internal bool Includes(string name) => fields == null || Array.IndexOf(fields, name) >= 0;
        internal IndexPlan Child(string name)
        {
            foreach (var child in children)
                if (child.Name == name) return child.Plan;
            return null;
        }
    }

    internal static void CopyRange(Stream source, Stream destination, Range range)
    {
        using var slice = new SegmentStream(source, range.Offset, range.Length);
        slice.CopyTo(destination, 64 * 1024);
    }

    internal static void WriteMemberPrefix(Stream destination, string name, ref bool first)
    {
        if (!first) destination.WriteByte((byte)',');
        first = false;
        JsonSerializer.Serialize(destination, name);
        destination.WriteByte((byte)':');
    }

    // A forward-only decoded payload can be indexed as it is written to a raw snapshot.
    // Always finish reading the input before exposing the index, including gzip trailer verification.
    internal static List<Member> IndexObject(Stream source, IndexPlan plan, Stream snapshot = null, bool native = false)
    {
        using var tokens = new JsonTokens(source, snapshot, native);
        if (!tokens.Read() || tokens.Kind != JsonTokenType.StartObject)
            throw new JsonException("Expected save object");
        var members = ReadMembers(tokens, plan);
        if (tokens.Read()) throw new JsonException("Invalid save root");
        return members;
    }

    private static List<Member> ReadMembers(JsonTokens tokens, IndexPlan plan)
    {
        var members = new List<Member>();
        while (tokens.Read(readName: true))
        {
            if (tokens.Kind == JsonTokenType.EndObject) return members;
            if (tokens.Kind != JsonTokenType.PropertyName) throw new JsonException("Expected save property");
            string name = tokens.Name;
            bool include = plan.Includes(name);
            if (!tokens.Read()) throw new JsonException("Missing save property value");
            var kind = tokens.Kind;
            long start = tokens.Start;
            List<Member> children = null;
            if (kind == JsonTokenType.StartObject && include && plan.Child(name) is { } child)
                children = ReadMembers(tokens, child);
            else if (kind is JsonTokenType.StartObject or JsonTokenType.StartArray)
                tokens.ReadBlockEnd();
            if (include) members.Add(new(name, new(start, tokens.End - start, kind), children));
        }
        throw new JsonException("Unterminated save object");
    }

    // The rotation marker is a single top-level scalar. Scan to EOF so even skipped
    // fields and the gzip trailer must pass the original structural checks.
#if DEBUG
    internal static void CheckRotationScan()
    {
        var blob = new string('x', 65537);
        var valid = JsonSerializer.Serialize(new { slot = 2, rows = new[] { new { name = blob + "中文", n = -310 } } });
        foreach (bool native in new[] { false, true })
        {
            int Scan(string text) {
                using var file = new MemoryStream();
                Write(file, text); file.Position = 0;
                return ReadRootInt32(file, "slot", native);
            }
            if (Scan(valid) != 2 || Scan("{}") != 0) throw new InvalidOperationException("Rotation slot");
            foreach (var bad in new[] { valid[..^2], valid + "[]", """{"slot":2,"rows":[1,]}""", """{"slot":2,"rows":[01]}""" })
            {
                try { Scan(bad); throw new InvalidOperationException("Invalid rotation payload accepted"); }
                catch (JsonException) { }
                catch (InvalidDataException) { }
            }
        }
        Godot.GD.Print($"ROTATION SCAN PASS native={DmExposureDecision.ScanSave != null} cases=12");
    }
#endif
    internal static int ReadRootInt32(Stream source, string key, bool native = true)
    {
        using var payload = OpenPayload(source);
        using var tokens = new JsonTokens(payload, native: native);
        if (!tokens.Read() || tokens.Kind != JsonTokenType.StartObject) throw new JsonException("Expected save object");
        int value = 0;
        while (tokens.Read(readName: true))
        {
            if (tokens.Kind == JsonTokenType.EndObject)
            {
                if (tokens.Read()) throw new JsonException("Invalid save root");
                return value;
            }
            bool match = tokens.Name == key;
            if (!tokens.Read(readInt: match)) throw new JsonException("Missing save property value");
            if (match) value = tokens.Number;
            if (tokens.Kind is JsonTokenType.StartObject or JsonTokenType.StartArray) tokens.ReadBlockEnd();
        }
        throw new JsonException("Unterminated save root");
    }

    private sealed class JsonTokens : IDisposable
    {
        private readonly Stream source;
        private readonly Stream snapshot;
        private byte[] buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        private int begin, end;
        private long offset;
        private bool eof;
        private JsonReaderState state;
        internal long Start { get; private set; }
        internal long End { get; private set; }
        internal int Depth { get; private set; }
        internal JsonTokenType Kind { get; private set; }
        internal string Name { get; private set; }
        internal int Number { get; private set; }

        private readonly DmExposureDecision.SaveScanner scanner;
        internal JsonTokens(Stream source, Stream snapshot = null, bool native = false)
        {
            if (native) scanner = DmExposureDecision.ScanSave;
            this.source = source;
            this.snapshot = snapshot;
            try
            {
                Refill();
                if (buffer.AsSpan(0, end).StartsWith(Encoding.UTF8.Preamble)) begin = 3;
            }
            catch { Dispose(); throw; }
        }

        internal bool Read(bool readName = false, bool readInt = false)
        {
            while (true)
            {
                var reader = new Utf8JsonReader(buffer.AsSpan(begin, end - begin), eof, state);
                bool read = reader.Read();
                Start = offset + begin + reader.TokenStartIndex;
                begin += checked((int)reader.BytesConsumed);
                End = offset + begin;
                state = reader.CurrentState;
                if (read)
                {
                    Kind = reader.TokenType;
                    Depth = reader.CurrentDepth;
                    Name = null;
                    Number = 0;
                    if (readInt && Kind == JsonTokenType.Number && reader.TryGetInt32(out int number)) Number = number;
                    if ((Kind is JsonTokenType.PropertyName or JsonTokenType.String) &&
                        !System.Text.Unicode.Utf8.IsValid(reader.ValueSpan))
                        throw new InvalidDataException("Invalid UTF-8 in save payload.");
                    if (readName && Kind == JsonTokenType.PropertyName) Name = reader.GetString();
                    return true;
                }
                if (eof) { Kind = JsonTokenType.None; return false; }
                Refill();
            }
        }

        private void ScanBlock(DmExposureDecision.SaveScanner scan)
        {
            bool obj = Kind == JsonTokenType.StartObject;
            Span<byte> phases = stackalloc byte[64];
            phases[0] = obj ? (byte)0 : (byte)5;
            int level = 1;
            while (level != 0)
            {
                if (begin < end)
                {
                    int used = scan(ref buffer[begin], end-begin, ref phases[0], 64-Depth, ref level);
                    if (used < 0 || used > end-begin) throw new JsonException("Invalid save block");
                    begin += used;
                    if (level == 0) break;
                }
                if (eof) throw new JsonException("Unterminated save block");
                Refill();
            }
            // The enclosing reader needs only the matching closing token.
            var close = new Utf8JsonReader(buffer.AsSpan(begin-1, 1), false, state);
            if (!close.Read() || close.CurrentDepth != Depth || close.TokenType != (obj ? JsonTokenType.EndObject : JsonTokenType.EndArray))
                throw new JsonException("Invalid save block end");
            state = close.CurrentState;
            Kind = close.TokenType;
            End = offset + begin;
        }

        // Scan a whole nested block per buffer, retaining the reader state only at chunk boundaries.
        internal void ReadBlockEnd()
        {
            if (scanner != null) { ScanBlock(scanner); return; }
            int depth = Depth;
            while (true)
            {
                var reader = new Utf8JsonReader(buffer.AsSpan(begin, end - begin), eof, state);
                while (reader.Read())
                {
                    if ((reader.TokenType is JsonTokenType.PropertyName or JsonTokenType.String) &&
                        !System.Text.Unicode.Utf8.IsValid(reader.ValueSpan))
                        throw new InvalidDataException("Invalid UTF-8 in save payload.");
                    if (reader.CurrentDepth > depth) continue;
                    if (reader.TokenType is not (JsonTokenType.EndObject or JsonTokenType.EndArray))
                        throw new JsonException("Unterminated save block");
                    Kind = reader.TokenType;
                    state = reader.CurrentState;
                    begin += checked((int)reader.BytesConsumed);
                    End = offset + begin;
                    return;
                }
                if (eof) throw new JsonException("Unterminated save block");
                begin += checked((int)reader.BytesConsumed);
                state = reader.CurrentState;
                Refill();
            }
        }

        private void Refill()
        {
            offset += begin;
            buffer.AsSpan(begin, end - begin).CopyTo(buffer);
            end -= begin;
            begin = 0;
            if (end == buffer.Length)
            {
                if (end >= MaxPayloadBytes) throw TooLarge();
                var larger = ArrayPool<byte>.Shared.Rent((int)Math.Min(MaxPayloadBytes, end * 2L));
                buffer.AsSpan(0, end).CopyTo(larger);
                ArrayPool<byte>.Shared.Return(buffer);
                buffer = larger;
            }
            int count = source.ReadAtLeast(buffer.AsSpan(end), buffer.Length - end, false);
            if (count != 0) snapshot?.Write(buffer.AsSpan(end, count));
            end += count;
            eof = count == 0;
        }

        public void Dispose() => ArrayPool<byte>.Shared.Return(buffer);
    }

    // Leave the seekable backing file open. Each read starts from this slice’s own cursor.
    internal sealed class SegmentStream(Stream source, long offset, long length) : ReadOnlyStream
    {
        private long consumed;
        public override int Read(Span<byte> buffer)
        {
            if (consumed == length || buffer.IsEmpty) return 0;
            source.Position = offset + consumed;
            int count = source.Read(buffer[..(int)Math.Min(length - consumed, buffer.Length)]);
            if (count == 0) throw new EndOfStreamException("Truncated save section");
            consumed += count;
            return count;
        }
    }

    internal static JsonDocument ReadElement(Stream source, Range value)
    {
        using var slice = new SegmentStream(source, value.Offset, value.Length);
        var bytes = GC.AllocateUninitializedArray<byte>(checked((int)value.Length));
        slice.ReadExactly(bytes);
        return JsonDocument.Parse((ReadOnlyMemory<byte>)bytes);
    }

    internal static void Write(Stream stream, Action<Stream> writeUtf8)
    {
        using var gzip = new GZipStream(stream, new ZLibCompressionOptions { CompressionLevel = 4 }, leaveOpen: true);
        writeUtf8(gzip);
    }

    internal static JsonDocument ReadDocument(Stream stream)
    {
        var bytes = WithoutBom(ReadBytes(stream, MaxPayloadBytes));
        if (!System.Text.Unicode.Utf8.IsValid(bytes.Span))
            throw new InvalidDataException("Invalid UTF-8 in save payload.");
        return JsonDocument.Parse(bytes);
    }

    internal static string ReadText(Stream stream)
    {
        return Utf8.GetString(WithoutBom(ReadBytes(stream, MaxPayloadBytes)).Span);
    }

    private static InvalidDataException TooLarge() => new InvalidDataException("Save payload exceeds the UTF-8 size limit.");

    private static ReadOnlyMemory<byte> WithoutBom(byte[] bytes) =>
        bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? bytes.AsMemory(3) : bytes;

    // Raw UTF-8 bytes (including any BOM); the caller supplies its own byte budget.
    internal static byte[] ReadBytes(Stream stream, int maxBytes)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (maxBytes < 0 || maxBytes > MaxPayloadBytes) throw new ArgumentOutOfRangeException(nameof(maxBytes));
        long position = stream.CanSeek ? stream.Position : 0;
        long remaining = stream.CanSeek ? stream.Length - position : 0;
        using var payload = new PayloadStream(stream, maxBytes);
        byte[] bytes;
        if (stream.CanSeek && !payload.IsGzip)
        {
            if (remaining > maxBytes) throw TooLarge();
            bytes = ReadExact(payload, (int)Math.Max(0, remaining));
        }
        else if (stream.CanSeek && remaining >= 18)
        {
            // Trailer ISIZE is only a hint. For a large allocation verify the complete
            // member first, then inflate straight into the final sized buffer.
            long bodyPosition = stream.Position;
            Span<byte> size = stackalloc byte[4];
            stream.Seek(-4, SeekOrigin.End);
            stream.ReadExactly(size);
            stream.Position = bodyPosition;
            uint hint = BinaryPrimitives.ReadUInt32LittleEndian(size);
            if (hint > maxBytes) throw TooLarge();
            if (hint <= SmallBufferLimit)
                bytes = ReadExact(payload, (int)hint);
            else
            {
                byte[] scratch = ArrayPool<byte>.Shared.Rent(64 * 1024);
                try { while (payload.Read(scratch.AsSpan()) != 0) { } }
                finally { ArrayPool<byte>.Shared.Return(scratch, clearArray: true); }
                stream.Position = position;
                using var verified = new PayloadStream(stream, maxBytes);
                bytes = ReadExact(verified, (int)hint);
            }
        }
        else
            bytes = ReadUnknownLength(payload);

        return bytes;
    }

    private static byte[] ReadExact(PayloadStream payload, int size)
    {
        byte[] bytes = GC.AllocateUninitializedArray<byte>(size);
        if (payload.ReadAtLeast(bytes, size, false) != size || payload.ReadByte() != -1)
            throw new InvalidDataException("Save payload length changed or does not match the gzip trailer.");
        return bytes;
    }

    private static byte[] ReadUnknownLength(PayloadStream payload)
    {
        // A forward-only input has no length hint. Accumulate bounded chunks and
        // combine them once, without oversized power-of-two allocations.
        const int chunkSize = 64 * 1024;
        var chunks = new List<byte[]>();
        int length = 0;
        try
        {
            while (true)
            {
                byte[] chunk = ArrayPool<byte>.Shared.Rent(chunkSize);
                chunks.Add(chunk);
                int count = payload.ReadAtLeast(chunk.AsSpan(0, chunkSize), chunkSize, false);
                length += count;
                if (count != chunkSize) break;
            }
            byte[] bytes = GC.AllocateUninitializedArray<byte>(length);
            int offset = 0;
            foreach (byte[] chunk in chunks)
            {
                int count = Math.Min(chunkSize, length - offset);
                chunk.AsSpan(0, count).CopyTo(bytes.AsSpan(offset));
                offset += count;
            }
            return bytes;
        }
        finally
        {
            foreach (byte[] chunk in chunks) ArrayPool<byte>.Shared.Return(chunk, clearArray: true);
        }
    }

    internal abstract class ReadOnlyStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public abstract override int Read(Span<byte> buffer);
    }

    private sealed class PayloadStream : ReadOnlyStream
    {
        private readonly Stream source;
        private readonly int maxBytes;
        private readonly GzipBody gzipBody;
        private readonly DeflateStream inflater;
        private readonly byte[] prefix = new byte[2];
        private int prefixLength, prefixOffset, length;
        private uint crc = uint.MaxValue;
        private bool finished;
        internal bool IsGzip => inflater != null;

        internal PayloadStream(Stream source, int maxBytes)
        {
            this.source = source;
            this.maxBytes = maxBytes;
            prefixLength = source.ReadAtLeast(prefix, prefix.Length, false);
            if (prefixLength != 2 || prefix[0] != 0x1f || prefix[1] != 0x8b) return;

            gzipBody = new GzipBody(source);
            try
            {
                inflater = new DeflateStream(gzipBody, CompressionMode.Decompress, leaveOpen: true);
            }
            catch
            {
                gzipBody.Dispose();
                throw;
            }
        }

        public override int Read(Span<byte> buffer)
        {
            if (finished || buffer.IsEmpty) return 0;
            buffer = buffer[..Math.Min(buffer.Length, maxBytes - length + 1)];
            int count;
            if (inflater != null)
                count = inflater.Read(buffer);
            else if (prefixOffset < prefixLength)
            {
                count = Math.Min(buffer.Length, prefixLength - prefixOffset);
                prefix.AsSpan(prefixOffset, count).CopyTo(buffer);
                prefixOffset += count;
            }
            else
                count = source.Read(buffer);

            if (count == 0)
            {
                gzipBody?.VerifyTrailer(~crc, (uint)length);
                finished = true;
                return 0;
            }

            length += count;
            if (length > maxBytes) throw TooLarge();
            if (inflater != null) crc = Crc32.Update(crc, buffer[..count]);
            return count;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inflater?.Dispose();
                gzipBody?.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    // Saves use one gzip member. Keep the trailer out of the raw inflater and
    // prevent read-ahead near EOF so trailing bytes cannot masquerade as its trailer.
    private sealed class GzipBody : ReadOnlyStream
    {
        private const int MaxHeaderBytes = 1024 * 1024;
        private readonly Stream source;
        private byte[] input = ArrayPool<byte>.Shared.Rent(8192);
        private int start, end;
        private bool eof;

        internal GzipBody(Stream source)
        {
            this.source = source;
            try { ReadHeader(); }
            catch { Dispose(); throw; }
        }

        private void ReadHeader()
        {
            // The magic bytes have already been consumed.
            uint headerCrc = Crc32.Update(uint.MaxValue, stackalloc byte[] { 0x1f, 0x8b });
            int headerSize = 2;
            byte Next(bool checksum = true)
            {
                if (++headerSize > MaxHeaderBytes) throw new InvalidDataException("Gzip header is too large.");
                if (start == end) Fill();
                if (start == end) throw new InvalidDataException("Truncated gzip header.");
                byte value = input[start++];
                if (checksum) headerCrc = Crc32.UpdateByte(headerCrc, value);
                return value;
            }

            int method = Next(), flags = Next();
            if (method != 8 || (flags & 0xe0) != 0) throw new InvalidDataException("Invalid gzip header.");
            for (int i = 0; i < 6; i++) Next(); // MTIME, XFL, OS
            if ((flags & 4) != 0)
            {
                int extraLength = Next() | (Next() << 8);
                for (int i = 0; i < extraLength; i++) Next();
            }
            if ((flags & 8) != 0) while (Next() != 0) { } // FNAME
            if ((flags & 16) != 0) while (Next() != 0) { } // FCOMMENT
            if ((flags & 2) != 0 && (Next(false) | (Next(false) << 8)) != (ushort)~headerCrc)
                throw new InvalidDataException("Gzip header CRC mismatch.");
        }

        private void Fill()
        {
            if (eof) return;
            input.AsSpan(start, end - start).CopyTo(input);
            end -= start;
            start = 0;
            while (end < input.Length)
            {
                int count = source.Read(input, end, input.Length - end);
                if (count == 0) { eof = true; break; }
                end += count;
            }
        }

        public override int Read(Span<byte> buffer)
        {
            if (buffer.IsEmpty) return 0;
            if (end - start <= TrailerSize + 1) Fill();
            if (end - start <= TrailerSize) throw new InvalidDataException("Truncated gzip body or trailer.");
            // At least nine bytes stay buffered after a bulk read. In the last
            // buffer use single-byte reads to locate the exact DEFLATE boundary.
            int count = eof ? 1 : Math.Min(buffer.Length, end - start - TrailerSize - 1);
            input.AsSpan(start, count).CopyTo(buffer);
            start += count;
            return count;
        }

        internal void VerifyTrailer(uint crc, uint length)
        {
            if (!eof || end - start != TrailerSize)
                throw new InvalidDataException("Invalid gzip trailer or data after gzip member.");
            if (BinaryPrimitives.ReadUInt32LittleEndian(input.AsSpan(start)) != crc ||
                BinaryPrimitives.ReadUInt32LittleEndian(input.AsSpan(start + 4)) != length)
                throw new InvalidDataException($"Gzip payload CRC or size mismatch ({crc:x8}/{BinaryPrimitives.ReadUInt32LittleEndian(input.AsSpan(start)):x8}, {length}/{BinaryPrimitives.ReadUInt32LittleEndian(input.AsSpan(start + 4))}).");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && input != null)
            {
                ArrayPool<byte>.Shared.Return(input);
                input = null;
            }
            base.Dispose(disposing);
        }
    }

    private static class Crc32
    {
        private static readonly uint[] Table = CreateTable();

        private static uint[] CreateTable()
        {
            var table = new uint[8 * 256];
            for (uint i = 0; i < 256; i++)
            {
                uint value = i;
                for (int bit = 0; bit < 8; bit++) value = (value >> 1) ^ ((value & 1) == 0 ? 0u : 0xedb88320u);
                table[i] = value;
            }
            for (uint i = 0; i < 256; i++)
            {
                uint value = table[i];
                for (int row = 1; row < 8; row++)
                {
                    value = table[(byte)value] ^ (value >> 8);
                    table[row * 256 + i] = value;
                }
            }
            return table;
        }

        internal static uint UpdateByte(uint crc, byte value) => Table[(byte)(crc ^ value)] ^ (crc >> 8);

        internal static uint Update(uint crc, ReadOnlySpan<byte> bytes)
        {
            while (bytes.Length >= 8)
            {
                uint first = crc ^ BinaryPrimitives.ReadUInt32LittleEndian(bytes);
                crc = Table[1792 + (byte)first] ^ Table[1536 + (byte)(first >> 8)] ^
                    Table[1280 + (byte)(first >> 16)] ^ Table[1024 + (first >> 24)] ^
                    Table[768 + bytes[4]] ^ Table[512 + bytes[5]] ^ Table[256 + bytes[6]] ^ Table[bytes[7]];
                bytes = bytes[8..];
            }
            foreach (byte value in bytes) crc = UpdateByte(crc, value);
            return crc;
        }
    }
}
