using GPSControl.Data;
using GPSControl.Services;

namespace GPSControl;

public partial class MainPage : ContentPage
{
    private readonly LocationService gps = new();
    private readonly LocationDatabase banco = new();
    private readonly Task inicializacaoBanco;

    public MainPage()
    {
        InitializeComponent();
        inicializacaoBanco = banco.InicializarAsync();
    }

    private async void CapturarLocalizacao_Clicked(object sender, EventArgs e)
    {
        try
        {
            lblStatus.Text = "Buscando localização GPS...";

            await inicializacaoBanco;

            var local = await gps.ObterLocalizacaoAsync();

            if (local == null)
            {
                lblStatus.Text = "Não foi possível obter o GPS.";
                await DisplayAlert(
                    "GPS",
                    "Verifique se a localização está ativada e se a permissão foi concedida.",
                    "OK");
                return;
            }

            await banco.SalvarLocalizacaoAsync(
                local.Latitude,
                local.Longitude);

            await banco.LimparHistoricoAntigoAsync();

            lblStatus.Text =
                $"Latitude: {local.Latitude:F6}\n" +
                $"Longitude: {local.Longitude:F6}\n" +
                $"Precisão: {local.Accuracy?.ToString("F1") ?? "N/D"} metros";

            await DisplayAlert(
                "GPS",
                "Localização salva no banco de dados!",
                "OK");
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
            await inicializacaoBanco;

            var historico = await banco.ObterHistoricoAsync();

            if (historico.Count == 0)
            {
                await DisplayAlert(
                    "Histórico",
                    "Nenhuma localização registrada.",
                    "OK");
                return;
            }

            var texto = string.Join("\n\n",
                historico.Take(10).Select(x =>
                    $"{x.DataHora.ToLocalTime():dd/MM/yyyy HH:mm:ss}\n" +
                    $"Lat: {x.Latitude:F6}\n" +
                    $"Lon: {x.Longitude:F6}"));

            await DisplayAlert("Histórico GPS", texto, "Fechar");
        }
        catch (Exception ex)
        {
            await DisplayAlert("Erro", ex.Message, "OK");
        }
    }
}