using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using TwichifyDesktop.Data;
using TwichifyDesktop.Services;

namespace TwichifyDesktop;

public partial class MainWindow : Window
{
    private readonly SmtcService _smtc = new();
    private readonly BridgeService _bridge;
    private readonly AuthService _auth = new();
    private readonly AudioSourcePreferences _audioSources = new();
    private readonly NowPlayingSync _sync;

    private StatsDatabase? _statsDatabase;
    private ListeningTracker? _tracker;
    private ListenUploader? _uploader;
    private string? _statsError;
    private TrayService? _tray;
    private bool _quitting;
    private readonly AppSettings _appSettings = AppSettings.Load();

    private readonly UpdateService _updates = new();

    private void PostUpdateStatus()
    {
        if (_updates.Status is { } status)
            _bridge.Post("app.update", new { state = status.State, version = status.Version, progress = status.Progress });
        else
            _bridge.Post("app.update", new { state = "none" });
    }

    private async Task CheckForUpdatesNowAsync()
    {
        var result = await _updates.CheckAsync();
        _bridge.Post("app.update.checked", new { result });
        PostUpdateStatus();
    }

    private bool _updating;

    private async void RestartForUpdate()
    {
        if (_updating || _updates.Status is not { State: "ready" } status)
            return;

        _updating = true;

        try
        {
            // Laisse le temps de lire l'écran d'installation avant que la fenêtre se ferme.
            _bridge.Post("app.update", new { state = "installing", version = status.Version, progress = 100 });
            await Task.Delay(2000);

            _updates.RestartToApply();

            // Fermeture normale : l'écoute en cours est enregistrée et l'icône retirée.
            _quitting = true;
            Close();
        }
        catch (Exception ex)
        {
            AppLog.Write("Installation de la mise à jour impossible : " + ex.Message);
            _updating = false;
            PostUpdateStatus();
        }
    }

    private void PostAppSettings() => _bridge.Post("app.settings", new
    {
        version = typeof(MainWindow).Assembly.GetName().Version?.ToString(3),
        startup = TrayService.IsStartupEnabled(),
        startHidden = _appSettings.StartHidden,
        closeToTray = _appSettings.CloseToTray
    });

    private void SetAppSetting(string key, bool value)
    {
        if (key == "startup")
            TrayService.SetStartup(value);
        else if (key == "startHidden")
            _appSettings.StartHidden = value;
        else if (key == "closeToTray")
            _appSettings.CloseToTray = value;

        _appSettings.Save();
        PostAppSettings();
    }

    /// <summary>Réaffiche la fenêtre depuis la zone de notification.</summary>
    public void ShowFromTray()
    {
        ShowInTaskbar = true;
        Show();

        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;

        Activate();
    }

