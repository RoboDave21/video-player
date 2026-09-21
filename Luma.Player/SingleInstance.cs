using System.IO;
using System.IO.Pipes;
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
    public bool IsPrimary => _ownsMutex;
    public SingleInstance(string? name = null)
    {
        _name = name ?? DefaultName;
        _mutex = new Mutex(false, @"Local\" + _name);
        try { _ownsMutex = _mutex.WaitOne(0); }
        catch (AbandonedMutexException) { _ownsMutex = true; }
    }
    public static async Task Forward(string name, string[] args)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await client.ConnectAsync(deadline.Token);
        using var writer = new StreamWriter(client, leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(client, leaveOpen: true);
        await writer.WriteLineAsync(JsonSerializer.Serialize(args).AsMemory(), deadline.Token);
        if (await reader.ReadLineAsync(deadline.Token) != "OK") throw new IOException("The player did not accept the video.");
    }
    public void Listen(Func<string[], Task> receive)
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
                    await receive(args);
                    await writer.WriteLineAsync("OK".AsMemory(), timeout.Token);
                }
                catch (OperationCanceledException) { }
                catch (IOException) { }
                catch (JsonException) { }
            }
        });
    }
    public void Dispose()
    {
        _stop.Cancel();
        if (_ownsMutex) _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}
