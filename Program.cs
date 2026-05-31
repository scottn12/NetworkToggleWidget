using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Text;

namespace NetworkToggleWidget;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write(e.ExceptionObject as Exception);
        Application.ThreadException += (_, e) => Log.Write(e.Exception);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        ApplicationConfiguration.Initialize();
        using var app = new TrayApp();
        Application.Run();
    }
}

internal static class Log
{
    public static readonly string FilePath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NetworkToggleWidget", "log.txt");

    public static void Write(Exception? ex)
    {
        if (ex is null) return;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
            File.AppendAllText(FilePath, $"[{DateTime.Now:O}] {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { /* logging must never throw */ }
    }
}

internal sealed class TrayApp : IDisposable
{
    private const string EthernetName = "Ethernet";
    private const string WiFiName = "Wi-Fi";
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(5);

    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _statusItem;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly System.Windows.Forms.Timer _busyTimer;
    private readonly Icon _ethernetIcon;
    private readonly Icon _wifiIcon;
    private readonly Icon _switchingIcon;
    private readonly Icon _unknownIcon;

    private int _busy; // 0 = idle, 1 = switching (Interlocked-guarded)
    private string _busyLabel = "Switching";
    private int _busyTick;

    public TrayApp()
    {
        _ethernetIcon = LoadIcon("ethernet.ico") ?? SystemIcons.Shield;
        _wifiIcon = LoadIcon("wifi.ico") ?? SystemIcons.Information;
        _switchingIcon = LoadIcon("switch.ico") ?? SystemIcons.Question;
        _unknownIcon = SystemIcons.Warning;

        _statusItem = new ToolStripMenuItem("Checking...") { Enabled = false };
        _menu = new ContextMenuStrip();
        _menu.Items.Add(_statusItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Toggle (Ethernet \u2194 Wi-Fi)", null, (_, _) => ToggleAsync());
        _menu.Items.Add("Force Ethernet", null, (_, _) => ForceAsync(ethernet: true));
        _menu.Items.Add("Force Wi-Fi", null, (_, _) => ForceAsync(ethernet: false));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Refresh", null, (_, _) => Refresh());
        _menu.Items.Add("Open log folder", null, (_, _) => OpenLogFolder());
        _menu.Items.Add("Exit", null, (_, _) => Application.Exit());

        _icon = new NotifyIcon
        {
            Visible = true,
            ContextMenuStrip = _menu,
            Icon = _unknownIcon,
            Text = "Network Toggle"
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ToggleAsync();
        };

        _timer = new System.Windows.Forms.Timer { Interval = (int)RefreshInterval.TotalMilliseconds };
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();

        _busyTimer = new System.Windows.Forms.Timer { Interval = 350 };
        _busyTimer.Tick += (_, _) => TickBusy();

        _menu.Opening += (_, _) => SetMenuEnabled(_busy == 0);

        Refresh();
    }

    private static Icon? LoadIcon(string fileName)
    {
        try
        {
            var path = System.IO.Path.Combine(AppContext.BaseDirectory, "assets", fileName);
            if (File.Exists(path)) return new Icon(path);
            var resName = $"NetworkToggleWidget.assets.{fileName}";
            using var stream = typeof(TrayApp).Assembly.GetManifestResourceStream(resName);
            return stream is null ? null : new Icon(stream);
        }
        catch (Exception ex) { Log.Write(ex); return null; }
    }

    private async void ToggleAsync()
    {
        var ethUp = IsUp(EthernetName);
        var wifiUp = IsUp(WiFiName);
        if (ethUp)
            await RunSwitch(WiFiName, () => SwitchTo(enable: WiFiName, disable: EthernetName));
        else if (wifiUp)
            await RunSwitch(EthernetName, () => SwitchTo(enable: EthernetName, disable: WiFiName));
        else
            await RunSwitch(EthernetName, () => SetEnabled(EthernetName, true));
    }

    private async void ForceAsync(bool ethernet)
    {
        if (ethernet)
            await RunSwitch(EthernetName, () => SwitchTo(enable: EthernetName, disable: WiFiName));
        else
            await RunSwitch(WiFiName, () => SwitchTo(enable: WiFiName, disable: EthernetName));
    }

    private async Task RunSwitch(string targetName, Action work)
    {
        // Atomic gate: ignore re-entry while a switch is in flight.
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;
        try
        {
            _timer.Stop();
            _busyLabel = $"Switching to {targetName}";
            _busyTick = 0;
            _icon.Icon = _switchingIcon;
            _statusItem.Text = _busyLabel + "...";
            _icon.Text = Truncate(_busyLabel + "...", 63);
            _busyTimer.Start();

            await Task.Run(work);
        }
        catch (Exception ex) { ShowError(ex); }
        finally
        {
            _busyTimer.Stop();
            Interlocked.Exchange(ref _busy, 0);
            Refresh();
            _timer.Start();
        }
    }

    private void TickBusy()
    {
        _busyTick = (_busyTick + 1) % 4;
        var dots = new string('.', _busyTick);
        var text = _busyLabel + dots;
        _statusItem.Text = text;
        _icon.Text = Truncate(text, 63);
    }

    private void SetMenuEnabled(bool enabled)
    {
        foreach (ToolStripItem item in _menu.Items)
        {
            if (item is ToolStripSeparator) continue;
            if (ReferenceEquals(item, _statusItem)) continue; // status item stays disabled
            // Always allow Exit and Open log folder.
            if (item.Text is "Exit" or "Open log folder") { item.Enabled = true; continue; }
            item.Enabled = enabled;
        }
    }

    private static void SwitchTo(string enable, string disable)
    {
        // Enable target first so we don't lose connectivity mid-flip.
        SetEnabled(enable, true);
        SetEnabled(disable, false);
    }

    private static void SetEnabled(string adapterName, bool enabled)
    {
        var verb = enabled ? "Enable-NetAdapter" : "Disable-NetAdapter";
        var psName = adapterName.Replace("'", "''");
        var script = $"{verb} -Name '{psName}' -Confirm:$false -ErrorAction Stop";
        RunPowerShell(script);
    }

    private static void RunPowerShell(string script)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"{script.Replace("\"", "\\\"")}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var p = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start powershell.exe");
        var stderr = p.StandardError.ReadToEnd();
        var stdout = p.StandardOutput.ReadToEnd();
        p.WaitForExit(20_000);
        if (p.ExitCode != 0)
        {
            var msg = new StringBuilder();
            msg.Append("PowerShell exited with code ").Append(p.ExitCode);
            if (!string.IsNullOrWhiteSpace(stderr)) msg.AppendLine().Append(stderr.Trim());
            if (!string.IsNullOrWhiteSpace(stdout)) msg.AppendLine().Append(stdout.Trim());
            throw new InvalidOperationException(msg.ToString());
        }
    }

    private static bool IsUp(string adapterName)
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (string.Equals(nic.Name, adapterName, StringComparison.OrdinalIgnoreCase))
                return nic.OperationalStatus == OperationalStatus.Up;
        }
        return false;
    }

    private void Refresh()
    {
        if (_busy != 0) return; // don't fight the busy indicator
        try
        {
            var ethUp = IsUp(EthernetName);
            var wifiUp = IsUp(WiFiName);
            string label;
            Icon icon;
            if (ethUp && !wifiUp) { label = "Active: Ethernet"; icon = _ethernetIcon; }
            else if (wifiUp && !ethUp) { label = "Active: Wi-Fi"; icon = _wifiIcon; }
            else if (ethUp && wifiUp) { label = "Active: Both (!)"; icon = _ethernetIcon; }
            else { label = "Active: None"; icon = _unknownIcon; }

            _statusItem.Text = label;
            _icon.Text = Truncate($"Network Toggle \u2014 {label}", 63);
            _icon.Icon = icon;
        }
        catch (Exception ex)
        {
            Log.Write(ex);
            _statusItem.Text = "Error: " + ex.Message;
            _icon.Icon = _unknownIcon;
        }
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

    private void ShowError(Exception ex)
    {
        Log.Write(ex);
        _icon.BalloonTipTitle = "Network Toggle";
        _icon.BalloonTipText = Truncate(ex.Message, 255);
        _icon.ShowBalloonTip(4000);
    }

    private static void OpenLogFolder()
    {
        try
        {
            var dir = System.IO.Path.GetDirectoryName(Log.FilePath)!;
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
        }
        catch (Exception ex) { Log.Write(ex); }
    }

    public void Dispose()
    {
        _timer.Dispose();
        _busyTimer.Dispose();
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        _ethernetIcon.Dispose();
        _wifiIcon.Dispose();
        _switchingIcon.Dispose();
    }
}
