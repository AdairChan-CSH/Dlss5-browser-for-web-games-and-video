using System.Diagnostics;
using System.Text;

namespace Dlss5HighNr;

/// <summary>
/// Controls the desktop DLSS High NR filter (dlss-filter.exe) alongside the WebView2 game.
/// The filter captures the desktop with Desktop Duplication and applies Streamline / DLSS / NIS
/// scaling with the requested noise-reduction strength.
/// </summary>
internal sealed class DlssFilterController : IDisposable
{
    public enum FilterMode { Dlss, Nis, Builtin }

    private readonly AppSettings _set;
    private readonly System.Windows.Forms.Timer _watchdog = new() { Interval = 1500 };
    private readonly System.Windows.Forms.Timer _restart = new() { Interval = 450 };
    private Process? _proc;
    private bool _wantRunning;
    private bool _autoFallbackTried;
    private string _exePath = "";

    public event Action? StateChanged;
    public event Action<string>? Message;

    public DlssFilterController(AppSettings set)
    {
        _set = set;
        _exePath = FindFilter();
        _watchdog.Tick += (_, _) => CheckProcess();
        _restart.Tick += (_, _) =>
        {
            _restart.Stop();
            if (_wantRunning) Launch();
        };
    }

    public bool IsRunning => _proc is { HasExited: false };
    public bool Enabled => _wantRunning;
    public double Nr => Math.Clamp(_set.NrStrength, 0, 1);
    public FilterMode Mode { get; set; } = FilterMode.Dlss;
    public string ExePath => _exePath;
    public string? LastError { get; private set; }

