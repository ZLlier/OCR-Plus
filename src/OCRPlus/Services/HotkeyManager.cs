using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace OCRPlus.Services;

/// <summary>
/// 全局热键封装（RegisterHotKey）。
/// 需要传一个隐藏窗口的 hwnd 来接收 WM_HOTKEY 消息。
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;

    private readonly IntPtr _hwnd;
    private readonly Dictionary<int, Action> _actions = new();
    private int _nextId = 0x9000;

    public HotkeyManager(IntPtr hwnd) => _hwnd = hwnd;

    /// <summary>注册热键；返回 id（&gt;0 成功，-1 失败并在 error 中给出原因）。</summary>
    public int Register(string combo, Action action, out string error)
    {
        error = string.Empty;
        if (!TryParse(combo, out var modifiers, out var vk))
        {
            error = $"无法解析热键: {combo}";
            return -1;
        }
        int id = _nextId++;
        if (!RegisterHotKey(_hwnd, id, modifiers | ModNoRepeat, vk))
        {
            error = $"热键注册失败，可能被其他程序占用: {combo.Trim()}";
            return -1;
        }
        _actions[id] = action;
        return id;
    }

    public void Unregister(int id)
    {
        if (id <= 0) return;
        UnregisterHotKey(_hwnd, id);
        _actions.Remove(id);
    }

    /// <summary>分发 WM_HOTKEY，由消息循环钩子调用。</summary>
    public bool OnHotKeyMessage(int id)
    {
        if (_actions.TryGetValue(id, out var action))
        {
            action();
            return true;
        }
        return false;
    }

    /// <summary>
    /// 校验一组热键：格式合法，且非空项之间无重复（忽略大小写、修饰键顺序与空白；留空表示禁用）。
    /// 返回错误信息；null 表示通过。
    /// </summary>
    public static string? Validate(IEnumerable<(string Name, string Combo)> bindings)
    {
        var seen = new Dictionary<(uint Mods, uint Vk), string>();
        foreach (var (name, combo) in bindings)
        {
            if (string.IsNullOrWhiteSpace(combo)) continue; // 留空 = 禁用
            if (!TryParse(combo, out uint mods, out uint vk))
                return $"无法解析热键：{name}（{combo.Trim()}）";
            var key = (mods, vk);
            if (seen.TryGetValue(key, out var other))
                return $"热键重复：{other} 与 {name} 都使用 {combo.Trim()}";
            seen[key] = name;
        }
        return null;
    }

    private static readonly Dictionary<string, uint> KeyAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Backspace"] = 0x08,
        ["Enter"] = 0x0D,
        ["Return"] = 0x0D,
        ["Esc"] = 0x1B,
        ["Escape"] = 0x1B,
        ["Space"] = 0x20,
        ["Tab"] = 0x09,
        ["Delete"] = 0x2E,
        ["Insert"] = 0x2D,
        ["Home"] = 0x24,
        ["End"] = 0x23,
        ["PageUp"] = 0x21,
        ["PageDown"] = 0x22,
        ["Up"] = 0x26,
        ["Down"] = 0x28,
        ["Left"] = 0x25,
        ["Right"] = 0x27,
    };

    public static bool TryParse(string combo, out uint modifiers, out uint vk)
    {
        modifiers = 0;
        vk = 0;
        if (string.IsNullOrWhiteSpace(combo)) return false;

        var parts = combo.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;
        var keyPart = parts[^1];

        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "ctrl":
                case "control": modifiers |= ModControl; break;
                case "shift": modifiers |= ModShift; break;
                case "alt": modifiers |= ModAlt; break;
                case "win":
                case "windows":
                case "meta": modifiers |= ModWin; break;
                default: return false;
            }
        }

        if (keyPart.Length == 1 && char.IsLetterOrDigit(keyPart[0]))
        {
            vk = char.ToUpperInvariant(keyPart[0]);
            return true;
        }
        if (KeyAliases.TryGetValue(keyPart, out vk))
            return true;
        if (keyPart.All(char.IsDigit))
            return false;
        if (Enum.TryParse<Key>(keyPart, true, out var key))
        {
            vk = (uint)KeyInterop.VirtualKeyFromKey(key);
            return vk != 0;
        }
        return false;
    }

    /// <summary>将按键与修饰键格式化为界面显示/配置保存用的统一文本（数字键显示为 1 而非 D1）。</summary>
    public static string FormatCombo(ModifierKeys modifiers, Key key)
    {
        string name = FormatKey(key);
        if (name.Length == 0) return "";
        var parts = new List<string>();
        if ((modifiers & ModifierKeys.Control) != 0) parts.Add("Ctrl");
        if ((modifiers & ModifierKeys.Shift) != 0) parts.Add("Shift");
        if ((modifiers & ModifierKeys.Alt) != 0) parts.Add("Alt");
        if ((modifiers & ModifierKeys.Windows) != 0) parts.Add("Win");
        parts.Add(name);
        return string.Join("+", parts);
    }

    /// <summary>把已有热键文本规范化为显示格式（如 D1→1、ctrl+alt+r→Ctrl+Alt+R）；非法文本原样返回。</summary>
    public static string FormatCombo(string? combo)
    {
        if (string.IsNullOrWhiteSpace(combo)) return "";
        if (!TryParse(combo, out uint mods, out uint vk)) return combo.Trim();
        var key = KeyInterop.KeyFromVirtualKey((int)vk);
        string name = key == Key.None ? "" : FormatKey(key);
        if (name.Length == 0) return combo.Trim();
        var parts = new List<string>();
        if ((mods & ModControl) != 0) parts.Add("Ctrl");
        if ((mods & ModShift) != 0) parts.Add("Shift");
        if ((mods & ModAlt) != 0) parts.Add("Alt");
        if ((mods & ModWin) != 0) parts.Add("Win");
        parts.Add(name);
        return string.Join("+", parts);
    }

    public static string FormatKey(Key key)
    {
        if (key is >= Key.D0 and <= Key.D9)
            return ((int)(key - Key.D0)).ToString(CultureInfo.InvariantCulture);
        if (key is >= Key.A and <= Key.Z)
            return key.ToString();
        if (key is >= Key.F1 and <= Key.F24)
            return key.ToString();
        if (key is >= Key.NumPad0 and <= Key.NumPad9)
            return key.ToString();
        return key switch
        {
            Key.Return => "Enter",
            Key.Back => "Backspace",
            Key.Escape => "Esc",
            Key.Space => "Space",
            Key.Tab => "Tab",
            Key.Delete => "Delete",
            Key.Insert => "Insert",
            Key.Home => "Home",
            Key.End => "End",
            Key.PageUp => "PageUp",
            Key.PageDown => "PageDown",
            Key.Up => "Up",
            Key.Down => "Down",
            Key.Left => "Left",
            Key.Right => "Right",
            Key.None => "",
            _ => key.ToString(),
        };
    }

    public void Dispose()
    {
        foreach (var id in _actions.Keys.ToList())
            UnregisterHotKey(_hwnd, id);
        _actions.Clear();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}

