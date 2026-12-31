using System.Windows;
using Microsoft.Win32;

namespace GreenView;

public partial class MainWindow : Window
{
    private readonly App _app;

    public MainWindow(App app)
    {
        InitializeComponent();
        Theme.ApplyDarkTitle(this);
        _app = app;
        RefreshAll();
    }

    public void RefreshAll()
    {
        var on = _app.Store.State.ProtectionEnabled;
        StatusText.Text = on ? "当前状态：保护中。名单网站会被拦截。" : "当前状态：已暂停。";
        ToggleButton.Content = on ? "暂停保护" : "开启保护";
        BlockList.ItemsSource = _app.Store.State.Blocklist.ToList();
        WhiteList.ItemsSource = _app.Store.State.Whitelist.ToList();
        AutoStartBox.IsChecked = _app.Store.State.AutoStart;
        TitleBox.Text = _app.Store.State.WarnTitle;
        MessageBox.Text = _app.Store.State.WarnMessage;
        RefreshLogs();
    }

    private void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (_app.Store.State.ProtectionEnabled && !_app.ConfirmBreak("暂停"))
            return;
        _app.ApplyProtection(!_app.Store.State.ProtectionEnabled);
    }

    private void AddBlock_Click(object sender, RoutedEventArgs e) => AddDomain(BlockInput, _app.Store.State.Blocklist, BlockInput);
    private void AddWhite_Click(object sender, RoutedEventArgs e) => AddDomain(WhiteInput, _app.Store.State.Whitelist, WhiteInput);

    private void AddDomain(System.Windows.Controls.TextBox input, List<string> list, System.Windows.Controls.TextBox clear)
    {
        var host = DomainMatcher.NormalizeHost(input.Text);
        if (host.Length == 0)
            return;
        if (!list.Contains(host))
            list.Add(host);
        _app.Store.Save();
        _app.ReloadHosts();
        clear.Clear();
        RefreshAll();
    }

    private void RemoveBlock_Click(object sender, RoutedEventArgs e) => RemoveSelected(BlockList, _app.Store.State.Blocklist);
    private void RemoveWhite_Click(object sender, RoutedEventArgs e) => RemoveSelected(WhiteList, _app.Store.State.Whitelist);

    private void RemoveSelected(System.Windows.Controls.ListBox box, List<string> list)
    {
        if (box.SelectedItem is not string host)
            return;
        list.Remove(host);
        _app.Store.Save();
        _app.ReloadHosts();
        RefreshAll();
    }

    private void ImportBlock_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "文本文件|*.txt|所有文件|*.*" };
        if (dialog.ShowDialog() != true)
            return;
        foreach (var host in DomainMatcher.ParseList(File.ReadAllText(dialog.FileName)))
        {
            if (!_app.Store.State.Blocklist.Contains(host))
                _app.Store.State.Blocklist.Add(host);
        }
        _app.Store.Save();
        _app.ReloadHosts();
        RefreshAll();
    }

    private void ExportBlock_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "文本文件|*.txt", FileName = "greenview-blocklist.txt" };
        if (dialog.ShowDialog() != true)
            return;
        File.WriteAllLines(dialog.FileName, _app.Store.State.Blocklist);
    }

    private void RefreshLogs_Click(object sender, RoutedEventArgs e) => RefreshLogs();

    private void RefreshLogs()
    {
        LogList.ItemsSource = _app.Store.ReadLogs().Reverse().ToList();
    }

    private void ClearLogs_Click(object sender, RoutedEventArgs e)
    {
        _app.Store.ClearLogs();
        RefreshLogs();
    }

    private void AutoStart_Click(object sender, RoutedEventArgs e)
    {
        _app.Store.State.AutoStart = AutoStartBox.IsChecked == true;
        _app.Store.Save();
        Autostart.Apply(_app.Store.State.AutoStart);
    }

    private void SaveWarn_Click(object sender, RoutedEventArgs e)
    {
        _app.Store.State.WarnTitle = string.IsNullOrWhiteSpace(TitleBox.Text) ? "安全提示" : TitleBox.Text.Trim();
        _app.Store.State.WarnMessage = string.IsNullOrWhiteSpace(MessageBox.Text)
            ? "该网站已被绿色访问限制。请立即离开，不要继续访问。"
            : MessageBox.Text.Trim();
        _app.Store.Save();
        System.Windows.MessageBox.Show("已保存。", "绿色访问");
    }
}
