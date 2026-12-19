using System.Windows.Input;
using System.Windows.Interop;
using OCRPlus.Services;

namespace OCRPlus.Tests;

/// <summary>S4：热键重复/系统冲突校验与失败回滚（使用真实隐藏窗口与 RegisterHotKey）。</summary>
public class HotkeyTests
{
    private sealed class HiddenWindow : IDisposable
    {
        private readonly HwndSource _source;
        public IntPtr Handle => _source.Handle;

        public HiddenWindow()
        {
            var parameters = new HwndSourceParameters("OCRPlusTestHotkeyHost")
            {
                WindowStyle = unchecked((int)0x80000000), // WS_POPUP
                Width = 0,
                Height = 0,
            };
            _source = new HwndSource(parameters);
        }

        public void Dispose() => _source.Dispose();
    }

    private static (string Name, string Combo)[] V(params (string Name, string Combo)[] items) => items;

    private static (string Name, string Combo, Action Action)[] B(
        params (string Name, string Combo, Action Action)[] items) => items;

    [Fact]
    public void Validate_NoConflicts_ReturnsNull()
    {
        string? error = HotkeyManager.Validate(V(
            ("截图识别", "F4"),
            ("剪贴板图片识别", "Ctrl+Shift+F4"),
            ("划词翻译", "Ctrl+Shift+D")));
        Assert.Null(error);
    }

    [Fact]
    public void Validate_DuplicateIgnoringCaseAndModifierOrder_ReturnsError()
    {
        string? error = HotkeyManager.Validate(V(
            ("截图识别", "F4"),
            ("剪贴板图片识别", "Ctrl+Shift+F4"),
            ("划词翻译", "shift+ctrl+f4")));
        Assert.NotNull(error);
        Assert.Contains("热键重复", error!);
        Assert.Contains("剪贴板图片识别", error!);
        Assert.Contains("划词翻译", error!);
    }

    [Fact]
    public void Validate_EmptyCombo_MeansDisabled_NotDuplicate()
    {
        Assert.Null(HotkeyManager.Validate(V(
            ("截图识别", ""),
            ("剪贴板图片识别", "   "),
            ("划词翻译", ""))));

        string? error = HotkeyManager.Validate(V(
            ("截图识别", ""),
            ("剪贴板图片识别", "Ctrl+Shift+D"),
            ("划词翻译", "Ctrl+Shift+D")));
        Assert.NotNull(error);
        Assert.Contains("热键重复", error!);
    }

    [Fact]
    public void Validate_InvalidCombo_ReturnsError()
    {
        string? error = HotkeyManager.Validate(V(("截图识别", "Ctrl+NotAKey")));
        Assert.NotNull(error);
        Assert.Contains("无法解析热键", error!);

        Assert.NotNull(HotkeyManager.Validate(V(("截图识别", "Ctrl+Shift"))));
    }

    [Fact]
    public void TryReplace_RegistersNonEmpty_AndSkipsEmpty()
    {
        TestUtil.RunSta(() =>
        {
            using var window = new HiddenWindow();
            using var manager = new HotkeyManager(window.Handle);
            using var set = new HotkeySet(manager);

            bool ok = set.TryReplace(B(
                ("截图识别", "Ctrl+Alt+Shift+F9", () => { }),
                ("剪贴板图片识别", "", () => { }),
                ("划词翻译", "Ctrl+Alt+Shift+F10", () => { })), out var error);

            Assert.True(ok, error);
            Assert.Equal(2, set.Active.Count);
            Assert.DoesNotContain(set.Active, b => string.IsNullOrWhiteSpace(b.Combo));
        });
    }

    [Fact]
    public void TryReplace_Duplicate_Fails_AndKeepsOldRegistrations()
    {
        TestUtil.RunSta(() =>
        {
            using var window = new HiddenWindow();
            using var manager = new HotkeyManager(window.Handle);
            using var set = new HotkeySet(manager);

            Assert.True(set.TryReplace(B(
                ("截图识别", "Ctrl+Alt+Shift+F9", () => { }),
                ("剪贴板图片识别", "Ctrl+Alt+Shift+F10", () => { })), out var err1), err1);
            var oldActive = set.Active.ToList();

            bool ok = set.TryReplace(B(
                ("截图识别", "Ctrl+Alt+Shift+F11", () => { }),
                ("剪贴板图片识别", "ctrl+alt+shift+f11", () => { })), out var error);

            Assert.False(ok);
            Assert.Contains("热键重复", error);

            // 旧注册保持不变
            Assert.Equal(oldActive, set.Active.ToList());

            // 验证旧热键仍被占用（无法被其它窗口再注册）
            using var probeWindow = new HiddenWindow();
            using var probe = new HotkeyManager(probeWindow.Handle);
            Assert.True(probe.Register("Ctrl+Alt+Shift+F9", () => { }, out _) < 0);
        });
    }

