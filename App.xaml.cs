namespace GPSControl;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        try
        {
            return new Window(new MainPage());
        }
        catch (Exception ex)
        {
            var mensagem = new Label
            {
                Text = "FALHA AO ABRIR A TELA PRINCIPAL\n\n" + ex.ToString(),
                TextColor = Colors.White,
                FontSize = 14
            };

            var pagina = new ContentPage
            {
                Title = "Diagnóstico GPS-Control",
                BackgroundColor = Colors.DarkRed,
                Content = new ScrollView
                {
                    Content = new VerticalStackLayout
                    {
                        Padding = 20,
                        Children = { mensagem }
                    }
                }
            };

            return new Window(pagina);
        }
    }
}
