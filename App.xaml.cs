using System;
using System.Windows;
using System.Windows.Threading;

namespace FotoLabek
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            DispatcherUnhandledException += App_DispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
        }

        private void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            var inner = e.Exception.InnerException != null ? $"\n\nSzczegół:\n{e.Exception.InnerException.Message}" : "";
            MessageBox.Show($"Wystąpił błąd aplikacji:\n{e.Exception.Message}{inner}\n\nŚlad:\n{e.Exception.StackTrace}", 
                            "Foto labek PRO v4.0 - Błąd", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }

        private void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            if (e.ExceptionObject is Exception ex)
            {
                MessageBox.Show($"Błąd krytyczny:\n{ex.Message}", 
                                "Foto labek PRO v4.0 - Błąd krytyczny", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
