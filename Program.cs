using System.Runtime.InteropServices;

namespace FifineAm8Control;

internal static class Program
{
    public const int HWND_BROADCAST = 0xFFFF;
    public static readonly uint WM_SHOW_FIFINE_AM8 = RegisterWindowMessage("WM_SHOW_FIFINE_AM8_CONTROL");

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, "Local\\FifineAm8Control_SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            // Existing instance is already running (likely in tray) — bring it to front
            PostMessage((IntPtr)HWND_BROADCAST, WM_SHOW_FIFINE_AM8, IntPtr.Zero, IntPtr.Zero);
            return;
        }

        ApplicationConfiguration.Initialize();

        Application.ThreadException += (_, e) => LogCrash("UI ThreadException", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            LogCrash("UnhandledException", e.ExceptionObject as Exception);

        bool startMinimized = args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        Application.Run(new MainForm(startMinimized));
    }

    private static void LogCrash(string kind, Exception? ex)
    {
        try
        {
            var path = Path.Combine(AppSettings.AppDataDir, "debug.log");
            File.AppendAllText(path, $"[{DateTime.Now:HH:mm:ss.fff}] [FATAL:{kind}] {ex}{Environment.NewLine}");
        }
        catch { }
    }
}
