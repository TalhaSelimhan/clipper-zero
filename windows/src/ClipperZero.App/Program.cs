using ClipperZero.App.Services;
using Velopack;

namespace ClipperZero.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Has to come first: the installer and the updater start the app with their own arguments, and this handles them.
        // App applies a waiting update itself, because here a second start would replace the files of the first one.
        VelopackApp.Build()
            .SetAutoApplyOnStartup(false)
            .OnBeforeUninstallFastCallback(_ => StartupRegistration.IsEnabled = false)
            .Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
