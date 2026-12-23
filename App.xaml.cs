using System.Windows;
using ImaraBankATM.Data;

namespace ImaraBankATM;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DatabaseManager.InitializeDatabase();

        var mainWindow = new MainWindow();
        mainWindow.Show();
    }
}
