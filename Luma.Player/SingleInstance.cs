using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;

namespace Luma;
internal sealed class SingleInstance : IDisposable
{
    internal static string DefaultName => "LumaPlayer-" + WindowsIdentity.GetCurrent().User!.Value;
    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _stop = new();
    private readonly string _name;
    private readonly bool _ownsMutex;
    private bool _disposed;
    public bool IsPrimary => _ownsMutex;
    public SingleInstance(string? name = null)
    {
        _name = name ?? DefaultName;
        _mutex = new Mutex(false, @"Local\" + _name);
        try { _ownsMutex = _mutex.WaitOne(0); }
        catch (AbandonedMutexException) { _ownsMutex = true; }
    }
    /// <summary>Hands the arguments to the running player. Fails after a few seconds if it does not answer.</summary>
    public static async Task Forward(string name, string[] args)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await client.ConnectAsync(deadline.Token);
        using var writer = new StreamWriter(client, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(client, leaveOpen: true);
        AllowSetForegroundWindow(-1); // the user started this process, so only it can let the player come to the front
        await writer.WriteLineAsync(JsonSerializer.Serialize(args).AsMemory(), deadline.Token);
        if (await reader.ReadLineAsync(deadline.Token) != "OK") throw new IOException("The player did not accept the video.");
    }
    /// <param name="accept">Called on a background thread. Must return at once, because the sender waits; false refuses the arguments.</param>
    public void Listen(Func<string[], bool> accept)
    {
        _ = Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(_name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(_stop.Token);
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                    timeout.CancelAfter(TimeSpan.FromSeconds(15));
                    using var reader = new StreamReader(server, leaveOpen: true);
                    using var writer = new StreamWriter(server, leaveOpen: true) { AutoFlush = true };
                    var line = await reader.ReadLineAsync(timeout.Token);
                    var args = JsonSerializer.Deserialize<string[]>(line ?? "[]") ?? [];
                    await writer.WriteLineAsync((accept(args) ? "OK" : "NO").AsMemory(), timeout.Token);
                }
                catch (OperationCanceledException) { }
                catch (IOException) { await Task.Delay(50); } // the previous Luma may hold the name for another moment
                catch (JsonException) { }
            }
        });
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stop.Cancel();
        if (_ownsMutex) _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int process);
}
