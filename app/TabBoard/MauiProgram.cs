using Microsoft.Extensions.Logging;
using TabBoard.Core.Client;
using TabBoard.Services;
using TabBoard.ViewModels;
using TabBoard.Views;

namespace TabBoard;

public static class MauiProgram
{
    private const string DeviceIdKey = "deviceId";

    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("Inter-Light.ttf", "InterLight");
                fonts.AddFont("Inter-Regular.ttf", "InterRegular");
                fonts.AddFont("Inter-Medium.ttf", "InterMedium");
                fonts.AddFont("Inter-SemiBold.ttf", "InterSemiBold");
                fonts.AddFont("InterDisplay-Thin.ttf", "InterDisplayThin");
                fonts.AddFont("InterDisplay-Light.ttf", "InterDisplayLight");
            });

#if ANDROID
        // Text fields sit in graphite wells (Styles.xaml, Field): drop Android's underline.
        Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping("NoUnderline", (h, _) => h.PlatformView.Background = null);
        Microsoft.Maui.Handlers.EditorHandler.Mapper.AppendToMapping("NoUnderline", (h, _) => h.PlatformView.Background = null);
#endif

        var services = builder.Services;
        services.AddSingleton(_ => CreateIdentity());
        services.AddSingleton<IPairingStore, MauiPairingStore>();
        services.AddSingleton<DiscoveryService>();
        services.AddSingleton<ConnectionService>();
        services.AddSingleton<Dialogs>();
        services.AddSingleton<ActionRunner>();

        services.AddSingleton<AppShell>();
        services.AddSingleton<ConnectViewModel>();
        services.AddSingleton<DashboardViewModel>();
        services.AddTransient<AgentViewModel>();
        services.AddTransient<ConnectPage>();
        services.AddTransient<DashboardPage>();
        services.AddTransient<AgentPage>();

#if DEBUG
        builder.Logging.AddDebug();
#endif
        return builder.Build();
    }

    /// <summary>A random id kept for this install, and the tablet's own name, as the PC lists it.</summary>
    private static DeviceIdentity CreateIdentity()
    {
        var id = Preferences.Default.Get<string?>(DeviceIdKey, null);
        if (string.IsNullOrEmpty(id))
        {
            id = Guid.NewGuid().ToString("N");
            Preferences.Default.Set(DeviceIdKey, id);
        }
        var name = DeviceInfo.Current.Name;
        if (string.IsNullOrWhiteSpace(name)) name = $"{DeviceInfo.Current.Manufacturer} {DeviceInfo.Current.Model}".Trim();
        return new DeviceIdentity(id, string.IsNullOrWhiteSpace(name) ? "Tablet" : name);
    }
}