/// <summary>
/// 命名热键集合：支持原子替换（失败恢复旧注册）与启动时的宽松注册。
/// 留空字符串表示禁用该热键。
/// </summary>
public sealed class HotkeySet : IDisposable
{
    private readonly HotkeyManager _manager;
    private readonly List<(string Name, string Combo, Action Action)> _active = new();
    private readonly Dictionary<string, int> _ids = new();

    public HotkeySet(HotkeyManager manager) => _manager = manager;

    /// <summary>当前已注册的绑定（留空项不在其中）。</summary>
    public IReadOnlyList<(string Name, string Combo)> Active =>
        _active.Select(b => (b.Name, b.Combo)).ToList();

    /// <summary>临时注销全部热键但保留绑定列表（设置页打开期间避免已注册热键拦截按键录制）；之后用 TryReplace 恢复。</summary>
    public void Suspend() => UnregisterAll();

    /// <summary>返回指定动作当前生效的热键；留空/启动时注册失败/未注册返回 null。</summary>
    public string? GetActiveCombo(string name)
    {
        foreach (var b in _active)
            if (b.Name == name) return b.Combo;
        return null;
    }

    /// <summary>
    /// 校验并原子替换全部热键：
    /// 先校验重复/格式（失败不改动任何注册），再注销旧注册并注册新绑定；
    /// 若有系统冲突导致失败，则注销已注册的新绑定并恢复旧绑定，返回 false 与错误信息。
    /// </summary>
    public bool TryReplace(IReadOnlyList<(string Name, string Combo, Action Action)> bindings, out string error)
    {
        error = string.Empty;
        var validation = HotkeyManager.Validate(bindings.Select(b => (b.Name, b.Combo)));
        if (validation != null)
        {
            error = validation;
            return false;
        }

        var old = _active.ToList();
        bool hadOld = _ids.Count > 0;
        UnregisterAll();

        if (!TryRegisterAll(bindings, out error))
        {
            UnregisterAll();
            if (hadOld) TryRegisterAll(old, out _); // 尽力恢复旧注册
            return false;
        }

        _active.Clear();
        _active.AddRange(bindings.Where(b => !string.IsNullOrWhiteSpace(b.Combo)));
        return true;
    }

    /// <summary>
    /// 启动时宽松注册：跳过无法解析、重复或系统冲突的项，其余继续生效。
    /// 返回是否全部成功；errors 中为各失败项原因。
    /// </summary>
    public bool ApplyInitial(IReadOnlyList<(string Name, string Combo, Action Action)> bindings, out List<string> errors)
    {
        errors = new List<string>();
        UnregisterAll();
        _active.Clear();
        var seen = new Dictionary<(uint Mods, uint Vk), string>();

        foreach (var b in bindings)
        {
            if (string.IsNullOrWhiteSpace(b.Combo)) continue;
            if (!HotkeyManager.TryParse(b.Combo, out uint mods, out uint vk))
            {
                errors.Add($"无法解析热键：{b.Name}（{b.Combo.Trim()}）");
                continue;
            }
            var key = (mods, vk);
            if (seen.TryGetValue(key, out var other))
            {
                errors.Add($"热键重复：{other} 与 {b.Name} 都使用 {b.Combo.Trim()}");
                continue;
            }
            int id = _manager.Register(b.Combo, b.Action, out _);
            if (id < 0)
            {
                errors.Add($"热键注册失败（{b.Name}：{b.Combo.Trim()}），可能被其他程序占用，请更换组合键");
                continue;
            }
            seen[key] = b.Name;
            _active.Add(b);
            _ids[b.Name] = id;
        }
        return errors.Count == 0;
    }

    private bool TryRegisterAll(IReadOnlyList<(string Name, string Combo, Action Action)> bindings, out string error)
    {
        error = string.Empty;
        _ids.Clear();
        foreach (var b in bindings)
        {
            if (string.IsNullOrWhiteSpace(b.Combo)) continue;
            int id = _manager.Register(b.Combo, b.Action, out _);
            if (id < 0)
            {
                error = $"热键注册失败（{b.Name}：{b.Combo.Trim()}），可能被其他程序占用，请更换组合键";
                return false;
            }
            _ids[b.Name] = id;
        }
        return true;
    }

    private void UnregisterAll()
    {
        foreach (var id in _ids.Values) _manager.Unregister(id);
        _ids.Clear();
    }

    public void Dispose() => UnregisterAll();
}