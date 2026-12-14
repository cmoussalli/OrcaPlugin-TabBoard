using TabBoard.Services;

namespace TabBoard;

public partial class App : Application
{
    private readonly ConnectionService _connection;
    private readonly IServiceProvider _services;

    public App(ConnectionService connection, IServiceProvider services)
    {
        InitializeComponent();
        UserAppTheme = AppTheme.Dark;
        _connection = connection;
        _services = services;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(_services.GetRequiredService<AppShell>()) { Title = "TabBoard" };
        // Back from sleep: the socket may have survived, but events were missed. Ask for a snapshot.
        window.Resumed += async (_, _) => await _connection.ResumeAsync();
        return window;
    }
}
