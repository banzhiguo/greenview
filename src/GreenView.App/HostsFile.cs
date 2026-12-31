using System.Diagnostics;
using System.Text;

namespace GreenView;

internal static class HostsFile
{
    private const string Begin = "# GreenView begin";
    private const string End = "# GreenView end";
    private static readonly string FilePath = Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts");

    public static bool TryApply(IEnumerable<string> blocklist, IEnumerable<string> whitelist)
    {
        try
        {
            Apply(blocklist, whitelist);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }

    public static bool TryClear()
    {
        try
        {
            Clear();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }

    public static void Apply(IEnumerable<string> blocklist, IEnumerable<string> whitelist)
    {
        var text = File.Exists(FilePath) ? Decode(File.ReadAllBytes(FilePath)) : "";
        text = RemoveSection(text) + BuildSection(blocklist, whitelist);
        File.WriteAllBytes(FilePath, Encoding.ASCII.GetBytes(text));
        FlushDns();
    }

    public static void Clear()
    {
        if (!File.Exists(FilePath))
            return;
        File.WriteAllBytes(FilePath, Encoding.ASCII.GetBytes(RemoveSection(Decode(File.ReadAllBytes(FilePath)))));
        FlushDns();
    }

    internal static string Decode(byte[] bytes)
    {
        var start = 0;
        while (start < bytes.Length && bytes[start] == 0)
            start++;
        if (start >= bytes.Length)
            return "";
        if (bytes.Length - start >= 2 && bytes[start] == 0xFF && bytes[start + 1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, start + 2, bytes.Length - start - 2);
        return Encoding.UTF8.GetString(bytes, start, bytes.Length - start).Replace("\0", "");
    }

    public static bool RunElevated(string argument)
    {
        try
        {
            var start = new ProcessStartInfo
            {
                FileName = Environment.ProcessPath,
                Arguments = argument,
                UseShellExecute = true,
                Verb = "runas"
            };
            using var process = Process.Start(start);
            process?.WaitForExit();
            return process?.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    internal static string BuildSection(IEnumerable<string> blocklist, IEnumerable<string> whitelist)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var item in blocklist)
        {
            var domain = DomainMatcher.NormalizeHost(item);
            if (domain.Length == 0 || DomainMatcher.IsMatch(domain, whitelist))
                continue;
            names.Add(domain);
            if (!domain.StartsWith("www.", StringComparison.Ordinal))
                names.Add("www." + domain);
        }

        var sb = new StringBuilder();
        sb.Append("\r\n").Append(Begin).Append("\r\n");
        foreach (var name in names)
        {
            sb.Append("127.0.0.1 ").Append(name).Append("\r\n");
            sb.Append("::1 ").Append(name).Append("\r\n");
        }
        sb.Append(End).Append("\r\n");
        return sb.ToString();
    }

    private static string RemoveSection(string text)
    {
        var start = text.IndexOf(Begin, StringComparison.Ordinal);
        if (start < 0)
            return text;
        var end = text.IndexOf(End, start, StringComparison.Ordinal);
        if (end < 0)
            return text[..start];
        end += End.Length;
        if (end < text.Length && text[end] == '\r')
            end++;
        if (end < text.Length && text[end] == '\n')
            end++;
        return text[..start] + text[end..];
    }

    private static void FlushDns()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "ipconfig",
                Arguments = "/flushdns",
                CreateNoWindow = true,
                UseShellExecute = false
            })?.WaitForExit(5000);
        }
        catch
        {
            // shortcut: flush failure leaves stale DNS until TTL expires, next apply retries
        }
    }
}
