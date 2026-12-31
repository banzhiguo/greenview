using System.Windows;

namespace GreenView;

public partial class ConfirmWindow : Window
{
    public ConfirmWindow(int days, string action)
    {
        InitializeComponent();
        Theme.ApplyDarkTitle(this);
        GiveUpButton.Content = "仍要" + action;
        MessageText.Text = days <= 0
            ? "你今天才开始坚持，真的要破戒吗？"
            : $"你已经坚持了 {days} 天，真的要破戒吗？";
    }

    private void Keep_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void GiveUp_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
