using System.IO;
using System.Windows;

namespace Luma;
public partial class App : Application
{
    private SingleInstance? _instance;
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length == 2 && e.Args[0] == "--make-icon") { LumaMark.SaveIcon(e.Args[1]); LumaMark.SaveSplash(Path.ChangeExtension(e.Args[1], ".splash.png")); Shutdown(0); return; }
        if (e.Args.Length == 2 && e.Args[0] == "--update-test" && !UpdateService.Official) { await UpdateTest(e.Args[1]); return; }
        bool testing = e.Args.Length > 0 && e.Args[0] is "--smoke-test" or "--ui-shots" or "--forward-test";
        void Report(string english, string german, Exception error)
        {
            // Test runs must end with a message instead of waiting for someone to close a dialog.
            if (testing) { Console.Error.WriteLine(error); Environment.ExitCode = 1; Shutdown(1); }
            else
            {
                try { new NoticeWindow(Loc.T(english, german), error.Message, "OK").ShowDialog(); }
                catch (Exception) { MessageBox.Show(Loc.T(english, german) + "\n\n" + error.Message, "Luma", MessageBoxButton.OK, MessageBoxImage.Error); } // the design itself could not be loaded
            }
        }
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            Report("Luma ran into a problem.", "In Luma ist ein Fehler aufgetreten.", args.Exception);
        };
        try
        {
            if (e.Args.Length >= 2 && e.Args[0] == "--forward-test")
            {
                using var probe = new SingleInstance(e.Args[1]);
                if (probe.IsPrimary) throw new InvalidOperationException("The primary instance was not detected.");
                await SingleInstance.Forward(e.Args[1], e.Args.Skip(2).ToArray());
                Shutdown(0);
                return;
            }
            if (!testing)
            {
                var paths = e.Args.Select(Path.GetFullPath).ToArray();
                for (int attempt = 1; !(_instance = new SingleInstance()).IsPrimary; attempt++)
                {
                    ReleaseInstance();
                    // The other Luma may just be starting or closing. In that case try again, and take over once it is gone.
                    try { await SingleInstance.Forward(SingleInstance.DefaultName, paths); Shutdown(0); return; }
                    catch (Exception ex) when (attempt < 5 && ex is IOException or OperationCanceledException or TimeoutException) { await Task.Delay(200); }
                }
            }
            var window = new MainWindow(e.Args);
            MainWindow = window;
            window.Leaving += ReleaseInstance;
            window.Show();
            _instance?.Listen(args =>
            {
                if (window.IsLeaving) return false;
                Dispatcher.BeginInvoke(() => window.Receive(args));
                return true;
            });
        }
        catch (Exception ex)
        {
            Report("Luma could not start. Keep Luma.exe together with the files in its folder.", "Luma konnte nicht starten. Luma.exe muss zusammen mit den Dateien in ihrem Ordner bleiben.", ex);
            Shutdown(1);
        }
    }
    /// <summary>Used by test-install.ps1 with an installed copy whose updates come from a local folder: one full update, ending in the new version.</summary>
    private async Task UpdateTest(string report)
    {
        new NoticeWindow("Luma update test", UpdateService.Version, null).Show();
        var service = new UpdateService();
        var updater = new Updater(service);
        await updater.Check();
        File.AppendAllText(report, $"{UpdateService.Version} installed={service.Installed} {updater.State} {updater.NewVersion} {DateTime.Now:HH:mm:ss.fff}\n");
        if (await updater.Download()) { updater.ApplyAfterExit(true, "--update-test", report); File.AppendAllText(report, $"leaving {DateTime.Now:HH:mm:ss.fff}\n"); }
        else File.AppendAllText(report, "END\n");
        Shutdown(0);
    }
    private void ReleaseInstance() { _instance?.Dispose(); _instance = null; }
    protected override void OnExit(ExitEventArgs e)
    {
        ReleaseInstance();
        base.OnExit(e);
    }
}
