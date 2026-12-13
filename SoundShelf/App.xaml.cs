using System.Windows;

namespace SoundShelf;

public partial class App : Application
{
	protected override void OnStartup(StartupEventArgs e)
	{
		DispatcherUnhandledException += (s, a) =>
		{
			MessageBox.Show(a.Exception.Message, "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
			a.Handled = true;
		};
		base.OnStartup(e);
	}
}
