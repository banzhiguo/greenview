using System.Text.Json;

namespace GreenView;

internal sealed class AppStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly object _gate = new();

    public string DataDir { get; }
    public AppState State { get; private set; }

    public AppStore()
    {
        DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GreenView");
        Directory.CreateDirectory(DataDir);
        State = Load();
        Save();
    }

    public string StatePath => Path.Combine(DataDir, "state.json");
    public string LogPath => Path.Combine(DataDir, "access.log");
    public string ProxyBackupPath => Path.Combine(DataDir, "proxy-backup.json");

    public bool HasPassword => !string.IsNullOrEmpty(State.PasswordHash);

    public void SetPassword(string password)
    {
        var (salt, hash) = PasswordHasher.Hash(password);
        lock (_gate)
        {
            State.PasswordSalt = salt;
            State.PasswordHash = hash;
            SaveUnlocked();
        }
    }

    public bool CheckPassword(string password) =>
        PasswordHasher.Verify(password, State.PasswordSalt, State.PasswordHash);

    public void Save()
    {
        lock (_gate)
            SaveUnlocked();
    }

    public void AddLog(string host, string action)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\t{action}\t{host}{Environment.NewLine}";
        lock (_gate)
        {
            File.AppendAllText(LogPath, line);
            TrimLogUnlocked();
        }
    }

    public string[] ReadLogs()
    {
        lock (_gate)
        {
            if (!File.Exists(LogPath))
                return [];
            return File.ReadAllLines(LogPath);
        }
    }

    public void ClearLogs()
    {
        lock (_gate)
        {
            if (File.Exists(LogPath))
                File.Delete(LogPath);
        }
    }

    private AppState Load()
    {
        AppState state;
        if (File.Exists(StatePath))
        {
            state = JsonSerializer.Deserialize<AppState>(File.ReadAllText(StatePath)) ?? new AppState();
        }
        else
        {
            state = new AppState();
            var bundled = Path.Combine(AppContext.BaseDirectory, "blocklist.txt");
            if (File.Exists(bundled))
                state.Blocklist = DomainMatcher.ParseList(File.ReadAllText(bundled));
        }

        state.Blocklist = DomainMatcher.Canonicalize(state.Blocklist ?? []);
        state.Whitelist = DomainMatcher.Canonicalize(state.Whitelist ?? []);
        if (string.IsNullOrWhiteSpace(state.WarnTitle))
            state.WarnTitle = "安全提示";
        if (string.IsNullOrWhiteSpace(state.WarnMessage))
            state.WarnMessage = "该网站已被绿色访问限制。请立即离开，不要继续访问。";
        if (state.StartedAt == default)
            state.StartedAt = File.Exists(StatePath) ? File.GetCreationTime(StatePath) : DateTime.Now;
        return state;
    }

    internal static int PersistDays(DateTime startedAt, DateTime now) =>
        Math.Max(0, (now.Date - startedAt.Date).Days);

    private void SaveUnlocked()
    {
        File.WriteAllText(StatePath, JsonSerializer.Serialize(State, JsonOptions));
    }

    private void TrimLogUnlocked()
    {
        var lines = File.ReadAllLines(LogPath);
        if (lines.Length <= 2000)
            return;
        File.WriteAllLines(LogPath, lines.Skip(lines.Length - 2000));
    }
}

internal sealed class AppState
{
    public string PasswordSalt { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public bool ProtectionEnabled { get; set; } = true;
    public bool AutoStart { get; set; } = true;
    public DateTime StartedAt { get; set; }
    public string WarnTitle { get; set; } = "安全提示";
    public string WarnMessage { get; set; } = "该网站已被绿色访问限制。请立即离开，不要继续访问。";
    public List<string> Blocklist { get; set; } = [];
    public List<string> Whitelist { get; set; } = [];
}
