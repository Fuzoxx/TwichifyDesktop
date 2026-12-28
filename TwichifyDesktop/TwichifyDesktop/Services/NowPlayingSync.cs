using System.Diagnostics;
using System.Text.Json;

namespace TwichifyDesktop.Services;

/// <summary>
/// Envoie les sources autorisées détectées par SMTC vers Twichify, pour le widget musique.
/// Envoi immédiat à chaque changement (morceau, pause, saut), sinon toutes les 5 s.
/// Par défaut, seul Spotify est autorisé. Appelé sur le thread UI.
/// </summary>
public sealed class NowPlayingSync
{
    private const string ApiPath = "/api/desktop/now-playing";
    private static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(1);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly AuthService _auth;
    private readonly AudioSourcePreferences _sourcePreferences;

    private bool _busy;
    private bool _active;
    private bool _wasPlaying;
    private string _trackKey = "";
    private string _coverSentKey = "";
    private long _position;
    private DateTime _sentAt = DateTime.MinValue;

    /// <summary>Résultat du dernier envoi (null = réussi).</summary>
    public event Action<string?>? Sent;

    public NowPlayingSync(AuthService auth, AudioSourcePreferences sourcePreferences)
    {
        _auth = auth;
        _sourcePreferences = sourcePreferences;
    }

    public void OnState(PlayerState state)
    {
        if (_busy)
            return;

        if (_auth.Snapshot.Status != "signedIn")
        {
            _active = false;
            _trackKey = _coverSentKey = "";
            return;
        }

        if (!state.HasTrack || !_sourcePreferences.IsAllowed(state.SourceAppId))
        {
            if (_active && DateTime.UtcNow - _sentAt >= TimeSpan.FromSeconds(1))
                _ = StopAsync();

            return;
        }

        var elapsed = DateTime.UtcNow - _sentAt;
        var expected = _position + (_wasPlaying ? (long)elapsed.TotalMilliseconds : 0);

        var changed = !_active ||
            state.TrackKey != _trackKey ||
            state.IsPlaying != _wasPlaying ||
            Math.Abs(state.PositionMs - expected) > 3000;

        // Au moins 1 s entre deux envois, même si l'état change sans arrêt.
        if (elapsed >= Heartbeat || (changed && elapsed >= TimeSpan.FromSeconds(1)))
            _ = SendAsync(state);
    }

    private async Task SendAsync(PlayerState state)
    {
        _busy = true;

        try
        {
            _active = true;
            _trackKey = state.TrackKey;
            _wasPlaying = state.IsPlaying;
            _position = state.PositionMs;
            _sentAt = DateTime.UtcNow;

            // La pochette n'est envoyée qu'une fois par morceau (le serveur la conserve).
            var cover = state.TrackKey != _coverSentKey
                ? CoverThumbnailer.TryCreate(state.CoverDataUrl, 240)
                : null;

            var json = JsonSerializer.Serialize(new
            {
                title = state.Title,
                artist = state.Artist,
                album = state.Album,
                isPlaying = state.IsPlaying,
                positionMs = state.PositionMs,
                durationMs = state.DurationMs,
                cover
            }, JsonOptions);

            var (ok, error) = await _auth.PostJsonAsync(ApiPath, json);

            if (ok && cover is not null)
                _coverSentKey = state.TrackKey;

            Sent?.Invoke(ok ? null : error ?? "Envoi impossible.");
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Envoi de la musique impossible : " + ex.Message);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task StopAsync()
    {
        _busy = true;

        try
        {
            _sentAt = DateTime.UtcNow;
            var (ok, _) = await _auth.PostJsonAsync(ApiPath, "{\"active\":false}");

            if (ok)
            {
                _active = false;
                _coverSentKey = "";
            }
        }
        finally
        {
            _busy = false;
        }
    }
}
