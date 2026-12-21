using GPSControl.Data;
using GPSControl.Services;
using Microsoft.Maui.ApplicationModel;

namespace GPSControl;

public partial class MainPage : ContentPage
{
    private readonly LocationService gps = new();
    private readonly LocationDatabase banco = new();

    public MainPage()
    {
        InitializeComponent();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        try
        {
            await banco.InicializarAsync();
            var autenticado = await FirebaseSyncService.TemSessaoLocalAsync();
            painelLogin.IsVisible = !autenticado;
            painelRastreamento.IsVisible = autenticado;
            if (autenticado)
            {
                var numero = await FirebaseSyncService.ObterNumeroPedestreAsync() ?? "";
                lblPedestre.Text = "Pedestre " + numero;
                lblStatus.Text = "Conta conectada. Aguardando localização...";
            }
        }
        catch (Exception ex)
        {
            painelLogin.IsVisible = true;
            painelRastreamento.IsVisible = false;
            lblLoginStatus.Text = "Não foi possível verificar a sessão: " + ex.Message;
        }
    }

    private async void Entrar_Clicked(object sender, EventArgs e)
    {
        try
        {
            lblLoginStatus.Text = "Verificando acesso...";
            var sincronizacao = new FirebaseSyncService(banco);
            await sincronizacao.EntrarAsync(txtNumeroPedestre.Text ?? "", txtSenha.Text ?? "");
            var numero = await FirebaseSyncService.ObterNumeroPedestreAsync() ?? "";
            lblPedestre.Text = "Pedestre " + numero;
            txtSenha.Text = "";
            painelLogin.IsVisible = false;
            painelRastreamento.IsVisible = true;
            lblStatus.Text = "Login realizado. Aguardando início do rastreamento.";
        }
        catch (Exception ex)
        {
            lblLoginStatus.Text = ex.Message;
        }
    }

    private async void Sair_Clicked(object sender, EventArgs e)
    {
        bool confirmar = await DisplayAlert("Sair da conta",
            "O rastreamento será interrompido neste aparelho. Deseja continuar?", "Sim", "Não");
        if (!confirmar) return;

#if ANDROID
        var context = Android.App.Application.Context;
        var prefs = context.GetSharedPreferences("gpscontrol_tracking", Android.Content.FileCreationMode.Private);
        prefs?.Edit()?.PutBoolean("tracking_enabled", false)?.Apply();
        var intent = new Android.Content.Intent(context, typeof(Platforms.Android.LocationForegroundService));
        intent.SetAction(Platforms.Android.LocationForegroundService.ActionStop);
        context.StartService(intent);
#endif
        await new FirebaseSyncService(banco).SairAsync();
        painelRastreamento.IsVisible = false;
        painelLogin.IsVisible = true;
        txtSenha.Text = "";
        txtNumeroPedestre.Text = "";
        lblLoginStatus.Text = "Você saiu da conta.";
    }

