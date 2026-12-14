using Android.App;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.View;

namespace TabBoard;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        if (Window is { } window)
        {
            // Black behind the bars for the moment they show.
            window.SetStatusBarColor(Android.Graphics.Color.Black);
            window.SetNavigationBarColor(Android.Graphics.Color.Black);
        }
        HideSystemBars();
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        // A dialog or the keyboard can bring the bars back; hide them again once the board has focus.
        if (hasFocus) HideSystemBars();
    }

    /// <summary>A dashboard, edge to edge: the system bars stay out of the way until swiped in.</summary>
    private void HideSystemBars()
    {
        if (Window is not { } window) return;
        if (WindowCompat.GetInsetsController(window, window.DecorView) is not { } controller) return;
        controller.SystemBarsBehavior = WindowInsetsControllerCompat.BehaviorShowTransientBarsBySwipe;
        controller.Hide(WindowInsetsCompat.Type.SystemBars());
    }
}
