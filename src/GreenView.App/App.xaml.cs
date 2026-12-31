using System.Runtime.InteropServices;
using System.Windows;

namespace GreenView;

public partial class App : System.Windows.Application
{
    private Mutex? _mutex;
    internal AppStore Store { get; } = new();
    internal SystemProxy Proxy { get; private set; } = null!;
    internal FilterService? Filter { get; private set; }
    internal bool DevMode { get; private set; }
    private System.Windows.Forms.NotifyIcon? _tray;
    private MainWindow? _main;
    private WarningWindow? _warning;
    private DateTime _lastWarnAt = DateTime.MinValue;
    private string _lastWarnHost = "";

    protected override void OnStartup(StartupEventArgs e)
    {
        if (e.Args.Any(a => a.Equals("--self-check", StringComparison.OrdinalIgnoreCase)))
        {
            AttachConsole(-1);
            Shutdown(SelfCheck.Run());
            return;
        }

        if (e.Args.Any(a => a.Equals("--hosts-on", StringComparison.OrdinalIgnoreCase)))
        {
            Shutdown(ApplyHostsFromStore() ? 0 : 1);
            return;
        }

        if (e.Args.Any(a => a.Equals("--hosts-off", StringComparison.OrdinalIgnoreCase)))
        {
            Shutdown(ClearHosts() ? 0 : 1);
            return;
        }

        _mutex = new Mutex(true, "GreenView.SingleInstance", out var created);
        if (!created)
        {
            System.Windows.MessageBox.Show("绿色访问已经在运行。", "绿色访问");
            Shutdown();
            return;
        }

        DevMode = e.Args.Any(a => a.Equals("--dev", StringComparison.OrdinalIgnoreCase));
        Proxy = new SystemProxy(Store);
        Proxy.RecoverIfNeeded();

        if (!Store.HasPassword && !AskNewPassword())
        {
            Shutdown();
            return;
        }

        Autostart.Apply(Store.State.AutoStart);
        BuildTray();
        ApplyProtection(Store.State.ProtectionEnabled);
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (Proxy is not null)
            StopProtection();
        if (_tray is not null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        _mutex?.ReleaseMutex();
        base.OnExit(e);
    }

    internal bool Unlock()
    {
        var dialog = new PasswordWindow("请输入管理密码");
        return dialog.ShowDialog() == true && Store.CheckPassword(dialog.Password);
    }

    internal void ShowMain()
    {
        if (!Unlock())
        {
            System.Windows.MessageBox.Show("密码不正确。", "绿色访问");
            return;
        }

        if (_main is null)
        {
            _main = new MainWindow(this);
            _main.Closed += (_, _) => _main = null;
        }
        _main.Show();
        _main.Activate();
        _main.RefreshAll();
    }

    internal void ApplyProtection(bool enabled)
    {
        Store.State.ProtectionEnabled = enabled;
        Store.Save();
        if (enabled)
            StartProtection();
        else
            StopProtection();
        UpdateTrayText();
        _main?.RefreshAll();
    }

    internal void RequestExit()
    {
        if (!Unlock())
        {
            System.Windows.MessageBox.Show("密码不正确，不能退出。", "绿色访问");
            return;
        }
        if (!ConfirmBreak("退出"))
            return;
        Shutdown();
    }

    internal bool ConfirmBreak(string action)
    {
        var days = AppStore.PersistDays(Store.State.StartedAt, DateTime.Now);
        return new ConfirmWindow(days, action).ShowDialog() == true;
    }

    private void StartProtection()
    {
        Filter ??= new FilterService(Store, OnBlocked);
        Filter.Start();
        if (!DevMode)
            Proxy.Enable(FilterService.ProxyPort);
        EnsureHosts(true);
    }

    private void StopProtection()
    {
        Filter?.Stop();
        Filter = null;
        Proxy.Restore();
        EnsureHosts(false);
    }

    internal void ReloadHosts()
    {
        if (Store.State.ProtectionEnabled)
            EnsureHosts(true);
    }

    private void EnsureHosts(bool enabled)
    {
        var ok = enabled ? TryEnableLocalBlock() : TryDisableLocalBlock();
        if (ok)
            return;
        ok = HostsFile.RunElevated(enabled ? "--hosts-on" : "--hosts-off");
        if (!ok)
            System.Windows.MessageBox.Show("需要管理员权限才能拦截浏览器访问。请在弹出的窗口中选择允许。", "绿色访问");
    }

    private bool TryEnableLocalBlock()
    {
        try
        {
            if (!HostsFile.TryApply(Store.State.Blocklist, Store.State.Whitelist))
                return false;
            BrowserPolicy.Apply(Store);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private bool TryDisableLocalBlock()
    {
        try
        {
            if (!HostsFile.TryClear())
                return false;
            BrowserPolicy.Clear(Store);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private bool ApplyHostsFromStore()
    {
        try
        {
            HostsFile.Apply(Store.State.Blocklist, Store.State.Whitelist);
            BrowserPolicy.Apply(Store);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool ClearHosts()
    {
        try
        {
            HostsFile.Clear();
            BrowserPolicy.Clear(new AppStore());
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void OnBlocked(string host)
    {
        Dispatcher.BeginInvoke(() => ShowWarning(host));
    }

    private void ShowWarning(string host)
    {
        if (host == _lastWarnHost && DateTime.Now - _lastWarnAt < TimeSpan.FromSeconds(2))
            return;
        _lastWarnHost = host;
        _lastWarnAt = DateTime.Now;

        if (_warning is null)
        {
            _warning = new WarningWindow();
            _warning.Closed += (_, _) => _warning = null;
        }
        _warning.ShowHost(Store.State.WarnTitle, Store.State.WarnMessage, host);
        _tray?.ShowBalloonTip(2500, "绿色访问", $"已拦截 {host}", System.Windows.Forms.ToolTipIcon.Warning);
    }

    private bool AskNewPassword()
    {
        var dialog = new PasswordWindow("首次使用，请设置管理密码", confirm: true);
        if (dialog.ShowDialog() != true)
            return false;
        if (dialog.Password.Length < 4)
        {
            System.Windows.MessageBox.Show("密码至少 4 位。", "绿色访问");
            return AskNewPassword();
        }
        Store.SetPassword(dialog.Password);
        return true;
    }

    private void BuildTray()
    {
        _tray = new System.Windows.Forms.NotifyIcon
        {
            Visible = true,
            Text = "绿色访问",
            Icon = LoadAppIcon()
        };
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("打开设置", null, (_, _) => ShowMain());
        menu.Items.Add("退出", null, (_, _) => RequestExit());
        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => ShowMain();
        UpdateTrayText();
    }

    private void UpdateTrayText()
    {
        if (_tray is null)
            return;
        _tray.Text = Store.State.ProtectionEnabled ? "绿色访问 - 保护中" : "绿色访问 - 已暂停";
    }

    private static System.Drawing.Icon LoadAppIcon()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "greenview.ico");
        return File.Exists(path) ? new System.Drawing.Icon(path) : System.Drawing.SystemIcons.Shield;
    }

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);
}
