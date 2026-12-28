using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;

namespace TwichifyDesktop.Data;

/// <summary>Une écoute terminée (un morceau, du début à la fin de sa lecture).</summary>
public sealed record ListenRecord(
    string TrackKey,
    string Title,
    string Artist,
    string Album,
    long DurationMs,
    long StartedMs,
    long EndedMs,
    long ListenedMs,
    bool Skipped,
    string? CoverDataUrl);

/// <summary>
/// Base SQLite locale des statistiques d'écoute (%LocalAppData%\Twichify Desktop\stats.db).
/// Les dates sont stockées en millisecondes Unix (UTC). Les règles de calcul sont celles du site Twichify :
/// une écoute de moins de 15 s est un « skip », une session est coupée après 30 min sans musique.
/// </summary>
public sealed class StatsDatabase
{
    public const int RetentionDays = 180;

    /// <summary>En dessous de ce temps écouté, l'écoute est un skip (même seuil que le site).</summary>
    public const long MinListenMs = 15_000;

    /// <summary>Écart maximal entre deux écoutes pour rester dans la même session (même règle que le site).</summary>
    public static readonly TimeSpan SessionGap = TimeSpan.FromMinutes(30);

    private const long DayMs = 86_400_000;
    private const int SessionRowsCap = 30_000;

    private readonly string _connectionString;
    private readonly object _lock = new();

    public string DatabasePath { get; }

    public StatsDatabase(string? path = null)
    {
        DatabasePath = path ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Twichify Desktop",
            "stats.db"
        );

        Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();

