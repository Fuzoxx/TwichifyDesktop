namespace TwichifyDesktop.Data;

// Rapport de statistiques : même structure que l'API /api/user/listening-history du site Twichify,
// pour que Desktop affiche exactement les mêmes indicateurs. Les pochettes sont dédupliquées dans `Covers`
// (clé = clé du morceau) et référencées par `CoverKey`.

public sealed record StatsTotals(
    long MsPlayed,
    int Plays,
    int DistinctTracks,
    int DistinctArtists,
    int Skipped,
    int SkipRate);

public sealed record StatsPrevious(long MsPlayed, int Plays);

public sealed record DailyStat(string Date, int Plays, long MsPlayed);

public sealed record StatsStreak(int Current, int Longest);

public sealed record HourStat(int Hour, int Plays);

public sealed record SessionLongest(long Ms, DateTimeOffset StartedAt);

public sealed record StatsSessions(int Count, long AvgMs, SessionLongest? Longest, bool Capped);

public sealed record DiscoveryArtist(string Artist, int Plays, string? CoverKey);

public sealed record StatsDiscoveries(int Count, IReadOnlyList<DiscoveryArtist> Top);

public sealed record RecentListen(
    string Title,
    string Artist,
    string? CoverKey,
    DateTimeOffset PlayedAt,
    long MsPlayed);

public sealed record TrackStat(
    string Title,
    string Artist,
    string? CoverKey,
    int Plays,
    long MsPlayed,
    DateTimeOffset LastPlayedAt);

public sealed record ArtistStat(
    string Artist,
    string? CoverKey,
    int Plays,
    long MsPlayed,
    int DistinctTracks);

public sealed record LastTrack(
    string Title,
    string Artist,
    string? CoverKey,
    DateTimeOffset PlayedAt);

/// <summary>Totaux sur tout l'historique conservé (bandeau en haut de la page).</summary>
public sealed record StatsHeader(long TotalMsListened, int TotalTracksPlayed, LastTrack? LastTrack);

public sealed record StatsReport(
    string Period,
    DateTimeOffset? TrackingSince,
    StatsHeader Header,
    StatsTotals Totals,
    StatsPrevious? Previous,
    IReadOnlyList<DailyStat> Daily,
    StatsStreak Streak,
    int[][] Heatmap,
    IReadOnlyList<HourStat> ActivityByHour,
    StatsSessions Sessions,
    StatsDiscoveries? Discoveries,
    IReadOnlyList<RecentListen> Recent,
    IReadOnlyList<TrackStat> TopTracks,
    IReadOnlyList<ArtistStat> TopArtists,
    IReadOnlyDictionary<string, string> Covers);
