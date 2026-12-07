using Android.App;
using Android.Content;
using Android.OS;
using Android.Content.PM;

namespace GPSControl.Platforms.Android;

[BroadcastReceiver(Enabled = true, Exported = true)]
[IntentFilter(new[] {
    Intent.ActionBootCompleted,
    Intent.ActionMyPackageReplaced
})]
public class BootReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context == null || intent?.Action == null)
            return;

        var prefs = context.GetSharedPreferences("gpscontrol_tracking", FileCreationMode.Private);
        var rastreamentoAtivo = prefs?.GetBoolean("tracking_enabled", false) ?? false;

        if (!rastreamentoAtivo)
            return;

        if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
        {
            var permissaoSegundoPlano = context.CheckSelfPermission(
                global::Android.Manifest.Permission.AccessBackgroundLocation);

            if (permissaoSegundoPlano != Permission.Granted)
                return;
        }

        var serviceIntent = new Intent(context, typeof(LocationForegroundService));
        serviceIntent.SetAction(LocationForegroundService.ActionStart);

        try
        {
            if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
                context.StartForegroundService(serviceIntent);
            else
                context.StartService(serviceIntent);
        }
        catch (Exception)
        {
            // Se o Android bloquear o início automático, o usuário poderá
            // reativar o rastreamento abrindo o GPS-Control.
        }
    }
}
