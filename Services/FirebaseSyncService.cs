using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Maui.Storage;
using GPSControl.Data;

namespace GPSControl.Services;

public sealed class FirebaseSyncService
{
    private const string ApiKey = "__FIREBASE_API_KEY__";
    private const string ProjectId = "gps-control-188b6";
    private static readonly HttpClient Http = new();
    private readonly LocationDatabase _database;
    private string? _uid;
    private string? _idToken;

    public FirebaseSyncService(LocationDatabase database) => _database = database;

    public async Task<int> SincronizarPendentesAsync()
    {
        if (ApiKey.StartsWith("__"))
            throw new InvalidOperationException("A chave do Firebase não foi configurada na compilação.");

        await AutenticarAsync();
        await AtualizarCadastroDispositivoAsync();

        int enviados = 0;
        var pendentes = await _database.ObterPendentesAsync();
        foreach (var ponto in pendentes)
        {
            var nome = $"projects/{ProjectId}/databases/(default)/documents/localizacoes/{_uid}/pontos/{ponto.Id}";
            var corpo = new
            {
                writes = new[]
                {
                    new
                    {
                        update = new
                        {
                            name = nome,
                            fields = new
                            {
                                latitude = new { doubleValue = ponto.Latitude },
                                longitude = new { doubleValue = ponto.Longitude },
                                dataHora = new { timestampValue = ponto.DataHora.ToUniversalTime().ToString("O") },
                                deviceUid = new { stringValue = _uid }
                            }
                        },
                        currentDocument = new { exists = false }
                    }
                }
            };

            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"https://firestore.googleapis.com/v1/projects/{ProjectId}/databases/(default)/documents:commit");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _idToken);
            request.Content = new StringContent(JsonSerializer.Serialize(corpo), Encoding.UTF8, "application/json");

            using var response = await Http.SendAsync(request);
            if (response.IsSuccessStatusCode ||
                (int)response.StatusCode == 409)
            {
                await _database.MarcarComoSincronizadoAsync(ponto.Id);
                enviados++;
                continue;
            }

            var detalhe = await response.Content.ReadAsStringAsync();
            throw new HttpRequestException($"Firestore recusou o envio ({(int)response.StatusCode}): {detalhe}");
        }
        return enviados;
    }

    private async Task AutenticarAsync()
    {
        var refresh = await SecureStorage.Default.GetAsync("gps_firebase_refresh");
        if (!string.IsNullOrWhiteSpace(refresh))
        {
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = refresh
            });

            // Falhas de rede não apagam o token: a próxima tentativa reutiliza a mesma conta.
            using var response = await Http.PostAsync(
                $"https://securetoken.googleapis.com/v1/token?key={ApiKey}", form);
            var responseText = await response.Content.ReadAsStringAsync();

            if (response.IsSuccessStatusCode)
            {
                using var json = JsonDocument.Parse(responseText);
                _idToken = json.RootElement.GetProperty("id_token").GetString();
                _uid = json.RootElement.GetProperty("user_id").GetString();
                var novoRefresh = json.RootElement.GetProperty("refresh_token").GetString();
                if (!string.IsNullOrEmpty(novoRefresh))
                    await SecureStorage.Default.SetAsync("gps_firebase_refresh", novoRefresh);
                return;
            }

            bool tokenInvalido =
                responseText.Contains("INVALID_REFRESH_TOKEN", StringComparison.OrdinalIgnoreCase) ||
                responseText.Contains("USER_DISABLED", StringComparison.OrdinalIgnoreCase) ||
                responseText.Contains("USER_NOT_FOUND", StringComparison.OrdinalIgnoreCase);

            if (!tokenInvalido)
                throw new HttpRequestException(
                    $"Falha ao renovar autenticação Firebase ({(int)response.StatusCode}): {responseText}",
                    null, response.StatusCode);

            SecureStorage.Default.Remove("gps_firebase_refresh");
            SecureStorage.Default.Remove("gps_firebase_uid");
        }

        var payload = JsonSerializer.Serialize(new { returnSecureToken = true });
        using var signIn = await Http.PostAsync(
            $"https://identitytoolkit.googleapis.com/v1/accounts:signUp?key={ApiKey}",
            new StringContent(payload, Encoding.UTF8, "application/json"));
        signIn.EnsureSuccessStatusCode();
        using var authJson = JsonDocument.Parse(await signIn.Content.ReadAsStringAsync());
        _idToken = authJson.RootElement.GetProperty("idToken").GetString();
        _uid = authJson.RootElement.GetProperty("localId").GetString();
        var refreshToken = authJson.RootElement.GetProperty("refreshToken").GetString();
        if (string.IsNullOrWhiteSpace(_idToken) || string.IsNullOrWhiteSpace(_uid) ||
            string.IsNullOrWhiteSpace(refreshToken))
            throw new InvalidOperationException("O Firebase não retornou os dados de autenticação.");
        await SecureStorage.Default.SetAsync("gps_firebase_refresh", refreshToken);
        await SecureStorage.Default.SetAsync("gps_firebase_uid", _uid);
    }

    private async Task AtualizarCadastroDispositivoAsync()
    {
        var nome = $"projects/{ProjectId}/databases/(default)/documents/localizacoes/{_uid}";
        var corpo = new
        {
            writes = new[]
            {
                new
                {
                    update = new
                    {
                        name = nome,
                        fields = new
                        {
                            deviceUid = new { stringValue = _uid },
                            plataforma = new { stringValue = "Android" },
                            ultimoContato = new { timestampValue = DateTime.UtcNow.ToString("O") }
                        }
                    }
                }
            }
        };

        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"https://firestore.googleapis.com/v1/projects/{ProjectId}/databases/(default)/documents:commit");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _idToken);
        request.Content = new StringContent(JsonSerializer.Serialize(corpo), Encoding.UTF8, "application/json");
        using var response = await Http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            var detalhe = await response.Content.ReadAsStringAsync();
            throw new HttpRequestException($"Não foi possível registrar o dispositivo ({(int)response.StatusCode}): {detalhe}");
        }
    }
}