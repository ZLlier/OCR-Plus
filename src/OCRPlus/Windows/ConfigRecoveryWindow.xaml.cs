using System.Windows;
using System.Windows.Controls;
using OCRPlus.Providers;
using OCRPlus.Services;
using Button = System.Windows.Controls.Button;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using MessageBox = System.Windows.MessageBox;

namespace OCRPlus.Windows;

/// <summary>
/// 启动时的配置恢复窗口（C1.1）：
/// - 主配置缺失/损坏时明确显示可恢复来源（旧备份 / 旧目录配置），用户确认后才恢复，绝不静默回退；
/// - 提供导入配置、重置设置（重置前需确认，确认前不写入任何默认值）、退出；
/// - 未知配置版本/接口 ID 时显示明确错误，不自动恢复旧备份。
/// </summary>
public partial class ConfigRecoveryWindow : Window
{
    public AppConfig? ResultConfig { get; private set; }
    private int _candidateIndex;

    public ConfigRecoveryWindow(ConfigLoadResult load, IReadOnlyList<RecoveryCandidate> candidates)
    {
        InitializeComponent();
        Loaded += (_, _) => ThemeManager.ApplyWindowChrome(this);

        StatusText.Text = load.Status switch
        {
            ConfigLoadStatus.Missing =>
                "未找到主配置文件。检测到可恢复的旧配置，请选择恢复来源，或导入配置/重置设置。",
            ConfigLoadStatus.Corrupt =>
                "主配置文件损坏或无法解密（程序不会静默回退到旧备份或旧目录配置）。请选择恢复来源，或导入配置/重置设置。",
            ConfigLoadStatus.Unsupported =>
                "配置文件不可用：" + (load.Error ?? "配置版本或接口不受支持"),
            _ => load.Error ?? "配置不可用",
        };

        if (candidates.Count == 0 || load.Status == ConfigLoadStatus.Unsupported)
        {
            CandidateBox.Visibility = Visibility.Collapsed;
        }
        else
        {
            foreach (var candidate in candidates)
                CandidateList.Children.Add(BuildCandidateRow(candidate));
        }
    }

    private UIElement BuildCandidateRow(RecoveryCandidate candidate)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        var sourceText = new TextBlock
        {
            Text = $"来源：{candidate.SourceKind}",
            FontWeight = FontWeights.SemiBold,
            FontSize = 12,
        };
        ThemeManager.SetForeground(sourceText, "TextPrimary");
        panel.Children.Add(sourceText);
        var pathText = new TextBlock
        {
            Text = $"路径：{candidate.Path}（修改时间 {candidate.LastWriteTime:yyyy-MM-dd HH:mm:ss}）",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
        };
        ThemeManager.SetForeground(pathText, "TextMuted");
        panel.Children.Add(pathText);
        var summaryText = new TextBlock
        {
            Text = "内容摘要：" + DescribeConfig(candidate.Config),
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 6),
        };
        ThemeManager.SetForeground(summaryText, "TextMuted");
        panel.Children.Add(summaryText);

        var btn = new Button
        {
            Content = $"从此来源恢复（{candidate.SourceKind}）",
            Style = (Style)FindResource("FlatButton"),
            Height = 30,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(btn, "RestoreCandidate" + _candidateIndex++);
        btn.Click += (_, _) => TryRestore(candidate);
        panel.Children.Add(btn);
        return panel;
    }

    private static string DescribeConfig(AppConfig cfg)
    {
        string ocr = OcrProfileCatalog.FullDisplayName(cfg.Ocr.DefaultProfileId);
        string translate = cfg.TranslateProvider == "Tencent" ? "腾讯云翻译" : "百度翻译";
        return $"OCR={ocr}；翻译={translate}；截图={cfg.Hotkeys.ScreenshotOcr}";
    }

    private void TryRestore(RecoveryCandidate candidate)
    {
        try
        {
            ConfigService.Save(candidate.Config, AppPaths.ConfigDir);
            ResultConfig = candidate.Config;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                $"恢复失败：{ex.Message}\n原备份/旧配置未被修改，可重试或选择导入配置/重置设置。",
                "OCR+", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var localBase = ConfigService.CreateDefault();
        var imported = ConfigImportFlow.PromptAndPrepare(this, localBase, out _);
        if (imported == null) return;

        // 凭据齐全则直接进入托盘常驻；缺少凭据时保留首次引导，提示填写
        var missing = ConfigTransfer.GetMissingCredentials(imported);
        imported.FirstRunDone = missing.Count == 0;
        try
        {
            ConfigService.Save(imported, AppPaths.ConfigDir);
            ResultConfig = imported;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"导入配置保存失败：{ex.Message}", "OCR+",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this,
                "将清除当前不可用的配置并使用默认设置（不会自动创建备份，也无法自动撤销）。是否继续？",
                "重置设置", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        var def = ConfigService.CreateDefault();
        try
        {
            ConfigService.Save(def, AppPaths.ConfigDir);
            ResultConfig = def;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"重置失败：{ex.Message}", "OCR+",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        ResultConfig = null;
        DialogResult = false;
    }
}