    public bool LocateFilter()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Locate dlss-filter.exe",
            Filter = "DLSS filter (dlss-filter.exe)|dlss-filter.exe|All files (*.*)|*.*",
            FileName = "dlss-filter.exe",
            InitialDirectory = string.IsNullOrEmpty(_exePath) ? "" : Path.GetDirectoryName(_exePath),
        };
        if (dlg.ShowDialog() != DialogResult.OK) return false;
        _exePath = dlg.FileName;
        return File.Exists(_exePath);
    }

    public void SetNr(double value, bool restartNow = true)
    {
        double nr = Math.Clamp(Math.Round(value, 2), 0, 1);
        if (Math.Abs(nr - _set.NrStrength) < 0.005) return;
        _set.NrStrength = nr;
        StateChanged?.Invoke();
        if (_wantRunning && restartNow) QueueRestart();
    }

    public void SetMode(FilterMode mode)
    {
        if (Mode == mode) return;
        Mode = mode;
        _autoFallbackTried = false;
        StateChanged?.Invoke();
        if (_wantRunning) QueueRestart();
    }

    public void Toggle()
    {
        if (_wantRunning) Stop();
        else Start();
    }

    public void Start()
    {
        _wantRunning = true;
        _autoFallbackTried = false;
        Launch();
        _watchdog.Start();
        StateChanged?.Invoke();
    }

    public void Stop()
    {
        _wantRunning = false;
        _restart.Stop();
        KillProcess();
        _watchdog.Stop();
        StateChanged?.Invoke();
    }

    private void QueueRestart()
    {
        _restart.Stop();
        _restart.Start();
    }

    private void Launch()
    {
        KillProcess();

        if (string.IsNullOrEmpty(_exePath) || !File.Exists(_exePath))
        {
            _exePath = FindFilter();
        }
        if (string.IsNullOrEmpty(_exePath) || !File.Exists(_exePath))
        {
            _wantRunning = false;
            LastError = "dlss-filter.exe not found. Use menu → DLSS High NR → Locate dlss-filter.exe.";
            Message?.Invoke(LastError);
            StateChanged?.Invoke();
            return;
        }

        string dir = Path.GetDirectoryName(_exePath)!;
        string modeArg = Mode switch
        {
            FilterMode.Dlss => "dlss",
            FilterMode.Nis => "nis",
            _ => "builtin",
        };

        var psi = new ProcessStartInfo
        {
            FileName = _exePath,
            WorkingDirectory = dir,
            Arguments = $"--mode {modeArg} --nr {Nr.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}",
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        try
        {
            string logBefore = Path.Combine(dir, "dlss-filter.log");
            DateTime logStamp = File.Exists(logBefore) ? File.GetLastWriteTimeUtc(logBefore) : DateTime.MinValue;
            _proc = Process.Start(psi);
            LastError = null;
            _ = CheckUnsupportedGpuAsync(logBefore, logStamp);
            Log.Write($"dlss filter start: {psi.Arguments} ({_exePath})");
            Message?.Invoke($"DLSS High NR {Nr:0.00} · {modeArg.ToUpperInvariant()} started");
        }
        catch (Exception ex)
        {
            _wantRunning = false;
            LastError = ex.Message;
            Log.Write("dlss filter start failed: " + ex);
            Message?.Invoke("Could not start DLSS filter: " + ex.Message);
        }
        StateChanged?.Invoke();
    }

    /// <summary>
    /// The bundled filter falls back to NIS when the GPU has no Tensor Cores. Detect that in its
    /// log and relaunch in NIS mode so High NR still works on GTX / non-RTX systems.
    /// </summary>
    private async Task CheckUnsupportedGpuAsync(string logPath, DateTime stampBefore)
    {
        try
        {
            await Task.Delay(12_000);
            if (!_wantRunning || !IsRunning || Mode != FilterMode.Dlss || _autoFallbackTried) return;
            if (!File.Exists(logPath) || File.GetLastWriteTimeUtc(logPath) <= stampBefore) return;
            string text;
            using (var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sr = new StreamReader(fs, Encoding.UTF8))
                text = sr.ReadToEnd();

            if (text.Contains("DLSS is not supported on this GPU", StringComparison.OrdinalIgnoreCase))
            {
                _autoFallbackTried = true;
                Mode = FilterMode.Nis;
                Log.Write("dlss filter: GPU has no DLSS support, switching to NIS High NR");
                Message?.Invoke("RTX/Tensor Core DLSS unavailable — using NIS High NR instead");
                Launch();
            }
        }
        catch { /* log not ready yet - ignore */ }
    }

    private void CheckProcess()
    {
        if (!_wantRunning) return;
        if (_proc is null || _proc.HasExited)
        {
            Log.Write("dlss filter exited unexpectedly; restarting");
            Launch();
        }
    }

    private void KillProcess()
    {
        try
        {
            if (_proc != null && !_proc.HasExited)
            {
                _proc.Kill(true);
                _proc.WaitForExit(1500);
            }
        }
        catch { }
        finally
        {
            try { _proc?.Dispose(); } catch { }
            _proc = null;
        }
    }

    public static string FindFilter()
    {
        var candidates = new List<string>();

        // 1. Next to the app / dist folder or 1-3 folders up (project lives in dlss5highernr\Dlss5HighNr)
        string baseDir = AppContext.BaseDirectory;
        for (int i = 0; i < 4; i++)
        {
            candidates.Add(Path.Combine(baseDir, "dlss-filter.exe"));
            baseDir = Path.GetDirectoryName(baseDir.TrimEnd(Path.DirectorySeparatorChar)) ?? "";
            if (string.IsNullOrEmpty(baseDir)) break;
        }

        // 2. Well-known Desktop / Documents locations
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        candidates.Add(Path.Combine(desktop, "dlss5highernr", "dlss-filter.exe"));
        candidates.Add(Path.Combine(desktop, "dlss5highernr", "Dlss5HighNr", "dlss-filter.exe"));
        candidates.Add(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "CAPCOM", "dlss5highernr", "dlss-filter.exe"));

        return candidates.FirstOrDefault(File.Exists) ?? "";
    }

    public static string? FindFilterLog()
    {
        string exe = FindFilter();
        if (string.IsNullOrEmpty(exe)) return null;
        string p = Path.Combine(Path.GetDirectoryName(exe)!, "dlss-filter.log");
        return File.Exists(p) ? p : null;
    }

    public void Dispose()
    {
        Stop();
        _watchdog.Dispose();
        _restart.Dispose();
    }
}
