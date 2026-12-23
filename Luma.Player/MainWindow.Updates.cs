using System.Windows;

namespace Luma;
// Looking for updates, the button in the title bar, and handing over to the installer when closing.
public partial class MainWindow
{
    private Updater _updater = null!;
    private bool _restartAfterUpdate;
    private void StartUpdates(Updater updater)
    {
        _updater = updater;
        updater.Changed += ShowUpdateState;
        ShowUpdateState();
    }
    private async Task CheckForUpdatesLater()
    {
        await Task.Delay(4000); // the video comes first
        if (!_closing && _preferences.CheckUpdates) await _updater.Check();
    }
    private void ShowUpdateState()
    {
        if (_closing) return;
        UpdateButton.Visibility = _updater.State is UpdateState.Available or UpdateState.Downloading or UpdateState.Ready ? Visibility.Visible : Visibility.Collapsed;
        UpdateButton.IsEnabled = _updater.State != UpdateState.Downloading;
        UpdateButton.Content = _updater.State switch
        {
            UpdateState.Downloading => $"{_updater.Percent} %",
            UpdateState.Ready => Loc.T("Restart now", "Jetzt neu starten"),
            _ => Loc.T("Update", "Aktualisieren")
        };
        Ui.Describe(UpdateButton, _updater.State == UpdateState.Ready
            ? Loc.T($"Luma {_updater.NewVersion} is ready. It is also installed when you close Luma.", $"Luma {_updater.NewVersion} ist bereit. Es wird auch beim Schließen eingespielt.")
            : Loc.T($"Luma {_updater.NewVersion} is available", $"Luma {_updater.NewVersion} ist verfügbar"));
    }
    private void UpdateClick(object sender, RoutedEventArgs e) => _ = InstallUpdate();
    internal async Task InstallUpdate()
    {
        bool waiting = _updater.State == UpdateState.Ready;
        if (!await _updater.Download())
        {
            if (_updater.State == UpdateState.Failed) ShowStatus(Loc.T("The update could not be downloaded.", "Das Update konnte nicht geladen werden."), Loc.T("Try again", "Erneut versuchen"), async () => { await _updater.Check(); if (_updater.State == UpdateState.Available) await InstallUpdate(); });
            return;
        }
        if (_closing) return;
        // Whoever went on watching during the download is not interrupted; the button then offers the restart.
        if (!waiting && _index >= 0 && (_switching || _player.IsPlaying)) { ShowStatus(Loc.T($"Luma {_updater.NewVersion} is ready", $"Luma {_updater.NewVersion} ist bereit"), Loc.T("Restart now", "Jetzt neu starten"), RestartForUpdate); return; }
        RestartForUpdate();
    }
    private void RestartForUpdate()
    {
        _restartAfterUpdate = true;
        Application.Current.ShutdownMode = ShutdownMode.OnMainWindowClose; // the notice must not keep the program alive
        new NoticeWindow(Loc.T($"Installing Luma {_updater.NewVersion}", $"Luma {_updater.NewVersion} wird eingespielt"), Loc.T("Luma opens again in a few seconds.", "Luma öffnet sich in ein paar Sekunden wieder."), null).Show();
        Close();
    }
    /// <summary>The installer waits for the end of this process. After a restart the same video continues at its saved position; a playlist says so in its session file.</summary>
    private void HandOverUpdate() => _updater.ApplyAfterExit(_restartAfterUpdate, _restartAfterUpdate && !_inPlaylist && _currentPath is { } path && _index >= 0 ? [path] : []);
}
