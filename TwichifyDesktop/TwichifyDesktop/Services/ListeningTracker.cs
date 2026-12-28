using System.Diagnostics;
using TwichifyDesktop.Data;

namespace TwichifyDesktop.Services;

/// <summary>
/// Transforme les états SMTC en écoutes enregistrées dans SQLite, avec les mêmes règles que le site Twichify :
/// - Temps écouté = temps passé réellement en lecture (pauses et déplacements dans le morceau exclus).
/// - Skip = écoute de moins de 15 s (StatsDatabase.MinListenMs).
/// - Répétition : le retour au début d'un même morceau termine l'écoute et en démarre une nouvelle.
/// </summary>
public sealed class ListeningTracker
{
    private const long MinRecordedMs = 1_000;
    private const long MaxTickMs = 2_000;
    private const long RepeatWindowMs = 4_000;

    private static readonly TimeSpan PurgeInterval = TimeSpan.FromHours(6);

    private readonly StatsDatabase _database;

    private ActiveListen? _active;
    private long _lastTickTimestamp;
    private DateTime _lastPurgeUtc = DateTime.MinValue;

    public ListeningTracker(StatsDatabase database)
    {
        _database = database;
        MaybePurge();
    }

    /// <summary>À appeler à chaque PlayerState (thread UI).</summary>
    public void OnState(PlayerState state, bool sourceAllowed)
    {
        var timestamp = Stopwatch.GetTimestamp();

        if (_active is not null && _active.WasPlaying && _lastTickTimestamp != 0)
        {
            var delta = (long)Stopwatch
                .GetElapsedTime(_lastTickTimestamp, timestamp)
                .TotalMilliseconds;

            _active.ListenedMs += Math.Clamp(delta, 0, MaxTickMs);
        }

        _lastTickTimestamp = timestamp;

        if (!sourceAllowed)
        {
            if (_active is not null && _active.TrackKey == state.TrackKey)
                _active = null;
            else
                Finish(flushSynchronously: false);

            return;
        }

        if (!state.HasTrack)
        {
            Finish(flushSynchronously: false);
            return;
        }

        if (_active is not null &&
            (_active.TrackKey != state.TrackKey || IsRepeat(_active, state)))
        {
            Finish(flushSynchronously: false);
        }

        _active ??= new ActiveListen(state);
        _active.Update(state);

        MaybePurge();
    }

    /// <summary>À appeler à la fermeture de l'application.</summary>
    public void Flush()
    {
        Finish(flushSynchronously: true);
    }

    private static bool IsRepeat(ActiveListen active, PlayerState state)
    {
        return active.DurationMs > 0
            && active.LastPositionMs >= active.DurationMs - RepeatWindowMs
            && state.PositionMs < RepeatWindowMs
            && state.IsPlaying;
    }

    private void Finish(bool flushSynchronously)
    {
        var active = _active;
        _active = null;

        if (active is null || active.ListenedMs < MinRecordedMs)
            return;

        var endedMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var cover = active.CoverDataUrl;

        if (flushSynchronously)
        {
            Save(active, endedMs, cover);
            return;
        }

        _ = Task.Run(() => Save(active, endedMs, cover));
    }

    private void Save(ActiveListen active, long endedMs, string? cover)
    {
        try
        {
            var record = new ListenRecord(
                active.TrackKey,
                active.Title,
                active.Artist,
                active.Album,
                active.DurationMs,
                active.StartedMs,
                endedMs,
                active.ListenedMs,
                active.ListenedMs < StatsDatabase.MinListenMs,
                CoverThumbnailer.TryCreate(cover));

            _database.RecordListen(record);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Enregistrement de l'écoute impossible : " + ex.Message);
        }
    }

    private void MaybePurge()
    {
        if (DateTime.UtcNow - _lastPurgeUtc < PurgeInterval)
            return;

        _lastPurgeUtc = DateTime.UtcNow;

        _ = Task.Run(() =>
        {
            try
            {
                var deleted = _database.PurgeOldData();
                Debug.WriteLine($"Purge des statistiques : {deleted} écoute(s) supprimée(s).");
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Purge impossible : " + ex.Message);
            }
        });
    }

    private sealed class ActiveListen
    {
        public string TrackKey { get; }
        public string Title { get; }
        public string Artist { get; }
        public string Album { get; }
        public long StartedMs { get; }

        public long DurationMs { get; private set; }
        public long LastPositionMs { get; private set; }
        public bool WasPlaying { get; private set; }
        public string? CoverDataUrl { get; private set; }
        public long ListenedMs { get; set; }

        public ActiveListen(PlayerState state)
        {
            TrackKey = state.TrackKey;
            Title = state.Title;
            Artist = state.Artist;
            Album = state.Album;
            StartedMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }

        public void Update(PlayerState state)
        {
            if (state.DurationMs > 0)
                DurationMs = state.DurationMs;

            if (CoverDataUrl is null && state.CoverDataUrl is not null)
                CoverDataUrl = state.CoverDataUrl;

            LastPositionMs = state.PositionMs;
            WasPlaying = state.IsPlaying;
        }
    }
}
