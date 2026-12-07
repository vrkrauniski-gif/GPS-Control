namespace GPSControl;

public partial class App : Application
{
    public App()
    {
        // Inicialização mínima para isolar a tela XAML.
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var status = new Label
        {
            Text = "GPS-CONTROL\n\nTESTE DE INICIALIZAÇÃO\n\nSe esta mensagem aparece, o Android e o .NET MAUI conseguiram abrir a interface.",
            TextColor = Colors.White,
            FontSize = 20,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center
        };

        var botao = new Button
        {
            Text = "TESTAR INTERFACE",
            BackgroundColor = Colors.DodgerBlue,
            TextColor = Colors.White
        };

        botao.Clicked += (sender, args) =>
        {
            status.Text = "INTERFACE FUNCIONANDO!\n\nO próximo passo será corrigir a tela principal.";
        };

        var pagina = new ContentPage
        {
            Title = "GPS-Control - Teste",
            BackgroundColor = Color.FromArgb("#101827"),
            Content = new VerticalStackLayout
            {
                Padding = 24,
                Spacing = 24,
                VerticalOptions = LayoutOptions.Center,
                Children = { status, botao }
            }
        };

        return new Window(pagina);
    }
}
