using TabBoard.Views;

namespace TabBoard;

public partial class AppShell : Shell
{
    public AppShell()
    {
        InitializeComponent();
        Routing.RegisterRoute("agent", typeof(AgentPage));
    }
}
