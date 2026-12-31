using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace GreenView;

internal sealed class SystemProxy
{
    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    private readonly AppStore _store;

    public SystemProxy(AppStore store) => _store = store;

    public void RecoverIfNeeded()
    {
        if (!File.Exists(_store.ProxyBackupPath))
            return;
        if (!IsOurProxyActive())
        {
            File.Delete(_store.ProxyBackupPath);
            return;
        }
        Restore();
    }

    public void Enable(int port)
    {
        RecoverIfNeeded();
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath, writable: true)
            ?? Registry.CurrentUser.CreateSubKey(KeyPath);
        var backup = new ProxyBackup
        {
            ProxyEnable = Convert.ToInt32(key.GetValue("ProxyEnable", 0)),
            ProxyServer = Convert.ToString(key.GetValue("ProxyServer", "")) ?? "",
            ProxyOverride = Convert.ToString(key.GetValue("ProxyOverride", "")) ?? ""
        };
        File.WriteAllText(_store.ProxyBackupPath, JsonSerializer.Serialize(backup));
        key.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
        key.SetValue("ProxyServer", $"127.0.0.1:{port}");
        key.SetValue("ProxyOverride", "localhost;127.*;<local>");
        Refresh();
    }

    public void Restore()
    {
        if (!File.Exists(_store.ProxyBackupPath))
            return;

        var backup = JsonSerializer.Deserialize<ProxyBackup>(File.ReadAllText(_store.ProxyBackupPath)) ?? new ProxyBackup();
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath, writable: true)
            ?? Registry.CurrentUser.CreateSubKey(KeyPath);
        key.SetValue("ProxyEnable", backup.ProxyEnable, RegistryValueKind.DWord);
        key.SetValue("ProxyServer", backup.ProxyServer);
        key.SetValue("ProxyOverride", backup.ProxyOverride);
        File.Delete(_store.ProxyBackupPath);
        Refresh();
    }

    public bool IsOurProxyActive()
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
        if (key is null)
            return false;
        var enabled = Convert.ToInt32(key.GetValue("ProxyEnable", 0)) == 1;
        var server = Convert.ToString(key.GetValue("ProxyServer", "")) ?? "";
        return enabled && server.Contains("127.0.0.1:17890", StringComparison.OrdinalIgnoreCase);
    }

    private static void Refresh()
    {
        InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0);
        InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0);
    }

    [DllImport("wininet.dll", SetLastError = true)]
    private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

    private sealed class ProxyBackup
    {
        public int ProxyEnable { get; set; }
        public string ProxyServer { get; set; } = "";
        public string ProxyOverride { get; set; } = "";
    }
}
