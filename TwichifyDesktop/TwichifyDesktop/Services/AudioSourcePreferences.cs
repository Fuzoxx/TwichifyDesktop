using System.IO;
using System.Text.Json;

namespace TwichifyDesktop.Services;

public sealed class AudioSourcePreferences
{
    private const string AnySpotifySource = "*spotify*";
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Twichify Desktop",
        "audio-sources.json");

    private HashSet<string> _allowedSources = new(StringComparer.OrdinalIgnoreCase) { AnySpotifySource };

    public string? LoadError { get; private set; }
    public IEnumerable<string> ConfiguredSources =>
        _allowedSources.Where(sourceAppId => sourceAppId != AnySpotifySource);

    public AudioSourcePreferences()
    {
        if (!File.Exists(SettingsPath))
            return;

        try
        {
            var stored = JsonSerializer.Deserialize<string[]>(File.ReadAllText(SettingsPath));
            if (stored is null || stored.Any(source =>
                string.IsNullOrWhiteSpace(source) ||
                source.Length > 512 ||
                source.Any(char.IsControl)))
                throw new JsonException("La liste des sources est invalide.");

            _allowedSources = new HashSet<string>(stored, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            LoadError = "Impossible de charger les filtres audio locaux : " + ex.Message;
            _allowedSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { AnySpotifySource };
        }
    }

    public bool IsAllowed(string sourceAppId) =>
        _allowedSources.Contains(sourceAppId) ||
        (_allowedSources.Contains(AnySpotifySource) && IsSpotify(sourceAppId));

    public void SetAllowed(string sourceAppId, bool allowed)
    {
        if (string.IsNullOrWhiteSpace(sourceAppId) || sourceAppId.Length > 512 || sourceAppId.Any(char.IsControl))
            throw new ArgumentException("Identifiant de source audio invalide.", nameof(sourceAppId));

        var next = new HashSet<string>(_allowedSources, StringComparer.OrdinalIgnoreCase);
        if (IsSpotify(sourceAppId))
        {
            if (allowed)
            {
                next.Add(AnySpotifySource);
                next.Add(sourceAppId);
            }
            else
            {
                next.Remove(AnySpotifySource);
                next.RemoveWhere(IsSpotify);
            }
        }
        else if (allowed)
        {
            next.Add(sourceAppId);
        }
        else
        {
            next.Remove(sourceAppId);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(next.Order(StringComparer.OrdinalIgnoreCase)));
        _allowedSources = next;
        LoadError = null;
    }

    public static string DisplayName(string sourceAppId)
    {
        if (IsSpotify(sourceAppId)) return "Spotify";
        if (ContainsAny(sourceAppId, "msedge", "microsoftedge")) return "Microsoft Edge";
        if (sourceAppId.Contains("chrome", StringComparison.OrdinalIgnoreCase)) return "Google Chrome";
        if (sourceAppId.Contains("firefox", StringComparison.OrdinalIgnoreCase)) return "Firefox";
        if (sourceAppId.Contains("brave", StringComparison.OrdinalIgnoreCase)) return "Brave";
        if (sourceAppId.Contains("opera", StringComparison.OrdinalIgnoreCase)) return "Opera";
        return sourceAppId;
    }

    private static bool IsSpotify(string sourceAppId) =>
        sourceAppId.Contains("spotify", StringComparison.OrdinalIgnoreCase);

    private static bool ContainsAny(string value, params string[] candidates) =>
        candidates.Any(candidate => value.Contains(candidate, StringComparison.OrdinalIgnoreCase));
}
