using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace TwichifyDesktop.Services;

/// <summary>Préférences Windows de l'application, enregistrées sur ce PC uniquement.</summary>
public sealed class AppSettings
{
    private static readonly string FilePath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Twichify Desktop", "app-settings.json");

    /// <summary>La croix range la fenêtre dans la zone de notification au lieu de quitter.</summary>
    public bool CloseToTray { get; set; } = true;

    /// <summary>Lancée avec Windows, l'application démarre sans ouvrir sa fenêtre.</summary>
    public bool StartHidden { get; set; } = true;

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Debug.WriteLine("Préférences illisibles : " + ex.Message);
        }

        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine("Préférences non enregistrées : " + ex.Message);
        }
    }
}
