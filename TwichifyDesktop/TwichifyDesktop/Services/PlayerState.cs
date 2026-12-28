namespace TwichifyDesktop.Services;

/// <summary>
/// Instantané de l'état du lecteur Windows (SMTC) à un instant donné.
/// PositionMs est déjà extrapolée localement entre deux lectures SMTC.
/// </summary>
public sealed record PlayerState(
    bool Connected,
    string TrackKey,
    string Title,
    string Artist,
    string Album,
    string? CoverDataUrl,
    bool IsPlaying,
    long PositionMs,
    long DurationMs,
    double PlaybackRate)
{
    public static PlayerState Empty { get; } =
        new(false, "", "", "", "", null, false, 0, 0, 1.0);

    public bool HasTrack =>
        Connected && !string.IsNullOrWhiteSpace(Title);

    public string SourceAppId
    {
        get
        {
            var separator = TrackKey.IndexOf('|');
            return separator < 0 ? TrackKey : TrackKey[..separator];
        }
    }
}
