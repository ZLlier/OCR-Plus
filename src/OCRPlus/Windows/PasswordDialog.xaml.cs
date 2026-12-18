using System.Windows;

namespace OCRPlus.Windows;

/// <summary>通用密码输入框（配置导出/导入用）。allowEmpty=true 时留空表示不加密。</summary>
public partial class PasswordDialog : Window
{
    public string? Password { get; private set; }

    public PasswordDialog(string message, string hint, bool allowEmpty)
    {
        InitializeComponent();
        MsgText.Text = message;
        HintText.Text = hint;
        if (allowEmpty) HintText.Text += "（留空表示不加密）";
        Loaded += (_, _) => PasswordBox.Focus();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        Password = PasswordBox.Password;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Password = null;
        Close();
    }
}
