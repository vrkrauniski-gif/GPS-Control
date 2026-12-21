using Android.App;
using global::Android.Content;
using Android.OS;
using GPSControl.Data;
using Microsoft.Maui.Devices.Sensors;

namespace GPSControl.Platforms.Android;

[Service(Name = "com.vrkrauniski.gpscontrol.LocationForegroundService", Exported = false)]
public class LocationForegroundService : Service
{
    public const string ActionStart = "GPSControl.action.START_TRACKING";
    public const string ActionStop = "GPSControl.action.STOP_TRACKING";

    private const string ChannelId = "gps_tracking_channel";
    private const int NotificationId = 4101;
    private CancellationTokenSource? cancellation;
    private Task? trackingTask;
    private Location? ultimaAmostra;
    private DateTimeOffset? ultimoPontoSalvoUtc;
    private DateTimeOffset? ultimoMovimentoDetectadoUtc;
    private bool estavaEmMovimento;

    public override void OnCreate()
    {
        base.OnCreate();
        CriarCanalNotificacao();
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (intent?.Action == ActionStop)
        {
            PararServico();
            return StartCommandResult.NotSticky;
        }

        var notification = CriarNotificacao();
        if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
            StartForeground(NotificationId, notification, global::Android.Content.PM.ForegroundService.TypeLocation);
        else
            StartForeground(NotificationId, notification);

        if (cancellation == null)
        {
            cancellation = new CancellationTokenSource();
            trackingTask = Task.Run(() => CicloRastreamentoAsync(cancellation.Token));
        }

        return StartCommandResult.Sticky;
    }

    private void CriarCanalNotificacao()
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.O)
            return;

        var manager = (NotificationManager?)GetSystemService(NotificationService);
        var channel = new NotificationChannel(
            ChannelId,
            "Rastreamento GPS",
            NotificationImportance.Low)
        {
            Description = "Notificação exibida enquanto o GPS-Control registra a localização."
        };
        manager?.CreateNotificationChannel(channel);
    }

    private Notification CriarNotificacao()
    {
        var builder = Build.VERSION.SdkInt >= BuildVersionCodes.O
            ? new Notification.Builder(this, ChannelId)
            : new Notification.Builder(this);

        return builder
            .SetContentTitle("GPS-Control ativo")
            .SetContentText("30 s em movimento · 5 min parado")
            .SetSmallIcon(global::Android.Resource.Drawable.IcMenuMyLocation)
            .SetOngoing(true)
            .SetCategory(Notification.CategoryService)
            .Build();
    }

    private async Task CicloRastreamentoAsync(CancellationToken token)
    {
        var banco = new LocationDatabase();

        while (!token.IsCancellationRequested)
        {
            try
            {
                await banco.InicializarAsync();

                var request = new GeolocationRequest(
                    GeolocationAccuracy.High,
                    TimeSpan.FromSeconds(20));

                var local = await Geolocation.GetLocationAsync(request);

                if (local != null)
                {
                    var agora = DateTimeOffset.UtcNow;
                    if (DetectarMovimento(local))
                        ultimoMovimentoDetectadoUtc = agora;

                    // Mantém o estado "em movimento" por 90 s após a última amostra móvel,
                    // evitando alternância causada por pequenas oscilações do GPS.
                    var movimentoDetectado = ultimoMovimentoDetectadoUtc.HasValue
                        && agora - ultimoMovimentoDetectadoUtc.Value <= TimeSpan.FromSeconds(90);
                    var iniciouMovimento = movimentoDetectado && !estavaEmMovimento;
                    estavaEmMovimento = movimentoDetectado;

                    var intervaloMinimo = estavaEmMovimento
                        ? TimeSpan.FromSeconds(30)
                        : TimeSpan.FromMinutes(5);

                    var deveSalvar = ultimoPontoSalvoUtc == null
                        || iniciouMovimento
                        || agora - ultimoPontoSalvoUtc.Value >= intervaloMinimo;

                    if (deveSalvar)
                    {
                        await banco.SalvarLocalizacaoAsync(
                            local.Latitude,
                            local.Longitude);
                        ultimoPontoSalvoUtc = agora;

                        // O registro local é preservado mesmo se a internet/Firebase falhar.
                        await banco.LimparHistoricoAntigoAsync();
                    }
                }

                // Tenta reenviar pendências em todo ciclo (a cada 30 s),
                // mesmo quando não houve uma nova posição GPS para salvar.
                try
                {
                    var sincronizacao = new GPSControl.Services.FirebaseSyncService(banco);
                    await sincronizacao.SincronizarPendentesAsync();
                }
                catch (Exception ex)
                {
                    global::Android.Util.Log.Warn("GPS-Control", $"Falha ao sincronizar posições: {ex.Message}");
                    // As posições continuam pendentes no SQLite para nova tentativa.
                }
            }
            catch (global::System.OperationCanceledException)
            {
                break;
            }
            catch (Exception)
            {
                // Falhas temporárias de GPS não encerram o serviço.
            }

            try
            {
                // A amostragem ocorre a cada 30 s para detectar o início/fim do movimento.
                // O envio/gravação é adaptativo: 30 s em movimento e 5 min parado.
                await Task.Delay(TimeSpan.FromSeconds(30), token);
            }
            catch (global::System.OperationCanceledException)
            {
                break;
            }
        }
    }

    private bool DetectarMovimento(Location atual)
    {
        var anterior = ultimaAmostra;
        ultimaAmostra = atual;

        if (anterior == null)
            return false;

        // Velocidade do provedor GPS (m/s), quando disponível.
        if (atual.Speed.HasValue && atual.Speed.Value >= 1.2)
            return true;

        // Complementa a velocidade usando deslocamento entre amostras.
        // Exige precisão razoável para reduzir falsos movimentos causados pelo GPS parado.
        if (anterior.Accuracy.HasValue && atual.Accuracy.HasValue
            && anterior.Accuracy.Value <= 50
            && atual.Accuracy.Value <= 50)
        {
            var segundos = Math.Max(1, (atual.Timestamp - anterior.Timestamp).TotalSeconds);
            var distancia = Location.CalculateDistance(
                anterior,
                atual,
                DistanceUnits.Kilometers) * 1000;

            var velocidadeCalculada = distancia / segundos;
            if (distancia >= 20 || velocidadeCalculada >= 1.2)
                return true;
        }

        return false;
    }

    private void PararServico()
    {
        cancellation?.Cancel();
        cancellation?.Dispose();
        cancellation = null;

        if (Build.VERSION.SdkInt >= BuildVersionCodes.N)
            StopForeground(StopForegroundFlags.Remove);
        else
            StopForeground(true);

        StopSelf();
    }

    public override void OnDestroy()
    {
        cancellation?.Cancel();
        cancellation?.Dispose();
        cancellation = null;
        base.OnDestroy();
    }

    public override IBinder? OnBind(Intent? intent) => null;
}
