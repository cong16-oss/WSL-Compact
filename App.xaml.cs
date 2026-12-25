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
        if (command.Length > 0 && command[0] == "--compact")
        {
            Environment.Exit(Task.Run(() => Compaction.Worker(command)).GetAwaiter().GetResult());
            return;
        }
        // Setup checks this name so that it never replaces or removes the app while a disk is being compacted.
        try { running = new Mutex(false, "WslCompact.Running"); }
        catch (UnauthorizedAccessException) { } // Another instance with higher privileges already holds it.
        window = new MainWindow();
        window.Activate();
    }
}
