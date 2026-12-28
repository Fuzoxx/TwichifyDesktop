using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TwichifyDesktop.Services;

public sealed record AuthUser(string? Name, string? Image);

/// <summary>
/// État de connexion envoyé à l'interface.
/// Status : "checking" | "signedOut" | "waiting" | "signedIn".
/// </summary>
public sealed record AuthSnapshot(
    string Status,
    AuthUser? User = null,
    string? UserCode = null,
    string? VerificationUrl = null,
    string? Error = null,
    bool Offline = false,
    string? DeviceName = null,
    DateTimeOffset? ExpiresAt = null);

/// <summary>
/// Connexion à Twichify par « code d'appareil » : aucune saisie de mot de passe dans l'application.
/// Desktop ouvre la page /desktop/authorize du site, l'utilisateur s'y connecte via Twitch et autorise l'ordinateur,
/// puis Desktop récupère un jeton d'appareil qu'il conserve chiffré (DPAPI, lié au compte Windows).
/// </summary>
public sealed class AuthService : IDisposable
{
    public static readonly string BaseUrl =
        (Environment.GetEnvironmentVariable("TWICHIFY_URL") ?? "https://twichify.vercel.app").TrimEnd('/');

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("TwichifyDesktop.auth.v1");

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly string TokenPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Twichify Desktop",
        "auth.bin");

    private readonly HttpClient _http;
    private readonly string _deviceName = Environment.MachineName;
    private readonly string _appVersion =
        typeof(AuthService).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";

    private CancellationTokenSource? _loginCts;
    private string? _token;

    public AuthSnapshot Snapshot { get; private set; } = new("checking");

    /// <summary>Levé après chaque changement d'état (sur le thread UI).</summary>
    public event Action<AuthSnapshot>? Changed;

    public AuthService()
    {
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"TwichifyDesktop/{_appVersion}");
    }

    // ==========================================
    // DÉMARRAGE : reprise d'une session existante
    // ==========================================

    public async Task InitializeAsync()
    {
        var stored = LoadStored();

        if (stored is null)
        {
            Set(new AuthSnapshot("signedOut"));
            return;
        }

        _token = stored.Token;
        var storedUser = new AuthUser(stored.Name, stored.Image);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, BaseUrl + "/api/desktop/me");
            request.Headers.Authorization = new("Bearer", _token);

            using var response = await _http.SendAsync(request);

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                // Jeton révoqué depuis le dashboard (ou compte supprimé) : retour à l'écran de connexion.
                ClearStored();
                Set(new AuthSnapshot("signedOut",
                    Error: "Cet ordinateur n'est plus autorisé. Connecte-toi à nouveau."));
                return;
            }

            if (response.IsSuccessStatusCode)
            {
                var me = await response.Content.ReadFromJsonAsync<MeResponse>(JsonOptions);
                var user = me?.User ?? storedUser;

                SaveStored(new StoredAuth(_token, user.Name, user.Image));
                Set(new AuthSnapshot("signedIn", user, DeviceName: _deviceName));
                return;
            }

            // Erreur serveur : on garde la session locale, elle sera revérifiée au prochain lancement.
            Set(new AuthSnapshot("signedIn", storedUser, Offline: true, DeviceName: _deviceName));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Hors ligne : l'application reste utilisable (les statistiques sont locales).
            Set(new AuthSnapshot("signedIn", storedUser, Offline: true, DeviceName: _deviceName));
        }
    }

    // ==========================================
    // CONNEXION
    // ==========================================

    public async Task StartLoginAsync()
    {
        if (Snapshot.Status == "waiting")
            return;

        CancelLoginInternal();

        var cts = new CancellationTokenSource();
        _loginCts = cts;

        try
        {
            StartResponse? start;

            using (var response = await _http.PostAsJsonAsync(
                BaseUrl + "/api/desktop/auth/start",
                new { deviceName = _deviceName, appVersion = _appVersion },
                JsonOptions,
                cts.Token))
            {
                if (!response.IsSuccessStatusCode)
                {
                    Set(new AuthSnapshot("signedOut",
                        Error: await ReadErrorAsync(response, "Impossible de démarrer la connexion.")));
                    return;
                }

                start = await response.Content.ReadFromJsonAsync<StartResponse>(JsonOptions, cts.Token);
            }

            if (start is null || !IsTrustedUrl(start.VerificationUrl))
            {
                Set(new AuthSnapshot("signedOut", Error: "Réponse inattendue du serveur Twichify."));
                return;
            }

            Set(new AuthSnapshot("waiting",
                UserCode: start.UserCode,
                VerificationUrl: start.VerificationUrl,
                DeviceName: _deviceName,
                ExpiresAt: start.ExpiresAt));

            OpenInBrowser(start.VerificationUrl);

            await PollAsync(start, cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // Annulée par l'utilisateur : l'état a déjà été mis à jour.
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Set(new AuthSnapshot("signedOut",
                Error: "Impossible de joindre Twichify. Vérifie ta connexion Internet."));
        }
    }

    private async Task PollAsync(StartResponse start, CancellationToken cancellation)
    {
        var interval = TimeSpan.FromSeconds(Math.Clamp(start.IntervalSeconds, 1, 10));
        var failures = 0;

        while (!cancellation.IsCancellationRequested)
        {
            await Task.Delay(interval, cancellation);

            if (DateTimeOffset.UtcNow >= start.ExpiresAt)
            {
                Set(new AuthSnapshot("signedOut", Error: "La demande a expiré. Relance la connexion."));
                return;
            }

            PollResponse? poll;

            try
            {
                using var response = await _http.PostAsJsonAsync(
                    BaseUrl + "/api/desktop/auth/poll",
                    new { requestId = start.RequestId, pollSecret = start.PollSecret },
                    JsonOptions,
                    cancellation);

                if (!response.IsSuccessStatusCode)
                    throw new HttpRequestException("poll " + (int)response.StatusCode);

                poll = await response.Content.ReadFromJsonAsync<PollResponse>(JsonOptions, cancellation);
                failures = 0;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellation.IsCancellationRequested)
            {
                if (++failures >= 10)
                {
                    Set(new AuthSnapshot("signedOut",
                        Error: "Impossible de joindre Twichify. Vérifie ta connexion Internet."));
                    return;
                }

                continue;
            }

            switch (poll?.Status)
            {
                case "approved" when !string.IsNullOrEmpty(poll.Token):
                    _token = poll.Token;
                    var user = poll.User ?? new AuthUser(null, null);

                    SaveStored(new StoredAuth(poll.Token, user.Name, user.Image));
                    Set(new AuthSnapshot("signedIn", user, DeviceName: _deviceName));
                    return;

                case "denied":
                    Set(new AuthSnapshot("signedOut", Error: "La connexion a été refusée sur le site."));
                    return;

                case "expired":
                    Set(new AuthSnapshot("signedOut", Error: "La demande a expiré. Relance la connexion."));
                    return;
            }
        }
    }

    public void ReopenBrowser()
    {
        var url = Snapshot.VerificationUrl;

        if (Snapshot.Status == "waiting" && url is not null && IsTrustedUrl(url))
            OpenInBrowser(url);
    }

    public void CancelLogin()
    {
        if (Snapshot.Status != "waiting")
            return;

        CancelLoginInternal();
        Set(new AuthSnapshot("signedOut"));
    }

    private void CancelLoginInternal()
    {
        _loginCts?.Cancel();
        _loginCts?.Dispose();
        _loginCts = null;
    }

    // ==========================================
    // DÉCONNEXION
    // ==========================================

    public async Task SignOutAsync()
    {
        CancelLoginInternal();

        var token = _token;
        _token = null;

        ClearStored();
        Set(new AuthSnapshot("signedOut"));

        if (token is null)
            return;

        // Retire l'ordinateur des appareils autorisés côté serveur (au mieux : sans réseau, il restera dans la liste du dashboard).
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, BaseUrl + "/api/desktop/me");
            request.Headers.Authorization = new("Bearer", token);
            await _http.SendAsync(request);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Déconnexion serveur impossible : " + ex.Message);
        }
    }

    // ==========================================
    // APPELS AUTHENTIFIÉS
    // ==========================================

    /// <summary>
    /// GET sur l'API Twichify avec le jeton de cet ordinateur. Un 401 signifie que l'ordinateur a été révoqué :
    /// on repasse immédiatement à l'écran de connexion. `path` est toujours un chemin interne fixe, jamais une saisie.
    /// </summary>
    public async Task<(JsonElement? Data, string? Error)> GetAsync(string path)
    {
        if (_token is null)
            return (null, "Non connecté.");

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, BaseUrl + path);
            request.Headers.Authorization = new("Bearer", _token);

            using var response = await _http.SendAsync(request);

            if (response.StatusCode == HttpStatusCode.Unauthorized)
                return (null, HandleRevoked());

            if (!response.IsSuccessStatusCode)
                return (null, await ReadErrorAsync(response, $"Erreur Twichify ({(int)response.StatusCode})."));

            using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());

            return (document.RootElement.Clone(), null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return (null, "Impossible de joindre Twichify. Vérifie ta connexion Internet.");
        }
    }

    /// <summary>
    /// POST JSON sur l'API Twichify avec le jeton de cet ordinateur (enregistrement des réglages des widgets).
    /// `path` est toujours un chemin interne fixe choisi par le code C#, jamais une saisie de l'interface.
    /// </summary>
    public async Task<(bool Ok, string? Error)> PostJsonAsync(string path, string json)
    {
        if (_token is null)
            return (false, "Non connecté.");

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, BaseUrl + path);
            request.Headers.Authorization = new("Bearer", _token);
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");

            using var response = await _http.SendAsync(request);

            if (response.StatusCode == HttpStatusCode.Unauthorized)
                return (false, HandleRevoked());

            if (!response.IsSuccessStatusCode)
                return (false, await ReadErrorAsync(response, $"Erreur Twichify ({(int)response.StatusCode})."));

            return (true, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return (false, "Impossible de joindre Twichify. Vérifie ta connexion Internet.");
        }
    }

    // Jeton refusé par le serveur : l'ordinateur a été révoqué, retour immédiat à l'écran de connexion.
    private string HandleRevoked()
    {
        _token = null;
        ClearStored();

        Set(new AuthSnapshot("signedOut",
            Error: "Cet ordinateur n'est plus autorisé. Connecte-toi à nouveau."));

        return "Cet ordinateur n'est plus autorisé.";
    }

    // ==========================================
    // OUTILS
    // ==========================================

    private static bool IsTrustedUrl(string url) =>
        url.StartsWith(BaseUrl + "/desktop/authorize?request=", StringComparison.Ordinal);

    private static void OpenInBrowser(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Ouverture du navigateur impossible : " + ex.Message);
        }
    }

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response, string fallback)
    {
        try
        {
            var body = await response.Content.ReadFromJsonAsync<ErrorResponse>(JsonOptions);
            return string.IsNullOrWhiteSpace(body?.Error) ? fallback : body.Error;
        }
        catch
        {
            return fallback;
        }
    }

    private void Set(AuthSnapshot snapshot)
    {
        Snapshot = snapshot;
        Changed?.Invoke(snapshot);
    }

    // ----- Stockage du jeton (DPAPI, lié à l'utilisateur Windows) -----

    private static StoredAuth? LoadStored()
    {
        try
        {
            if (!File.Exists(TokenPath))
                return null;

            var plain = ProtectedData.Unprotect(
                File.ReadAllBytes(TokenPath),
                Entropy,
                DataProtectionScope.CurrentUser);

            var stored = JsonSerializer.Deserialize<StoredAuth>(plain, JsonOptions);

            return string.IsNullOrEmpty(stored?.Token) ? null : stored;
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Jeton illisible, il sera ignoré : " + ex.Message);
            ClearStored();
            return null;
        }
    }

    private static void SaveStored(StoredAuth stored)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(TokenPath)!);

            var plain = JsonSerializer.SerializeToUtf8Bytes(stored, JsonOptions);

            File.WriteAllBytes(
                TokenPath,
                ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Jeton non enregistré : " + ex.Message);
        }
    }

    private static void ClearStored()
    {
        try
        {
            if (File.Exists(TokenPath))
                File.Delete(TokenPath);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Suppression du jeton impossible : " + ex.Message);
        }
    }

    public void Dispose()
    {
        CancelLoginInternal();
        _http.Dispose();
    }

    private sealed record StoredAuth(string Token, string? Name, string? Image);
    private sealed record MeResponse(AuthUser? User);
    private sealed record ErrorResponse(string? Error);
    private sealed record StartResponse(
        string RequestId,
        string PollSecret,
        string UserCode,
        string VerificationUrl,
        DateTimeOffset ExpiresAt,
        int IntervalSeconds);
    private sealed record PollResponse(string? Status, string? Token, AuthUser? User);
}
