using Microsoft.UI.Xaml;

namespace WslCompact;

public partial class App : Application
{
    private Window? window;
    public App() => InitializeComponent();
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var command = Environment.GetCommandLineArgs().Skip(1).ToArray();
        if (command.Length > 0 && command[0] == "--compact")
        {
            Environment.Exit(Task.Run(() => Compaction.Worker(command)).GetAwaiter().GetResult());
            return;
        }
        window = new MainWindow();
        window.Activate();
    }
}
