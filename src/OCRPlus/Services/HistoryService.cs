using System.Text.Encodings.Web;
using System.Text.Json;

namespace OCRPlus.Services;

public enum HistorySaveOutcome
{
    Disabled,
    Saved,
    Failed,
}

public sealed record HistoryAddResult(HistorySaveOutcome Outcome, string? Error, int Count);

public sealed class OcrHistoryEntry
{
    public string Id { get; set; } = "";
    public DateTime Timestamp { get; set; }
    public string Text { get; set; } = "";
    public string Source { get; set; } = "";
}

/// <summary>
/// F4 OCR 历史记录服务：
/// - 默认关闭；仅在启用且 OCR 成功时写入；最多保留最近 50 条；
/// - 独立本地 DPAPI 加密文件（ocr_history.dat），不进入配置导出包与诊断日志；
/// - 内存中搜索；提供单条删除与清空（含应用管理的临时/备份文件清理）；
/// - 历史文件损坏或目录不可写时返回 Failed，由调用方提示保存失败但不影响 OCR 结果。
/// 历史窗口只通过本服务访问记录。
/// </summary>
public sealed class HistoryService
{
    public const int MaxEntries = 50;
    private const int FileVersion = 1;

    private sealed class HistoryFileDto
    {
        public int Version { get; set; } = FileVersion;
        public List<OcrHistoryEntry> Entries { get; set; } = new();
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly object _gate = new();
    private List<OcrHistoryEntry> _entries = new();
    private bool _corrupt;
    private string? _loadError;

    /// <summary>历史记录开关；关闭后立即停止写入（已有数据默认保留，清空需显式调用 Clear）。</summary>
    public bool Enabled { get; set; }

    public string FilePath { get; }

    public HistoryService(string? filePath = null)
    {
        FilePath = filePath ?? AppPaths.HistoryFile;
        Reload();
    }

    public int Count
    {
        get { lock (_gate) return _entries.Count; }
    }

    public string? LoadError
    {
        get { lock (_gate) return _loadError; }
    }

    public bool IsCorrupt
    {
        get { lock (_gate) return _corrupt; }
    }

    /// <summary>是否存在主文件、临时/备份文件或已加载记录（用于关闭时是否询问清除）。</summary>
    public bool HasExistingData
    {
        get
        {
            lock (_gate)
            {
                if (_entries.Count > 0 || _corrupt) return true;
            }
            return File.Exists(FilePath) || File.Exists(FilePath + ".tmp") || File.Exists(FilePath + ".bak");
        }
    }

    /// <summary>从磁盘重新加载；文件损坏/无法解密时记录错误且不抛出异常。</summary>
    public void Reload()
    {
        lock (_gate)
        {
            _entries = new List<OcrHistoryEntry>();
            _corrupt = false;
            _loadError = null;
            if (!File.Exists(FilePath)) return;
            try
            {
                byte[] bytes = File.ReadAllBytes(FilePath);
                string json = Dpapi.Unprotect(bytes);
                var dto = JsonSerializer.Deserialize<HistoryFileDto>(json, JsonOptions);
                if (dto == null || dto.Version != FileVersion || dto.Entries == null)
                    throw new InvalidDataException("历史记录文件格式无效");
                _entries = dto.Entries
                    .Where(e => e != null && !string.IsNullOrEmpty(e.Id) && !string.IsNullOrEmpty(e.Text))
                    .OrderByDescending(e => e.Timestamp)
                    .Take(MaxEntries)
                    .ToList();
            }
            catch (Exception ex)
            {
                _entries = new List<OcrHistoryEntry>();
                _corrupt = true;
                _loadError = $"历史记录文件损坏或无法解密（{ex.GetType().Name}）";
            }
        }
    }

    public IReadOnlyList<OcrHistoryEntry> GetAll()
    {
        lock (_gate) return _entries.ToList();
    }

