using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Threading;

namespace iStick;

public partial class App : Application
{
    private Window? errorWindow;
    private Mutex? instanceMutex;
    private AppHost? host;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        instanceMutex = new Mutex(true, @"Local\iStick.SingleInstance", out bool isFirst);
        if (!isFirst)
        {
            // Ask the running instance to show its Notes Manager instead of starting a second copy.
            if (NativeHost.SignalRunningInstance()) Environment.Exit(0);
            ShowError("iStick is already running but did not respond. Use its tray icon, or end the iStick process and try again.");
            return;
        }

        bool background = Environment.GetCommandLineArgs().Contains("--background", StringComparer.OrdinalIgnoreCase);
        try
        {
            host = new AppHost(new NoteStore(NoteStore.DefaultPath));
            host.Start(background);
        }
        catch (Exception ex)
        {
            ShowError($"Could not start iStick. Your notes have not been deleted.\n\n{ex.Message}");
        }
    }

    private void ShowError(string message)
    {
        errorWindow = new Window
        {
            Title = "iStick",
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24) }
        };
        errorWindow.Activate();
    }
}