    [Fact]
    public void TryReplace_SystemConflict_Fails_AndRestoresOldRegistrations()
    {
        TestUtil.RunSta(() =>
        {
            // 模拟系统/其它程序占用 Ctrl+Alt+Shift+F8
            using var blockerWindow = new HiddenWindow();
            using var blocker = new HotkeyManager(blockerWindow.Handle);
            int blockedId = blocker.Register("Ctrl+Alt+Shift+F8", () => { }, out var blockErr);
            Assert.True(blockedId > 0, blockErr);

            using var window = new HiddenWindow();
            using var manager = new HotkeyManager(window.Handle);
            using var set = new HotkeySet(manager);
            Assert.True(set.TryReplace(B(
                ("截图识别", "Ctrl+Alt+Shift+F9", () => { }),
                ("剪贴板图片识别", "Ctrl+Alt+Shift+F10", () => { })), out var err1), err1);
            var oldActive = set.Active.ToList();

            // 新配置包含被占用的热键 => 失败
            bool ok = set.TryReplace(B(
                ("截图识别", "Ctrl+Alt+Shift+F8", () => { }),
                ("剪贴板图片识别", "Ctrl+Alt+Shift+F9", () => { })), out var error);

            Assert.False(ok);
            Assert.Contains("占用", error);

            // 旧配置的注册必须被恢复
            Assert.Equal(oldActive, set.Active.ToList());
            using var probeWindow = new HiddenWindow();
            using var probe = new HotkeyManager(probeWindow.Handle);
            Assert.True(probe.Register("Ctrl+Alt+Shift+F9", () => { }, out _) < 0);
            Assert.True(probe.Register("Ctrl+Alt+Shift+F10", () => { }, out _) < 0);

            // 冲突方仍持有 F8
            using var probe2Window = new HiddenWindow();
            using var probe2 = new HotkeyManager(probe2Window.Handle);
            Assert.True(probe2.Register("Ctrl+Alt+Shift+F8", () => { }, out _) < 0);
        });
    }

    [Fact]
    public void ApplyInitial_SkipsDuplicateAndInvalid_KeepsOthers()
    {
        TestUtil.RunSta(() =>
        {
            using var window = new HiddenWindow();
            using var manager = new HotkeyManager(window.Handle);
            using var set = new HotkeySet(manager);

            bool allOk = set.ApplyInitial(B(
                ("截图识别", "Ctrl+Alt+Shift+F9", () => { }),
                ("重复项", "ctrl+alt+shift+f9", () => { }),
                ("无效项", "Ctrl+BadKey", () => { }),
                ("剪贴板图片识别", "Ctrl+Alt+Shift+F10", () => { })), out var errors);

            Assert.False(allOk);
            Assert.Equal(2, errors.Count);
            Assert.Equal(2, set.Active.Count);
            Assert.Contains(set.Active, b => b.Name == "截图识别");
            Assert.Contains(set.Active, b => b.Name == "剪贴板图片识别");
        });
    }

    [Fact]
    public void ApplyInitial_NewScreenshotTranslateConflict_OnlyDisablesNewAction()
    {
        TestUtil.RunSta(() =>
        {
            using var window = new HiddenWindow();
            using var manager = new HotkeyManager(window.Handle);
            using var set = new HotkeySet(manager);

            bool allOk = set.ApplyInitial(B(
                ("截图识别", "Ctrl+Alt+Shift+F9", () => { }),
                ("截图翻译", "ctrl+alt+shift+f9", () => { }), // 新动作冲突/被占用
                ("剪贴板图片识别", "Ctrl+Alt+Shift+F10", () => { })), out var errors);

            Assert.False(allOk);
            Assert.Contains(errors, e => e.Contains("截图翻译"));
            Assert.Contains(set.Active, b => b.Name == "截图识别");
            Assert.Contains(set.Active, b => b.Name == "剪贴板图片识别");
            Assert.DoesNotContain(set.Active, b => b.Name == "截图翻译");
        });
    }

    [Fact]
    public void TryReplace_EmptyDisablesAll_ReleasesOldRegistrations()
    {
        TestUtil.RunSta(() =>
        {
            using var window = new HiddenWindow();
            using var manager = new HotkeyManager(window.Handle);
            using var set = new HotkeySet(manager);
            Assert.True(set.TryReplace(B(
                ("截图识别", "Ctrl+Alt+Shift+F9", () => { })), out var err1), err1);

            Assert.True(set.TryReplace(B(
                ("截图识别", "", () => { })), out var err2), err2);
            Assert.Empty(set.Active);

            // 旧热键已释放，可被重新注册
            using var probeWindow = new HiddenWindow();
            using var probe = new HotkeyManager(probeWindow.Handle);
            int id = probe.Register("Ctrl+Alt+Shift+F9", () => { }, out var err3);
            Assert.True(id > 0, err3);
        });
    }

