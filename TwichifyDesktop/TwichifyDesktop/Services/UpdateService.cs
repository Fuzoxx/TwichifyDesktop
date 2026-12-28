using System.Diagnostics;
using System.Reflection;
using System.Windows.Threading;
using Velopack;
using Velopack.Sources;

namespace TwichifyDesktop.Services;

/// <summary>
/// Télécharge les nouvelles versions publiées sur GitHub, au lancement puis toutes les 6 heures.
/// La mise à jour s'applique au lancement suivant, pour ne jamais redémarrer pendant un stream.
/// </summary>
public sealed class UpdateService
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromHours(6) };
    private bool _busy;

    public UpdateService() => _timer.Tick += async (_, _) => await CheckAsync();

    public void Start()
    {
        _timer.Start();
        _ = CheckAsync();
    }

    private async Task CheckAsync()
    {
        var repository = Assembly.GetExecutingAssembly()
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "UpdateRepository")?.Value;

        if (_busy || string.IsNullOrEmpty(repository))
            return;

        _busy = true;

        try
        {
            var manager = new UpdateManager(new GithubSource(repository, null, false));

            // Faux en développement ou en version non installée.
            if (!manager.IsInstalled)
                return;

            var update = await manager.CheckForUpdatesAsync();

            if (update is not null)
                await manager.DownloadUpdatesAsync(update);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Recherche de mise à jour impossible : " + ex.Message);
        }
        finally
        {
            _busy = false;
        }
    }
}
