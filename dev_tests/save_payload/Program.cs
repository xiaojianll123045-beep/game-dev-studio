#if SAVE_PAYLOAD_CHECKS
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

if (args is ["--sample", var samplePath])
{
    using var input = File.OpenRead(samplePath);
    var original = SavePayload.ReadBytes(input, SavePayload.MaxPayloadBytes);
    var text = Encoding.UTF8.GetString(original);
    using var output = new MemoryStream();
    var timer = Stopwatch.StartNew();
    SavePayload.Write(output, text);
    var writeMs = timer.ElapsedMilliseconds;
    output.Position = 0;
    timer.Restart();
    var restored = SavePayload.ReadBytes(output, SavePayload.MaxPayloadBytes);
    var readMs = timer.ElapsedMilliseconds;
    if (!original.AsSpan().SequenceEqual(restored)) throw new InvalidDataException("Sample changed");
    Console.WriteLine($"PASS raw={original.Length} previous={input.Length} optimal={output.Length} writeMs={writeMs} readMs={readMs}");
    return;
}

string json = """
     {"studio":"中文 🦊","cash":42,"array":[1,true,null]}
    """ + " " + (char)13 + (char)10;
var utf8 = Encoding.UTF8.GetBytes(json);
var bomJson = Encoding.UTF8.GetPreamble().Concat(utf8).ToArray();
int checks = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    checks++;
}
byte[] Compress(string text)
{
    using var storage = new MemoryStream();
    using var output = new ForwardStream(storage, 3);
    SavePayload.Write(output, text);
    Check(output.CanWrite, "write leaves stream open");
    return storage.ToArray();
}
void Reject<T>(Action action, string name) where T : Exception
{
    try { action(); }
    catch (T) { checks++; return; }
    throw new Exception("Accepted " + name);
}
void RejectGzip(byte[] data, string name)
{
    using var seekable = new MemoryStream(data);
    Reject<InvalidDataException>(() => SavePayload.ReadText(seekable), name + " (seekable)");
    Check(seekable.CanRead, "exception leaves seekable open");
    seekable.Position = 0;
    using var forward = new ForwardStream(seekable, 1);
    Reject<InvalidDataException>(() => SavePayload.ReadDocument(forward).Dispose(), name + " (forward only)");
    Check(forward.CanRead, "exception leaves forward stream open");
}

var gzip = Compress(json);
Check(gzip.AsSpan(0, 3).SequenceEqual(new byte[] { 31, 139, 8 }), "gzip magic/method");
using (var bcl = new GZipStream(new MemoryStream(gzip), CompressionMode.Decompress))
using (var output = new MemoryStream())
{
    bcl.CopyTo(output);
    Check(utf8.AsSpan().SequenceEqual(output.ToArray()), "standard gzip compatibility and byte identity");
}

foreach (var data in new[] { utf8, bomJson, gzip })
{
    using var stream = new MemoryStream(new byte[] { 0, 0 }.Concat(data).ToArray());
    stream.Position = 2;
    Check(SavePayload.ReadText(stream) == json, "text round trip from initial position");
    Check(stream.CanRead && stream.Position == stream.Length, "read consumes and leaves open");
    stream.Position = 2;
    using var forward = new ForwardStream(stream, 1);
    using var doc = SavePayload.ReadDocument(forward);
    Check(doc.RootElement.GetProperty("studio").GetString() == "中文 🦊", "forward JSON, split bytes");
    Check(forward.CanRead, "forward read leaves open");
}

// A gzip member with all optional fields, including FHCRC.
var header = new byte[] { 31, 139, 8, 31, 0, 0, 0, 0, 0, 255, 2, 0, 8, 9, 97, 0, 98, 0 };
uint headerCrc = uint.MaxValue;
foreach (byte b in header)
{
    headerCrc ^= b;
    for (int bit = 0; bit < 8; bit++) headerCrc = (headerCrc >> 1) ^ ((headerCrc & 1) != 0 ? 0xedb88320u : 0u);
}
var withHeader = header.Concat(new[] { (byte)~headerCrc, (byte)(~headerCrc >> 8) }).Concat(gzip[10..]).ToArray();
Check(SavePayload.ReadText(new MemoryStream(withHeader)) == json, "optional gzip fields");
withHeader[header.Length] ^= 1;
RejectGzip(withHeader, "bad header CRC");

for (int i = 2; i < gzip.Length; i++) RejectGzip(gzip[..i], "truncation at byte " + i);
foreach (int offset in new[] { 2, 3, 10, gzip.Length - 8, gzip.Length - 4 })
{
    var corrupt = (byte[])gzip.Clone();
    corrupt[offset] ^= 0x80;
    RejectGzip(corrupt, "corrupted byte " + offset);
}
RejectGzip(gzip.Concat(new byte[] { 0 }).ToArray(), "trailing byte");
RejectGzip(gzip.Concat(gzip).ToArray(), "second member");
RejectGzip(gzip[..^8].Concat(new byte[] { 0 }).Concat(gzip[^8..]).ToArray(), "data before trailer");