    public MainWindow()
    {
        InitializeComponent();
        TitleBar.Apply(this);

        // Fermer la fenêtre la range dans la zone de notification : le widget reste alimenté pendant le stream.
        _tray = new TrayService(ShowFromTray, () =>
        {
            _quitting = true;
            Close();
        });
        Application.Current.SessionEnding += (_, _) => _quitting = true;
        Closing += (_, e) =>
        {
            if (_quitting || !_appSettings.CloseToTray)
                return;

            e.Cancel = true;
            Hide();
        };

        // Lancé avec Windows : la fenêtre s'initialise réduite puis se range.
        var startHidden = _appSettings.StartHidden &&
            Environment.GetCommandLineArgs().Contains(TrayService.StartHiddenArgument);

        if (startHidden)
        {
            WindowState = WindowState.Minimized;
            ShowInTaskbar = false;
        }

        _bridge = new BridgeService(Browser);
        _sync = new NowPlayingSync(_auth, _audioSources);
        _sync.Sent += RecordSend;
        _sync.Sent += error => _bridge.Post("widgets.sync", new { ok = error is null, error });

        _smtc.StateChanged += OnPlayerStateChanged;
        _smtc.SourcesChanged += _ => SendAudioSources();
        _bridge.MessageReceived += OnBridgeMessage;
        _auth.Changed += snapshot =>
        {
            // Déconnecté : on oublie les liens des widgets (ils contiennent le jeton du compte).
            if (snapshot.Status != "signedIn")
                _widgetUrls = null;

            _bridge.Post("auth", snapshot);
        };

        Loaded += async (_, _) =>
        {
            InitializeStatistics();

            await _bridge.InitializeAsync();

            if (startHidden && WindowState == WindowState.Minimized)
                Hide();

            await _smtc.StartAsync();
            await _auth.InitializeAsync();
            _updates.Changed += PostUpdateStatus;
            _updates.Start();

            if (_statsDatabase is not null)
            {
                _uploader = new ListenUploader(_auth, _statsDatabase);
                _uploader.Start();
            }
        };

        Closed += (_, _) =>
        {
            _smtc.Stop();
            _smtc.StateChanged -= OnPlayerStateChanged;

            _tracker?.Flush();
            _uploader?.Stop();
            _auth.Dispose();
            _bridge.Shutdown();
            _tray?.Dispose();
        };
    }

    private void InitializeStatistics()
    {
        try
        {
            _statsDatabase = new StatsDatabase();
            _tracker = new ListeningTracker(_statsDatabase);

            Debug.WriteLine("Statistiques : " + _statsDatabase.DatabasePath);
        }
        catch (Exception ex)
        {
            // Les statistiques ne doivent jamais empêcher le lecteur de fonctionner.
            _statsError = "Ouverture de la base : " + Describe(ex);
            Debug.WriteLine("Statistiques indisponibles : " + ex);
        }
    }

    private static string Describe(Exception ex)
    {
        var inner = ex.InnerException is null ? "" : " -> " + ex.InnerException.Message;
        return ex.GetType().Name + " : " + ex.Message + inner;
    }

    private void OnPlayerStateChanged(PlayerState state)
    {
        var sourceAllowed = !state.HasTrack || _audioSources.IsAllowed(state.SourceAppId);
        _bridge.SendPlayerState(sourceAllowed ? state : PlayerState.Empty);
        _tracker?.OnState(state, sourceAllowed);
        _lastState = state;
        _sync.OnState(state);
    }

    // ==========================================
    // MESSAGES DE L'INTERFACE
    // ==========================================

