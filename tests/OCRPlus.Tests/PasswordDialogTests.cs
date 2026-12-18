using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using OCRPlus.Windows;

namespace OCRPlus.Tests;

/// <summary>
/// C1 复现回归：PasswordDialog 的确定按钮必须让 ShowDialog 返回 true（修复前返回 false），
/// 并校验空密码/两次密码不一致不会关闭对话框。
/// </summary>
public class PasswordDialogTests
{
    private static void Click(PasswordDialog dlg, string name) =>
        ((Button)dlg.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void SetPassword(PasswordDialog dlg, string name, string value) =>
        ((PasswordBox)dlg.FindName(name)).Password = value;

    [Fact]
    public void Ok_Confirm_Cancel_Validation_And_DialogResult()
    {
        TestUtil.RunSta(() =>
        {
            if (Application.Current == null)
            {
                var app = new OCRPlus.App();
                app.InitializeComponent();
            }

            // 1) 正常输入相同密码 + 确认 → ShowDialog 返回 true
            string? password = null;
            bool? result = null;
            var dlg1 = new PasswordDialog("msg", "hint", allowEmpty: false, requireConfirm: true)
            {
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
            };
            dlg1.Loaded += (_, _) =>
            {
                dlg1.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    SetPassword(dlg1, "PasswordBox", "pwd123");
                    SetPassword(dlg1, "ConfirmBox", "pwd123");
                    Click(dlg1, "OkBtn");
                }));
            };
            result = dlg1.ShowDialog();
            password = dlg1.Password;
            Assert.True(result, "确定按钮应让 ShowDialog 返回 true");
            Assert.Equal("pwd123", password);

            // 2) 空密码被拒绝；修正后确定可关闭
            var dlg2 = new PasswordDialog("msg", "hint", allowEmpty: false, requireConfirm: true)
            {
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
            };
            dlg2.Loaded += (_, _) =>
            {
                dlg2.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    Click(dlg2, "OkBtn"); // 空密码：不关闭
                    SetPassword(dlg2, "PasswordBox", "abc");
                    SetPassword(dlg2, "ConfirmBox", "abc");
                    Click(dlg2, "OkBtn");
                }));
            };
            var result2 = dlg2.ShowDialog();
            Assert.True(result2);
            Assert.Equal("abc", dlg2.Password);

            // 3) 两次密码不一致被拒绝；修正后确定可关闭
            var dlg3 = new PasswordDialog("msg", "hint", allowEmpty: false, requireConfirm: true)
            {
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
            };
            dlg3.Loaded += (_, _) =>
            {
                dlg3.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    SetPassword(dlg3, "PasswordBox", "a");
                    SetPassword(dlg3, "ConfirmBox", "b");
                    Click(dlg3, "OkBtn"); // 不一致：不关闭
                    SetPassword(dlg3, "ConfirmBox", "a");
                    Click(dlg3, "OkBtn");
                }));
            };
            var result3 = dlg3.ShowDialog();
            Assert.True(result3);
            Assert.Equal("a", dlg3.Password);

            // 4) 取消 → ShowDialog 返回 false，Password 为 null
            var dlg4 = new PasswordDialog("msg", "hint", allowEmpty: false, requireConfirm: false)
            {
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
            };
            dlg4.Loaded += (_, _) =>
            {
                dlg4.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    SetPassword(dlg4, "PasswordBox", "should-not-matter");
                    Click(dlg4, "CancelBtn");
                }));
            };
            var result4 = dlg4.ShowDialog();
            Assert.False(result4);
            Assert.Null(dlg4.Password);
        });
    }
}