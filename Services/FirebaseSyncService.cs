using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Maui.Storage;
using GPSControl.Data;

namespace GPSControl.Services;

public sealed class FirebaseSyncService
{
    private const string ApiKey = "AIzaSyAx4jM6Gl4U8vqoduaeqahf0TpGxBCZ0tM";
    private const string ProjectId = "gps-control-188b6";
    private static readonly HttpClient Http = new();
    private readonly LocationDatabase _database;
    private string? _uid;
    private string? _idToken;

    public FirebaseSyncService(LocationDatabase database) => _database = database;

    public static async Task<bool> TemSessaoLocalAsync()
    {
        var refresh = await SecureStorage.Default.GetAsync("gps_firebase_refresh");
        var uid = await SecureStorage.Default.GetAsync("gps_firebase_uid");
        return !string.IsNullOrWhiteSpace(refresh) && !string.IsNullOrWhiteSpace(uid);
    }

    public static Task<string?> ObterNumeroPedestreAsync() =>
        SecureStorage.Default.GetAsync("gps_pedestrian_number");

    public async Task EntrarAsync(string numero, string senha)
    {
        if (ApiKey.StartsWith("__"))
            throw new InvalidOperationException("A chave do Firebase não foi configurada na compilação.");
        if (string.IsNullOrWhiteSpace(senha))
            throw new InvalidOperationException("Informe a senha.");

        numero = numero.Trim();
        if (numero.Length == 1) numero = "00" + numero;
        else if (numero.Length == 2) numero = "0" + numero;

        var email = numero switch
        {
            "001" => "vrkrauniski+pedestre001@gmail.com",
            "002" => "vrkrauniski+pedestre002@gmail.com",
            "003" => "vrkrauniski+pedestre003@gmail.com",
            "004" => "vrkrauniski+pedestre004@gmail.com",
            "005" => "vrkrauniski+pedestre005@gmail.com",
            "006" => "vrkrauniski+pedestre006@gmail.com",
            _ => throw new InvalidOperationException("Número inválido. Use um pedestre de 001 a 006.")
        };

        await _database.InicializarAsync();
        var uidAnterior = await SecureStorage.Default.GetAsync("gps_firebase_uid");
        if (!string.IsNullOrWhiteSpace(uidAnterior))
            await _database.AtribuirRegistrosSemProprietarioAsync(uidAnterior);

        var payload = JsonSerializer.Serialize(new
        {
            email,
            password = senha,
            returnSecureToken = true
        });

        using var response = await Http.PostAsync(
            $"https://identitytoolkit.googleapis.com/v1/accounts:signInWithPassword?key={ApiKey}",
            new StringContent(payload, Encoding.UTF8, "application/json"));
        var responseText = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            string mensagem = responseText.Contains("INVALID_PASSWORD", StringComparison.OrdinalIgnoreCase) ||
                              responseText.Contains("INVALID_LOGIN_CREDENTIALS", StringComparison.OrdinalIgnoreCase)
                ? "Número do pedestre ou senha incorretos."
                : responseText.Contains("EMAIL_NOT_FOUND", StringComparison.OrdinalIgnoreCase)
                    ? "Cadastro do pedestre não encontrado."
                    : $"Não foi possível entrar no Firebase ({(int)response.StatusCode}).";
            throw new InvalidOperationException(mensagem);
        }

        using var json = JsonDocument.Parse(responseText);
        var idToken = json.RootElement.GetProperty("idToken").GetString();
        var uid = json.RootElement.GetProperty("localId").GetString();
        var refreshToken = json.RootElement.GetProperty("refreshToken").GetString();
        if (string.IsNullOrWhiteSpace(idToken) || string.IsNullOrWhiteSpace(uid) ||
            string.IsNullOrWhiteSpace(refreshToken))
            throw new InvalidOperationException("O Firebase não retornou os dados de autenticação.");

