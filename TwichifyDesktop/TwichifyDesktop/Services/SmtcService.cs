using System.Diagnostics;
using System.Windows.Threading;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace TwichifyDesktop.Services;

/// <summary>
/// Moteur Windows SMTC (logique reprise telle quelle depuis MainWindow).
/// Publie un PlayerState toutes les 200 ms sur le thread UI.
/// </summary>
public sealed class SmtcService
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;

    private readonly DispatcherTimer _pollTimer =
        new() { Interval = TimeSpan.FromSeconds(1) };

    private readonly DispatcherTimer _displayTimer =
        new() { Interval = TimeSpan.FromMilliseconds(200) };

    private readonly Stopwatch _positionClock = new();

    private long _basePositionMs;
    private long _durationMs;

    private bool _isPlaying;
    private bool _isRefreshing;
    private bool _connected;

    private double _lastPlaybackRate = 1.0;

    private DateTimeOffset _lastTimelineUpdateTime =
        DateTimeOffset.MinValue;
    private DateTimeOffset _lastCoverAttemptAt =
        DateTimeOffset.MinValue;

    private string _lastTrackKey = "";
    private string _title = "";
    private string _artist = "";
    private string _album = "";
    private string? _coverDataUrl;

    public PlayerState Current { get; private set; } = PlayerState.Empty;
    public IReadOnlyList<string> SourceAppIds { get; private set; } = Array.Empty<string>();

    public event Action<PlayerState>? StateChanged;
    public event Action<IReadOnlyList<string>>? SourcesChanged;

    public SmtcService()
    {
        _pollTimer.Tick += async (_, _) =>
            await RefreshSessionsAsync();

        _displayTimer.Tick += (_, _) =>
            Publish();
    }

    public async Task StartAsync()
    {
        try
        {
            _manager =
                await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();

            await RefreshSessionsAsync();
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Erreur SMTC : " + ex.Message);
            ClearPlayer();
        }

        _pollTimer.Start();
        _displayTimer.Start();
    }

    public void Stop()
    {
        _pollTimer.Stop();
        _displayTimer.Stop();
    }

    // ==========================================
    // SESSIONS
    // ==========================================

    private async Task RefreshSessionsAsync()
    {
        if (_manager is null || _isRefreshing)
            return;

        _isRefreshing = true;

        try
        {
            var sessions = _manager.GetSessions();
            UpdateSourceAppIds(sessions);

            var spotify = sessions.FirstOrDefault(IsSpotify);
            var session = sessions.FirstOrDefault(x => IsSpotify(x) && IsPlaying(x))
                ?? sessions.FirstOrDefault(IsPlaying)
                ?? spotify;

            session ??= _manager.GetCurrentSession();

            if (session is null)
            {
                ClearPlayer();
                return;
            }

            await ReadSessionAsync(session);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Erreur de session : " + ex.Message);
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private async Task ReadSessionAsync(
        GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            var appId = session.SourceAppUserModelId ?? "";

            var media = await session.TryGetMediaPropertiesAsync();
            var timeline = session.GetTimelineProperties();
            var playback = session.GetPlaybackInfo();

            var start = timeline.StartTime;
            var end = timeline.EndTime;

            var duration = end > start
                ? (long)(end - start).TotalMilliseconds
                : 0;

            var position = Math.Max(
                0,
                (long)(timeline.Position - start).TotalMilliseconds
            );

            if (duration > 0)
                position = Math.Min(position, duration);

            var playing =
                playback.PlaybackStatus ==
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            var rate = playback.PlaybackRate ?? 1.0;

            if (rate <= 0 || double.IsNaN(rate) || double.IsInfinity(rate))
                rate = 1.0;

            var trackKey =
                $"{appId}|{media.Title}|{media.Artist}|{media.AlbumTitle}";

            var isNewTrack = trackKey != _lastTrackKey;

            if (isNewTrack)
            {
                _lastTrackKey = trackKey;
                _lastTimelineUpdateTime = DateTimeOffset.MinValue;

                _title = media.Title ?? "";
                _artist = media.Artist ?? "";
                _album = media.AlbumTitle ?? "";
                _coverDataUrl = null;
                _lastCoverAttemptAt = DateTimeOffset.MinValue;
            }

            var updateTime = timeline.LastUpdatedTime;
            var coverAttemptAt = DateTimeOffset.UtcNow;
            if (media.Thumbnail is not null &&
                _coverDataUrl is null &&
                (isNewTrack || coverAttemptAt - _lastCoverAttemptAt >= TimeSpan.FromSeconds(2)))
            {
                _lastCoverAttemptAt = coverAttemptAt;
                _coverDataUrl = await LoadThumbnailAsync(media.Thumbnail);
            }

            var now = DateTimeOffset.UtcNow;
            var age = Math.Clamp(
                (now - updateTime).TotalMilliseconds,
                0,
                5000
            );

            var correctedPosition = position;

            if (playing)
                correctedPosition += (long)(age * rate);

            if (duration > 0)
            {
                correctedPosition = Math.Clamp(
                    correctedPosition,
                    0,
                    duration
                );
            }

            var isNewSample =
                isNewTrack ||
                updateTime > _lastTimelineUpdateTime ||
                _isPlaying != playing;

            if (isNewSample)
            {
                _basePositionMs = correctedPosition;
                _durationMs = duration;
                _lastTimelineUpdateTime = updateTime;
                _lastPlaybackRate = rate;

                if (playing)
                    _positionClock.Restart();
                else
                    _positionClock.Reset();
            }

            _isPlaying = playing;
            _connected = true;

            Publish();
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Lecture SMTC impossible : " + ex.Message);
        }
    }

    private void UpdateSourceAppIds(IEnumerable<GlobalSystemMediaTransportControlsSession> sessions)
    {
        var sourceAppIds = sessions
            .Select(session => session.SourceAppUserModelId ?? "")
            .Where(sourceAppId => !string.IsNullOrWhiteSpace(sourceAppId))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(sourceAppId => sourceAppId, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (SourceAppIds.SequenceEqual(sourceAppIds, StringComparer.OrdinalIgnoreCase))
            return;

        SourceAppIds = sourceAppIds;
        SourcesChanged?.Invoke(SourceAppIds);
    }

    private static bool IsSpotify(GlobalSystemMediaTransportControlsSession session) =>
        (session.SourceAppUserModelId ?? "").Contains("spotify", StringComparison.OrdinalIgnoreCase);

    private static bool IsPlaying(GlobalSystemMediaTransportControlsSession session) =>
        session.GetPlaybackInfo().PlaybackStatus ==
        GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

    // ==========================================
    // POCHETTE
    // ==========================================

    private static async Task<string?> LoadThumbnailAsync(
        IRandomAccessStreamReference? thumbnail)
    {
        if (thumbnail is null)
            return null;

        try
        {
            using var stream = await thumbnail.OpenReadAsync();

            if (stream.Size == 0 || stream.Size > 15 * 1024 * 1024)
                return null;

            using var reader = new DataReader(
                stream.GetInputStreamAt(0)
            );

            await reader.LoadAsync((uint)stream.Size);

            var bytes = new byte[(int)stream.Size];
            reader.ReadBytes(bytes);

            return "data:image/jpeg;base64," +
                Convert.ToBase64String(bytes);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Pochette indisponible : " + ex.Message);
            return null;
        }
    }

    // ==========================================
    // PUBLICATION DE L'ÉTAT
    // ==========================================

    private void Publish()
    {
        var current = _basePositionMs;

        if (_isPlaying && _positionClock.IsRunning)
        {
            current += (long)(
                _positionClock.Elapsed.TotalMilliseconds *
                _lastPlaybackRate
            );
        }

        if (_durationMs > 0)
            current = Math.Clamp(current, 0, _durationMs);

        var state = new PlayerState(
            _connected,
            _lastTrackKey,
            _title,
            _artist,
            _album,
            _coverDataUrl,
            _isPlaying,
            current,
            _durationMs,
            _lastPlaybackRate
        );

        Current = state;
        StateChanged?.Invoke(state);
    }

    private void ClearPlayer()
    {
        _basePositionMs = 0;
        _durationMs = 0;

        _isPlaying = false;
        _connected = false;

        _positionClock.Reset();

        _lastTrackKey = "";
        _lastTimelineUpdateTime = DateTimeOffset.MinValue;
        _lastCoverAttemptAt = DateTimeOffset.MinValue;

        _title = "";
        _artist = "";
        _album = "";
        _coverDataUrl = null;

        Publish();
    }
}
