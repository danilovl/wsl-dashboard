using System.Windows;

namespace WslDashboard.Views;

/// <summary>Settings dialog. Fields and translations come from the main window (its DataContext).</summary>
public partial class SettingsWindow : Window
{
    private readonly MainWindow _main;

    public SettingsWindow(MainWindow main)
    {
        InitializeComponent();
        _main = main;
        Owner = main;
        DataContext = main;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        // The dialog closes only when everything passed validation and was saved.
        if (_main.SaveSettings()) DialogResult = true;
    }
}