    /// <summary>在内存中按关键词搜索（不区分大小写，匹配原文或来源动作）；空白关键词返回全部。</summary>
    public IReadOnlyList<OcrHistoryEntry> Search(string? keyword)
    {
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(keyword)) return _entries.ToList();
            string k = keyword.Trim();
            return _entries
                .Where(e => e.Text.Contains(k, StringComparison.OrdinalIgnoreCase) ||
                            e.Source.Contains(k, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
    }

    /// <summary>记录一次成功识别的原文；关闭状态下直接忽略不写文件。</summary>
    public HistoryAddResult Add(string text, string source, DateTime? timestamp = null)
    {
        lock (_gate)
        {
            if (!Enabled)
                return new HistoryAddResult(HistorySaveOutcome.Disabled, null, _entries.Count);
            if (_corrupt)
                return new HistoryAddResult(HistorySaveOutcome.Failed,
                    "历史记录文件损坏，请先在设置中清空历史记录", _entries.Count);
            if (string.IsNullOrEmpty(text))
                return new HistoryAddResult(HistorySaveOutcome.Saved, null, _entries.Count);

            var entry = new OcrHistoryEntry
            {
                Id = Guid.NewGuid().ToString("N"),
                Timestamp = timestamp ?? DateTime.Now,
                Text = text,
                Source = source ?? "",
            };
            var next = new List<OcrHistoryEntry>(_entries.Count + 1) { entry };
            next.AddRange(_entries);
            if (next.Count > MaxEntries)
                next = next.Take(MaxEntries).ToList();

            if (!SaveLocked(next, out var error))
                return new HistoryAddResult(HistorySaveOutcome.Failed, error, _entries.Count);
            _entries = next;
            return new HistoryAddResult(HistorySaveOutcome.Saved, null, _entries.Count);
        }
    }

    /// <summary>单条删除并立即持久化；找不到记录或写入失败返回 false。</summary>
    public bool Delete(string id, out string? error)
    {
        lock (_gate)
        {
            error = null;
            if (_corrupt)
            {
                error = "历史记录文件损坏，请清空历史记录后重试";
                return false;
            }
            var next = _entries.Where(e => !string.Equals(e.Id, id, StringComparison.Ordinal)).ToList();
            if (next.Count == _entries.Count)
            {
                error = "未找到该历史记录";
                return false;
            }
            if (next.Count == 0)
            {
                if (!DeleteFilesLocked(out error)) return false;
            }
            else if (!SaveLocked(next, out error))
            {
                return false;
            }
            _entries = next;
            return true;
        }
    }

    /// <summary>全部清空：删除主文件、临时文件与备份文件并清空内存。</summary>
    public bool Clear(out string? error)
    {
        lock (_gate)
        {
            if (!DeleteFilesLocked(out error)) return false;
            _entries = new List<OcrHistoryEntry>();
            _corrupt = false;
            _loadError = null;
            return true;
        }
    }

    private bool DeleteFilesLocked(out string? error)
    {
        error = null;
        try
        {
            foreach (string path in new[] { FilePath, FilePath + ".tmp", FilePath + ".bak" })
            {
                if (File.Exists(path)) File.Delete(path);
            }
            return true;
        }
        catch (Exception ex)
        {
            error = $"清空历史记录失败：{ex.Message}";
            return false;
        }
    }

    private bool SaveLocked(List<OcrHistoryEntry> entries, out string? error)
    {
        error = null;
        string tmpPath = FilePath + ".tmp";
        try
        {
            string json = JsonSerializer.Serialize(new HistoryFileDto
            {
                Version = FileVersion,
                Entries = entries,
            }, JsonOptions);
            byte[] encrypted = Dpapi.Protect(json);
            File.WriteAllBytes(tmpPath, encrypted);
            // 写入后回读校验（DPAPI 解密 + JSON 解析），再原子替换，避免损坏旧历史
            byte[] check = File.ReadAllBytes(tmpPath);
            string checkJson = Dpapi.Unprotect(check);
            var dto = JsonSerializer.Deserialize<HistoryFileDto>(checkJson, JsonOptions);
            if (dto == null || dto.Version != FileVersion || dto.Entries == null ||
                dto.Entries.Count != entries.Count)
                throw new InvalidDataException("历史记录校验失败");
            File.Move(tmpPath, FilePath, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            error = $"写入历史记录失败：{ex.Message}";
            return false;
        }
    }
}