namespace MotrivexStudio;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        using var splash = new BrandForm(true);
        splash.Show();
        splash.Refresh();

        using var workbench = new WheelWorkbench();
        workbench.Shown += (_, _) => splash.Close();
        Application.Run(workbench);
    }
}
