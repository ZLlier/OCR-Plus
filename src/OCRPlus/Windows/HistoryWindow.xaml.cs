using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OCRPlus.Services;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MessageBox = System.Windows.MessageBox;

namespace OCRPlus.Windows;

public sealed class HistoryListItem
{
    public OcrHistoryEntry Entry { get; }
    public string TimeText => Entry.Timestamp.ToString("yyyy-MM-dd HH:mm:ss");
    public string Source => Entry.Source;
    public string Text => Entry.Text;

    public HistoryListItem(OcrHistoryEntry entry) => Entry = entry;
}

/// <summary>
/// F4 OCR 历史窗口：只通过 HistoryService 访问记录；支持关键词搜索、复制选中、单条删除、全部清空。
/// </summary>
public partial class HistoryWindow : Window
{
    private readonly HistoryService _history;

    public HistoryWindow(HistoryService history)
    {
        InitializeComponent();
        _history = history;
        Title = $"OCR+ 历史记录 v{AppInfo.Version}";
        HeaderTitleText.Text = Title;
        Loaded += (_, _) => Refresh();
        Activated += (_, _) => Refresh();
    }

    private void Refresh()
    {
        string? selectedId = (HistoryList.SelectedItem as HistoryListItem)?.Entry.Id;
        string keyword = SearchBox.Text ?? "";
        var entries = _history.Search(keyword);
        HistoryList.Items.Clear();
        HistoryListItem? toSelect = null;
        foreach (var entry in entries)
        {
            var item = new HistoryListItem(entry);
            HistoryList.Items.Add(item);
            if (entry.Id == selectedId) toSelect = item;
        }
        if (toSelect != null) HistoryList.SelectedItem = toSelect;

        string status = $"显示 {entries.Count} 条 / 共 {_history.Count} 条（最多保留最近 {HistoryService.MaxEntries} 条）";
        if (!_history.Enabled) status += "；历史记录已关闭，已有记录仍保留在本机";
        if (!string.IsNullOrEmpty(_history.LoadError)) status += "；" + _history.LoadError;
        StatusText.Text = status;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        bool selected = HistoryList.SelectedItem is HistoryListItem;
        CopyBtn.IsEnabled = selected;
        DeleteBtn.IsEnabled = selected;
        ClearBtn.IsEnabled = _history.HasExistingData;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        Refresh();
    }

    private void Selection_Changed(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (HistoryList.SelectedItem is not HistoryListItem item) return;
        if (!ClipboardService.TrySetText(item.Entry.Text))
            MessageBox.Show("复制失败：剪贴板被占用", "OCR+", MessageBoxButton.OK, MessageBoxImage.Warning);
        // 复制成功保持静默（与结果窗复制行为一致）
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (HistoryList.SelectedItem is not HistoryListItem item) return;
        if (!_history.Delete(item.Entry.Id, out var error))
        {
            MessageBox.Show($"删除失败：{error ?? "未知错误"}", "OCR+", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Refresh();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (!_history.HasExistingData)
        {
            MessageBox.Show("暂无历史记录。", "OCR+", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var confirm = MessageBox.Show(
            "确定清空全部 OCR 历史记录？此操作不可撤销。",
            "清空历史记录", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;
        if (!_history.Clear(out var error))
        {
            MessageBox.Show($"清空失败：{error ?? "未知错误"}", "OCR+", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Refresh();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        if (e.OriginalSource is System.Windows.Controls.Button) return;
        try { DragMove(); } catch { }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }
}