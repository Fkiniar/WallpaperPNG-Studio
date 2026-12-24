using RePKGStudio.Core;

namespace RePKGStudio.App;

static class Program
{
    [STAThread]
    static void Main()
    {
        AutoUpdater.CleanupOldBackups();
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
