using Microsoft.Maui.Controls.Shapes;
using TabBoard.ViewModels;

namespace TabBoard.Views;

/// <summary>
/// The app's own alert, confirm, prompt and choice sheet: a graphite card over a dimmed board,
/// in place of the platform dialogs, so they match the rest of the app. It is drawn inside the page
/// (see <see cref="SheetHost"/>), not in a window of its own, so the board stays full-screen.
/// Resolves to the pressed button's text, the typed text for a prompt, or null when dismissed.
/// </summary>
public sealed class Sheet : Grid
{
    public enum Kind { Primary, Secondary, Ghost }

    public sealed record Choice(string Text, Kind Kind, string? Result = null);

    private readonly TaskCompletionSource<string?> _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Border _card;
    private readonly Entry? _entry;
    private readonly string? _acceptText;
    private bool _closing;

    public Sheet(string title, string? message, IReadOnlyList<Choice> choices, bool stacked = false,
        string? placeholder = null, int maxLength = -1, Keyboard? keyboard = null, string? initial = null, string? acceptText = null)
    {
        BackgroundColor = Color.FromRgba(0, 0, 0, 0.78);
        _acceptText = acceptText;

        var body = new VerticalStackLayout { Spacing = 12 };
        body.Add(new Label { Text = title, FontFamily = "InterDisplayLight", FontSize = 26, LineBreakMode = LineBreakMode.WordWrap });
        if (!string.IsNullOrWhiteSpace(message))
            body.Add(new Label { Text = message, TextColor = Palette.Muted, FontSize = 15, LineHeight = 1.2, LineBreakMode = LineBreakMode.WordWrap });

        if (acceptText is not null)
        {
            _entry = new Entry
            {
                Placeholder = placeholder,
                Text = initial ?? "",
                Keyboard = keyboard ?? Keyboard.Default,
                MaxLength = maxLength > 0 ? maxLength : int.MaxValue,
                ReturnType = ReturnType.Done,
            };
            _entry.Completed += (_, _) => _ = CloseAsync(_entry.Text ?? "");
            body.Add(new Border
            {
                BackgroundColor = Palette.Surface2,
                StrokeShape = new RoundRectangle { CornerRadius = 14 },
                Padding = new Thickness(14, 0),
                Margin = new Thickness(0, 10, 0, 0),
                Content = _entry,
            });
        }

        body.Add(stacked ? StackedButtons(choices) : RowButtons(choices));

        _card = new Border
        {
            BackgroundColor = Color.FromArgb("#161618"),
            StrokeShape = new RoundRectangle { CornerRadius = 26 },
            Padding = new Thickness(32, 28, 32, 24),
            Margin = new Thickness(24),
            MaximumWidthRequest = 560,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Opacity = 0,
            Scale = 0.96,
            Content = body,
        };
        // A sheet that types sits high, so the keyboard does not cover its buttons.
        if (acceptText is not null)
        {
            _card.VerticalOptions = LayoutOptions.Start;
            _card.Margin = new Thickness(24, 72, 24, 24);
        }
        // Taps on the card stay on the card; taps on the dimmed board dismiss.
        _card.GestureRecognizers.Add(new TapGestureRecognizer());

        GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => Dismiss()) });
        Add(_card);
        Opacity = 0;
    }

    public Task<string?> Result => _done.Task;

    private View RowButtons(IReadOnlyList<Choice> choices)
    {
        var row = new HorizontalStackLayout { Spacing = 10, HorizontalOptions = LayoutOptions.End, Margin = new Thickness(0, 18, 0, 0) };
        foreach (var c in choices) row.Add(MakeButton(c));
        return row;
    }

    private View StackedButtons(IReadOnlyList<Choice> choices)
    {
        var stack = new VerticalStackLayout { Spacing = 8, Margin = new Thickness(0, 14, 0, 0) };
        foreach (var c in choices)
        {
            var b = MakeButton(c);
            b.HorizontalOptions = LayoutOptions.Fill;
            b.HeightRequest = 52;
            b.CornerRadius = 16;
            stack.Add(b);
        }
        return stack;
    }

    private Button MakeButton(Choice c)
    {
        var button = new Button { Text = c.Text, MinimumWidthRequest = 96 };
        switch (c.Kind)
        {
            case Kind.Primary:
                button.BackgroundColor = Palette.Accent;
                button.TextColor = Colors.White;
                break;
            case Kind.Ghost:
                button.BackgroundColor = Colors.Transparent;
                button.TextColor = Palette.Muted;
                break;
            default:
                button.BackgroundColor = Palette.Surface3;
                button.TextColor = Palette.Text;
                break;
        }
        var result = c.Result;
        button.Clicked += (_, _) => _ = CloseAsync(_entry is not null && c.Text == _acceptText ? _entry.Text ?? "" : result);
        return button;
    }

    /// <summary>Fades the sheet in once it is on the page.</summary>
    public async Task ShowAsync()
    {
        await Task.WhenAll(this.FadeToAsync(1, 140, Easing.CubicOut), _card.FadeToAsync(1, 160, Easing.CubicOut), _card.ScaleToAsync(1, 180, Easing.CubicOut));
        _entry?.Focus();
    }

    /// <summary>Closes as if cancelled (the back button, a tap outside).</summary>
    public void Dismiss() => _ = CloseAsync(null);

    private async Task CloseAsync(string? result)
    {
        if (_closing) return;
        _closing = true;
        _entry?.Unfocus();
        await this.FadeToAsync(0, 120, Easing.CubicIn);
        (Parent as Layout)?.Remove(this);
        _done.TrySetResult(result);
    }
}

/// <summary>
/// Gives a page a top layer for sheets: its content is wrapped once, at construction, in a grid
/// the sheets are added to. Pages forward the back button here so it closes a sheet first.
/// </summary>
public static class SheetHost
{
    private sealed class Layer : Grid;

    public static void Attach(ContentPage page)
    {
        if (page.Content is Layer) return;
        var content = page.Content;
        page.Content = null;
        var layer = new Layer();
        if (content is not null) layer.Add(content);
        page.Content = layer;
    }

    public static async Task<string?> ShowAsync(Page page, Sheet sheet)
    {
        if (page is not ContentPage content) throw new InvalidOperationException("Sheets need a ContentPage.");
        Attach(content);
        ((Layer)content.Content).Add(sheet);
        await sheet.ShowAsync();
        return await sheet.Result;
    }

    /// <summary>Closes the top sheet; false when none is open.</summary>
    public static bool Dismiss(ContentPage page)
    {
        if (page.Content is not Layer layer || layer.Children.OfType<Sheet>().LastOrDefault() is not { } sheet) return false;
        sheet.Dismiss();
        return true;
    }
}
