namespace TabBoard.Views;

/// <summary>A thin rounded gauge, like a battery bar: a graphite track and a coloured fill.</summary>
public sealed class Meter : GraphicsView, IDrawable
{
    public static readonly BindableProperty ValueProperty =
        BindableProperty.Create(nameof(Value), typeof(double), typeof(Meter), 0.0, propertyChanged: Redraw);

    public static readonly BindableProperty FillColorProperty =
        BindableProperty.Create(nameof(FillColor), typeof(Color), typeof(Meter), Colors.White, propertyChanged: Redraw);

    public static readonly BindableProperty TrackColorProperty =
        BindableProperty.Create(nameof(TrackColor), typeof(Color), typeof(Meter), Color.FromArgb("#2A2A2E"), propertyChanged: Redraw);

    public Meter()
    {
        Drawable = this;
        HeightRequest = 6;
        BackgroundColor = Colors.Transparent;
    }

    /// <summary>0 to 1.</summary>
    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public Color FillColor
    {
        get => (Color)GetValue(FillColorProperty);
        set => SetValue(FillColorProperty, value);
    }

    public Color TrackColor
    {
        get => (Color)GetValue(TrackColorProperty);
        set => SetValue(TrackColorProperty, value);
    }

    private static void Redraw(BindableObject bindable, object oldValue, object newValue) => ((Meter)bindable).Invalidate();

    public void Draw(ICanvas canvas, RectF rect)
    {
        var radius = rect.Height / 2;
        canvas.FillColor = TrackColor;
        canvas.FillRoundedRectangle(rect, radius);

        var value = Math.Clamp(Value, 0, 1);
        if (value <= 0) return;
        // Never thinner than a dot, so a low reading still shows.
        var width = Math.Max(rect.Height, (float)(rect.Width * value));
        canvas.FillColor = FillColor;
        canvas.FillRoundedRectangle(new RectF(rect.X, rect.Y, width, rect.Height), radius);
    }
}
