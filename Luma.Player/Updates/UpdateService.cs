using System.Reflection;
using Velopack;
using Velopack.Sources;

namespace Luma;
public interface IUpdateService
{
    /// <summary>False for a plain folder build; such a copy cannot replace itself.</summary>
    bool Installed { get; }
    /// <summary>The newer version, or null when this is the latest one.</summary>
    Task<string?> CheckAsync();
    Task DownloadAsync(Action<int> percent);
    /// <summary>Installs the download as soon as this process has ended, without a window of the installer.</summary>
    void ApplyAfterExit(bool restart, string[] arguments);
}
/// <summary>Updates from the project's GitHub releases. No account and no personal data; GitHub sees an ordinary download.</summary>
public sealed class UpdateService : IUpdateService
{
    private static readonly string Source = typeof(UpdateService).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "UpdateSource").Value!;
    /// <summary>False in builds that test-install.ps1 makes with a local folder as their source.</summary>
    internal static bool Official => Source.StartsWith("https://", StringComparison.Ordinal);
    public static string Version { get; } = typeof(UpdateService).Assembly.GetName().Version!.ToString(3);
    private readonly UpdateManager _manager = Official ? new(new GithubSource(Source, null, false)) : new(Source);
    private UpdateInfo? _found;
    public bool Installed => _manager.IsInstalled;
    public async Task<string?> CheckAsync() => (_found = await _manager.CheckForUpdatesAsync())?.TargetFullRelease.Version.ToString();
    public Task DownloadAsync(Action<int> percent) => _manager.DownloadUpdatesAsync(_found ?? throw new InvalidOperationException("Nothing to download."), percent);
    public void ApplyAfterExit(bool restart, string[] arguments) => _manager.WaitExitThenApplyUpdates(_found!.TargetFullRelease, silent: true, restart, arguments);
}
/// <summary>For test runs: they never contact GitHub.</summary>
internal sealed class NoUpdates : IUpdateService
{
    public bool Installed => false;
    public Task<string?> CheckAsync() => Task.FromResult<string?>(null);
    public Task DownloadAsync(Action<int> percent) => Task.CompletedTask;
    public void ApplyAfterExit(bool restart, string[] arguments) { }
}
