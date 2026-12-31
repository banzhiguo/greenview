using System.Text.Json;
using Microsoft.Win32;

namespace GreenView;

internal static class BrowserPolicy
{
    private static readonly string[] Keys =
    [
        @"SOFTWARE\Policies\Google\Chrome",
        @"SOFTWARE\Policies\Microsoft\Edge"
    ];

    public static void Apply(AppStore store)
    {
        var backupPath = Path.Combine(store.DataDir, "browser-policy-backup.json");
        if (!File.Exists(backupPath))
        {
            var backup = Keys.Select(Read).ToList();
            File.WriteAllText(backupPath, JsonSerializer.Serialize(backup));
        }

        var blocked = BuildList(store.State.Blocklist, store.State.Whitelist);
        var allowed = BuildList(store.State.Whitelist, []);
        foreach (var path in Keys)
        {
            using var key = Registry.LocalMachine.CreateSubKey(path, true)
                ?? throw new InvalidOperationException(path);
            key.DeleteValue("HostResolverRules", false);
            key.DeleteValue("ProxySettings", false);
            key.DeleteValue("QuicAllowed", false);
            key.SetValue("DnsOverHttpsMode", "off", RegistryValueKind.String);
            WriteList(path, "URLBlocklist", blocked);
            WriteList(path, "URLAllowlist", allowed);
        }
    }

    public static void Clear(AppStore store)
    {
        var backupPath = Path.Combine(store.DataDir, "browser-policy-backup.json");
        if (!File.Exists(backupPath))
            return;

        var backup = JsonSerializer.Deserialize<List<PolicyBackup>>(File.ReadAllText(backupPath)) ?? [];
        foreach (var item in backup)
        {
            using var key = Registry.LocalMachine.CreateSubKey(item.Path, true);
            if (key is null)
                continue;
            Write(key, "HostResolverRules", item.HostResolverRules);
            Write(key, "DnsOverHttpsMode", item.DnsOverHttpsMode);
            Write(key, "ProxySettings", item.ProxySettings);
            WriteDword(key, "QuicAllowed", item.QuicAllowed);
            WriteList(item.Path, "URLBlocklist", item.UrlBlocklist);
            WriteList(item.Path, "URLAllowlist", item.UrlAllowlist);
        }
        File.Delete(backupPath);
    }

    internal static List<string> BuildList(IEnumerable<string> domains, IEnumerable<string> exclude)
    {
        var result = new List<string>();
        foreach (var item in domains)
        {
            var domain = DomainMatcher.NormalizeHost(item);
            if (domain.Length == 0 || DomainMatcher.IsMatch(domain, exclude) || result.Contains(domain))
                continue;
            result.Add(domain);
        }
        return result;
    }

    private static PolicyBackup Read(string path)
    {
        using var key = Registry.LocalMachine.OpenSubKey(path);
        return new PolicyBackup
        {
            Path = path,
            HostResolverRules = key?.GetValue("HostResolverRules") as string,
            DnsOverHttpsMode = key?.GetValue("DnsOverHttpsMode") as string,
            ProxySettings = key?.GetValue("ProxySettings") as string,
            QuicAllowed = key?.GetValue("QuicAllowed") is int quic ? quic : null,
            UrlBlocklist = ReadList(path, "URLBlocklist"),
            UrlAllowlist = ReadList(path, "URLAllowlist")
        };
    }

    private static string[]? ReadList(string path, string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey(path + "\\" + name);
        if (key is null)
            return null;
        return key.GetValueNames()
            .OrderBy(n => int.TryParse(n, out var i) ? i : int.MaxValue)
            .Select(n => Convert.ToString(key.GetValue(n)) ?? "")
            .Where(v => v.Length > 0)
            .ToArray();
    }

    private static void WriteList(string path, string name, IReadOnlyList<string>? values)
    {
        var sub = path + "\\" + name;
        Registry.LocalMachine.DeleteSubKeyTree(sub, false);
        if (values is null || values.Count == 0)
            return;
        using var key = Registry.LocalMachine.CreateSubKey(sub, true)
            ?? throw new InvalidOperationException(sub);
        for (var i = 0; i < values.Count; i++)
            key.SetValue((i + 1).ToString(), values[i], RegistryValueKind.String);
    }

    private static void Write(RegistryKey key, string name, string? value)
    {
        if (value is null)
            key.DeleteValue(name, false);
        else
            key.SetValue(name, value, RegistryValueKind.String);
    }

    private static void WriteDword(RegistryKey key, string name, int? value)
    {
        if (value is null)
            key.DeleteValue(name, false);
        else
            key.SetValue(name, value.Value, RegistryValueKind.DWord);
    }

    private sealed class PolicyBackup
    {
        public string Path { get; set; } = "";
        public string? HostResolverRules { get; set; }
        public string? DnsOverHttpsMode { get; set; }
        public string? ProxySettings { get; set; }
        public int? QuicAllowed { get; set; }
        public string[]? UrlBlocklist { get; set; }
        public string[]? UrlAllowlist { get; set; }
    }
}
