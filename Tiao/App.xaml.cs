using System.Windows;

namespace Tiao
{
    public partial class App : Application
    {
        public const string Title = "TIAO Engineering";

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            DispatcherUnhandledException += (_, args) =>
            {
                Exception shown = args.Exception;
                while (shown is System.Reflection.TargetInvocationException && shown.InnerException != null)
                    shown = shown.InnerException; // XAML wraps the real error
                MessageBox.Show(shown.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
                args.Handled = true;
            };
        }
    }
}