    private void OnBridgeMessage(string type, JsonElement message)
    {
        switch (type)
        {
            case "auth.state":
                _bridge.Post("auth", _auth.Snapshot);
                break;

            case "auth.login":
                _ = _auth.StartLoginAsync();
                break;

            case "auth.reopen":
                _auth.ReopenBrowser();
                break;

            case "auth.cancel":
                _auth.CancelLogin();
                break;

            case "auth.logout":
                _ = _auth.SignOutAsync();
                break;

            case "stats.get":
                var period = "30d";
                var limit = 20;

                if (message.TryGetProperty("period", out var periodElement) &&
                    periodElement.ValueKind == JsonValueKind.String)
                {
                    period = periodElement.GetString() ?? period;
                }

                if (message.TryGetProperty("limit", out var limitElement) &&
                    limitElement.ValueKind == JsonValueKind.Number &&
                    limitElement.TryGetInt32(out var requestedLimit))
                {
                    limit = requestedLimit;
                }

                _ = SendStatisticsAsync(period, limit);
                break;

            case "stats.reset":
                _ = ResetStatisticsAsync();
                break;

            case "widgets.get":
                _ = SendWidgetsAsync();
                break;

            case "widgets.settings.get":
                _ = SendWidgetSettingsAsync();
                break;

            case "app.settings.get":
                PostAppSettings();
                PostUpdateStatus();
                break;

            case "app.diagnostics.get":
                PostDiagnostics();
                break;

            case "app.diagnostics.copy":
                CopyDiagnostics();
                break;

            case "app.log.open":
                OpenLog();
                break;

            case "app.update.check":
                _ = CheckForUpdatesNowAsync();
                break;

            case "app.update.restart":
                RestartForUpdate();
                break;

            case "app.settings.set":
                if (message.TryGetProperty("key", out var appKey) && appKey.ValueKind == JsonValueKind.String &&
                    message.TryGetProperty("value", out var appValue) &&
                    appValue.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    SetAppSetting(appKey.GetString()!, appValue.GetBoolean());
                }
                break;

            case "widgets.settings.save":
                if (message.TryGetProperty("widget", out var settingsWidget) &&
                    settingsWidget.ValueKind == JsonValueKind.String &&
                    settingsWidget.GetString() is "music" or "chat" or "banner" &&
                    message.TryGetProperty("settings", out var settings) &&
                    settings.ValueKind == JsonValueKind.Object)
                {
                    _ = SaveWidgetSettingsAsync(settingsWidget.GetString()!, settings.GetRawText());
                }
                break;

            case "audio.sources.get":
                SendAudioSources();
                break;

            case "audio.sources.set":
                if (message.TryGetProperty("appId", out var appIdElement) &&
                    appIdElement.ValueKind == JsonValueKind.String &&
                    message.TryGetProperty("allowed", out var allowedElement) &&
                    (allowedElement.ValueKind == JsonValueKind.True || allowedElement.ValueKind == JsonValueKind.False))
                {
                    try
                    {
                        _audioSources.SetAllowed(appIdElement.GetString() ?? "", allowedElement.GetBoolean());
                        OnPlayerStateChanged(_smtc.Current);
                        SendAudioSources();
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                    {
                        _bridge.Post("audio.sources.error", "Impossible d'enregistrer ce filtre : " + ex.Message);
                    }
                }
                else
                {
                    _bridge.Post("audio.sources.error", "Réglage de source audio invalide.");
                }
                break;

            case "widgets.copy":
                if (message.TryGetProperty("widget", out var widgetElement) &&
                    widgetElement.ValueKind == JsonValueKind.String)
                {
                    _ = CopyWidgetLinkAsync(widgetElement.GetString() ?? "");
                }
                break;

            case "link.open":
                if (message.TryGetProperty("target", out var targetElement) &&
                    targetElement.ValueKind == JsonValueKind.String)
                {
                    OpenDashboardPage(targetElement.GetString() ?? "");
                }
                break;
        }
    }

    // ==========================================
    // WIDGETS ET LIENS
    // ==========================================

    private static readonly string[] WidgetNames = { "music", "chat", "banner" };

    // Seules ces pages du dashboard peuvent être ouvertes depuis l'interface (jamais une URL fournie par la page).
    private static readonly Dictionary<string, string> DashboardLinks = new()
    {
        ["dashboard"] = "/dashboard",
        ["desktop"] = "/dashboard/desktop",
        ["design"] = "/dashboard/design",
        ["chat"] = "/dashboard/chat",
        ["banner"] = "/dashboard/banner",
        ["account"] = "/dashboard/account",
        ["twitch"] = "/dashboard/twitch",
        ["spotify"] = "/dashboard/spotify"
    };

    private Dictionary<string, string>? _widgetUrls;

    private void SendAudioSources()
    {
        var sources = _smtc.SourceAppIds
            .Concat(_audioSources.ConfiguredSources)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(id => new
        {
            id,
            name = AudioSourcePreferences.DisplayName(id),
            allowed = _audioSources.IsAllowed(id),
        });

        _bridge.Post("audio.sources", new { sources, error = _audioSources.LoadError });
    }

    private async Task<bool> EnsureWidgetUrlsAsync()
    {
        if (_widgetUrls is not null)
            return true;

        var (data, error) = await _auth.GetAsync("/api/desktop/widgets");

        if (data is not { } root ||
            !root.TryGetProperty("urls", out var urls) ||
            urls.ValueKind != JsonValueKind.Object)
        {
            _bridge.Post("widgets.error", error ?? "Réponse inattendue de Twichify.");
            return false;
        }

        var result = new Dictionary<string, string>();

        foreach (var name in WidgetNames)
        {
            if (urls.TryGetProperty(name, out var value) &&
                value.ValueKind == JsonValueKind.String &&
                value.GetString() is { } url &&
                url.StartsWith(AuthService.BaseUrl + "/widget/", StringComparison.Ordinal))
            {
                result[name] = url;
            }
        }

        if (result.Count != WidgetNames.Length)
        {
            _bridge.Post("widgets.error", "Réponse inattendue de Twichify.");
            return false;
        }

        _widgetUrls = result;
        return true;
    }

    private async Task SendWidgetsAsync()
    {
        if (await EnsureWidgetUrlsAsync())
            _bridge.Post("widgets", new { urls = _widgetUrls });
    }

    private async Task SendWidgetSettingsAsync()
    {
        var (data, error) = await _auth.GetAsync("/api/desktop/widget-settings");

        if (data is not { } settings)
        {
            _bridge.Post("widgets.settings.error", error ?? "Réponse inattendue de Twichify.");
            return;
        }

        _bridge.Post("widgets.settings", settings);
    }

    private async Task SaveWidgetSettingsAsync(string widget, string json)
    {
        // Chemins fixes : seules les routes du dashboard sont appelées, avec le même corps que le site.
        // Le bandeau contient les logos personnalisés : sa limite est plus haute.
        if (json.Length > (widget == "banner" ? 400_000 : 32_768))
        {
            _bridge.Post("widgets.settings.saved", new { widget, ok = false, error = "Réglages trop volumineux." });
            return;
        }

        var path = widget switch
        {
            "chat" => "/api/user/chat-widget-setup",
            "banner" => "/api/user/banner-widget-setup",
            _ => "/api/user/design-setup"
        };
        var (ok, error) = await _auth.PostJsonAsync(path, json);

        _bridge.Post("widgets.settings.saved", new { widget, ok, error });
    }

    private async Task CopyWidgetLinkAsync(string widget)
    {
        var copied = false;

        if (WidgetNames.Contains(widget) &&
            await EnsureWidgetUrlsAsync() &&
            _widgetUrls is not null &&
            _widgetUrls.TryGetValue(widget, out var url))
        {
            try
            {
                Clipboard.SetText(url);
                copied = true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Presse-papiers indisponible : " + ex.Message);
            }
        }

        _bridge.Post("widgets.copied", new { widget, ok = copied });
    }

    private static void OpenDashboardPage(string target)
    {
        if (!DashboardLinks.TryGetValue(target, out var path))
            return;

        try
        {
            Process.Start(new ProcessStartInfo(AuthService.BaseUrl + path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Ouverture du navigateur impossible : " + ex.Message);
        }
    }

    private async Task ResetStatisticsAsync()
    {
        var database = _statsDatabase;

        if (database is null)
            return;

        try
        {
            await Task.Run(database.ResetAll);
            _bridge.Post("stats.reset", null);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Réinitialisation impossible : " + ex);
            _bridge.Post("stats.error", "Réinitialisation : " + Describe(ex));
        }
    }

    private async Task SendStatisticsAsync(string period, int limit)
    {
        var database = _statsDatabase;

        if (database is null)
        {
            _bridge.Post("stats.error", _statsError ?? "Base de données non initialisée.");
            return;
        }

        try
        {
            var report = await Task.Run(() => database.GetReport(period, limit));
            _bridge.Post("stats", report);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Lecture des statistiques impossible : " + ex);
            _bridge.Post("stats.error", "Lecture des statistiques : " + Describe(ex));
        }
    }
}
