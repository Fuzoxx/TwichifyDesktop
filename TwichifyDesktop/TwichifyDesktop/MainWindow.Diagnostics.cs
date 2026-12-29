using System.Diagnostics;
using System.IO;
using System.Windows;
using TwichifyDesktop.Services;

namespace TwichifyDesktop;

/// <summary>Carte « Diagnostic » des Paramètres.</summary>
public partial class MainWindow
{
    private PlayerState? _lastState;
    private DateTime? _lastSendOk;
    private DateTime? _lastSendFailed;
    private string? _lastSendError;

    private void RecordSend(string? error)
    {
        if (error is null)
        {
            _lastSendOk = DateTime.Now;
            return;
        }

        _lastSendFailed = DateTime.Now;
        _lastSendError = error;
        AppLog.Write("Envoi de la musique : " + error);
    }

    private (string Label, string Value)[] Diagnostics()
    {
        var source = _lastState is { HasTrack: true } ? _lastState.TrackKey.Split('|')[0] : "Aucune";

        return new[]
        {
            ("Version", typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "inconnue"),
            ("Compte", _auth.Snapshot.Status == "signedIn" ? "Connecté" : "Non connecté"),
            ("Source détectée", source),
            ("Dernier envoi réussi", _lastSendOk?.ToString("HH:mm:ss") ?? "Aucun depuis le lancement"),
            ("Dernier échec", _lastSendFailed is { } at ? $"{at:HH:mm:ss} : {_lastSendError}" : "Aucun")
        };
    }

    private void PostDiagnostics() => _bridge.Post("app.diagnostics",
        new { rows = Diagnostics().Select(row => new { label = row.Label, value = row.Value }) });

    private void CopyDiagnostics()
    {
        try
        {
            Clipboard.SetText(string.Join(Environment.NewLine, Diagnostics().Select(row => $"{row.Label} : {row.Value}")));
        }
        catch (System.Runtime.InteropServices.ExternalException ex)
        {
            AppLog.Write("Copie du diagnostic impossible : " + ex.Message);
        }
    }

    private static void OpenLog()
    {
        if (!File.Exists(AppLog.FilePath))
            AppLog.Write("Journal ouvert : aucune erreur enregistrée.");

        Process.Start("explorer.exe", $"/select,\"{AppLog.FilePath}\"");
    }
}
