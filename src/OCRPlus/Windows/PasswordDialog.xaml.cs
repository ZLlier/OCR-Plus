using System.Windows;
using OCRPlus.Services;

namespace OCRPlus.Windows;

/// <summary>
/// 通用密码输入框（配置导出/导入用）。
/// 通过 DialogResult 明确返回确定/取消，避免调用方把 Close() 误判为取消。
/// </summary>
public partial class PasswordDialog : Window
{
    private readonly bool _allowEmpty;
    private readonly bool _requireConfirm;

    public string? Password { get; private set; }

    public PasswordDialog(string message, string hint, bool allowEmpty, bool requireConfirm = false)
    {
        InitializeComponent();
        _allowEmpty = allowEmpty;
        _requireConfirm = requireConfirm;
        MsgText.Text = message;
        HintText.Text = hint;
        if (allowEmpty) HintText.Text += "（留空表示不加密）";
        if (requireConfirm) ConfirmPanel.Visibility = Visibility.Visible;
        Loaded += (_, _) =>
        {
            ThemeManager.ApplyWindowChrome(this);
            PasswordBox.Focus();
            PasswordBox.SelectAll();
        };
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var pwd = PasswordBox.Password;
        if (!_allowEmpty && string.IsNullOrWhiteSpace(pwd))
        {
            ShowError("密码不能为空");
            return;
        }
        if (_requireConfirm && pwd != ConfirmBox.Password)
        {
            ShowError("两次输入的密码不一致");
            return;
        }
        Password = pwd;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Password = null;
        DialogResult = false;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}