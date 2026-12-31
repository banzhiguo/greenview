using System.Windows;

namespace GreenView;

public partial class WarningWindow : Window
{
    public WarningWindow()
    {
        InitializeComponent();
        Theme.ApplyDarkTitle(this);
    }

    public void ShowHost(string title, string message, string host)
    {
        TitleText.Text = title;
        MessageText.Text = message;
        HostText.Text = "当前网站：" + host;
        Show();
        Activate();
    }

    private void Leave_Click(object sender, RoutedEventArgs e) => Hide();
}
