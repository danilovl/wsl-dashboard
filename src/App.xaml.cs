using System.IO;
using System.Windows;

namespace WslDashboard;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // "--screenshots <folder>": save pictures of every page with demo data and exit.
        // (Views.MainWindow, because inside Application the plain name means the MainWindow property.)
        if (e.Args.Length >= 2 && e.Args[0] == "--screenshots")
            Views.MainWindow.ScreenshotDir = Path.GetFullPath(e.Args[1]);
        // "--background": start hidden in the tray (used by "Start with Windows").
        else if (e.Args.Contains("--background"))
            Views.MainWindow.StartInBackground = true;
        base.OnStartup(e);
    }
}
