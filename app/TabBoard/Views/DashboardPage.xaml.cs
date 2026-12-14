using TabBoard.ViewModels;

namespace TabBoard.Views;

public partial class DashboardPage : ContentPage
{
    /// <summary>Below this width the three columns become tabs (a tablet held upright).</summary>
    private const double WideWidth = 1000;
    private const string PulseAnimation = "statusPulse";
    private readonly DashboardViewModel _vm;
    private bool? _wide;
    private View _selected;

    public DashboardPage(DashboardViewModel vm)
    {
        InitializeComponent();
        SheetHost.Attach(this);
        BindingContext = _vm = vm;
        _selected = ColAgents;
        SizeChanged += (_, _) => ApplyLayout();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _vm.OnAppearing();
        StartPulse();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _vm.OnDisappearing();
        StatusDot.AbortAnimation(PulseAnimation);
        StatusDot.Opacity = 1;
    }

    /// <summary>The link light breathes slowly, so a glance tells the board is alive.</summary>
    private void StartPulse() =>
        new Animation
        {
            { 0, 0.5, new Animation(v => StatusDot.Opacity = v, 1, 0.25, Easing.SinInOut) },
            { 0.5, 1, new Animation(v => StatusDot.Opacity = v, 0.25, 1, Easing.SinInOut) },
        }.Commit(StatusDot, PulseAnimation, length: 2400, repeat: () => true);

    private void ApplyLayout()
    {
        if (Width <= 0) return;

        // The hero drops tiles from the right as it narrows: the load gauges first, then the counts.
        ShowHeroTile(Machine, 4, Width >= 900, 1.7);
        ShowHeroTile(HeroAutomations, 3, Width >= 620);
        ShowHeroTile(HeroWorkspaces, 2, Width >= 480);

        var wide = Width >= WideWidth;
        if (_wide == wide) return;
        _wide = wide;

        Columns.ColumnDefinitions.Clear();
        if (wide)
        {
            Columns.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1.25, GridUnitType.Star)));
            Columns.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            Columns.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            Grid.SetColumn(ColAgents, 0);
            Grid.SetColumn(ColBoard, 1);
            Grid.SetColumn(ColFeed, 2);
            ColAgents.IsVisible = ColBoard.IsVisible = ColFeed.IsVisible = true;
        }
        else
        {
            Columns.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            Grid.SetColumn(ColAgents, 0);
            Grid.SetColumn(ColBoard, 0);
            Grid.SetColumn(ColFeed, 0);
            Show(_selected);
        }
        Segments.IsVisible = !wide;
    }

    private void ShowHeroTile(View tile, int column, bool visible, double stars = 1)
    {
        tile.IsVisible = visible;
        Hero.ColumnDefinitions[column].Width = visible ? new GridLength(stars, GridUnitType.Star) : new GridLength(0);
    }

    /// <summary>A completed workspace swiped left: it leaves the board.</summary>
    private void OnDismissCompleted(object? sender, EventArgs e)
    {
        if (sender is SwipeItemView item && (item.CommandParameter ?? item.BindingContext) is WorkspaceItem workspace)
            _vm.DismissCompleted(workspace);
    }

    private void OnSegment(object? sender, EventArgs e) =>
        Show(sender == SegBoard ? ColBoard : sender == SegFeed ? ColFeed : ColAgents);

    private void Show(View column)
    {
        _selected = column;
        ColAgents.IsVisible = column == ColAgents;
        ColBoard.IsVisible = column == ColBoard;
        ColFeed.IsVisible = column == ColFeed;
        foreach (var (button, col) in new[] { (SegAgents, ColAgents), (SegBoard, ColBoard), (SegFeed, ColFeed) })
        {
            var on = col == column;
            button.BackgroundColor = on ? Palette.Surface3 : Colors.Transparent;
            button.TextColor = on ? Palette.Text : Palette.Muted;
        }
    }

    protected override bool OnBackButtonPressed() => SheetHost.Dismiss(this) || base.OnBackButtonPressed();
}
