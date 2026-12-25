using Microsoft.UI.Xaml;

namespace WslCompact;

public partial class App : Application
{
    private Window? window;
    private Mutex? running;
    public App() => InitializeComponent();
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var command = Environment.GetCommandLineArgs().Skip(1).ToArray();
        // Setup looks for this name and does not continue while the app or its elevated worker is running.
        try { running = new Mutex(false, "WslCompact.Running"); }
        catch (UnauthorizedAccessException) { } // Another instance with higher privileges already holds it.
        if (command.Length > 0 && command[0] == "--compact")
        {
            Environment.Exit(Task.Run(() => Compaction.Worker(command)).GetAwaiter().GetResult());
            return;
        }
        window = new MainWindow();
        window.Activate();
    }
}
