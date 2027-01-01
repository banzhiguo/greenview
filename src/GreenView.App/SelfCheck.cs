namespace GreenView;

internal static class SelfCheck
{
    public static int Run()
    {
        var failed = 0;
        failed += Check("normalize www", DomainMatcher.NormalizeHost("https://WWW.Example.COM/a") == "example.com");
        failed += Check("normalize http www", DomainMatcher.NormalizeHost("http://www.80mt.com") == "80mt.com");
        failed += Check("normalize https www", DomainMatcher.NormalizeHost("https://www.80mt.com/path") == "80mt.com");
        failed += Check("subdomain match", DomainMatcher.IsMatch("www.example.com", ["example.com"]));
        failed += Check("exact match", DomainMatcher.IsMatch("example.com", ["example.com"]));
        failed += Check("no partial suffix", !DomainMatcher.IsMatch("notexample.com", ["example.com"]));
        failed += Check("whitelist wins", !DomainMatcher.ShouldBlock("www.pornhub.com", ["pornhub.com"], ["pornhub.com"]));
        failed += Check("block subdomain", DomainMatcher.ShouldBlock("www.pornhub.com", ["pornhub.com"], []));
        failed += Check("www list blocks apex", DomainMatcher.ShouldBlock("80mt.com", ["www.80mt.com"], []));
        failed += Check("www list blocks www", DomainMatcher.ShouldBlock("https://www.80mt.com", ["www.80mt.com"], []));
        failed += Check("www list blocks child", DomainMatcher.ShouldBlock("cdn.80mt.com", ["http://www.80mt.com"], []));
        failed += Check("canonicalize www", DomainMatcher.Canonicalize(["www.80mt.com", "80mt.com"]).SequenceEqual(["80mt.com"]));
        failed += Check("local skip", !DomainMatcher.ShouldBlock("127.0.0.1", ["127.0.0.1"], []));
        failed += Check("parse list", DomainMatcher.ParseList("# c\nPornhub.com\npornhub.com\n").SequenceEqual(["pornhub.com"]));
        var section = HostsFile.BuildSection(["pornhub.com"], []);
        failed += Check("hosts apex", section.Contains("127.0.0.1 pornhub.com"));
        failed += Check("hosts www", section.Contains("127.0.0.1 www.pornhub.com"));
        failed += Check("hosts whitelist", !HostsFile.BuildSection(["pornhub.com"], ["pornhub.com"]).Contains("pornhub.com"));
        failed += Check("chrome blocklist only",
            BrowserPolicy.BuildList(["pornhub.com", "youtube.com"], ["youtube.com"]).SequenceEqual(["pornhub.com"]));
        failed += Check("hosts skip nul", HostsFile.Decode([0, 0, (byte)'a', (byte)'b']) == "ab");

        var (salt, hash) = PasswordHasher.Hash("green-view");
        failed += Check("password ok", PasswordHasher.Verify("green-view", salt, hash));
        failed += Check("password bad", !PasswordHasher.Verify("wrong", salt, hash));
        failed += Check("persist days", AppStore.PersistDays(new DateTime(2026, 12, 20), new DateTime(2026, 12, 29)) == 9);
        failed += Check("persist same day", AppStore.PersistDays(new DateTime(2026, 12, 29, 8, 0, 0), new DateTime(2026, 12, 29, 21, 0, 0)) == 0);

        var summary = failed == 0 ? "SELF-CHECK PASS" : $"SELF-CHECK FAIL ({failed})";
        Console.WriteLine(summary);
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "greenview-self-check.txt"), summary);
        return failed == 0 ? 0 : 1;
    }

    private static int Check(string name, bool ok)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
        return ok ? 0 : 1;
    }
}
