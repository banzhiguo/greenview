using System.Windows;

namespace GreenView;

public partial class PasswordWindow : Window
{
    private readonly bool _confirm;
    public string Password => PasswordInput.Password;

    public PasswordWindow(string prompt, bool confirm = false)
    {
        InitializeComponent();
        Theme.ApplyDarkTitle(this);
        _confirm = confirm;
        PromptText.Text = prompt;
        ConfirmInput.Visibility = confirm ? Visibility.Visible : Visibility.Collapsed;
        Height = confirm ? 250 : 220;
        Loaded += (_, _) => PasswordInput.Focus();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(PasswordInput.Password))
        {
            System.Windows.MessageBox.Show("请输入密码。", "绿色访问");
            return;
        }
        if (_confirm && PasswordInput.Password != ConfirmInput.Password)
        {
            System.Windows.MessageBox.Show("两次密码不一致。", "绿色访问");
            return;
        }
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
