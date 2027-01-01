using System.Threading;

namespace Dlss5HighNr;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, @"Local\Dlss5HighNr.SingleInstance", out bool fresh);

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        AppMode.SelfTest = args.Any(a => a.Equals("--selftest", StringComparison.OrdinalIgnoreCase));
        AppMode.StartUrl = args.FirstOrDefault(a =>
            !a.StartsWith("--", StringComparison.Ordinal) &&
            (a.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
             a.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
             a.Contains('.') && !a.Contains(' ')));

        if (!fresh && !AppMode.SelfTest)
        {
            MessageBox.Show(AppSettings.AppTitle + " is already running.", AppSettings.AppTitle,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Application.Run(new MainForm());
    }
}