    private async void IniciarRastreamento_Clicked(object sender, EventArgs e)
    {
        if (!await FirebaseSyncService.TemSessaoLocalAsync())
        {
            painelLogin.IsVisible = true;
            painelRastreamento.IsVisible = false;
            return;
        }
#if ANDROID
        try
        {
            var status = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
            if (status != PermissionStatus.Granted)
                status = await Permissions.RequestAsync<Permissions.LocationWhenInUse>();

            if (status != PermissionStatus.Granted)
            {
                await DisplayAlert("Permissão necessária",
                    "Autorize o acesso à localização precisa para iniciar o rastreamento.", "OK");
                return;
            }

            var notificacao = await Permissions.CheckStatusAsync<Permissions.PostNotifications>();
            if (notificacao != PermissionStatus.Granted)
                await Permissions.RequestAsync<Permissions.PostNotifications>();

            await banco.InicializarAsync();

            var prefs = Android.App.Application.Context.GetSharedPreferences("gpscontrol_tracking", Android.Content.FileCreationMode.Private);
            prefs?.Edit()?.PutBoolean("tracking_enabled", true)?.Apply();

            var context = Android.App.Application.Context;
            var intent = new Android.Content.Intent(context, typeof(Platforms.Android.LocationForegroundService));
            intent.SetAction(Platforms.Android.LocationForegroundService.ActionStart);

            if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.O)
                context.StartForegroundService(intent);
            else
                context.StartService(intent);

            lblStatus.Text = "Rastreamento iniciado: 30 segundos em movimento e 5 minutos parado.";
            await DisplayAlert("GPS-Control",
                "Rastreamento iniciado. Ele continuará em segundo plano com uma notificação ativa.", "OK");
        }
        catch (Exception ex)
        {
            await DisplayAlert("Não foi possível iniciar", ex.Message, "OK");
        }
#else
        await DisplayAlert("GPS-Control", "O rastreamento em segundo plano está disponível nesta versão Android.", "OK");
#endif
    }

    private async void PararRastreamento_Clicked(object sender, EventArgs e)
    {
#if ANDROID
        try
        {
            var context = Android.App.Application.Context;
            var prefs = context.GetSharedPreferences("gpscontrol_tracking", Android.Content.FileCreationMode.Private);
            prefs?.Edit()?.PutBoolean("tracking_enabled", false)?.Apply();

            var intent = new Android.Content.Intent(context, typeof(Platforms.Android.LocationForegroundService));
            intent.SetAction(Platforms.Android.LocationForegroundService.ActionStop);
            context.StartService(intent);
            lblStatus.Text = "Comando para parar o rastreamento enviado.";
        }
        catch (Exception ex)
        {
            await DisplayAlert("Erro", ex.Message, "OK");
        }
#else
        await DisplayAlert("GPS-Control", "Comando disponível somente no Android.", "OK");
#endif
    }

    private async void ConfigurarLocalizacaoSempre_Clicked(object sender, EventArgs e)
    {
#if ANDROID
        try
        {
            await DisplayAlert(
                "Permissão de localização",
                "Para reiniciar o rastreamento após o celular ligar, abra as configurações do GPS-Control e selecione Permissões > Localização > Permitir o tempo todo. Também mantenha a notificação permitida.",
                "Abrir configurações");

            var intent = new Android.Content.Intent(
                Android.Provider.Settings.ActionApplicationDetailsSettings,
                Android.Net.Uri.Parse("package:" + Android.App.Application.Context.PackageName));
            intent.AddFlags(Android.Content.ActivityFlags.NewTask);
            Android.App.Application.Context.StartActivity(intent);
        }
        catch (Exception ex)
        {
            await DisplayAlert("Configurações", ex.Message, "OK");
        }
#endif
    }

    private async void CapturarLocalizacao_Clicked(object sender, EventArgs e)
    {
        if (!await FirebaseSyncService.TemSessaoLocalAsync())
        {
            await DisplayAlert("Acesso", "Entre com o número do pedestre e a senha.", "OK");
            return;
        }
        try
        {
            lblStatus.Text = "Preparando banco de dados...";
            await banco.InicializarAsync();

            lblStatus.Text = "Buscando localização GPS...";
            var local = await gps.ObterLocalizacaoAsync();

            if (local == null)
            {
                lblStatus.Text = "Não foi possível obter o GPS.";
                await DisplayAlert("GPS",
                    "Verifique se a localização está ativada e se a permissão foi concedida.", "OK");
                return;
            }

            await banco.SalvarLocalizacaoAsync(local.Latitude, local.Longitude);
            await banco.LimparHistoricoAntigoAsync();

            lblStatus.Text =
                $"Latitude: {local.Latitude:F6}\n" +
                $"Longitude: {local.Longitude:F6}\n" +
                $"Precisão: {local.Accuracy?.ToString("F1") ?? "N/D"} metros";

            await DisplayAlert("GPS", "Localização salva no banco de dados!", "OK");
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Erro ao salvar localização.";
            await DisplayAlert("Erro", ex.Message, "OK");
        }
    }

    private async void ConsultarHistorico_Clicked(object sender, EventArgs e)
    {
        try
        {
            await banco.InicializarAsync();
            var historico = await banco.ObterHistoricoAsync();

            if (historico.Count == 0)
            {
                await DisplayAlert("Histórico", "Nenhuma localização registrada.", "OK");
                return;
            }

            var texto = string.Join("\n\n", historico.Take(10).Select(x =>
                $"{x.DataHora.ToLocalTime():dd/MM/yyyy HH:mm:ss}\nLat: {x.Latitude:F6}\nLon: {x.Longitude:F6}"));

            await DisplayAlert("Histórico GPS", texto, "Fechar");
        }
        catch (Exception ex)
        {
            await DisplayAlert("Erro", ex.Message, "OK");
        }
    }
}