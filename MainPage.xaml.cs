
using GPSControl.Services;
using System.Text.Json;

namespace GPSControl;

public partial class MainPage : ContentPage
{
    private readonly LocationService gps = new();

    public MainPage()
    {
        InitializeComponent();
    }

    private async void CapturarLocalizacao_Clicked(
        object sender, EventArgs e)
    {
        lblStatus.Text = "Buscando localização GPS...";

        var local = await gps.ObterLocalizacaoAsync();

        if (local == null)
        {
            lblStatus.Text = "Não foi possível obter o GPS.";
            await DisplayAlert("GPS", 
                "Verifique a permissão de localização.", "OK");
            return;
        }

        var registro = new RegistroGps
        {
            Latitude = local.Latitude,
            Longitude = local.Longitude,
            Data = DateTime.Now
        };

        var historico = CarregarHistorico();
        historico.Add(registro);

        Preferences.Default.Set(
            "historico_gps",
            JsonSerializer.Serialize(historico));

        lblStatus.Text =
            $"Latitude: {local.Latitude:F6}\n" +
            $"Longitude: {local.Longitude:F6}\n" +
            $"Precisão: {local.Accuracy?.ToString("F1") ?? "N/D"} metros";

        await DisplayAlert("GPS",
            "Localização registrada com sucesso!", "OK");
    }

    private async void ConsultarHistorico_Clicked(
        object sender, EventArgs e)
    {
        var historico = CarregarHistorico();

        if (historico.Count == 0)
        {
            await DisplayAlert("Histórico",
                "Nenhuma localização registrada.", "OK");
            return;
        }

        var texto = string.Join("\n\n",
            historico.TakeLast(10).Reverse().Select(x =>
                $"{x.Data:dd/MM/yyyy HH:mm:ss}\n" +
                $"Lat: {x.Latitude:F6}\n" +
                $"Lon: {x.Longitude:F6}"));

        await DisplayAlert("Histórico GPS", texto, "Fechar");
    }

    private List<RegistroGps> CarregarHistorico()
    {
        var json = Preferences.Default.Get(
            "historico_gps", "");

        if (string.IsNullOrWhiteSpace(json))
            return new List<RegistroGps>();

        return JsonSerializer.Deserialize<List<RegistroGps>>(json)
            ?? new List<RegistroGps>();
    }
}

public class RegistroGps
{
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public DateTime Data { get; set; }
}
