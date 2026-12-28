using System.IO;
using System.Windows.Media.Imaging;

namespace TwichifyDesktop.Services;

/// <summary>
/// Réduit une pochette (data URL fournie par SMTC) en miniature JPEG de 160 px pour la base de statistiques.
/// Peut s'exécuter hors du thread UI : l'image est figée avant tout partage.
/// </summary>
public static class CoverThumbnailer
{
    public static string? TryCreate(string? dataUrl, int size = 160)
    {
        if (string.IsNullOrEmpty(dataUrl))
            return null;

        try
        {
            var comma = dataUrl.IndexOf(',');

            if (comma < 0)
                return null;

            var bytes = Convert.FromBase64String(dataUrl[(comma + 1)..]);

            using var input = new MemoryStream(bytes);

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = size;
            bitmap.StreamSource = input;
            bitmap.EndInit();
            bitmap.Freeze();

            var encoder = new JpegBitmapEncoder { QualityLevel = 82 };
            encoder.Frames.Add(BitmapFrame.Create(bitmap));

            using var output = new MemoryStream();
            encoder.Save(output);

            return "data:image/jpeg;base64," + Convert.ToBase64String(output.ToArray());
        }
        catch
        {
            // Pochette illisible : la page affichera l'icône par défaut.
            return null;
        }
    }
}