foreach (var data in new[] { utf8, gzip })
{
    Check(SavePayload.ReadBytes(new MemoryStream(data), utf8.Length).AsSpan().SequenceEqual(utf8), "exact byte budget");
    Reject<InvalidDataException>(() => SavePayload.ReadBytes(new MemoryStream(data), utf8.Length - 1), "seekable byte budget");
    using var forward = new ForwardStream(new MemoryStream(data), 1);
    Reject<InvalidDataException>(() => SavePayload.ReadBytes(forward, utf8.Length - 1), "forward-only byte budget");
}
Check(SavePayload.ReadBytes(new MemoryStream(bomJson), bomJson.Length).AsSpan().SequenceEqual(bomJson), "raw bytes include BOM");
var forged = (byte[])gzip.Clone();
BinaryPrimitives.WriteUInt32LittleEndian(forged.AsSpan(^4), 1);
Reject<InvalidDataException>(() => SavePayload.ReadBytes(new MemoryStream(forged), 1), "forged output size");
Reject<JsonException>(() => SavePayload.ReadDocument(new MemoryStream(Encoding.UTF8.GetBytes("""{"missing":"""))).Dispose(), "legacy truncated JSON");
var invalidUtf8 = new byte[] { 34, 0xc0, 0x80, 34 };
Reject<InvalidDataException>(() => SavePayload.ReadDocument(new MemoryStream(invalidUtf8)).Dispose(), "invalid UTF-8 document");
Reject<DecoderFallbackException>(() => SavePayload.ReadText(new MemoryStream(invalidUtf8)), "invalid UTF-8 text");
var empty = Compress("");
Check(empty.Length >= 20 && SavePayload.ReadText(new MemoryStream(empty)) == "", "standard empty gzip");
var random = new Random(42);
var randomBytes = new byte[4096];
random.NextBytes(randomBytes);
var randomJson = (char)34 + Convert.ToHexString(randomBytes) + (char)34;
var randomGzip = Compress(randomJson);
for (int chunk = 1; chunk < 50; chunk++)
{
    using var forward = new ForwardStream(new MemoryStream(randomGzip), chunk);
    Check(SavePayload.ReadText(forward) == randomJson, "multi-block short reads");
}
Console.WriteLine($"PASS {checks} checks (format, Unicode, corruption, truncation, limits, stream ownership)");

if (args.Contains("--large"))
{
    // Large in-memory synthetic JSON; no player save or disk fixture is used.
    const int size = 460_000_000;
    const string record = """{"day":213,"inventory":120033,"genre":"strategy","revenue":302420.5},""";
    string large = string.Create(size, record, (destination, row) =>
    {
        destination.Fill(' ');
        destination[0] = '[';
        // Put the repeated records inside one JSON string to isolate payload-buffer
        // behavior from JsonDocument metadata allocations for millions of tokens.
        destination[1] = '"';
        var repeated = row.Replace('"', '_');
        for (int i = 2; i < destination.Length - 2; i += repeated.Length)
            repeated.AsSpan(0, Math.Min(repeated.Length, destination.Length - i - 2)).CopyTo(destination[i..]);
        destination[^2] = '"';
        destination[^1] = ']';
    });
    var clock = Stopwatch.StartNew();
    using var archive = new MemoryStream();
    SavePayload.Write(archive, large);
    long write = clock.ElapsedMilliseconds;
    archive.Position = 0;
    using (var independent = new GZipStream(archive, CompressionMode.Decompress, leaveOpen: true))
        independent.CopyTo(Stream.Null);
    archive.Position = 0;
    clock.Restart();
    using (var doc = SavePayload.ReadDocument(archive))
    {
        Check(doc.RootElement.GetArrayLength() == 1 && doc.RootElement[0].ValueKind == JsonValueKind.String, "large gzip JSON parse");
    }
    long readGzip = clock.ElapsedMilliseconds;
    archive.Position = 0;
    var payload = SavePayload.ReadBytes(archive, size);
    Check(payload.Length == size && payload[0] == (byte)'[' && payload[^1] == (byte)']', "large exact bytes");
    clock.Restart();
    using (var old = new MemoryStream(payload))
    using (var doc = SavePayload.ReadDocument(old))
        Check(doc.RootElement.GetArrayLength() == 1, "large legacy JSON parse");
    Console.WriteLine($"PASS large {size} UTF-8 bytes -> {archive.Length} gzip bytes; write {write} ms; gzip document {readGzip} ms; legacy document {clock.ElapsedMilliseconds} ms");
}

sealed class ForwardStream(Stream inner, int maxChunk) : Stream
{
    private bool disposed;
    public override bool CanRead => !disposed && inner.CanRead;
    public override bool CanWrite => !disposed && inner.CanWrite;
    public override bool CanSeek => false;
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Length => throw new NotSupportedException();
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public override int Read(Span<byte> buffer) => inner.Read(buffer[..Math.Min(maxChunk, buffer.Length)]);
    public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
    public override void Flush() => inner.Flush();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    protected override void Dispose(bool disposing) { disposed = true; base.Dispose(disposing); }
}
#endif
