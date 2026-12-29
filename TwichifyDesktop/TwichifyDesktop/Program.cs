using Velopack;
using TwichifyDesktop.Services;

namespace TwichifyDesktop;

public static class Program
{
    [STAThread]
    public static void Main()
    {
        // Gère l'installation et la désinstallation, et applique une mise à jour déjà téléchargée.
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => TrayService.SetStartup(false))
            .Run();

        var app = new App();
        app.InitializeComponent();

        // Erreurs non gérées : notées dans le journal avant que l'application s'arrête.
        app.DispatcherUnhandledException += (_, e) => AppLog.Write("Erreur non gérée : " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => AppLog.Write("Erreur fatale : " + e.ExceptionObject);

        app.Run();
    }
}
