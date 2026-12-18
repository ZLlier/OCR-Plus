using System.Windows;
using OCRPlus.Services;
using MessageBox = System.Windows.MessageBox;

namespace OCRPlus.Windows;

/// <summary>
/// 共享的配置导入交互（设置页与启动恢复窗口复用）：
/// 选择文件 → ConfigTransfer 结构化识别 → 仅加密文件请求密码 → 合并校验 → 摘要确认一次。
/// 取消或失败返回 null，不修改任何配置/未保存编辑。
/// </summary>
internal static class ConfigImportFlow
{
    public static AppConfig? PromptAndPrepare(Window owner, AppConfig localConfig, out bool includesCredentials)
    {
        includesCredentials = false;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "导入配置",
            // 默认筛选 JSON；旧版 .ocrp 保留只读兼容选项
            Filter = "OCR+ 配置文件 (*.json)|*.json|旧版 OCR+ 配置 (*.ocrp)|*.ocrp|所有文件 (*.*)|*.*",
            FilterIndex = 1,
            CheckFileExists = true,
        };
        if (dlg.ShowDialog(owner) != true) return null;

        var result = ConfigTransfer.Import(dlg.FileName, null);
        if (result.Status == ConfigTransferStatus.NeedPassword)
        {
            var pwdDlg = new PasswordDialog(
                "该配置文件已加密，请输入导出时设置的密码",
                "密码错误时无法导入；忘记密码无法恢复。",
                allowEmpty: false,
                requireConfirm: false) { Owner = owner };
            if (pwdDlg.ShowDialog() != true) return null;
            result = ConfigTransfer.Import(dlg.FileName, pwdDlg.Password);
        }

        if (!result.Ok)
        {
            MessageBox.Show(result.Message ?? "导入失败", "导入配置",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }

        AppConfig merged;
        try
        {
            merged = ConfigTransfer.PrepareApply(localConfig, result.Config!, result.IncludesCredentials, out var notices);
            string summary = ConfigTransfer.BuildImportSummary(localConfig, merged, result.IncludesCredentials, notices);
            if (MessageBox.Show(summary, "导入配置", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return null;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"导入失败：{ex.Message}", "导入配置",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }

        includesCredentials = result.IncludesCredentials;
        return merged;
    }
}