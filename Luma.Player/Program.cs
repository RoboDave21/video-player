using Velopack;

namespace Luma;
internal static class Program
{
    /// <summary>The installer starts Luma briefly with its own arguments after installing, updating and before removing it, so this comes before everything else.</summary>
    [STAThread]
    private static void Main()
    {
        VelopackApp.Build()
            // Applying a waiting update while starting would end a Luma that is still playing: every video opened from Explorer starts the program again.
            .SetAutoApplyOnStartup(false)
            .OnAfterInstallFastCallback(_ => { if (UpdateService.Official) AppRegistration.Register(); })
            .OnAfterUpdateFastCallback(_ => { if (UpdateService.Official) AppRegistration.Register(); })
            .OnBeforeUninstallFastCallback(_ => { if (UpdateService.Official) AppRegistration.Unregister(); })
            .Run();
        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
