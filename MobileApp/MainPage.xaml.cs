using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using MobileApp.Services;

namespace MobileApp
{
    public partial class MainPage : ContentPage
    {
        public MainPage()
        {
            InitializeComponent();
        }

        protected override bool OnBackButtonPressed()
        {
            var appState = IPlatformApplication.Current?.Services.GetService<AppStateService>();
            if (appState != null && appState.TryHandleHardwareBack())
            {
                return true;
            }

            return base.OnBackButtonPressed();
        }
    }
}
