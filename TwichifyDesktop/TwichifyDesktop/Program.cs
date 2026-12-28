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
        app.Run();
    }
}
