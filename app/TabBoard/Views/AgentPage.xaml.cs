using System.ComponentModel;
using TabBoard.ViewModels;

namespace TabBoard.Views;

public partial class AgentPage : ContentPage
{
    private readonly AgentViewModel _vm;

    public AgentPage(AgentViewModel vm)
    {
        InitializeComponent();
        SheetHost.Attach(this);
        BindingContext = _vm = vm;
        _vm.PropertyChanged += OnVmChanged;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _vm.OnAppearing();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _vm.OnDisappearing();
    }

    // New terminal output: follow the tail, as a terminal does.
    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AgentViewModel.Terminal))
            Dispatcher.Dispatch(async () => await TerminalScroll.ScrollToAsync(TerminalText, ScrollToPosition.End, false));
    }

    protected override bool OnBackButtonPressed() => SheetHost.Dismiss(this) || base.OnBackButtonPressed();
}
