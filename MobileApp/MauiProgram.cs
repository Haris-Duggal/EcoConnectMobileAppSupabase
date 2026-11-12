using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace MobileApp
{
    public static class MauiProgram
    {
        public static MauiApp CreateMauiApp()
        {
            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
                .ConfigureFonts(fonts =>
                {
                    fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                });

            builder.Services.AddMauiBlazorWebView();

#if DEBUG
            builder.Services.AddBlazorWebViewDeveloperTools();
            builder.Logging.AddDebug();
#endif

            var a = Assembly.GetExecutingAssembly();
            using var stream = a.GetManifestResourceStream("MobileApp.appsettings.json");
            if (stream != null)
            {
                var config = new ConfigurationBuilder().AddJsonStream(stream).Build();
                builder.Configuration.AddConfiguration(config);
            }
#if DEBUG
            using var devStream = a.GetManifestResourceStream("MobileApp.appsettings.Development.json");
            if (devStream != null)
            {
                var devConfig = new ConfigurationBuilder().AddJsonStream(devStream).Build();
                builder.Configuration.AddConfiguration(devConfig);
            }
#endif

            // ── HttpClient for EcoConnect API ──
            var baseUrl = builder.Configuration["ApiSettings:BaseUrl"] ?? "https://localhost:7082";
            
            builder.Services.AddSingleton(sp =>
            {
                var handler = new HttpClientHandler();
#if DEBUG
                // Trust the dev self-signed certificate
                handler.ServerCertificateCustomValidationCallback = (_, _, _, _) => true;
#endif
                var client = new HttpClient(handler);
                client.BaseAddress = new Uri(baseUrl);
                return client;
            });

            // ── Storage & Auth Services ──
            builder.Services.AddSingleton<global::IServices.ISecureStorageService, MobileApp.Services.SecureStorageService>();
            builder.Services.AddSingleton<global::IServices.IAuthService, global::Services.AuthService>();

            // ── Feature Services ──
            builder.Services.AddScoped<global::IServices.IFeedService, global::Services.FeedService>();
            builder.Services.AddScoped<global::IServices.ITourService, global::Services.TourService>();
            builder.Services.AddScoped<global::IServices.IBookingService, global::Services.BookingService>();
            builder.Services.AddScoped<global::IServices.ITouristService, global::Services.TouristService>();
            builder.Services.AddScoped<global::IServices.IGoogleAuthService, MobileApp.Services.GoogleAuthService>();
            builder.Services.AddScoped<global::IServices.IAgencyDashboardService, global::Services.AgencyDashboardService>();
            builder.Services.AddScoped<global::IServices.IAgencyService, global::Services.AgencyService>();
            builder.Services.AddScoped<global::IServices.IScheduleService, global::Services.ScheduleService>();
            builder.Services.AddSingleton<MobileApp.Services.AppStateService>();

            // ── Chat Services ──
            builder.Services.AddSingleton<global::Services.LocalChatDbService>();
            builder.Services.AddScoped<global::IServices.IChatHubClient, global::Services.ChatHubClient>();
            builder.Services.AddScoped<global::IServices.IChatService, global::Services.ChatService>();

            return builder.Build();
        }
    }
}
