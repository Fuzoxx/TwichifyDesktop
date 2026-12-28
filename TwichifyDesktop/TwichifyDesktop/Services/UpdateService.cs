using System.Diagnostics;
using System.Reflection;
using System.Windows.Threading;
using Velopack;
using Velopack.Sources;

namespace TwichifyDesktop.Services;

/// <summary>
/// Télécharge les nouvelles versions publiées sur GitHub, au lancement puis toutes les 6 heures.
/// Sans clic sur « Redémarrer », la mise à jour s'applique au lancement suivant : jamais de redémarrage forcé en stream.
/// </summary>
public sealed class UpdateService
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromHours(6) };
    private bool _busy;
    private UpdateManager? _manager;
    private VelopackAsset? _ready;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;

    /// <summary>État affiché dans l'application : « downloading » ou « ready ».</summary>
    public (string State, string Version, int Progress)? Status { get; private set; }

    public event Action? Changed;

    private void SetStatus(string state, string version, int progress)
    {
        Status = (state, version, progress);
        Changed?.Invoke();
    }

    /// <summary>
    /// Installe la version téléchargée une fois l'application fermée, sans fenêtre, puis la relance.
    /// L'appelant doit fermer l'application juste après.
    /// </summary>
    public void RestartToApply()
    {
        if (_manager is not null && _ready is not null)
            _manager.WaitExitThenApplyUpdates(_ready, silent: true, restart: true);
    }

    public UpdateService() => _timer.Tick += async (_, _) => await CheckAsync();

    public void Start()
    {
        _timer.Start();
        _ = CheckAsync();
    }

    /// <summary>Renvoie « found », « current », « busy », « dev » (version non installée) ou « error ».</summary>
    public async Task<string> CheckAsync()
    {
        var repository = Assembly.GetExecutingAssembly()
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "UpdateRepository")?.Value;

        if (Status?.State == "ready")
            return "found";

        if (_busy)
            return "busy";

        if (string.IsNullOrEmpty(repository))
            return "dev";

        _busy = true;

        try
        {
            var manager = new UpdateManager(new GithubSource(repository, null, false));

            // Faux en développement ou en version non installée.
            if (!manager.IsInstalled)
                return "dev";

            var update = await manager.CheckForUpdatesAsync();

            if (update is not null)
            {
                var version = update.TargetFullRelease.Version.ToString();
                SetStatus("downloading", version, 0);

                // La progression arrive sur un thread d'arrière-plan.
                await manager.DownloadUpdatesAsync(update, progress => _dispatcher.BeginInvoke(() =>
                {
                    if (Status?.State == "downloading")
                        SetStatus("downloading", version, progress);
                }));

                _manager = manager;
                _ready = update.TargetFullRelease;
                SetStatus("ready", version, 100);
            }

            return update is null ? "current" : "found";
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Recherche de mise à jour impossible : " + ex.Message);

            // Téléchargement interrompu : la notification disparaît, nouvel essai plus tard.
            if (Status?.State == "downloading")
            {
                Status = null;
                Changed?.Invoke();
            }

            return "error";
        }
        finally
        {
            _busy = false;
        }
    }
}
