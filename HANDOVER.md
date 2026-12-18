# OCR+ 项目移交说明与审核指南

> 面向对象：接手审核本项目的第三方模型 / 工程师
> 文档目的：在不阅读全部源码的前提下，快速理解项目目标、架构、关键决策、已知问题与审核关注点
> 对应代码版本：**v1.2.9**（`src/OCRPlus/OCRPlus.csproj` 中 `<Version>`）

---

## 1. 项目概览

**OCR+** 是一个 Windows 桌面轻量工具，参考 [天若OCR](https://github.com/AnyListen/tianruoocr) 的交互思路（已停止维护的 C# WPF 项目），用现代 .NET 8 + WPF 重新实现。

核心能力：

| 能力 | 触发方式 | 说明 |
|---|---|---|
| 截图识别 | 全局热键 `F4`（默认） | 全屏冻结画面 → 鼠标拖拽选区 → 云端 OCR → 悬浮窗显示结果 |
| 剪贴板图片识别 | `Ctrl+Shift+F4`（默认） | 直接识别剪贴板里的图片，无需重新截图 |
| 划词翻译 | `Ctrl+Shift+D`（默认） | 模拟 Ctrl+C 取任意程序选中文本 → 云端翻译 → 悬浮窗显示 |
| 识别结果翻译 / 搜索 | 结果窗按钮 | 识别文本可编辑修正后翻译或百度搜索 |

设计约束（用户明确确认过的范围）：

- **仅 Windows 桌面端**（win-x64），常驻系统托盘，无主窗口，单实例
- **便携绿色单文件 exe**（self-contained，约 66MB，目标机器无需安装 .NET 运行时）
- 服务商可插拔：**OCR = 百度智能云 / 腾讯云**，**翻译 = 百度翻译 / 腾讯云机器翻译**，可任意组合
- 所有热键自定义；识别后自动复制可开关；开机自启动（HKCU Run 键）可开关
- API Key 不落明文（DPAPI 整文件加密）；配置支持导出/导入（可选密码跨机器迁移）
- **不做**：朗读（TTS）、自动更新、主题切换、在线账号体系
- 预留扩展槽位但未实现：表格识别 / 公式识别 / 二维码 / 以图搜图 / LLM 翻译

> ⚠️ 发布流程约定（来自用户）：**任何改动先构建测试版给用户验证，用户确认后才能更新 `publish\` 正式产物**。当前 `publish\OCRPlus.exe` 是 v1.2.9，用户尚未确认测试。

---

## 2. 仓库与产物

```
D:\Mine\Code\Zcode\OCR\
├── OCRPlus.sln
├── README.md                 # 面向用户的使用说明（部分内容落后于代码，见 §9）
├── HANDOVER.md               # 本文档
├── config.json.bak           # ⚠️ 用户的历史配置备份（DPAPI 密文，勿删勿外传）
├── scripts/publish.bat       # 发布脚本（self-contained 单文件）
├── src/OCRPlus/              # 唯一项目（无多项目分层，刻意保持轻量）
└── publish/                  # 发布产物目录
    ├── OCRPlus.exe           # v1.2.9，约 66MB，单文件
    ├── OCRPlus.pdb
    ├── config.json           # ⚠️ 用户真实配置（含真实 API Key，DPAPI 加密，勿删勿外传）
    ├── config.json.bak       # ⚠️ 自动备份
    └── crash.log             # 崩溃/异常日志（见 §9.3）
```

> **审核注意**：`publish/config.json`、`publish/config.json.bak`、根目录 `config.json.bak` 属于用户数据，**不是项目源码**。请勿在报告中转述其内容，也不要删除——历史上曾两次误删用户配置。

---

## 3. 技术栈与构建

- **语言/框架**：C# 12 / .NET 8（`net8.0-windows`），WPF（主 UI）+ WindowsForms（仅用于 `NotifyIcon` 托盘图标与 `ContextMenuStrip`）
- **NuGet 依赖**：仅 1 个 `System.Security.Cryptography.ProtectedData` 8.0.0（DPAPI）
- **Manifest**（`src/OCRPlus/app.manifest`）：`asInvoker`（无需管理员）、`PerMonitorV2` DPI 感知、`longPathAware`
- **隐式 using 补充**（`GlobalUsings.cs`）：`System.IO`、`System.Net.Http`（WindowsDesktop SDK 默认不含）
- **代码规模**：约 2500 行手写 C#/XAML（不含 obj 生成代码），分布在 20 个 .cs + 8 个 .xaml

### 构建

```bat
dotnet build src\OCRPlus\OCRPlus.csproj          :: Debug 构建
scripts\publish.bat                              :: 发布到 publish\OCRPlus.exe
```

**本机环境注意**：这台机器没有系统级 .NET SDK（`C:\Program Files\dotnet` 只有运行时）。SDK 8.0.424 装在用户目录 `C:\Users\Administrator\AppData\Local\Microsoft\dotnet`，Bash 会话需用完整路径调用：`/c/Users/Administrator/AppData/Local/Microsoft/dotnet/dotnet.exe`。`publish.bat` 已内置 PATH 回退逻辑。

发布参数：`-c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true`。

---

## 4. 架构与文件职责

单项目、无分层框架，按职责分三个目录：

### 4.1 入口与编排

| 文件 | 职责 |
|---|---|
| `App.xaml.cs` | 单实例互斥（`Global\OCRPlus.SingleInstance`）；注册 3 个全局异常处理器写 `crash.log`；创建 `AppController` 并 `Start()` |
| `AppController.cs` | **编排中心**：加载配置、创建隐藏热键宿主窗口、托盘、热键分发、三大功能入口、识别/划词流程、翻译窗单例管理 |
| `AppInfo.cs` | 从程序集读版本号（显示在托盘提示、设置标题、关于区） |
| `App.xaml` | 全局样式：`FlatButton`、`PrimaryButton`、`FlatIconButton`、`PinToggleButton` |

### 4.2 Services（基础设施）

| 文件 | 职责与关键点 |
|---|---|
| `AppPaths.cs` | 配置目录：优先 exe 同目录（写探针测试），不可写则回退 `%APPDATA%\OCRPlus` |
| `AppConfig.cs` | 配置模型：`OcrProvider`/`TranslateProvider`（"Baidu"/"Tencent"）、`BaiduKeys`（4 项）、`TencentKeys`（2 项，OCR 与翻译共用）、`HotkeySettings`（3 个热键）、`AutoCopyAfterOcr`、`AutoStart`、`FirstRunDone` |
| `ConfigService.cs` | 整份 JSON 经 DPAPI（当前用户级）加密落盘；保存前把旧文件复制为 `config.json.bak`；加载顺序 `config.json` → `.bak` → `%APPDATA%\OCRPlus\config.json`，从备份恢复时写回 |
| `Dpapi.cs` | `ProtectedData.Protect/Unprotect`（CurrentUser）封装 |
| `ConfigTransfer.cs` | 配置导出/导入：魔数 `OCRP` + 类型字节（0=DPAPI 本机包，1=AES-GCM+PBKDF2-SHA256 100k 次 + 随机 salt/nonce/tag，可跨机器） |
| `Native.cs` | Win32 封装：虚拟桌面物理像素边界（`GetSystemMetrics` 76-79）、`GetCursorPos`、按显示器取 DPI（`MonitorFromPoint`+`GetDpiForMonitor`）、`PlaceNear`（右→左→下→上→居中钳制）、`ClampToScreen`、`WindowRect`、`SetWindowPos` |
| `HotkeyManager.cs` | `RegisterHotKey`/`UnregisterHotKey` 封装 + 字符串解析（`Ctrl+Shift+F4` 等，支持修饰键与单字符/`Key` 枚举）；`WM_HOTKEY` 分发 |
| `TrayService.cs` | `NotifyIcon` 托盘：菜单（截图/剪贴板/划词/设置/退出）、双击截图、气泡提示 `Toast` |
| `IconFactory.cs` | 运行时 GDI+ 画 32×32 托盘图标（蓝色圆底白 "O+"），`DestroyIcon` 释放句柄，免打包 .ico |
| `ClipboardService.cs` | 剪贴板读写，6 次×60ms 重试应对占用；图片转 PNG 字节 |
| `AutoStartService.cs` | HKCU `Software\Microsoft\Windows\CurrentVersion\Run` 写/删 `OCRPlus` 值，路径取 `Environment.ProcessPath` |
| `DiagLog.cs` | 诊断日志：写 `%TEMP%\ocrplus_translate.log`（划词/翻译/重试/布局等），**隐私影响见 §8** |

### 4.3 Providers（服务商可插拔层）

- 接口：`IOcrProvider`（`Name`、`RecognizeAsync(png)`、`TestAsync()`）、`ITranslateProvider`（`Name`、`TranslateAsync(text, from, to)`、`TestAsync()`）
- 实现：
  - `BaiduOcrProvider`：OAuth 换 `access_token`（缓存到过期前 60s），`POST general_basic`，`error_code=110`（token 失效）重试一次；`language_type=CHN_ENG`
  - `TencentOcrProvider`：`GeneralBasicOCR`（2018-11-19，区域 `ap-guangzhou`），`LanguageType=auto`
  - `TencentCloudClient`：**TC3-HMAC-SHA256** 签名客户端（`content-type;host;x-tc-action` 三头），OCR 与翻译共用
  - `BaiduTranslateProvider`：MD5 签名 `appid+q+salt+密钥`；**`to == "kr"` 时映射为百度代码 `"kor"`**；`from=auto` 返回与原文完全一致时用显式来源语言重试一次
  - `TencentTranslateProvider`：`TextTranslate`（2018-03-21）；同样有 no-op 重试
- `ProviderFactory`：按 `cfg.OcrProvider`/`cfg.TranslateProvider` 选择（"Tencent" 分支，否则默认百度）
- `LanguageHelper`（同文件）：语言常量 `auto/zh/en/jp/kr`、`DetectTarget`（CJK 字符占"汉字+字母"比例 ≥ 30% → 译英，否则译中）、`DisplayName`、`Opposite`

### 4.4 Windows（界面）

| 窗口 | 说明 |
|---|---|
| `ScreenshotOverlayWindow` | **全屏选区遮罩**（核心，见 §5.2）。不透明窗口（`Background=#000000`，v1.2.9 起去掉 `AllowsTransparency` 省 ~40MB 内存）；冻结画面、压暗、选区全部在 GDI+ 位图内合成，`WriteableBitmap`（Bgr24）复用显示；物理像素坐标；Esc 用全局热键 + 窗口按键双保险，右键取消 |
| `ResultWindow` | 识别结果悬浮窗（400×… 分层窗口 `AllowsTransparency=True`）：头部（标题、服务商徽章、置顶开关、✕）、可编辑 `TextBox`（不再是只读）、底部字数 + 复制/翻译/搜索 + 扩展槽 `ExtraActionsHost`。支持**消息模式** `ShowMessage`（隐藏按钮，仅提示）与 `ShowText`；Esc 关闭；高度显式计算 `FitHeight`；`AddAction(name, handler)` 预留扩展 |
| `TranslateWindow` | 翻译悬浮窗（单例复用）：原文灰卡片（最多 100 字）、译文区（ScrollViewer）；方向徽章可点击弹出语言菜单（自动（中英）/中文/English/日本語/한국어）；「换向」把当前译文当新原文反向翻译；**代际守卫** `_generation` 丢弃过期异步结果；`FitHeight` 用独立探针 `TextBlock` 量高（避开 ScrollViewer 约束） |
| `SettingsWindow` | 服务商下拉 + 各 Key 输入（PasswordBox）+ 测试连接；热键捕获（`PreviewKeyDown`，Esc 清空，纯修饰键忽略）；自动复制/自启动复选框；「数据」区导出/导入配置；「关于」区（版本 + 静态更新日志，快捷键说明已按用户要求移除）；保存/取消/恢复默认 |
| `FirstRunWindow` | 首次启动引导：4 个直达服务商申请页按钮（默认浏览器打开）+ 去设置 |
| `PasswordDialog` | 导出/导入用密码框（可留空表示不加密） |

---

## 5. 关键流程

### 5.1 启动

1. `App.OnStartup`：挂异常处理器 → 建全局 Mutex（已有实例则弹提示显示当前版本号后退出）→ `new AppController()`（读配置、建 `HwndSource("OCRPlusHotkeyHost")` 热键宿主、装托盘）→ `Start()`：应用自启动、注册 3 个热键（失败弹 MessageBox）、若 `!FirstRunDone` 则置真保存并显示引导窗。

### 5.2 截图 OCR（`F4`）

1. `AppController.ScreenshotOcr`：防重入 `_overlayOpen`；建 `ScreenshotOverlayWindow`，订阅 `RegionSelected` 后 `Show()`。
2. 遮罩 `OnSourceInitialized`：取虚拟桌面物理边界 → `CaptureScreen()`（24bpp 全屏 `CopyFromScreen` 到 `_screen`，`_display` 复制一份，`EnsureView()` 建 `WriteableBitmap`，`PushDisplay()`）→ 按 WPF DIP 设初始 Left/Top/Width/Height → 在自身 hwnd 注册全局 `Escape` 热键 → `Loaded` 里 `SetWindowPos` 以物理像素锁定窗口覆盖整个虚拟桌面。
3. 鼠标按下/移动：`Native.GetCursorPos` 取物理坐标 → `RedrawSelection()`：`_display` 重画 `_screen` → 选区外部上/下/左/右四条矩形填 `Color.FromArgb(130,0,0,0)` 压暗 → 画 2px `#2D6CDF` 边框 → `PushDisplay()` 写回复用的 `WriteableBitmap`。相同选区跳过重绘（`_lastSel` 缓存）。
4. 松开：选区 < 2×2 视为取消关闭；否则 `CropPng` 从**原始 `_screen`**（不含压暗/边框）按物理坐标裁剪 PNG，携带鼠标松开时的选区物理矩形触发 `RegionSelected`，关闭窗口（`OnClosed` 释放资源并后台 `GC.Collect`）。
5. `OcrAsync(png, anchor)`：按配置创建 provider → 识别 → 空文本 → `ResultWindow.ShowMessage("未识别到文字，请换一个区域重试。")`；开启自动复制 → **静默**写剪贴板；否则 → `ResultWindow.ShowText(text, anchor)`；异常 → `ResultWindow.ShowMessage("识别失败：" + ex.Message)`。

**设计要点**：整个选区交互不依赖 WPF 的 DIP/DPI 换算（历史 bug：跨 DPI 多显示器下选框与裁剪错位），坐标、截图、裁剪、显示全部在物理像素空间，`Image` 以 `Stretch=Fill` 1:1 显示。

### 5.3 剪贴板图片识别（`Ctrl+Shift+F4`）

`ClipboardService.GetImagePng()`：无图片 → `Toast("剪贴板中没有图片")`；有则 `OcrAsync(png, null)`（结果窗跟随光标）。

### 5.4 划词翻译（`Ctrl+Shift+D`）

1. 读当前剪贴板文本（诊断用）+ `GetClipboardSequenceNumber()` 记 `seqBefore`。
2. `SimulateCtrlC()`：若 Shift/Alt 正被物理按下先 `keybd_event` 抬起（否则目标程序收到 `Ctrl+Shift+C` 不复制），再发 Ctrl+C；**发送后不恢复**按下状态（恢复会导致 Shift 卡死污染后续选区，修饰键随用户下次按键自然同步）。
3. 轮询 15×60ms 等序号变化；不变 → `Toast("未检测到选中的文本，请先在任意程序中选中文字")` 并返回。
4. 序号变化后最多 8×60ms 循环读剪贴板文本（**先等序号再读**，避免读到上次残留内容），空 → 同上 Toast。
5. `TranslateText(after, null)` → 单例 `TranslateWindow.ShowWithAsync(text, anchor)`：
   - `++_generation`（代际守卫）；`_autoDetect=true`；`DetectTarget` 得目标语言；原文截 100 字显示；`FitHeight`+`PlaceNear`；`Show/Activate`；`Loaded` 后 `ClampToScreen`；
   - `RunTranslateAsync(gen)`：调 provider → 返回时 `gen != _generation` 则丢弃 → 否则更新译文、重新 `FitHeight` + `ClampToScreen`、写诊断日志；异常显示在译文区并标「失败」。
   - 点方向徽章 → 弹出语言菜单 → `SetTarget` 手动指定语言（`_autoDetect=false`，仅当前窗口生效；下次划词恢复自动）。
   - 「换向」：`_sourceText = _lastResult`，`_target = _srcLang`，`_srcLang` 互换，重新翻译（`_autoDetect=false`）。
   - 「复制译文」静默；Esc 关闭。

### 5.5 结果窗交互

- 文本可直接编辑；`TextChanged` 实时更新字数；复制/翻译/搜索/扩展动作都读取 `CurrentText`（修正后文本）。
- 「搜索」→ `Process.Start("https://www.baidu.com/s?wd=" + Uri.EscapeDataString(text), UseShellExecute=true)`（系统默认浏览器）。
- 「翻译」→ `controller.TranslateText(CurrentText, Native.WindowRect(this))`（锚点为结果窗物理矩形）。
- 置顶 ToggleButton 控制 `Topmost`；Esc 关闭；头部非按钮区可拖窗。

### 5.6 配置读写、备份与迁移

- 位置：exe 同目录（便携）或 `%APPDATA%\OCRPlus`（不可写时）。
- 保存：序列化 JSON → DPAPI 加密 → 旧文件先拷成 `config.json.bak` → 写 `config.json`。
- 加载：`config.json` → `.bak` → `%APPDATA%` 三级兜底，损坏自动跳下一个；从后两者恢复会写回。
- 导出/导入（设置页）：`OCRP` + 类型字节 + 载荷；无密码 DPAPI（仅本机当前用户可解），有密码 AES-GCM + PBKDF2（可跨机器）；导入先试空密码，返回"需要密码"再弹框；导入覆盖全部并 `ReplaceConfig` 立即生效（重存、重注册热键、同步自启动）。

---

## 6. 关键设计决策与原因（审核时重点理解）

| 决策 | 原因 / 踩过的坑 |
|---|---|
| 遮罩窗**物理像素**坐标（`GetCursorPos`+`GetSystemMetrics`），选区/压暗画进位图显示 | 原用 WPF DIP 坐标，跨 DPI 多显示器下选区与识别内容错位；改位图合成后 DPI 彻底解耦 |
| 遮罩窗为**不透明**普通窗口（v1.2.9） | 原 `AllowsTransparency` 分层窗口渲染内存多 ~40MB、性能差；位图已全屏铺满故不需要透明 |
| 遮罩用 `WriteableBitmap` **复用** + `WritePixels` | 原每帧 `BitmapSource.Create` 新建 ~8MB 缓冲导致拖拽期间内存堆积 |
| Esc 在遮罩期间注册**全局热键** + 窗口 KeyDown + 右键 | 遮罩被热键后台唤起时常拿不到键盘焦点，窗口收不到 Esc |
| 位图 `24bppRgb`、`PixelFormats.Bgr24` | 32bpp 的 alpha 预乘问题会把画面显示成黑 |
| 结果窗/翻译窗**显式计算高度**（`FitHeight`），不用 `SizeToContent` | 分层窗口（AllowsTransparency）+ `SizeToContent`+`MaxHeight` 用无限高度测量，底部按钮被排到可视区外（"长文本吞按钮"）；又因 DockPanel 末子元素被强制填充改成 Grid `Auto/*/Auto` |
| 翻译窗**单例复用** + **代际守卫** `_generation` | 多窗口并存会看到旧内容；并发请求乱序返回会覆盖窗口；新请求递增代际，过期结果丢弃 |
| 划词用 `keybd_event`（EntryPoint="keybd_event"）且**不恢复**修饰键 | 用户按 `Ctrl+Shift+D` 时 Shift 仍按下会变 `Ctrl+Shift+C`；恢复按下会让 Shift 卡死；P/Invoke 方法名与导出名不同必须写 `EntryPoint`（`GetCursorPosNative` 同理，曾漏写导致崩溃） |
| 划词先等剪贴板**序号变化**再读文本 | 复制落地前先读会读到上次残留的旧文本，表现为"偶发显示上次内容" |
| 结果窗文本**可编辑** | 识别错字改完再复制/翻译/搜索 |
| 识别失败/未识别在**结果窗消息模式**提示，自动复制静默，复制静默 | 用户明确反馈：浮条太丑（已删）、系统弹窗/托盘气泡烦；最终方案是结果窗显示提示 + 自动复制静默 + 复制静默 |
| 配置整文件 DPAPI 加密 + 三级加载兜底 + 保存留 `.bak` | 用户要求 Key 不落明文；防误删/换目录丢配置 |
| 单实例 Mutex + 提示显示版本号 | 托盘常驻，关窗口不退出，容易以为换了新版本实则旧进程占用 exe 文件 |
| 运行时画托盘图标 | 免打包 .ico 资源，保持极简单文件 |
| 提供方统一 20s HttpClient 超时；no-op 重试；`kr→kor` 映射 | 百度 `from=auto` 偶尔误判来源导致原样返回，用显式来源语言重试一次修正方向；百度韩语代码是 `kor` |

---

## 7. 线程模型与依赖说明

- WPF 单 UI 线程（STA）；`async/await` 全部回到 UI 上下文更新控件（`ShowWithAsync`/`RunTranslateAsync` 在 UI 线程调用）。
- `OcrAsync` 在 `RegionSelected` 事件里 `await`（async void 事件处理器），异常已用 try/catch 兜住并显示在结果窗。
- `AppController.TranslateText` 是 `void` + fire-and-forget `_ = ShowWithAsync(...)`，内部 top-level 只有窗口创建/显示可能同步抛错（已 catch 弹 MessageBox），布局错误 catch 后记日志不阻塞显示。
- `ScreenshotOverlayWindow.OnClosed` 起后台 Task 做 `GC.Collect`（仅回收瞬时缓冲，无共享状态）。
- 网络：仅 `BaiduOcrProvider`/`BaiduTranslateProvider`/`TencentCloudClient` 用静态 `HttpClient`；无遥测/无自建服务端；搜索与引导页通过系统默认浏览器打开外部 URL。
- 无后台服务、无计划任务、无驱动、无全局键盘钩子；全局热键走 `RegisterHotKey`（不改键鼠钩子）。

---

## 8. 安全与隐私审核要点

1. **Key 存储**：`config.json` 为 DPAPI 当前用户级密文；同机同用户可解，拷走不可用。明文 Key 仅在进程内存与设置页 `PasswordBox`/`TextBox` 中。
2. **导出安全**：无密码导出 = DPAPI 包（仅本机当前用户可解，**不是**可迁移包）；有密码 = PBKDF2-SHA256（100k 迭代，16B salt）+ AES-GCM（12B nonce + 16B tag），密码错误/损坏会分别提示。
3. **诊断日志有文本内容**：`DiagLog` 把选中的/翻译的文本前 20–24 字符写入 `%TEMP%\ocrplus_translate.log`（用于远程排查划词/方向问题）。**这是有意的临时诊断设施，但属于隐私面**（可能含用户选中的片段）。审核时可评估：是否保留、是否改为仅在调试开关开启时写、或截断更严格。`crash.log` 在配置目录写异常堆栈（不含 Key，但可能含异常消息里的响应片段）。
4. **剪贴板读取**：划词会先读一次当前剪贴板文本（仅用于诊断日志的 `before`），随后强制 Ctrl+C 覆盖。若用户剪贴板里有敏感文本，`before` 的片段可能进入日志——同上一条。
5. **外部网络**：仅百度/腾讯官方 API 域名（`aip.baidubce.com`、`fanyi-api.baidu.com`、`ocr.tencentcloudapi.com`、`tmt.tencentcloudapi.com`）；引导页/搜索跳转用系统默认浏览器。无自建域名。
6. **权限**：`asInvoker`，无管理员、无 UAC；写注册表仅 HKCU Run 键；写文件仅配置目录与 `%TEMP%`。
7. **自启动**：`Environment.ProcessPath` 加引号写 Run 键；单文件模式下需确认写入的是解压后的真实 exe 路径还是临时路径（值得审核核实——单文件运行时 `Environment.ProcessPath` 通常返回 bundle exe 自身路径）。
8. **截图数据**：仅在内存中，选区 PNG 通过 HTTPS 发往所选 OCR 服务商；不落盘。
9. **输入注入**：`keybd_event` 仅发 Ctrl+C（以及必要时抬起 Shift/Alt），不发送其它按键。

---

## 9. 已知限制、技术债与待审核问题

### 9.1 功能/实现层面

1. **Tencent 多语言代码可能不匹配**：`LanguageHelper` 使用 `jp`/`kr`；百度适配了 `kr→kor`，但腾讯云 TMT 一般使用 `ja`/`ko`，目前**未做腾讯侧映射**（选择日/韩 + 腾讯翻译时可能报错）。请审核确认腾讯 API 语言代码并补齐映射。
2. **no-op 重试的显式来源语言**只区分 `zh`/`en`（`to == "zh" ? "en" : "zh"`）；目标为日/韩且原文为中文时，重试来源可能不正确（或不需要重试）。
3. **百度 OCR token 重试路径代码重复**：`RecognizeWithTokenAsync` 与主流程几乎相同（可合并）。
4. **无测试工程**：整个项目无自动化测试；验证依赖脚本化 UI 冒烟（见 §11 的验证方式）和用户真机复测。
5. **UI 字符串硬编码中文**，未做本地化资源。
6. **布局魔法数**：`FitHeight` 的宽度/高度常数（412/352/40/12/20/46 等）与 XAML 边距耦合，改动 XAML 需同步改代码；无自动化布局断言。
7. **设置窗热键捕获只处理单键 + 修饰键**，不支持多键序列；全局热键冲突时弹 MessageBox 后该热键失效（未自动回退）。
8. **OCR 结果窗可编辑 TextBox**：使用默认 WPF 右键菜单/选择行为；编辑后高度不会随内容增长（有滚动条），是已知折衷。
9. **翻译窗原文截断 100 字显示**，但实际翻译用完整原文（`_sourceText` 未截断）——提示用户时需注意。
10. **翻译窗 `ShowWithAsync` 中对 `_target` 赋值重复**（`DetectTarget` 调用了两次，第一次的 `_srcLang` 已由第一次结果计算，二次赋值一致但冗余）。
11. **ReplaceConfig 后旧设置窗未刷新热键显示**（`LoadConfig` 已调用；但 `HotkeySummary` 已移除），再核对无遗留控件引用。
12. **`DiagLog` 命名空间**：`AppController`、`TranslateWindow` 用 `Services.DiagLog` / `DiagLog` 两种写法（可读性小问题）。
13. **AES 导出包未做版本/完整性头**（仅类型字节 + 载荷；AES-GCM 自带 tag 校验）。
14. **多显示器 / 跨 DPI 的自动化验证不足**：开发机为单显示器 1536×864@100%（实际物理 1920×1080 经 DPI 虚拟化），物理像素方案在跨屏不同缩放下的真实表现依赖用户环境验证。
15. **内存**：空闲私有内存约 100MB（托管堆仅 ~1MB，几乎全是 .NET 运行时 + WPF 原生的已提交内存），遮罩打开约 +65MB；已做的优化：遮罩改不透明 + `WriteableBitmap` 复用 + 关闭后 GC。若需再降需改框架依赖发布（exe ~1.5MB，目标机安装 .NET 8 桌面运行时）——用户未拍板，未实施。

### 9.2 文档漂移

- `README.md` 提到"识别中…"浮条/轻量浮条提示——**该功能 v1.2.4 起已整体删除**，现在识别中静默、失败/未识别显示在结果窗消息模式、自动复制静默、复制静默。`README.md` 的"功能与默认热键"表、识别提示段、FAQ 的"浮条"描述需更新。
- 设置页「关于」的更新日志写的是 v1.2.0 的条目，未记录 v1.2.1–v1.2.9 的变化（用户只要求版本与更新日志，未要求逐版维护）。
- 设置页「关于」已按用户要求移除快捷键说明（保留版本 + 简介 + 更新日志）。

### 9.3 `publish/crash.log` 中的条目

当前有一条例异常日志（`2026-08-16 10:17:11`）：

```
System.DllNotFoundException: Dll was not found.
   at __std_type_info_destroy_list(__type_info_node*)
   at __scrt_uninitialize_type_info()
   at _app_exit_callback()
   at <CrtImplementationDetails>.ModuleUninitializer.SingletonDomainUnload
```

这是 **进程退出阶段** C++/CLI（WPF 原生组件）静态析构抛出的噪声（单文件自解压 + 运行时卸载时常见），不影响功能；已确认应用运行期间正常。"崩溃日志记录器会把它写进 crash.log"导致文件看起来有错误。可考虑过滤该类退出期条目或明确其为无害。

### 9.4 仓库卫生

- 根目录 `config.json.bak` 是用户手动备份，不属于源码，提交/外发前应排除。
- `publish/` 下 exe/pdb 为构建产物（约 66MB），`publish/config*.json` 为用户配置——三者都不应作为源码分发。
- `src/OCRPlus/obj`、`bin` 存在构建中间产物（未 .gitignore，因项目未初始化 git）。

---

## 10. 建议审核重点（给第三方模型）

1. **正确性**
   - 物理像素坐标链路：`CaptureScreen` 的 `CopyFromScreen` 区域 → `RedrawSelection` 的 clamp/矩形 → `CropPng` 的裁剪区域 → `ScreenshotResult.ScreenBounds` 与 `Native.PlaceNear` 的 DPI 换算是否自洽（`vs.X + Left*dpi` 等符号、负坐标多屏）。
   - `SetWindowPos` 只用 `SWP_SHOWWINDOW | SWP_NOACTIVATE`，是否需要在 `Loaded` 后再设一次 `Topmost` / 避免焦点抢占。
   - 遮罩窗口改为不透明后，`Topmost` 与 `ShowInTaskbar=False` 的行为、以及 `Focusable`/Esc 热键注册在遮罩关闭时是否正确 `Dispose`。
   - `TranslateSelection` 的时序：`before` 读取时机、序号轮询上限（15×60ms）与慢应用（>900ms 复制）是否足够；剪贴板读取重试 8×60ms。
   - `SimulateCtrlC` 不恢复 Shift/Alt 的副作用（长按 Shift 的用户、输入法场景）。
   - `TranslateWindow` 的 `_generation` 是否覆盖所有异步路径（`ShowWithAsync`/`SetTarget`/`Swap_Click`）及 `_target`/`_srcLang` 在换向/手动选语言后的语义一致性。
   - `DetectTarget` 的 30% 阈值与日/韩文本（假名/谚文会被计为 `char.IsLetter` → 可能被判为译中，若用户手动选日/韩则 OK；自动模式只覆盖中英）。
   - 配置 DPAPI 异常处理、`ConfigService.Load` 返回默认后是否会被后续 `Save` 静默覆盖用户备份（`FirstRunDone` 逻辑）；导入配置的路径校验（目前仅文件对话框选择）。
   - 单实例 Mutex 命名空间（`Global\` 在无管理员/多会话环境是否可能受限——通常可创建但命名对象权限需注意）。
   - 所有 P/Invoke 的 `EntryPoint`/字符集/参数签名（`GetCursorPosNative`、`KeybdEvent`、`RegisterHotKey`、`GetDpiForMonitor`、`SetWindowPos`、`DestroyIcon`、`GetClipboardSequenceNumber` 等）。
   - 腾讯 TC3 签名实现细节（canonical request 的 content-type 值与 `StringContent` 实际头是否一致、`x-tc-action` 小写规则、日期/时区）；百度签名与 token 缓存；错误码处理；HTTP 状态码未检查/解析失败是否抛出可读异常。
   - 语言代码映射（百度 `kor`、`jp`；腾讯期望值待确认）。
2. **稳定性/资源**
   - 长时间拖拽时 `RedrawSelection` 每帧 GDI+ 全屏重绘的 CPU/内存峰值；`_lastSel` 缓存是否可能跳过必要的重绘（如窗口尺寸变化）。
   - `OcrAsync` 并发（连点 F4/两次识别）是否可能堆叠多个结果窗或乱序显示；`ScreenshotOcr` 的 `_overlayOpen` 防重入。
   - 窗口资源释放（模板 `Bitmap`/`WriteableBitmap`/HICON/热键）；`OnClosed` 中后台 GC 的合理性。
   - 空/异常配置下各窗的健壮性（`LastResult` 空时换向按钮无操作等）。
3. **安全/隐私**
   - 见 §8；重点：`DiagLog` 文本内容、`before` 剪贴板读取、crash.log 内容。
4. **可维护性**
   - 测试缺失、魔法数、README 漂移、Provider 重复代码、中文硬编码。
5. **待确认的原生行为**
   - 单文件发布下 `Environment.ProcessPath` 用于自启动写入的路径正确性。
   - 遮罩改为不透明窗口后是否影响多屏拼接下的覆盖范围（虚拟桌面负坐标等）。

---

## 11. 已做的验证方式（供参考）

无单元测试；此前用脚本化方式验证过以下行为（脚本为一次性，未入库）：

- 构建 0 error/0 warning（Debug/Release），发布后校验 `FileVersion`。
- 单实例提示、首次引导、配置保存与 `config.json.bak` 自动恢复（用"标记内容"法验证恢复确实来自备份）、配置导出/导入（含密码/无密码）。
- 截图遮罩：F4 触发（PostMessage WM_HOTKEY 或 SendKeys）→ 画面压暗/选区边框像素采样、应用侧坐标日志；
- 划词翻译：notepad 选中文本 → 模拟按住 Ctrl+Shift 按 D → 剪贴板内容正确替换 → 翻译窗出现 → 真实 key 翻译成功（"Good morning…"→"早上好，你今天怎么样？"）；
- 真实配置端到端：百度 OCR / 百度翻译均用用户提供的真实 key 验证；
- 内存：空闲 ~100MB 私有、遮罩 +65MB（不透明版）、托管堆 ~1MB。

**限制**：自动化测试机器的前台窗口/鼠标状态不稳定（有真实鼠标漂移、热键触发偶发失败），截图对分层窗口不可靠；验证以应用内部日志 + 像素采样为主。跨 DPI 多屏需在用户真机复测。

---

## 12. 版本演进摘要

| 版本 | 主要内容 |
|---|---|
| v1.0.0 | 首个版本：F4 截图 / 剪贴板 / 划词 / 设置 / 首次引导 / 配置 DPAPI / 百度+腾讯 OCR+翻译 |
| v1.1.x | 修截图选区坐标（物理像素+位图合成）、Esc/右键取消、拖拽崩溃（EntryPoint）、长文本吞按钮（Grid+显式计算高度）、弹窗定位、按钮布局、keybd_event 入口、修饰键卡死、剪贴板序号检测、方向检测（占比）、换向反向翻译、no-op 重试、单例翻译窗、代际守卫、读取时序、结果窗可编辑/搜索/Esc、多语言方向、配置导出导入、关于区、去掉快捷键说明 |
| v1.2.1–1.2.2 | 曾加窗口动画 / 浮条美化 / 悬停虚线框窗选（后按用户要求全部回退） |
| v1.2.3 | 回退上述三项，仅保留关于区删快捷键说明 |
| v1.2.4 | 整体删除识别浮条；失败/未识别走托盘气泡、自动复制气泡（随后再调整） |
| v1.2.5–1.2.6 | 失败/未识别改为**结果窗消息模式**；自动复制静默；复制静默（v1.2.7） |
| v1.2.8–1.2.9 | 内存优化：遮罩 `WriteableBitmap` 复用、遮罩改不透明窗口省 ~40MB、关闭后 GC；当前发布版本 |

> 说明：中间几个小版本（1.2.1/1.2.2 的尝试与回退）是用户测试反馈驱动的快速迭代；最终保留的行为以 v1.2.9 代码为准。