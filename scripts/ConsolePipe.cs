using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// One request per connection. All Godot access stays on the main thread (Pump).
internal sealed class ConsolePipe : IDisposable
{
    internal static string Name => $"GameTycoon.Console.{Environment.ProcessId}";
    private readonly NamedPipeServerStream _pipe = new(Name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _listener;
    private Pending _pending;
    internal ConsolePipe() => _listener = Task.Run(() => Listen(_stop.Token));

    private sealed record Request(int v, string id, string[] args);
    private sealed record Pending(string[] Args, CancellationToken Token, TaskCompletionSource<ConsoleReply> Result);
    internal void Pump(Func<string[], ConsoleReply> execute)
    {
        var job = Interlocked.Exchange(ref _pending, null);
        if (job != null && !job.Token.IsCancellationRequested)
        {
            try { job.Result.TrySetResult(execute(job.Args)); }
            catch (Exception ex) { job.Result.TrySetResult(ConsoleReply.Failure("command_error", ex.Message)); }
        }
    }

    private async Task Listen(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            bool accepted = false;
            try
            {
                await _pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
                accepted = true;
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
                deadline.CancelAfter(TimeSpan.FromSeconds(15));
                await Serve(deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            catch (ObjectDisposedException) when (stop.IsCancellationRequested) { return; }
            finally
            {
                Interlocked.Exchange(ref _pending, null);
                // Even if the client closed first (IsConnected == false), Windows still
                // needs the accepted server instance disconnected before it can listen again.
                if (accepted && !stop.IsCancellationRequested) _pipe.Disconnect();
            }
        }
    }

    private async Task Serve(CancellationToken token)
    {
        string id = null;
        ConsoleReply result;
        try
        {
            var bytes = new byte[8192];
            int pos = 0;
            while (true)
            {
                if (pos == bytes.Length) throw new InvalidDataException("Request exceeds 8192 bytes.");
                int count = await _pipe.ReadAsync(bytes.AsMemory(pos), token).ConfigureAwait(false);
                if (count == 0) return;
                int end = Array.IndexOf(bytes, (byte)'\n', pos, count);
                if (end >= 0) { pos = end; break; }
                pos += count;
            }
            var request = JsonSerializer.Deserialize<Request>(bytes.AsSpan(0, pos));
            if (request == null || request.id is not { Length: > 0 and <= 96 }) throw new InvalidDataException("Expected a request id.");
            id = request.id;
            if (request.v != 1) throw new InvalidDataException("Expected protocol v=1.");
            if (request.args is not { Length: > 0 and <= 64 } || request.args.Any(a => a == null) || string.IsNullOrWhiteSpace(request.args[0]))
                throw new InvalidDataException("Expected args: [command, ...].");
            var tcs = new TaskCompletionSource<ConsoleReply>(TaskCreationOptions.RunContinuationsAsynchronously);
            Interlocked.Exchange(ref _pending, new Pending(request.args, token, tcs));
            result = await tcs.Task.WaitAsync(token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            result = ConsoleReply.Failure("bad_request", ex.Message);
        }
        var reply = JsonSerializer.SerializeToUtf8Bytes(new { v = 1, id, result.ok, result.code, result.output, result.data });
        await _pipe.WriteAsync(reply, token).ConfigureAwait(false);
        await _pipe.WriteAsync(new byte[] { 10 }, token).ConfigureAwait(false);
        // Wait for the client to close after reading. Disconnect() would discard unread output on Windows.
        await _pipe.ReadAsync(new byte[1], token).ConfigureAwait(false);
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _listener.GetAwaiter().GetResult(); }
        finally { _pipe.Dispose(); _stop.Dispose(); }
    }
}

internal sealed record ConsoleReply(bool ok, string code, string[] output, object data)
{
    internal static ConsoleReply Failure(string code, string text) => new(false, code, new[] { text }, null);
}
