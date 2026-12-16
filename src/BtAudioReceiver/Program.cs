using System.Windows.Forms;

namespace BtAudioReceiver;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(true, @"Local\BtAudioReceiver.SingleInstance", out bool firstInstance);
        if (!firstInstance)
        {
            MessageBox.Show("Bluetooth Audio Receiver is already running. Look for its icon in the system tray.",
                "Bluetooth Audio Receiver", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            MessageBox.Show("This app needs Windows 11, or Windows 10 version 2004 or later.",
                "Bluetooth Audio Receiver", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        Log.Init();
        Log.Info($"Starting v{Application.ProductVersion} on {Environment.OSVersion}");

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Error("UI thread exception", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Unhandled exception", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error("Unobserved task exception", e.Exception); e.SetObserved(); };

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.Run(new TrayApp());
        Log.Info("Exited");
    }
}
