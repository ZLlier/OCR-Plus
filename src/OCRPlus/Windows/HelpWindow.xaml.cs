using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using OCRPlus.Services;

namespace OCRPlus.Windows;

/// <summary>v1.6.2 内置使用说明窗口：左侧章节导航，右侧显示对应说明；离线可用并跟随主题。</summary>
public partial class HelpWindow : Window
{
    public HelpWindow(string? sectionKey = null)
    {
        InitializeComponent();
        foreach (var section in HelpContent.Sections)
            SectionList.Items.Add(section);
        SelectSection(sectionKey);
        Loaded += (_, _) => ThemeManager.ApplyWindowChrome(this);
    }

    public void SelectSection(string? key)
    {
        var section = HelpContent.Get(key);
        SectionList.SelectedItem = SectionList.Items.OfType<HelpSection>()
            .FirstOrDefault(s => s.Key == section.Key) ?? SectionList.Items[0];
        ShowSection(section);
    }

    private void ShowSection(HelpSection section)
    {
        TitleText.Text = section.Title;
        ContentText.Text = section.Body;
    }

    private void SectionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SectionList.SelectedItem is HelpSection section)
            ShowSection(section);
    }

    private void OpenOnline_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://github.com/ZLlier/OCR-Plus/blob/main/README.md")
            {
                UseShellExecute = true,
            });
        }
        catch
        {
            // 打不开浏览器不致命
        }
    }

    private void Header_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) return;
        if (e.OriginalSource is System.Windows.Controls.Button) return;
        try { DragMove(); } catch { }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}