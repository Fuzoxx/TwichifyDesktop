using System.Diagnostics;
using System.Text.Json;
using System.Windows.Threading;
using TwichifyDesktop.Data;

namespace TwichifyDesktop.Services;

/// <summary>
/// Envoie l'historique local (avec les pochettes) vers les statistiques Twichify : au démarrage pour
/// rattraper l'existant, puis toutes les minutes. Une écoute n'est marquée envoyée qu'après accord du site.
/// </summary>
public sealed class ListenUploader
{
    private const int BatchSize = 20;
    private const int MaxBatchesPerRun = 10;

    // Laisse au widget le temps de finir d'enregistrer l'écoute, pour que le site évite un doublon.
    private const long SettleMs = 60_000;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly AuthService _auth;
    private readonly StatsDatabase _database;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(1) };
    private bool _busy;

    public ListenUploader(AuthService auth, StatsDatabase database)
    {
        _auth = auth;
        _database = database;
        _timer.Tick += async (_, _) => await RunAsync();
    }

    public void Start()
    {
        _timer.Start();
        _ = RunAsync();
    }

    public void Stop() => _timer.Stop();

    private async Task RunAsync()
    {
        if (_busy || _auth.Snapshot.Status != "signedIn")
            return;

        _busy = true;

        try
        {
            for (var i = 0; i < MaxBatchesPerRun; i++)
            {
                var before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - SettleMs;
                var batch = await Task.Run(() => _database.GetUnsynced(before, BatchSize));

                if (batch.Count == 0)
                    break;

                var json = JsonSerializer.Serialize(new
                {
                    listens = batch.Select(row => new
                    {
                        title = row.Listen.Title,
                        artist = row.Listen.Artist,
                        startedMs = row.Listen.StartedMs,
                        endedMs = row.Listen.EndedMs,
                        listenedMs = row.Listen.ListenedMs,
                        cover = row.Listen.CoverDataUrl
                    })
                }, JsonOptions);

                var (ok, error) = await _auth.PostJsonAsync("/api/desktop/listens", json);

                if (!ok)
                {
                    Debug.WriteLine("Envoi de l'historique impossible : " + error);
                    break;
                }

                await Task.Run(() => _database.MarkSynced(batch.Select(row => row.Id)));

                if (batch.Count < BatchSize)
                    break;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Envoi de l'historique impossible : " + ex.Message);
        }
        finally
        {
            _busy = false;
        }
    }
}
