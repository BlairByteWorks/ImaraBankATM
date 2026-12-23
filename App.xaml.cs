using System.Windows;
using ImaraBankATM.Data;
using ImaraBankATM.Services;

namespace ImaraBankATM;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DatabaseManager.InitializeDatabase();
        ThemeManager.InitializeSavedTheme();

        var mainWindow = new MainWindow();
        mainWindow.Show();
    }
}
