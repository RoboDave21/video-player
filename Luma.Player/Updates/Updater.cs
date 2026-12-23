namespace Luma;
public enum UpdateState { Unknown, Checking, Latest, Available, Downloading, Ready, Failed }
/// <summary>The steps from looking for an update to a finished download, for the title bar and the settings. UI thread only.</summary>
public sealed class Updater(IUpdateService service)
{
    public event Action? Changed;
    public UpdateState State { get; private set; }
    public string? NewVersion { get; private set; }
    public int Percent { get; private set; }
    public bool Installed => service.Installed;
    public async Task Check()
    {
        if (!Installed || State is UpdateState.Checking or UpdateState.Downloading or UpdateState.Ready) return;
        Set(UpdateState.Checking);
        try
        {
            NewVersion = await Task.Run(service.CheckAsync);
            Set(NewVersion is null ? UpdateState.Latest : UpdateState.Available);
        }
        catch (Exception) { NewVersion = null; Set(UpdateState.Failed); } // no internet, GitHub not reachable, limit reached
    }
    /// <summary>True once the update only needs a restart.</summary>
    public async Task<bool> Download()
    {
        if (State == UpdateState.Ready) return true;
        if (State != UpdateState.Available) return false;
        Percent = 0;
        Set(UpdateState.Downloading);
        var progress = new Progress<int>(p => { if (State == UpdateState.Downloading && p > Percent) { Percent = p; Changed?.Invoke(); } });
        try { await Task.Run(() => service.DownloadAsync(((IProgress<int>)progress).Report)); }
        catch (Exception) { Set(UpdateState.Failed); return false; }
        Set(UpdateState.Ready);
        return true;
    }
    /// <summary>Call while closing. Does nothing without a finished download.</summary>
    public void ApplyAfterExit(bool restart, params string[] arguments) { if (State == UpdateState.Ready) service.ApplyAfterExit(restart, arguments); }
    private void Set(UpdateState state) { State = state; Changed?.Invoke(); }
}
