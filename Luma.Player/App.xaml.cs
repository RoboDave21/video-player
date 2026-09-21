using System.Windows;
using System.IO;

namespace Luma;
public partial class App : Application
{
    private SingleInstance? _instance;
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show("Luma ran into a problem.\n\n" + args.Exception.Message, "Luma", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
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
            if (!e.Args.Contains("--smoke-test"))
            {
                _instance = new SingleInstance();
                if (!_instance.IsPrimary)
                {
                    var paths = e.Args.Select(Path.GetFullPath).ToArray();
                    await SingleInstance.Forward(SingleInstance.DefaultName, paths);
                    Shutdown(0);
                    return;
                }
            }
            var window = new MainWindow(e.Args);
            MainWindow = window;
            window.Show();
            _instance?.Listen(args => Dispatcher.InvokeAsync(async () =>
            {
                if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
                window.Activate();
                if (args.Length > 0) await window.OpenVideo(args[0]);
            }).Task.Unwrap());
        }
        catch (Exception ex)
        {
            MessageBox.Show("Luma could not start. Keep Luma.exe together with the files in its folder.\n\n" + ex.Message, "Luma");
            Shutdown(1);
        }
    }
    protected override void OnExit(ExitEventArgs e)
    {
        _instance?.Dispose();
        base.OnExit(e);
    }
}
