using System.Windows;

namespace CircuitSim.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string? fileToOpen = e.Args.Length > 0 ? e.Args[0] : null;
        var window = new MainWindow(fileToOpen);
        MainWindow = window;
        window.Show();
    }
}
