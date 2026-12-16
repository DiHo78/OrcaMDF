// PROTOTYPE (branch prototype/wpf-viewer): throwaway code, never merges.
using System.Windows;

namespace OrcaMDF.ViewerPrototype
{
	public partial class App : Application
	{
		public App()
		{
			DispatcherUnhandledException += (s, e) =>
			{
				MessageBox.Show(e.Exception.ToString(), "Prototype error");
				e.Handled = true;
			};
		}
	}
}
