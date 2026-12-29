using System.IO;

namespace TwichifyDesktop.Services;

/// <summary>
/// Journal des erreurs, sur ce PC uniquement. Il ne contient ni jeton ni titre de morceau.
/// Limité à 500 Ko, avec une archive.
/// </summary>
public static class AppLog
{
    private const long MaxBytes = 500_000;

    public static readonly string FilePath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Twichify Desktop", "app.log");

    private static readonly object Gate = new();
    private static string _last = "";
    private static DateTime _lastAt;

    public static void Write(string message)
    {
        lock (Gate)
        {
            // Une même erreur répétée (hors ligne par exemple) n'est notée qu'une fois toutes les 10 minutes.
            if (message == _last && DateTime.UtcNow - _lastAt < TimeSpan.FromMinutes(10))
                return;

            _last = message;
            _lastAt = DateTime.UtcNow;

            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);

                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxBytes)
                    File.Move(FilePath, FilePath + ".old", overwrite: true);

                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Le journal ne doit jamais faire échouer l'application.
            }
        }
    }
}
