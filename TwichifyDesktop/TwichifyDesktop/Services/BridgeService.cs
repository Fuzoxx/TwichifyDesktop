using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Wpf;

namespace TwichifyDesktop.Services;

/// <summary>
/// Pont C# -> JavaScript : charge l'interface dans WebView2 et lui envoie l'état musical.
/// Seule la dernière mise à jour est conservée si le navigateur est occupé.
/// </summary>
public sealed class BridgeService
{
    private readonly WebView2 _browser;

    private bool _ready;
    private bool _isSending;
    private object? _pending;
    private PlayerState? _lastState;

    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);

    /// <summary>Message envoyé par l'interface : type + charge utile (clonée, utilisable hors événement).</summary>
    public event Action<string, JsonElement>? MessageReceived;

    public BridgeService(WebView2 browser)
    {
        _browser = browser;
    }

    public async Task InitializeAsync()
    {
        try
        {
            // Hors du dossier d'installation, qui est remplacé à chaque mise à jour.
            var environment = await Microsoft.Web.WebView2.Core.CoreWebView2Environment.CreateAsync(
                userDataFolder: Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Twichify Desktop",
                    "WebView2"));

            await _browser.EnsureCoreWebView2Async(environment);

            var uiPath = Path.Combine(
                AppContext.BaseDirectory,
                "UI",
                "index.html"
            );

            if (!File.Exists(uiPath))
            {
                MessageBox.Show(
                    $"Interface introuvable :\n{uiPath}",
                    "Twichify Desktop",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error
                );

                return;
            }

            _browser.CoreWebView2.Settings.AreDevToolsEnabled = true;
            _browser.CoreWebView2.Settings.IsStatusBarEnabled = false;
            _browser.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;

            _browser.CoreWebView2.WebMessageReceived += OnWebMessageReceived;

            _browser.NavigationCompleted += (_, e) =>
            {
                _ready = e.IsSuccess;

                if (_ready)
                {
                    Debug.WriteLine("Interface Twichify chargée.");

                    if (_lastState is not null)
                        SendPlayerState(_lastState);
                }
                else
                {
                    Debug.WriteLine("Erreur de chargement de l'interface Twichify.");
                }
            };

            _browser.Source = new Uri(uiPath);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "Impossible de démarrer WebView2 :\n" + ex.Message,
                "Twichify Desktop",
                MessageBoxButton.OK,
                MessageBoxImage.Error
            );
        }
    }

    public void Shutdown()
    {
        _ready = false;
    }

    // ==========================================
    // MESSAGES JS <-> C#
    // ==========================================

    private void OnWebMessageReceived(
        object? sender,
        Microsoft.Web.WebView2.Core.CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var document = JsonDocument.Parse(e.WebMessageAsJson);
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("type", out var typeElement) ||
                typeElement.ValueKind != JsonValueKind.String)
            {
                return;
            }

            var type = typeElement.GetString() ?? "";

            MessageReceived?.Invoke(type, root.Clone());
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Message WebView2 invalide : " + ex.Message);
        }
    }

    /// <summary>Envoie un message { type, data } à l'interface (doit être appelé sur le thread UI).</summary>
    public void Post(string type, object? data)
    {
        if (!_ready || _browser.CoreWebView2 is null)
            return;

        try
        {
            var json = JsonSerializer.Serialize(new { type, data }, JsonOptions);
            _browser.CoreWebView2.PostWebMessageAsJson(json);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Envoi de message impossible : " + ex.Message);
        }
    }

    // ==========================================
    // ÉTAT MUSICAL
    // ==========================================

    public void SendPlayerState(PlayerState state)
    {
        _lastState = state;

        var progress = state.DurationMs > 0
            ? state.PositionMs * 100.0 / state.DurationMs
            : 0;

        var payload = new
        {
            connected = state.Connected,
            title = state.Title,
            artist = state.Artist,
            album = state.Album,
            cover = state.CoverDataUrl,
            sourceName = state.Connected ? AudioSourcePreferences.DisplayName(state.SourceAppId) : null,
            isPlaying = state.IsPlaying,
            position = FormatTime(state.PositionMs),
            duration = state.DurationMs > 0
                ? FormatTime(state.DurationMs)
                : "--:--",
            progress = progress
        };

        Enqueue(payload);
    }

    // ==========================================
    // ENVOI VERS JAVASCRIPT
    // ==========================================

    private void Enqueue(object data)
    {
        if (!_ready || _browser.CoreWebView2 is null)
            return;

        _pending = data;

        if (_isSending)
            return;

        _ = FlushAsync();
    }

    private async Task FlushAsync()
    {
        if (_isSending)
            return;

        _isSending = true;

        try
        {
            while (_pending is not null && _ready)
            {
                var data = _pending;
                _pending = null;

                var json = JsonSerializer.Serialize(data);

                await _browser.ExecuteScriptAsync(
                    $"window.updateSpotify && window.updateSpotify({json});"
                );
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Envoi WebView2 impossible : " + ex.Message);
        }
        finally
        {
            _isSending = false;
        }
    }

    private static string FormatTime(long milliseconds)
    {
        var seconds = Math.Max(0, milliseconds / 1000);

        return $"{seconds / 60:00}:{seconds % 60:00}";
    }
}