    [Fact]
    public void FormatCombo_DigitsLettersAliasesAndCanonicalization()
    {
        Assert.Equal("Ctrl+Shift+1", HotkeyManager.FormatCombo(ModifierKeys.Control | ModifierKeys.Shift, Key.D1));
        Assert.Equal("Alt+S", HotkeyManager.FormatCombo(ModifierKeys.Alt, Key.S));
        Assert.Equal("Shift+F4", HotkeyManager.FormatCombo(ModifierKeys.Shift, Key.F4));
        Assert.Equal("Ctrl+Alt+NumPad1", HotkeyManager.FormatCombo(ModifierKeys.Control | ModifierKeys.Alt, Key.NumPad1));
        Assert.Equal("Ctrl+Alt+R", HotkeyManager.FormatCombo("ctrl+alt+r"));
        Assert.Equal("Ctrl+1", HotkeyManager.FormatCombo("Ctrl+D1"));
        Assert.Equal("Ctrl+Enter", HotkeyManager.FormatCombo("Ctrl+Return"));
        Assert.Equal("Ctrl+Backspace", HotkeyManager.FormatCombo("Ctrl+Backspace"));
        Assert.Equal("", HotkeyManager.FormatCombo((string?)null));
        Assert.Equal("bad", HotkeyManager.FormatCombo("bad"));

        Assert.True(HotkeyManager.TryParse("Ctrl+1", out uint m1, out uint vk1));
        Assert.True(HotkeyManager.TryParse("Ctrl+D1", out uint m2, out uint vk2));
        Assert.Equal(m1, m2);
        Assert.Equal(vk1, vk2);
    }

    [Fact]
    public void Validate_DigitAliases_DetectDuplicate()
    {
        string? error = HotkeyManager.Validate(V(("截图识别", "Ctrl+D1"), ("截图翻译", "Ctrl+1")));
        Assert.NotNull(error);
        Assert.Contains("热键重复", error!);
    }

    [Fact]
    public void HotkeySet_GetActiveCombo_ReturnsOnlyRegisteredActions()
    {
        TestUtil.RunSta(() =>
        {
            using var window = new HiddenWindow();
            using var manager = new HotkeyManager(window.Handle);
            using var set = new HotkeySet(manager);
            Assert.True(set.TryReplace(B(
                ("截图识别", "Alt+Ctrl+Shift+F9", () => { }),
                ("截图翻译", "", () => { })), out var error), error);
            Assert.Equal("Alt+Ctrl+Shift+F9", set.GetActiveCombo("截图识别"));
            Assert.Null(set.GetActiveCombo("截图翻译"));
            Assert.Null(set.GetActiveCombo("不存在"));
        });
    }

    [Fact]
    public void TrayMenuText_ShowsActiveComboOrOmitsWhenDisabled()
    {
        Assert.Equal("截图识别（Alt+S）", TrayService.FormatMenuText("截图识别", "Alt+S"));
        Assert.Equal("截图识别（Ctrl+1）", TrayService.FormatMenuText("截图识别", "Ctrl+D1"));
        Assert.Equal("剪贴板图片识别", TrayService.FormatMenuText("剪贴板图片识别", null));
        Assert.Equal("剪贴板图片识别", TrayService.FormatMenuText("剪贴板图片识别", ""));
        Assert.Equal("剪贴板图片识别", TrayService.FormatMenuText("剪贴板图片识别", "   "));
    }

    [Fact]
    public void TryReplace_SystemConflict_ErrorIncludesActionNameAndCombo()
    {
        TestUtil.RunSta(() =>
        {
            using var blockerWindow = new HiddenWindow();
            using var blocker = new HotkeyManager(blockerWindow.Handle);
            int blockedId = blocker.Register("Ctrl+Alt+Shift+F8", () => { }, out var blockErr);
            Assert.True(blockedId > 0, blockErr);

            using var window = new HiddenWindow();
            using var manager = new HotkeyManager(window.Handle);
            using var set = new HotkeySet(manager);
            Assert.False(set.TryReplace(B(
                ("截图识别", "Ctrl+Alt+Shift+F8", () => { })), out var error));
            Assert.Contains("截图识别", error);
            Assert.Contains("Ctrl+Alt+Shift+F8", error);
            Assert.Contains("占用", error);
        });
    }
}