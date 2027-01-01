using System.Globalization;
using System.Net;

namespace GreenView;

internal static class DomainMatcher
{
    public static string NormalizeHost(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return "";

        var value = input.Trim().Trim('.').ToLowerInvariant();
        if (value.StartsWith("http://", StringComparison.Ordinal) || value.StartsWith("https://", StringComparison.Ordinal))
        {
            if (Uri.TryCreate(value, UriKind.Absolute, out var uri))
                value = uri.Host;
        }
        else
        {
            var slash = value.IndexOf('/');
            if (slash >= 0)
                value = value[..slash];
            var colon = value.LastIndexOf(':');
            if (colon > 0 && value.IndexOf(':') == colon && int.TryParse(value[(colon + 1)..], out _))
                value = value[..colon];
        }

        value = value.Trim().Trim('.');
        if (value.StartsWith('[') && value.EndsWith(']'))
            value = value[1..^1];

        if (IPAddress.TryParse(value, out _))
            return value;

        try
        {
            value = new IdnMapping().GetAscii(value);
        }
        catch (ArgumentException)
        {
        }

        // www.80mt.com and 80mt.com are the same site; keep the apex so subdomains match too.
        if (value.StartsWith("www.", StringComparison.Ordinal))
        {
            var rest = value[4..];
            if (rest.Contains('.'))
                value = rest;
        }

        return value;
    }

    public static List<string> Canonicalize(IEnumerable<string> items)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            var host = NormalizeHost(item);
            if (host.Length == 0 || !seen.Add(host))
                continue;
            result.Add(host);
        }
        return result;
    }

    public static bool IsMatch(string host, IEnumerable<string> domains)
    {
        host = NormalizeHost(host);
        if (host.Length == 0)
            return false;

        foreach (var item in domains)
        {
            var domain = NormalizeHost(item);
            if (domain.Length == 0 || domain.StartsWith('#'))
                continue;
            if (host == domain || host.EndsWith("." + domain, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    public static bool ShouldBlock(string host, IEnumerable<string> blocklist, IEnumerable<string> whitelist)
    {
        host = NormalizeHost(host);
        if (host.Length == 0 || IsLocal(host))
            return false;
        if (IsMatch(host, whitelist))
            return false;
        return IsMatch(host, blocklist);
    }

    public static bool IsLocal(string host)
    {
        host = NormalizeHost(host);
        return host is "localhost" or "127.0.0.1" or "::1" || host.EndsWith(".localhost", StringComparison.Ordinal);
    }

    public static List<string> ParseList(string text)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;
            var host = NormalizeHost(line);
            if (host.Length == 0 || !seen.Add(host))
                continue;
            result.Add(host);
        }
        return result;
    }
}
