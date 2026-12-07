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
            .SetContentText("Registrando localização a cada 1 minuto")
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
                    await banco.SalvarLocalizacaoAsync(
                        local.Latitude,
                        local.Longitude);

                    // O registro local é preservado mesmo se a internet/Firebase falhar.
                    try
                    {
                        var sincronizacao = new GPSControl.Services.FirebaseSyncService(banco);
                        await sincronizacao.SincronizarPendentesAsync();
                    }
                    catch (Exception)
                    {
                        // Os pontos ficam pendentes no SQLite e serão reenviados no próximo ciclo.
                    }

                    await banco.LimparHistoricoAntigoAsync();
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
                await Task.Delay(TimeSpan.FromMinutes(1), token);
            }
            catch (global::System.OperationCanceledException)
            {
                break;
            }
        }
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
