using TabBoard.ViewModels;

namespace TabBoard.Views;

public partial class ConnectPage : ContentPage
{
    private readonly ConnectViewModel _vm;

    public ConnectPage(ConnectViewModel vm)
    {
        InitializeComponent();
        SheetHost.Attach(this);
        BindingContext = _vm = vm;
        SizeChanged += (_, _) => ApplyLayout();
    }

    /// <summary>Side by side on a wide screen; stacked, intro first, when upright or narrow.</summary>
    private void ApplyLayout()
    {
        if (Width <= 0) return;
        var wide = Width >= 1000;
        Root.ColumnDefinitions[1].Width = wide ? GridLength.Star : new GridLength(0);
        Root.ColumnSpacing = wide ? 64 : 0;
        Root.Padding = wide ? new Thickness(56, 56, 56, 40) : new Thickness(32, 40, 32, 32);
        Grid.SetColumn(Pcs, wide ? 1 : 0);
        Grid.SetRow(Pcs, wide ? 0 : 1);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _vm.OnAppearingAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _vm.OnDisappearing();
    }

    protected override bool OnBackButtonPressed() => SheetHost.Dismiss(this) || base.OnBackButtonPressed();
}