        await SecureStorage.Default.SetAsync("gps_firebase_refresh", refreshToken);
        await SecureStorage.Default.SetAsync("gps_firebase_uid", uid);
        await SecureStorage.Default.SetAsync("gps_pedestrian_number", numero);
    }

    public async Task SairAsync()
    {
        SecureStorage.Default.Remove("gps_firebase_refresh");
        SecureStorage.Default.Remove("gps_firebase_uid");
        SecureStorage.Default.Remove("gps_pedestrian_number");
        await Task.CompletedTask;
    }

    public async Task<int> SincronizarPendentesAsync()
    {
        if (ApiKey.StartsWith("__"))
            throw new InvalidOperationException("A chave do Firebase não foi configurada na compilação.");

        await AutenticarAsync();

        int enviados = 0;
        var pendentes = await _database.ObterPendentesAsync(_uid!);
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
                                dataHora = new { timestampValue = DateTime.SpecifyKind(ponto.DataHora, DateTimeKind.Utc).ToString("O") },
                                deviceUid = new { stringValue = _uid },
                                numeroPedestre = new { stringValue = await ObterNumeroPedestreAsync() ?? "" }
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
            if (response.IsSuccessStatusCode || (int)response.StatusCode == 409)
            {
                await _database.MarcarComoSincronizadoAsync(ponto.Id);
                enviados++;
                continue;
            }

            var detalhe = await response.Content.ReadAsStringAsync();
            throw new HttpRequestException($"Firestore recusou o envio ({(int)response.StatusCode}): {detalhe}");
        }

        // Só registra contato recente depois que todos os pontos pendentes foram enviados.
        // Se algum envio falhar, a exceção interrompe o método e o contato não é atualizado.
        await AtualizarCadastroDispositivoAsync();

        return enviados;
    }

    private async Task AutenticarAsync()
    {
        var refresh = await SecureStorage.Default.GetAsync("gps_firebase_refresh");
        if (string.IsNullOrWhiteSpace(refresh))
            throw new InvalidOperationException("Entre com o número do pedestre e a senha.");

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refresh
        });

        using var response = await Http.PostAsync(
            $"https://securetoken.googleapis.com/v1/token?key={ApiKey}", form);
        var responseText = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            bool tokenInvalido =
                responseText.Contains("INVALID_REFRESH_TOKEN", StringComparison.OrdinalIgnoreCase) ||
                responseText.Contains("USER_DISABLED", StringComparison.OrdinalIgnoreCase) ||
                responseText.Contains("USER_NOT_FOUND", StringComparison.OrdinalIgnoreCase);
            if (tokenInvalido)
            {
                SecureStorage.Default.Remove("gps_firebase_refresh");
                SecureStorage.Default.Remove("gps_firebase_uid");
                SecureStorage.Default.Remove("gps_pedestrian_number");
                throw new InvalidOperationException("Sessão expirada. Entre novamente com seu número e senha.");
            }
            throw new HttpRequestException(
                $"Falha ao renovar autenticação Firebase ({(int)response.StatusCode}): {responseText}",
                null, response.StatusCode);
        }

        using var json = JsonDocument.Parse(responseText);
        _idToken = json.RootElement.GetProperty("id_token").GetString();
        _uid = json.RootElement.GetProperty("user_id").GetString();
        var novoRefresh = json.RootElement.GetProperty("refresh_token").GetString();
        if (!string.IsNullOrEmpty(novoRefresh))
            await SecureStorage.Default.SetAsync("gps_firebase_refresh", novoRefresh);
        if (!string.IsNullOrWhiteSpace(_uid))
            await SecureStorage.Default.SetAsync("gps_firebase_uid", _uid);
    }

    private async Task AtualizarCadastroDispositivoAsync()
    {
        var numero = await ObterNumeroPedestreAsync() ?? "";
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
                            numeroPedestre = new { stringValue = numero },
                            identificacao = new { stringValue = "Pedestre " + numero },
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