        try
        {
            Initialize();
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 11 or 26)
        {
            // 11 = SQLITE_CORRUPT, 26 = SQLITE_NOTADB : on conserve l'ancien fichier et on repart d'une base saine.
            QuarantineCorruptedFiles();
            Initialize();
        }
    }

    private void QuarantineCorruptedFiles()
    {
        SqliteConnection.ClearAllPools();

        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");

        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var source = DatabasePath + suffix;

            if (!File.Exists(source))
                continue;

            var target = $"{DatabasePath}.corrupt-{stamp}{suffix}";

            try
            {
                File.Move(source, target);
            }
            catch
            {
                // Dernier recours : le fichier est verrouillé, on tente de le supprimer.
                File.Delete(source);
            }
        }
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private void Initialize()
    {
        lock (_lock)
        {
            using var connection = Open();

            Execute(connection, null, "PRAGMA journal_mode=WAL;");

            Execute(connection, null, """
                CREATE TABLE IF NOT EXISTS sessions (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    started_ms INTEGER NOT NULL,
                    ended_ms INTEGER NOT NULL,
                    listened_ms INTEGER NOT NULL DEFAULT 0,
                    track_count INTEGER NOT NULL DEFAULT 0,
                    skip_count INTEGER NOT NULL DEFAULT 0
                );
                """);

            Execute(connection, null, """
                CREATE TABLE IF NOT EXISTS listens (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    session_id INTEGER NOT NULL,
                    track_key TEXT NOT NULL,
                    title TEXT NOT NULL,
                    artist TEXT NOT NULL,
                    album TEXT NOT NULL,
                    duration_ms INTEGER NOT NULL DEFAULT 0,
                    started_ms INTEGER NOT NULL,
                    ended_ms INTEGER NOT NULL,
                    listened_ms INTEGER NOT NULL,
                    skipped INTEGER NOT NULL DEFAULT 0
                );
                """);

            // Miniatures des pochettes (une par morceau), pour les classements et l'historique.
            Execute(connection, null, """
                CREATE TABLE IF NOT EXISTS covers (
                    track_key TEXT PRIMARY KEY,
                    data_url TEXT NOT NULL,
                    updated_ms INTEGER NOT NULL
                );
                """);

            // Suivi de l'envoi vers Twichify (colonne ajoutée aux bases existantes : tout l'historique sera envoyé).
            if (Query(connection, "SELECT COUNT(*) FROM pragma_table_info('listens') WHERE name = 'synced';",
                    r => r.GetInt32(0)).First() == 0)
            {
                Execute(connection, null, "ALTER TABLE listens ADD COLUMN synced INTEGER NOT NULL DEFAULT 0;");
            }

            Execute(connection, null, "CREATE INDEX IF NOT EXISTS idx_listens_started ON listens(started_ms);");
            Execute(connection, null, "CREATE INDEX IF NOT EXISTS idx_listens_artist ON listens(artist);");
            Execute(connection, null, "CREATE INDEX IF NOT EXISTS idx_listens_session ON listens(session_id);");
            Execute(connection, null, "CREATE INDEX IF NOT EXISTS idx_sessions_ended ON sessions(ended_ms);");
        }
    }

    // ==========================================
    // ENREGISTREMENT
    // ==========================================

    public void RecordListen(ListenRecord listen)
    {
        lock (_lock)
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();

            long sessionId;

            using (var find = connection.CreateCommand())
            {
                find.Transaction = transaction;
                find.CommandText =
                    "SELECT id, ended_ms FROM sessions ORDER BY ended_ms DESC LIMIT 1;";

                using var reader = find.ExecuteReader();

                if (reader.Read() &&
                    listen.StartedMs - reader.GetInt64(1) <= (long)SessionGap.TotalMilliseconds)
                {
                    sessionId = reader.GetInt64(0);
                }
                else
                {
                    sessionId = 0;
                }
            }

            if (sessionId == 0)
            {
                Execute(connection, transaction, """
                    INSERT INTO sessions (started_ms, ended_ms)
                    VALUES ($started, $ended);
                    """,
                    ("$started", listen.StartedMs),
                    ("$ended", listen.EndedMs));

                using var idCommand = connection.CreateCommand();
                idCommand.Transaction = transaction;
                idCommand.CommandText = "SELECT last_insert_rowid();";
                sessionId = Convert.ToInt64(idCommand.ExecuteScalar());
            }

            Execute(connection, transaction, """
                INSERT INTO listens
                    (session_id, track_key, title, artist, album, duration_ms,
                     started_ms, ended_ms, listened_ms, skipped)
                VALUES
                    ($session, $key, $title, $artist, $album, $duration,
                     $started, $ended, $listened, $skipped);
                """,
                ("$session", sessionId),
                ("$key", listen.TrackKey),
                ("$title", listen.Title),
                ("$artist", listen.Artist),
                ("$album", listen.Album),
                ("$duration", listen.DurationMs),
                ("$started", listen.StartedMs),
                ("$ended", listen.EndedMs),
                ("$listened", listen.ListenedMs),
                ("$skipped", listen.Skipped ? 1 : 0));

            Execute(connection, transaction, """
                UPDATE sessions
                SET ended_ms = MAX(ended_ms, $ended),
                    listened_ms = listened_ms + $listened,
                    track_count = track_count + 1,
                    skip_count = skip_count + $skipped
                WHERE id = $session;
                """,
                ("$ended", listen.EndedMs),
                ("$listened", listen.ListenedMs),
                ("$skipped", listen.Skipped ? 1 : 0),
                ("$session", sessionId));

            if (!string.IsNullOrEmpty(listen.CoverDataUrl))
            {
                Execute(connection, transaction, """
                    INSERT INTO covers (track_key, data_url, updated_ms)
                    VALUES ($key, $data, $updated)
                    ON CONFLICT(track_key) DO UPDATE
                    SET data_url = excluded.data_url, updated_ms = excluded.updated_ms;
                    """,
                    ("$key", listen.TrackKey),
                    ("$data", listen.CoverDataUrl),
                    ("$updated", listen.EndedMs));
            }

            transaction.Commit();
        }
    }

    // ==========================================
    // ENVOI VERS TWICHIFY
    // ==========================================

    /// <summary>Écoutes pas encore envoyées et terminées avant la date donnée, les plus anciennes d'abord.</summary>
    public IReadOnlyList<(long Id, ListenRecord Listen)> GetUnsynced(long endedBeforeMs, int limit)
    {
        lock (_lock)
        {
            using var connection = Open();

            return Query(connection, """
                SELECT l.id, l.track_key, l.title, l.artist, l.album, l.duration_ms,
                       l.started_ms, l.ended_ms, l.listened_ms, l.skipped, c.data_url
                FROM listens l
                LEFT JOIN covers c ON c.track_key = l.track_key
                WHERE l.synced = 0 AND l.ended_ms < $before
                ORDER BY l.id
                LIMIT $limit;
                """,
                r => (r.GetInt64(0), new ListenRecord(
                    r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
                    r.GetInt64(5), r.GetInt64(6), r.GetInt64(7), r.GetInt64(8),
                    r.GetInt32(9) != 0, r.IsDBNull(10) ? null : r.GetString(10))),
                ("$before", endedBeforeMs), ("$limit", limit));
        }
    }

    public void MarkSynced(IEnumerable<long> ids)
    {
        lock (_lock)
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();

            foreach (var id in ids)
                Execute(connection, transaction, "UPDATE listens SET synced = 1 WHERE id = $id;", ("$id", id));

            transaction.Commit();
        }
    }

    // ==========================================
    // PURGE (180 jours) ET RÉINITIALISATION
    // ==========================================

    /// <summary>Supprime les écoutes, sessions et pochettes devenues inutiles au-delà de 180 jours.</summary>
    public int PurgeOldData()
    {
        var cutoff = DateTimeOffset.UtcNow
            .AddDays(-RetentionDays)
            .ToUnixTimeMilliseconds();

        lock (_lock)
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();

            var deleted = Execute(connection, transaction,
                "DELETE FROM listens WHERE ended_ms < $cutoff;",
                ("$cutoff", cutoff));

            Execute(connection, transaction,
                "DELETE FROM sessions WHERE ended_ms < $cutoff;",
                ("$cutoff", cutoff));

            Execute(connection, transaction, """
                DELETE FROM sessions
                WHERE id NOT IN (SELECT DISTINCT session_id FROM listens);
                """);

            Execute(connection, transaction, """
                DELETE FROM covers
                WHERE track_key NOT IN (SELECT DISTINCT track_key FROM listens);
                """);

            transaction.Commit();

            return deleted;
        }
    }

    /// <summary>Efface tout l'historique et les statistiques locales (bouton « Réinitialiser »).</summary>
    public void ResetAll()
    {
        lock (_lock)
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();

            Execute(connection, transaction, "DELETE FROM listens;");
            Execute(connection, transaction, "DELETE FROM sessions;");
            Execute(connection, transaction, "DELETE FROM covers;");

            transaction.Commit();
        }
    }

    // ==========================================
    // RAPPORT (mêmes calculs que /api/user/listening-history)
    // ==========================================

    /// <param name="period">"7d", "30d", "90d" ou "all".</param>
    /// <param name="limit">Nombre d'écoutes récentes (1 à 100).</param>
    public StatsReport GetReport(string period, int limit)
    {
        long? periodMs = period switch
        {
            "7d" => 7 * DayMs,
            "30d" => 30 * DayMs,
            "90d" => 90 * DayMs,
            _ => null
        };

        period = periodMs is null ? "all" : period;
        limit = Math.Clamp(limit, 1, 100);

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var since = periodMs is { } p ? now - p : 0L;
        var previousSince = periodMs is { } pp ? since - pp : 0L;

        var timeSql = "started_ms / 1000, 'unixepoch', 'localtime'";

        lock (_lock)
        {
            using var connection = Open();

            var param = ("$since", (object)since);
            var minListen = ("$min", (object)MinListenMs);

            // ----- Totaux de la période -----
            var totalsRow = Query(connection, """
                SELECT COALESCE(SUM(listened_ms), 0),
                       COUNT(*),
                       COUNT(DISTINCT title || char(31) || artist),
                       COUNT(DISTINCT artist)
                FROM listens
                WHERE started_ms >= $since AND listened_ms >= $min;
                """,
                r => (Ms: r.GetInt64(0), Plays: r.GetInt32(1), Tracks: r.GetInt32(2), Artists: r.GetInt32(3)),
                param, minListen).First();

            var skipped = Query(connection, """
                SELECT COUNT(*) FROM listens
                WHERE started_ms >= $since AND listened_ms < $min;
                """,
                r => r.GetInt32(0), param, minListen).First();

            var skipRate = totalsRow.Plays + skipped > 0
                ? (int)Math.Round(skipped * 100.0 / (totalsRow.Plays + skipped))
                : 0;

            var totals = new StatsTotals(
                totalsRow.Ms, totalsRow.Plays, totalsRow.Tracks, totalsRow.Artists, skipped, skipRate);

            // ----- Période précédente (comparaison) -----
            StatsPrevious? previous = null;

            if (periodMs is not null)
            {
                previous = Query(connection, """
                    SELECT COALESCE(SUM(listened_ms), 0), COUNT(*)
                    FROM listens
                    WHERE started_ms >= $prev AND started_ms < $since AND listened_ms >= $min;
                    """,
                    r => new StatsPrevious(r.GetInt64(0), r.GetInt32(1)),
                    ("$prev", previousSince), param, minListen).First();
            }

            // ----- Activité par jour (tout l'historique : sert aussi aux séries) -----
            var dailyAll = Query(connection, $"""
                SELECT strftime('%Y-%m-%d', {timeSql}) AS day, COUNT(*), SUM(listened_ms)
                FROM listens
                WHERE listened_ms >= $min
                GROUP BY day
                ORDER BY day;
                """,
                r => new DailyStat(r.GetString(0), r.GetInt32(1), r.GetInt64(2)),
                minListen);

            var todayKey = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var sinceKey = periodMs is null
                ? null
                : DateTimeOffset.FromUnixTimeMilliseconds(since).ToLocalTime()
                    .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            var daily = sinceKey is null
                ? dailyAll
                : dailyAll.Where(d => string.CompareOrdinal(d.Date, sinceKey) >= 0).ToList();

            var streak = ComputeStreaks(dailyAll.Select(d => d.Date).ToList(), todayKey);

            // ----- Habitudes : carte de chaleur (lundi = 0) -----
            var heatmap = Enumerable.Range(0, 7).Select(_ => new int[24]).ToArray();
            var hourTotals = new int[24];

            var heat = Query(connection, $"""
                SELECT CAST(strftime('%w', {timeSql}) AS INTEGER),
                       CAST(strftime('%H', {timeSql}) AS INTEGER),
                       COUNT(*)
                FROM listens
                WHERE started_ms >= $since AND listened_ms >= $min
                GROUP BY 1, 2;
                """,
                r => (Dow: r.GetInt32(0), Hour: r.GetInt32(1), Plays: r.GetInt32(2)),
                param, minListen);

            foreach (var cell in heat)
            {
                var day = (cell.Dow + 6) % 7; // strftime %w : 0 = dimanche
                heatmap[day][cell.Hour] += cell.Plays;
                hourTotals[cell.Hour] += cell.Plays;
            }

            var activityByHour = hourTotals.Select((plays, hour) => new HourStat(hour, plays)).ToList();

            // ----- Sessions (skips inclus : ils font partie de la séance) -----
            var sessionRows = Query(connection, $"""
                SELECT started_ms, listened_ms FROM listens
                WHERE started_ms >= $since
                ORDER BY started_ms ASC
                LIMIT {SessionRowsCap};
                """,
                r => (Start: r.GetInt64(0), Ms: r.GetInt64(1)),
                param);

            var sessions = ComputeSessions(sessionRows, sessionRows.Count >= SessionRowsCap);

            // ----- Premier suivi -----
            long? firstMs = null;

            using (var firstCommand = connection.CreateCommand())
            {
                firstCommand.CommandText = "SELECT MIN(started_ms) FROM listens;";
                var value = firstCommand.ExecuteScalar();

                if (value is not null && value is not DBNull)
                    firstMs = Convert.ToInt64(value);
            }

            // ----- Classements -----
            var topTracks = Query(connection, """
                SELECT title, artist, COUNT(*) AS plays, SUM(listened_ms) AS ms,
                       MAX(started_ms) AS last, track_key
                FROM listens
                WHERE started_ms >= $since AND listened_ms >= $min
                GROUP BY title, artist
                ORDER BY plays DESC, ms DESC
                LIMIT 10;
                """,
                r => new TrackStat(
                    r.GetString(0), r.GetString(1), r.GetString(5),
                    r.GetInt32(2), r.GetInt64(3), FromMs(r.GetInt64(4))),
                param, minListen);

            var topArtists = Query(connection, """
                SELECT artist, COUNT(*) AS plays, SUM(listened_ms) AS ms,
                       COUNT(DISTINCT title), MAX(started_ms), track_key
                FROM listens
                WHERE started_ms >= $since AND listened_ms >= $min AND artist <> ''
                GROUP BY artist
                ORDER BY plays DESC, ms DESC
                LIMIT 10;
                """,
                r => new ArtistStat(
                    r.GetString(0), r.GetString(5),
                    r.GetInt32(1), r.GetInt64(2), r.GetInt32(3)),
                param, minListen);

            var recent = Query(connection, """
                SELECT title, artist, track_key, started_ms, listened_ms
                FROM listens
                WHERE started_ms >= $since
                ORDER BY started_ms DESC
                LIMIT $limit;
                """,
                r => new RecentListen(
                    r.GetString(0), r.GetString(1), r.GetString(2),
                    FromMs(r.GetInt64(3)), r.GetInt64(4)),
                param, ("$limit", limit));

            // ----- Découvertes : artistes de la période jamais écoutés avant -----
            StatsDiscoveries? discoveries = null;

            if (periodMs is not null && firstMs is { } first && first < since)
            {
                var periodArtists = Query(connection, """
                    SELECT artist, COUNT(*) AS plays, MAX(started_ms), track_key
                    FROM listens
                    WHERE started_ms >= $since AND listened_ms >= $min AND artist <> ''
                    GROUP BY artist
                    ORDER BY plays DESC;
                    """,
                    r => (Artist: r.GetString(0), Plays: r.GetInt32(1), Key: r.GetString(3)),
                    param, minListen);

                if (periodArtists.Count > 0)
                {
                    var knownBefore = Query(connection, """
                        SELECT DISTINCT artist FROM listens
                        WHERE started_ms < $since AND listened_ms >= $min;
                        """,
                        r => r.GetString(0), param, minListen).ToHashSet();

                    var fresh = periodArtists.Where(a => !knownBefore.Contains(a.Artist)).ToList();

                    discoveries = new StatsDiscoveries(
                        fresh.Count,
                        fresh.Take(5).Select(a => new DiscoveryArtist(a.Artist, a.Plays, a.Key)).ToList());
                }
            }

            // ----- Bandeau : totaux sur tout l'historique + dernier morceau -----
            var all = Query(connection, """
                SELECT COALESCE(SUM(listened_ms), 0),
                       COALESCE(SUM(CASE WHEN listened_ms >= $min THEN 1 ELSE 0 END), 0)
                FROM listens;
                """,
                r => (Ms: r.GetInt64(0), Plays: r.GetInt32(1)),
                minListen).First();

            var last = Query(connection, """
                SELECT title, artist, track_key, started_ms
                FROM listens
                ORDER BY started_ms DESC
                LIMIT 1;
                """,
                r => new LastTrack(r.GetString(0), r.GetString(1), r.GetString(2), FromMs(r.GetInt64(3))))
                .FirstOrDefault();

            // ----- Pochettes (dédupliquées) -----
            var keys = topTracks.Select(t => t.CoverKey)
                .Concat(topArtists.Select(a => a.CoverKey))
                .Concat(recent.Select(r => r.CoverKey))
                .Concat(discoveries?.Top.Select(d => d.CoverKey) ?? [])
                .Append(last?.CoverKey);

            var covers = LoadCovers(connection, keys);

            return new StatsReport(
                period,
                firstMs is { } f ? FromMs(f) : null,
                new StatsHeader(all.Ms, all.Plays, last),
                totals,
                previous,
                daily,
                streak,
                heatmap,
                activityByHour,
                sessions,
                discoveries,
                recent,
                topTracks,
                topArtists,
                covers);
        }
    }

    private static DateTimeOffset FromMs(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms);

    private static string ShiftDay(string day, int delta) =>
        DateOnly.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture)
            .AddDays(delta)
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // Série en cours : elle ne casse pas tant qu'on n'a pas laissé passer un jour entier (aujourd'hui peut ne pas être fini).
    private static StatsStreak ComputeStreaks(IReadOnlyList<string> days, string today)
    {
        var set = new HashSet<string>(days);

        var longest = 0;
        var run = 0;
        string? previous = null;

        foreach (var day in days)
        {
            run = previous is not null && ShiftDay(previous, 1) == day ? run + 1 : 1;
            longest = Math.Max(longest, run);
            previous = day;
        }

        var cursor = set.Contains(today) ? today : ShiftDay(today, -1);
        var current = 0;

        while (set.Contains(cursor))
        {
            current++;
            cursor = ShiftDay(cursor, -1);
        }

        return new StatsStreak(current, longest);
    }

    // Regroupe les écoutes en sessions (blocs de musique séparés par plus de 30 min de silence).
    private static StatsSessions ComputeSessions(IReadOnlyList<(long Start, long Ms)> rows, bool capped)
    {
        var gap = (long)SessionGap.TotalMilliseconds;

        var count = 0;
        long totalMs = 0;
        SessionLongest? longest = null;

        long? sessionStart = null;
        long sessionMs = 0;
        long lastEnd = 0;

        void Close()
        {
            if (sessionStart is null)
                return;

            count++;
            totalMs += sessionMs;

            if (longest is null || sessionMs > longest.Ms)
                longest = new SessionLongest(sessionMs, FromMs(sessionStart.Value));
        }

        foreach (var (start, ms) in rows)
        {
            if (sessionStart is not null && start - lastEnd > gap)
            {
                Close();
                sessionStart = null;
                sessionMs = 0;
            }

            sessionStart ??= start;
            sessionMs += ms;
            lastEnd = Math.Max(lastEnd, start + ms);
        }

        Close();

        return new StatsSessions(count, count > 0 ? (long)Math.Round(totalMs / (double)count) : 0, longest, capped);
    }

    private static Dictionary<string, string> LoadCovers(SqliteConnection connection, IEnumerable<string?> keys)
    {
        var list = keys
            .Where(k => !string.IsNullOrEmpty(k))
            .Select(k => k!)
            .Distinct()
            .ToList();

        var covers = new Dictionary<string, string>();

        if (list.Count == 0)
            return covers;

        using var command = connection.CreateCommand();
        var names = new List<string>();

        for (var i = 0; i < list.Count; i++)
        {
            var name = "$k" + i;
            names.Add(name);
            command.Parameters.AddWithValue(name, list[i]);
        }

        command.CommandText =
            $"SELECT track_key, data_url FROM covers WHERE track_key IN ({string.Join(",", names)});";

        using var reader = command.ExecuteReader();

        while (reader.Read())
            covers[reader.GetString(0)] = reader.GetString(1);

        return covers;
    }

    // ==========================================
    // OUTILS
    // ==========================================

    private static List<T> Query<T>(
        SqliteConnection connection,
        string sql,
        Func<SqliteDataReader, T> map,
        params (string Name, object Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;

        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);

        var rows = new List<T>();

        using var reader = command.ExecuteReader();

        while (reader.Read())
            rows.Add(map(reader));

        return rows;
    }

    private static int Execute(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;

        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);

        return command.ExecuteNonQuery();
    }
}
