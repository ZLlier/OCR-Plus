# OCR+ 执行报告

> 本文件统一维护 OCR+ 各版本执行报告，按工作包分章节记录；后续迭代在末尾续写。


---

## 一、v1.3.0（S1～S4，基线 v1.2.9）

> **注：后续 C1（单份配置与 JSON 导入导出）与 R1（接口配置模型）补修已由 本文件第二章（v1.3.0 补修 C1 + R1） 记录；本报告中关于自动备份轮换、旧 .ocrp 导出及旧配置行为的部分已被 C1 取代。**

> 基线版本：v1.2.9 ｜ 本轮范围：仅 v1.3.0 的 S1～S4 ｜ 执行日期：2026-12-18
> 执行环境：Windows 10.0.19045 x64、单显示器 1920×1080（系统缩放 125%）、.NET SDK 8.0.424（用户目录安装）、无真实 API Key

---

### 1. 工作包

| 交付项 | 填写内容 |
| --- | --- |
| 工作包 | **S1 日志与配置恢复**：完成。日志脱敏/默认关闭、旧日志升级说明、配置临时文件校验+原子替换、仅有效主配置轮换备份、首次保存/备份恢复分别处理、旧配置缺字段兼容，均已实现并验证。<br>**S2 百度鉴权复用**：完成。按凭据复用鉴权状态（跨实例共享）、凭据更换/导入配置失效、并发首次刷新单飞、合并重复请求/解析逻辑、令牌失效最多刷新并重试一次、其它错误直返、模拟 HTTP 计数验证（10 次识别 1 次鉴权、并发冷启动 1 次鉴权、过期/换密钥/刷新失败/连续失效）。<br>**S3 OCR 请求顺序与剪贴板**：完成。新增 `OcrService`（请求序号/取消/超时/耗时/结果分类）、截图与剪贴板识别共用调度、仅最新有效任务应用结果/报错/自动复制、服务商忽略取消时拦截迟到结果、请求开始记录剪贴板序号、自动复制前序号变化或写入失败时保留新内容并在结果窗展示文本供手动复制；模拟 Provider 与剪贴板占用验证通过。<br>**S4 划词、翻译和热键**：完成。划词改为可取消异步等待（剪贴板委托保持在调用方 STA/UI 上下文）、超时/空文本/取消不发送翻译、每次翻译开始清空旧译文与换向缓存并在等待时禁用复制与换向、错误提示不可复制、两家语言代码映射（百度 jp/kor/auto 仅来源；腾讯 ja/ko/auto 仅来源）、来源无法确认时禁用换向并说明原因、移除"译文与原文相同就猜来源重试"、保存热键前校验内部重复与系统冲突且失败恢复旧注册与旧配置、留空禁用保持。<br>**未完成/未纳入本轮**：F1～F5b 与 v1.4.0 的可见进度提示、结果窗布局与快捷键（按"不提前开发后续版本功能"未实施；S3 仅提供状态与取消接口）。S1～S4 的验收勾选项全部完成（真机 UI 人工项见"遗留"）。 |
| 变更 | **新增文件**：`src/OCRPlus/Services/OcrService.cs`（请求序号/取消/超时/耗时/结果分类与脱敏日志）、`src/OCRPlus/Services/TranslationService.cs`（翻译请求取消/代际校验/耗时统计 + 可取消异步划词捕获）、`src/OCRPlus/Providers/ProviderException.cs`（携带服务商错误码）；`tests/OCRPlus.Tests/`（xUnit 测试工程，已加入 `OCRPlus.sln`）；`OCRPlus-执行报告.md`（本文件）。<br>**修改文件**：`AppController.cs`（接入 OcrService/TranslationService/HotkeySet；异步划词；自动复制序号保护；设置/导入统一应用与失败回滚；Toast/日志改为元数据）、`OCRPlus.csproj`（版本 1.3.0 + InternalsVisibleTo）、`Services/DiagLog.cs`（默认关闭；仅 op/durationMs/length/provider/errorCode；新文件 `%TEMP%\ocrplus_diag.log`）、`Services/ConfigService.cs`（同目录临时文件+回读校验+原子替换；仅有效主配置轮换备份；恢复失败保护备份；支持目录参数便于测试）、`Services/ClipboardService.cs`（序号读取、`TrySetText` 返回成功、`TrySetTextIfUnchanged` 返回 Written/Changed/Failed、内部后端抽象便于模拟占用）、`Services/HotkeyManager.cs`（`Validate` + `HotkeySet` 原子替换/回滚/宽松初始化）、`Services/AppConfig.cs`（`Clone()`）、`Providers/BaiduOcrProvider.cs`（凭据键控鉴权缓存+单飞刷新+最多一次失效重试+合并请求解析+可注入 HttpClient + 错误码异常）、`Providers/ProviderFactory.cs`（按服务商+凭据复用实例、`ResetCache`；LanguageHelper 增加 `DetectSource`、`DetectTarget` 改用来源判定）、`Providers/BaiduTranslateProvider.cs` / `Providers/TencentTranslateProvider.cs`（源/目标分别映射语言代码；移除 no-op 猜测重试）、`Providers/TencentCloudClient.cs`（错误改抛 `ProviderException`）、`Windows/TranslateWindow.xaml(.cs)`（使用 TranslationService、清空旧译文/换向缓存、等待时禁用复制/换向、错误不可复制、来源未知禁用换向并说明、状态文案）、`Windows/ResultWindow.xaml.cs`（复制失败提示）、`Windows/SettingsWindow.xaml.cs`（草稿式保存 + TryApplySettings 失败提示 + 导入失败提示 + 恢复默认不改运行配置 + 关于页更新日志）、`README.md`（v1.3.0 交互/热键说明修正、升级说明与旧日志清理、测试命令、目录结构）。<br>**行为变化**：诊断日志默认关闭且脱敏；配置写入具备原子性与备份保护；OCR/翻译请求可取消、旧结果不覆盖新结果；自动复制不再覆盖用户期间复制的新剪贴板内容，写入失败时把文本展示在结果窗；划词不再阻塞 UI 线程，等待期间禁用复制/换向，错误不可复制；热键保存失败自动恢复旧配置与旧注册；腾讯日/韩代码修正为 ja/ko；移除同文重试的猜测逻辑。<br>**配置兼容性**：`AppConfig` 字段集与默认值未变，配置路径与 DPAPI 机制未变；旧版配置缺少字段可正常加载（测试覆盖）；配置导出/导入格式未变；凭据变更/导入配置会使旧服务商实例与百度鉴权缓存失效。 |
| 验证 | **命令与结果**：<br>· `dotnet --list-sdks`（系统 PATH 的 dotnet）：无 SDK 输出（既有环境限制）。<br>· `C:\Users\Administrator\AppData\Local\Microsoft\dotnet\dotnet.exe --list-sdks`：`8.0.424 [C:\Users\Administrator\AppData\Local\Microsoft\dotnet\sdk]`。<br>· `dotnet build OCRPlus.sln -c Release`：**0 错误，4 个警告**（与基线相同：`ConfigTransfer.cs` AesGcm 构造过时 ×2、`ScreenshotOverlayWindow.xaml.cs` 可空解引用 ×2，均为既有警告）。<br>· `dotnet test OCRPlus.sln -c Release`：**通过 90 / 失败 0 / 跳过 0 / 总计 90**（约 3 秒，xUnit；禁用并行保证剪贴板/热键/静态状态测试稳定）。<br>**测试分布**：S1 配置 9 + 日志 4；S2 百度 9；S3 OCR 服务 10 + 剪贴板 7；S4 翻译/划词 11 + 语言与映射 31 + 热键 9。测试全部使用模拟 HTTP Handler / 模拟 Provider / 临时目录 / 测试剪贴板后端，不读取真实 Key、不覆盖用户配置、不访问云端。<br>**隔离目录可执行回归**（`D:\Mine\Code\Zcode\OCR_run_v130\OCRPlus.exe`，独立发布，未触碰 `publish\`）：<br>· 首次启动：显示"欢迎使用 OCR+"引导窗，生成 694 字节 `config.json`（DPAPI 可解，`FirstRunDone=True`），进程存活，无 `crash.log`。<br>· 二次启动：仅托盘存活、无可见窗口，无 `crash.log`。<br>· F4 → 1536×864 遮罩窗口出现；Esc → 遮罩关闭；进程存活。<br>· 剪贴板放图后触发 `Ctrl+Shift+F4`（无 Key）：结果窗 460×174 正常出现（识别失败信息走结果窗消息模式），进程存活、无 `crash.log`。<br>· 无选区触发 `Ctrl+Shift+D`：不打开翻译窗，进程存活。<br>· 单实例：第二个进程显示"OCR+ 已在运行"对话框（454×194），首实例不受影响。<br>· UI Automation：Notepad 选中英文触发划词 → 翻译窗 400×190 出现，错误信息显示在译文区，`CopyBtn` 与 `SwapBtn` 均 `IsEnabled=False`，进程存活、无 `crash.log`。<br>**语言代码依据（S4）**：百度翻译开放平台通用文本翻译文档（fanyi-api.baidu.com/doc/21）：zh/en/**jp**/**kor**，`auto` 仅用于来源；腾讯云机器翻译 TextTranslate 文档与语言列表（cloud.tencent.com/document/product/551/15619、15620）：zh/en/**ja**/**ko**，`auto` 仅用于来源。代码中源/目标分别映射，并已用测试固定。<br>**真机环境**：Windows 10.0.19045 x64、单显示器 1920×1080 @125%、无真实 API Key（云端成功路径未用真实密钥验证）。 |
| 遗留 | **未验证项（明确标记，未虚报通过）**：<br>1. 真实百度/腾讯 Key 的云端 OCR 成功路径、自动复制成功静默路径、真实翻译成功路径（结果窗与翻译窗成功态按钮启用、换向前后语义）——因按约定不读取真实 Key 且测试环境无 Key，仅通过模拟 HTTP/Provider 验证逻辑与失败路径；需用户用真实 Key 真机复测。<br>2. "切换语言后立即换向"、"连续划词只展示最后一条"的 UI 级验证，以及纯数字/日文/韩文在真实翻译窗中的端到端表现（语言识别与映射已有单元测试；UI 交互需真机复测）。<br>3. 热键系统冲突后重启的完整 UI 路径：`HotkeySet` 回滚与 `ApplyInitial` 跳过冲突已自动化测试；设置页弹窗提示与重启恢复持久化配置需人工确认。<br>4. 多显示器/混合缩放（100%/150%/负坐标）下的选区与悬浮窗定位（S1～S4 未改动遮罩几何逻辑；本机单显示器）。<br>5. 设置页保存/取消/恢复默认与配置导入导出的手工 UI 流程（配置服务、导入导出逻辑沿用原有实现，其原子写入与恢复由单元测试覆盖）。<br>**阻塞原因**：无真实 API Key（不得读取真实密钥）；单显示器环境；本轮不启动真实 WPF 窗体的自动化边界（S3/S4 核心逻辑已用模拟 Provider 覆盖）。<br>**对下一包影响**：S2/S3/S4 接口已就绪——`IOcrProvider/ITranslateProvider` 未改签名；`OcrService.Start/IsCurrent/CancelCurrent`（结果区分 Success/Empty/Cancelled/Timeout/Error，含 ProviderName/DurationMs/ErrorCode）可供 F2/F3/F4 复用；`TranslationService.Start/CaptureSelectionAsync` 可供 F2 截图翻译复用；`ProviderException.ErrorCode` 可供错误日志；`DiagLog` 结构化元数据接口可供后续模块沿用。`ClipboardService` 内部后端可测试抽象已就位。未创建 F1/F3/F4/F5 模块。 |
| 回退 | **源码恢复**：开工前已将 v1.2.9 基线源码、脚本、解决方案与文档备份到 `D:\Mine\Code\Zcode\OCR_baseline_v1.2.9\`（不含 `publish` 密钥配置）。回退时将 `OCR_baseline_v1.2.9\src`、`scripts`、`OCRPlus.sln`、`README.md` 覆盖回 `D:\Mine\Code\Zcode\OCR\`，并删除 `tests\`、`src\OCRPlus\Services\OcrService.cs`、`Services\TranslationService.cs`、`Providers\ProviderException.cs` 及本报告（或直接整目录替换）。<br>**发布包回退**：本轮**未修改 `publish\`**（其中 `OCRPlus.exe` 仍为 v1.2.9，`config.json`/`config.json.bak` 原样保留）。若后续发布 v1.3.0 后需回退：保留升级前的 `publish\OCRPlus.exe` 与 `publish\config.json` 副本，回退时覆盖还原即可；旧版配置为同格式 DPAPI 文件，可由 v1.2.9 直接读取。<br>**旧配置副本**：升级前配置即当前 `publish\config.json`（806 字节，未改动）；正式发布新版本前建议再复制一份备份。<br>**测试产物清理**：可删除隔离回归目录 `D:\Mine\Code\Zcode\OCR_run_v130`（测试用发布 exe 与无 Key 默认配置）。`publish\crash.log` 在 2026-12-18 13:12 追加的一条为正在运行的旧 v1.2.9 退出时既有的 C++/CLI 静态析构噪声，不是本轮代码产生。 |

---

### 2. 模块职责迁移（对应需求第 6 节）

| 工作包 | 已迁移职责 | 保留在 `AppController` 的逻辑 |
| --- | --- | --- |
| S2 | `ProviderFactory` 按服务商+凭据复用服务商实例并在凭据变化/导入后清空缓存；`BaiduOcrProvider` 负责凭据键控的鉴权缓存、单飞刷新、令牌失效重试（一次）与统一请求解析 | 仅选择服务商与在配置应用后触发缓存失效 |
| S3 | `OcrService` 管理请求序号、取消、超时、耗时与结果分类；`ClipboardService` 负责剪贴板序号、写入重试与失败/变更反馈 | 触发动作（截图/剪贴板/重复识别预留）、窗口定位信息、结果展示与自动复制前的请求有效性/剪贴板校验 |
| S4 | `TranslationService` 统一翻译请求取消、代际校验、耗时/错误分类与划词异步捕获；各翻译 Provider 负责服务商语言代码映射；`HotkeyManager/HotkeySet` 负责热键校验与原子替换/回滚 | 热键绑定动作与设置/导入提交编排、窗口显示与按钮状态 |
| F1/F2/F3/F4/F5 | 未开工（本轮不提前开发） | — |

---

### 3. 验证命令记录

```text
# 环境（项目根目录）
dotnet --list-sdks                      # 系统 PATH 的 dotnet 无 SDK 输出（既有环境限制）
C:\Users\Administrator\AppData\Local\Microsoft\dotnet\dotnet.exe --list-sdks
# => 8.0.424 [C:\Users\Administrator\AppData\Local\Microsoft\dotnet\sdk]

# 构建
dotnet build OCRPlus.sln -c Release
# => 4 个警告（与基线相同，均为既有），0 个错误

# 自动化测试
dotnet test OCRPlus.sln -c Release
# => 已通过! - 失败: 0，通过: 90，已跳过: 0，总计: 90
```

隔离回归所用发布包：`D:\Mine\Code\Zcode\OCR_run_v130\OCRPlus.exe`（FileVersion 1.3.0.0，与 `publish\` 独立；`publish\` 保持 v1.2.9 未动）。


---

## 二、v1.3.0 补修（C1 + R1）

> 基线：v1.3.0（commit `d84d59c`，S1～S4 已实现）｜本轮范围：S1～S4 回归、**C1**、**R1**
> 执行日期：2026-12-18 ｜ 环境：Windows 10.0.19045 x64、单显示器 1920×1080 @125%、.NET SDK 8.0.424（用户目录）、无真实 API Key
> 关联文档：`README.md`、`OCRPlus-迭代需求.md`、本文件第一章（v1.3.0 S1～S4）（其中配置备份/导出相关行为已被本报告 C1 取代）

---

### 1. C1 复现记录（先复现，后修复）

#### 1.1 复现步骤（使用测试配置 A / B）

| 步骤 | 核对项 | 修复前实际结果 |
| --- | --- | --- |
| 1. 配置 A（百度 OCR + 腾讯翻译 + 模拟密钥 + 自定义热键 + 自适应开关），在设置页点击「保存并应用」 | 文件生成、磁盘持久化 | 通过（`config.json` 正常保存） |
| 2. 点击「导出配置…」→ 选择路径 → 在密码框输入密码并点击「确定」 | 文件生成、密码框 | **第一种差异：点击确定后没有生成任何导出文件**（对话框按取消处理） |
| 3. 通过代码直接调用旧 `ConfigTransfer.Export` 生成加密 `.ocrp` 文件，再在设置页点击「导入配置…」选择该文件 → 密码框输入正确密码 → 确定 | 密码框、解密、设置页 | **同一原因：密码框确定后直接返回，未执行解密与导入** |
| 4. 未加密（DPAPI 本机包）`.ocrp` 导入 | 导入、应用、重启持久化 | 该路径无密码框，可继续执行；但由于步骤 2 无法从界面导出，完整流程无法走通 |

#### 1.2 根因与证据

- 根因：`Windows/PasswordDialog.xaml.cs` 的 `Ok_Click` 只调用了 `Close()`，**没有设置 `DialogResult = true`**；WPF 的 `ShowDialog()` 在未设置 `DialogResult` 关闭时返回 `false`。
- 设置页 `ExportConfig_Click` / `ImportConfig_Click` 均使用 `if (pwd.ShowDialog() != true) return;`，因此点击「确定」一律被当作取消：导出永远不生成文件；加密 `.ocrp` 导入永远不执行解密与导入。
- 复现证据（修复前自动化 STA 复现测试）：模拟点击 `PasswordDialog` 的「确定」按钮后打印 `ShowDialog result=False`；该复现测试已在修复后转为回归测试 `PasswordDialogTests`（断言确定返回 `true`、取消返回 `false`、空密码/两次不一致被拒绝）。
- 同时确认旧 `ConfigTransfer` 还存在按提示文字 `err.Contains("需要密码")` 判断是否弹密码框的脆弱做法，已在 C1 重构为结构化状态 `ConfigTransferStatus`。
- 未发现其他未定位的导入导出差异。

#### 1.3 修复

- `PasswordDialog`：`Ok_Click` 设置 `DialogResult = true`，`Cancel_Click` 设置 `DialogResult = false`；增加「确认密码」输入行（导出包含密钥时必填并校验非空、两次一致），错误信息内联显示。
- `ConfigTransfer` 改为全新 C1 流程（见第 3 节）。

---

### 2. 工作包

| 交付项 | 填写内容 |
| --- | --- |
| 工作包 | **S1～S4 回归**：通过（S1 按 C1 调整：取消日常备份轮换，改为单份有效主配置；备份相关旧测试已按 C1 更新）。<br>**C1 简化配置保存与导入导出**：完成。C1.1 单份主配置/原子写入/停止备份轮换/显式恢复流程（恢复窗口显示来源并需确认；无副本时可导入/重置；确认重置前不写入默认值）；C1.2 导出单一选项（默认不含密钥 JSON；勾选「包含 API 密钥（需要密码）」需输入并确认非空密码，密文 Base64 放入同一种 JSON；普通 JSON 白名单字段；导出路径保护与先校验后替换）；C1.3 导入自动识别（默认筛选 JSON、保留 `.ocrp`、按内容校验格式、误选内部 `config.json` 明确提示、仅加密文件请求密码、结构化状态、普通 JSON 混入凭据拒绝、解密/迁移/校验后摘要确认一次、复用设置应用入口并失败回滚、跨服务商备用策略默认关闭）；C1.4 验收项对应自动化测试见第 4 节。<br>**R1 接口配置模型**：完成。`ConfigVersion=2`（缺失/0/1 视为旧版自动迁移）；百度 `baidu.general-basic`、腾讯 `tencent.general-basic` 映射；`Ocr` 对象新增 `DefaultProfileId`、`ScreenshotProfileId`、`ClipboardProfileId`、`FallbackProfileId`、`EnableFallback`；凭据仍存原 `Baidu`/`Tencent` 块；`Clone/保存/加载/导入/导出` 同步；未知版本或接口 ID 给出明确错误且不静默改投；迁移在内存完成、校验后按 C1 原子保存且不生成常驻迁移副本；迁移前后模拟请求路径/Action/参数比对通过。<br>**未纳入本轮**：R2（v1.3.1 内置产品目录）、R3（v1.4.0 分场景选择/备用切换）、F1～F5b；未提前实现。 |
| 变更 | **新增文件**：`src/OCRPlus/Providers/OcrProfileCatalog.cs`（内置接口 ID 目录与旧服务商映射）、`src/OCRPlus/Services/ConfigMigration.cs`（v1→v2 迁移与接口配置校验）、`src/OCRPlus/Windows/ConfigRecoveryWindow.xaml(.cs)`（启动配置显式恢复窗口）、`src/OCRPlus/Windows/ConfigImportFlow.cs`（导入共享交互：文件选择/密码仅加密文件请求/摘要确认）、`tests/OCRPlus.Tests/ConfigMigrationTests.cs`、`ConfigTransferTests.cs`、`PasswordDialogTests.cs`；`OCRPlus-执行报告.md`（本文件）。<br>**修改文件**：`Windows/SettingsWindow.xaml(.cs)`（数据区新增默认不选的「包含 API 密钥（需要密码）」复选框；导出默认 `OCRPlus-settings.json` JSON、固定文件名、覆盖确认、未保存修改拒绝导出；导入改走结构化 `ConfigImportFlow`；保存/恢复默认使用接口模型字段；更新日志）、`Windows/PasswordDialog.xaml(.cs)`（确认密码与 `DialogResult` 修复）、`Services/ConfigTransfer.cs`（重写为 C1 新 JSON 格式 + 旧 `.ocrp` 只读兼容 + 结构化状态 + 原子导出 + `PrepareApply`/导入摘要/凭据缺失检查）、`Services/ConfigService.cs`（单份主配置、临时文件+回读校验+原子替换、停止备份轮换、`LoadMain` 状态化、恢复候选、`IsProtectedPath`）、`Services/AppConfig.cs`（`ConfigVersion`、`OcrProfileSettings`、`Clone` 同步）、`AppController.cs`（启动先解析配置、不可用时显示恢复窗口、运行期初始化拆分；保存/导入失败回滚保持不变）、`Providers/ProviderFactory.cs`（按 `Ocr.DefaultProfileId` 选服务商与缓存键，兼容旧 `OcrProvider` 回退）、`Providers/TencentCloudClient.cs`（修复发现的一个潜在缺陷：`StringContent` 的 mediaType 不能带 `; charset=utf-8`，否则构造即抛 `FormatException`；改为 `application/json` 由 `StringContent` 自动追加 charset，与签名 canonical header 一致）、`tests/OCRPlus.Tests/ConfigServiceTests.cs`（按 C1 重写）、`README.md`（配置保存/导入导出/迁移说明与升级说明）、`OCRPlus-迭代需求.md`（用户新增需求原文，随提交保留）。<br>**行为变化**：① `config.json` 仅维护一份，不再自动创建/轮换 `config.json.bak`（已有旧备份保留不删）；主配置缺失/损坏/版本不受支持时不再静默回退，启动进入恢复窗口，用户确认后才恢复/导入/重置；② 导出改为带 `Format: OCRPlusSettings` / `Version: 1` 的 JSON，默认 `Settings` 不含任何凭据；勾选包含密钥时 `EncryptedPayload` 加密整份可迁移配置；旧 `.ocrp` 不再导出、仅支持导入；③ 导入需确认摘要后一次应用，失败回滚；普通 JSON 混入凭据字段拒绝；跨服务商备用接口默认关闭；④ 配置正文升级 `ConfigVersion=2`，旧版自动迁移并映射接口 ID；⑤ 修复腾讯云请求构造缺陷（`FormatException`，此前模拟请求测试首次暴露）。<br>**配置兼容性**：旧版 `config.json`（缺 `ConfigVersion`/`Ocr`）可加载并在内存迁移为 v2 后原子写回（保留密钥、翻译服务商、热键、开关；无 `.bak`/`.tmp` 残留）；旧 `.ocrp`（type 0 DPAPI / type 1 密码 AES）继续可导入并迁移；旧 `config.json.bak` 与 `%APPDATA%\OCRPlus\config.json` 仅作为显式恢复候选；配置导出/导入外层格式为本次新增，旧版程序不识别新的 JSON 导出文件（按需求仅要求旧版文件导入兼容）。 |
| 验证 | **构建**：`dotnet build OCRPlus.sln -c Release` → **0 错误 / 3 个警告**（2 个既有 `ScreenshotOverlayWindow` 可空警告 + 1 个测试分析器 `xUnit1031` 提示；原 `ConfigTransfer` 的 2 个 `SYSLIB0053` 警告已随 AES-GCM 构造修正消除）。<br>**自动化测试**：`dotnet test OCRPlus.sln -c Release` → **通过 138 / 失败 0 / 跳过 0 / 总计 138**（约 5 秒；全部使用模拟 HTTP/Provider/临时目录/测试剪贴板后端，不读取真实 Key、不访问云端）。分布：S1 日志 4；S2 百度 9；S3 OCR 服务 10 + 剪贴板 7；S4 翻译/划词 11 + 语言与映射 31 + 热键 9；**C1/R1 新增/改写 57**（ConfigService 18（含 Theory 行）、ConfigMigration 17、ConfigTransfer 21、PasswordDialog 1）。<br>**C1 关键测试覆盖**：10 次连续保存仅单份主配置；校验/替换失败保留旧配置并清理临时文件；普通/加密 JSON 导出内容检查（无凭据字段与值）；普通 JSON 在已有凭据/新机器导入（保留目标机凭据、检测缺失凭据）；加密 JSON 往返凭据一致；旧 OCRP type 0/1 导入（含错误密码、损坏、截断）；误选内部 `config.json` 明确提示；未知外层版本、未知 ConfigVersion/接口 ID、普通 JSON 混入凭据；受保护导出路径；导出写失败保持已有文件；跨服务商备用关闭；导入后再保存/重载无备份残留；`PasswordDialog` 确定/取消/空密码/密码不一致。<br>**R1 关键测试覆盖**：两家旧配置映射与字段保留、重复加载幂等、未知版本/接口 ID 错误、`Clone`、服务商按接口 ID 选择、旧版与迁移后百度/腾讯模拟请求的路径/Action/版本/参数逐项一致（含 `GeneralBasicOCR` / `general_basic`、`language_type` 等）。<br>**隔离目录可执行回归**（`D:\Mine\Code\Zcode\OCR_run_v130_c1\OCRPlus.exe`，独立发布，未触碰 `publish\`）：<br>· 全新安装：启动存活，仅生成 `config.json`（DPAPI，`ConfigVersion=2`、`DefaultProfileId=baidu.general-basic`、`OcrProvider=Baidu`、`FirstRunDone=True`），无 `.bak`/`.tmp`/`crash.log`。<br>· 旧版 Tencent 配置启动：自动迁移为 `ConfigVersion=2`、`DefaultProfileId=tencent.general-basic`、`SecretId=SID_SIM` 保留；目录只有 `config.json` 与 exe；无 `crash.log`。<br>· 主配置损坏（垃圾字节）+ 有效旧备份：启动显示配置恢复窗口；**打开窗口期间主配置字节未被改写**（无静默回退/覆盖）；通过 UI Automation 点击「从此来源恢复」后应用存活、`config.json` 恢复为 v2 且 `OcrApiKey=AK_BAK`、旧备份字节未变、无 `crash.log`。<br>**复现证据**：见第 1 节（修复前 ShowDialog 返回 False；修复后 PasswordDialogTests 断言通过）。 |
| 遗留 | **未验证项（明确标记，未虚报通过）**：<br>1. 设置页「导出配置…/导入配置…」中真实 Windows 文件保存/打开对话框的手工交互（默认文件名、覆盖确认、取消路径）：核心逻辑（ConfigTransfer/密码框/导入确认与合并/原子应用）已被自动化覆盖，文件对话框本身未做 UI 自动化，需人工确认一次。<br>2. 配置恢复窗口的「导入配置…」「重置设置」按钮的完整 UI 路径（恢复窗口显示、源确认恢复已做 UI 自动化；导入/重置涉及文件对话框与 MessageBox 确认，未自动化）。<br>3. 设置页导入遇到热键冲突时失败回滚的完整 UI 路径：`HotkeySet.TryReplace` 回滚、`TryApplySettings` 保存失败回滚已有单元测试/代码路径覆盖，但设置窗口弹窗与 UI 状态保持未做自动化 UI 测试。<br>4. “跨 Windows 用户”加密 JSON 往返：AES-GCM + PBKDF2 加解密路径不依赖 DPAPI，已在本机自动化测试验证密码往返；未在第二个 Windows 账户实际执行。<br>5. 真实旧版 v1.2.9 程序产生的 `.ocrp` 文件：按旧版实现格式构造同结构样本（DPAPI 与密码两型）测试并迁移成功，未用旧二进制实际导出样本（旧导出版本本身存在 PasswordDialog 缺陷，界面上无法完成密码导出）。<br>6. 旧备份恢复后重复迁移/再次保存/重启的完整路径：单元测试覆盖迁移幂等、恢复候选、保存/重载；隔离回归覆盖损坏主配置→确认恢复。<br>7. R2/R3 功能（v1.3.1/v1.4.0）按范围未开发、未验证。<br>**阻塞原因**：真实文件对话框/多 Windows 账户 UI 交互超出当前自动化范围；本轮仅交付 C1/R1 范围。<br>**对下一包影响**：R1 配置模型已稳定（`Ocr.DefaultProfileId` 等字段、`ConfigVersion=2`、`OcrProfileCatalog` 支持继续增加内置接口 ID）；R2 只需扩展 `OcrProfileCatalog`/Provider 请求构建与设置页产品选择；`ConfigMigration` 负责继续校验未知 ID；C1 导入导出流程已支持新字段自动往返（字段均在 `PortableSettings/PortableConfig` 与 `CanonicalJson` 中同步）。`ProviderFactory` 已按接口 ID 缓存；`TencentCloudClient.Http` 可注入便于后续模拟测试。 |
| 回退 | **源码回退**：本轮变更前 v1.3.0 已推送 GitHub `main`（commit `d84d59c`）；可 `git checkout d84d59c -- .`（或 `git revert` 本次补修提交）恢复到 C1/R1 之前状态；v1.2.9 基线备份仍在 `D:\Mine\Code\Zcode\OCR_baseline_v1.2.9\`。<br>**发布包回退**：本轮**未修改 `publish\`**（`OCRPlus.exe` 仍为 v1.2.9，`publish\config.json` 806 字节原样保留）；正式发布前建议先复制一份 `publish\config.json` 作为升级前配置副本。隔离回归目录 `D:\Mine\Code\Zcode\OCR_run_v130_c1` 可直接删除。<br>**配置回退**：新版本启动会把旧配置升级为 `ConfigVersion=2` 并原子写回（不创建备份）；若需回退到 v1.2.9 程序，预先留存的旧配置样本可覆盖 `publish\config.json`（v1.2.9 可读取旧字段；v2 配置包含新增 `Ocr` 字段与 `ConfigVersion`，v1.2.9 会忽略未知字段并读取 `OcrProvider`，仍可工作）。本机用户现有 `publish\config.json` 未触动。 |

---

### 3. C1/R1 实现要点补充

- **配置文件行为**：`config.json`（DPAPI 加密，程序目录或 `%APPDATA%\OCRPlus`）；`config.json.bak` 不再创建/轮换，仅作为恢复候选；临时文件 `config.json.tmp` 同目录写入、回读解密/反序列化/迁移校验后 `File.Move` 原子替换，`finally` 清理；导出使用 `目标路径 + .tmp` 同规则校验后替换。
- **恢复流程**：`ConfigService.LoadMain` 返回结构化状态 `Ok / Missing / Corrupt / Unsupported`；主配置可读时绝不看备份；`Missing` 且无任何配置 → 全新安装默认初始化；`Missing/Corrupt` 且存在有效旧备份/旧目录配置 → `ConfigRecoveryWindow` 展示来源、路径、时间与摘要，点击对应恢复按钮（即确认）才写入；`Unsupported`（未知版本/接口 ID）显示明确错误、不提供旧备份自动恢复；窗口同时提供导入配置/重置设置/退出；重置前有确认且确认前不写默认值。
- **导出 JSON 格式**：
  - 普通：`{ "Format": "OCRPlusSettings", "Version": 1, "Settings": { ConfigVersion, OcrProvider, TranslateProvider, Ocr { DefaultProfileId, ScreenshotProfileId, ClipboardProfileId, FallbackProfileId, EnableFallback }, Hotkeys { ScreenshotOcr, ClipboardOcr, TranslateSelection }, AutoCopyAfterOcr, AutoStart } }`（无任何凭据字段，无 FirstRunDone）。
  - 包含密钥：`{ "Format": "OCRPlusSettings", "Version": 1, "EncryptedPayload": "<Base64(salt16+nonce12+tag16+AES-GCM cipher)>" }`；明文为不含 `FirstRunDone` 的完整可迁移配置（含 Baidu/Tencent 凭据），PBKDF2-SHA256 100k + AES-GCM。
- **导入结构状态**：`Ok / NeedPassword / WrongPassword / DecryptFailed / InternalConfigFile / InvalidFormat / UnsupportedFormatVersion / UnsupportedConfig / CredentialsNotAllowed / InvalidPath / ReadFailed / WriteFailed / InvalidArgument`；密码提示仅由 `NeedPassword` 触发，不再通过提示文字判断。
- **导入应用**：`PrepareApply` 普通 JSON 保留本机凭据、含密钥文件替换凭据、保留本机 `FirstRunDone`、跨服务商备用强制关闭并提示；`BuildImportSummary` 展示服务商/接口、翻译服务商、截图/剪贴板/备用接口、热键、自启动、自动复制、密钥处理方式与提示。
- **R1 校验**：`ConfigMigration.Normalize` 校验 `DefaultProfileId` 必填且为内置 ID、场景/备用 ID 若填写必须为内置 ID、启用备用必须指定备用 ID；`OcrProvider` 与 profile 服务商保持同步（兼容字段仅展示/旧版读取）。
- **顺带修复的既有缺陷**：`TencentCloudClient` 构造请求内容时 `StringContent(..., "application/json; charset=utf-8")` 会抛 `FormatException`（mediaType 不能含参数），导致腾讯云 OCR/翻译请求在发送前失败；已改为 `new StringContent(payload, Encoding.UTF8, "application/json")`（实际头仍为 `application/json; charset=utf-8`，与签名串一致）。该问题由 R1「迁移前后模拟请求比对」测试首次触发。

### 4. 验证命令记录

```text
# 环境（项目根目录）
dotnet --list-sdks                       # 系统 PATH 的 dotnet 无 SDK 输出（既有环境限制）
C:\Users\Administrator\AppData\Local\Microsoft\dotnet\dotnet.exe --list-sdks
# => 8.0.424

# 构建
dotnet build OCRPlus.sln -c Release
# => 0 个错误，3 个警告（2 个既有主工程警告 + 1 个测试分析器提示）

# 自动化测试
dotnet test OCRPlus.sln -c Release
# => 已通过! - 失败: 0，通过: 138，已跳过: 0，总计: 138
```

隔离回归发布包：`D:\Mine\Code\Zcode\OCR_run_v130_c1\OCRPlus.exe`（FileVersion 1.3.0.0；与 `publish\` 独立；`publish\` 保持 v1.2.9 未动）。

**版本号说明**：v1.3.0 尚未写入/分发到 `publish\`（当前发布物仍为 v1.2.9），本轮按“未分发”继续使用 `1.3.0`；如审核认为之前推送的 v1.3.0 源码提交已构成分发，可在正式发布前改用独立修订号。


---

## 三、v1.3.1（R2）

- 执行日期：2026-12-18
- 执行基线：v1.3.0 补修提交 `a0f8751`（C1、R1 已通过）
- 目标版本：v1.3.1，仅执行需求文档中的 **R2（内置百度和腾讯多种 OCR 接口，支持选择与单独测试）**；未提前实现 R3、F1、F2、F4、F5 等功能
- 交付结论：R2 代码、文档、自动化测试、隔离目录构建与 UI 冒烟验证已完成，未执行正式发布（`publish/` 保持 v1.2.9 未动）

### 1. 工作包与验收条目

| 交付项 | 内容 |
| --- | --- |
| 工作包 | R2；基线 v1.3.0（`a0f8751`）；目标版本 v1.3.1 |
| 完成条目 | 1. 官方文档核验与内置产品目录（百度 4 个、腾讯云 3 个），附链接与核验日期 2026-12-18；2. 设置页先选服务商再选产品，无自定义 URL/签名脚本/JSON；3. 每项展示接口/用途/语言/坐标/权限/计费链接/核验日期/最近测试状态；4. 区分“验证凭据”与“测试此接口”，测试前提示可能计费，确认后使用内置完整 PNG 文字样图实际调用所选产品；5. 保存门禁（默认接口与配置模型中的备用接口）、凭据/产品参数变更后重新测试、未变更时离线可保存无关设置；6. 测试状态仅进程内存，不写入配置/导出包；7. 每个产品参数白名单、路径/Action/版本/地域一致性与成功/空结果/权限不足/额度错误/异常响应测试；8. 重启与导入后选择保持、同服务商切换无需重填密钥；9. 版本号 1.3.1、README、核验文档、执行报告 |
| 未纳入/未完成条目 | 备用接口 UI、分场景接口选择、OCR 历史、合并换行、截图翻译等属于后续 v1.4.0 R3/F1/F2/F4，本轮未开发（R2 仅实现配置模型中的备用保存门禁） |
| 真实账号实测 | 未进行（没有读取/使用用户真实 API 密钥，也未调用真实云端接口），所有云端行为由模拟 HTTP 测试覆盖；未验证项见第 4 节 |

### 2. 变更清单与行为说明

#### 2.1 文件清单

修改：

- `.gitignore`：忽略用户导出文件 `OCRPlus-settings.json`（未删除该文件）
- `README.md`：R2 产品选择、验证/测试、保存门禁、测试状态、升级说明、目录结构、文档链接
- `src/OCRPlus/OCRPlus.csproj`：版本 `1.3.0` → `1.3.1`
- `src/OCRPlus/Providers/OcrProfileCatalog.cs`：完整 7 个内置产品目录（ID、名称、用途、语言、坐标能力、权限要求、文档/计费链接、核验日期、端点/Action、Version/Region、允许参数白名单、可用性提示）；`ToString()` 返回展示名
- `src/OCRPlus/Providers/IOcrProvider.cs`：OCR 接口新增 `ProfileId`、`ValidateCredentialsAsync`、`TestProfileAsync`，移除旧 `TestAsync`
- `src/OCRPlus/Providers/BaiduOcrProvider.cs`：按所选百度产品使用对应路径与参数白名单；分离 OAuth 凭据验证与实际识别测试；响应结构加固（异常 JSON/字段类型返回 `invalid_response`）；测试样图完整 PNG 校验、识别文本非空校验
- `src/OCRPlus/Providers/TencentOcrProvider.cs`：按所选腾讯产品发送对应 Action/Version/Region 与白名单参数（仅 `GeneralBasicOCR` 白名单允许并发送 `LanguageType=auto`）；分离凭据验证（空图片最小鉴权请求，不标记通过）与接口测试；响应结构加固
- `src/OCRPlus/Providers/TencentCloudClient.cs`：加固非对象/异常 `Response`/`Error` 响应解析
- `src/OCRPlus/Providers/ProviderFactory.cs`：按 `Ocr.DefaultProfileId` 解析并创建对应产品 provider；缓存键包含产品 ID；未知 ID 明确报错
- `src/OCRPlus/Services/ConfigTransfer.cs`：导入摘要使用“服务商 · 产品”完整展示名
- `src/OCRPlus/AppController.cs`：导入配置后清空本轮测试状态（`OcrTestStatusStore.Clear()`），避免跨配置包继承
- `src/OCRPlus/Windows/SettingsWindow.xaml(.cs)`：服务商→产品选择、产品信息面板、计费说明/产品文档链接、验证凭据/测试此接口按钮、可能计费确认框、最近测试状态显示、保存门禁与忙碌禁用、版本日志更新
- `src/OCRPlus/Windows/ConfigRecoveryWindow.xaml.cs`：恢复候选摘要使用完整“服务商 · 产品”名
- `src/OCRPlus/Windows/FirstRunWindow.xaml`：引导文案更新为服务商/产品选择、验证凭据、测试此接口说明
- `tests/OCRPlus.Tests/TestInfrastructure.cs`：`FakeOcrProvider` 适配新 `IOcrProvider` 接口

新增：

- `src/OCRPlus/Services/OcrTestSample.cs`：运行时生成 640×180、文字 `OCR TEST 12345` 的无敏感信息 PNG 样图；`IsValidPng` 校验签名、IHDR 尺寸、chunk 边界与 IEND 末尾一致
- `src/OCRPlus/Services/OcrTestStatusStore.cs`：进程内测试状态（SHA-256 指纹键包含产品定义/端点参数/对应服务商凭据，不保存明文凭据，不落盘/不导出/不写日志）与保存门禁
- `docs/ocr-provider-catalog.md`：官方文档链接、核验日期、逐项字段/参数/权限/计费/缺口与维护约定
- `tests/OCRPlus.Tests/OcrProfileCatalogTests.cs`：目录元数据、参数白名单、默认值/顺序、样图完整性、工厂路由缓存
- `tests/OCRPlus.Tests/OcrTestStatusStoreTests.cs`：状态存取、指纹失效、保存门禁（默认/备用/跨服务商/凭据/无关设置/未知配置）、全产品配置保存往返、普通与加密配置包保留选择且不带测试状态
- `tests/OCRPlus.Tests/BaiduOcrProviderR2Tests.cs`：百度 4 个产品成功/空结果/权限不足/额度错误/异常响应、请求路径与表单白名单、JSON 解析、凭据验证/接口测试/无效样图/缺少密钥
- `tests/OCRPlus.Tests/TencentOcrProviderR2Tests.cs`：腾讯 3 个产品成功/空结果/权限不足/额度错误/异常响应、Action/Version/Region/请求体白名单、JSON 解析、凭据验证/接口测试/无效样图/缺少密钥

#### 2.2 行为变化

1. **产品目录与选择**
   - 百度：默认 `baidu.general-basic`（`general_basic`）；候选 `baidu.general`（`general`）、`baidu.accurate-basic`（`accurate_basic`）、`baidu.accurate`（`accurate`）。
   - 腾讯云：默认 `tencent.general-basic`（`GeneralBasicOCR`）；候选 `tencent.general-accurate`（`GeneralAccurateOCR`）、`tencent.general-fast`（`GeneralFastOCR`）；Version 均为 `2018-11-19`，默认 Region `ap-guangzhou`。
   - 设置页先选择服务商，再选择该服务商的产品；不提供自定义 URL、签名脚本或任意请求 JSON。
   - 含位置/坐标的接口仍只输出可编辑纯文本，忽略 `location`/`Polygon` 等坐标字段。
2. **产品信息展示**
   - 展示稳定接口 ID、实际请求路径/Action、Version/Region（腾讯）、用途、语言与坐标能力、权限要求、计费链接、官方文档链接、核验日期 2026-12-18 与可用性提示；明确“免费额度、共享规则与计费以服务商账号实际为准（不假定各产品独享额度）”，不写死 1000 次。
3. **验证凭据 vs 测试此接口**
   - “验证凭据”：百度仅调用 OAuth 令牌端点，不调用 OCR 接口；腾讯发送 `ImageBase64=""` 最小鉴权请求，仅 `AuthFailure*`/`UnauthorizedOperation`/响应异常判失败，其它业务错误视为鉴权通过且提示“未执行识别”。不写入接口测试状态、不代表接口测试通过。
   - “测试此接口”：先弹出“可能产生费用”确认框；用户确认后使用内置完整 PNG 文字样图调用界面所选产品；要求识别文本非空且包含字母或数字才判定通过；截断/损坏图片在发请求前判为无效。仅调用所选产品端点/Action，不触发备用接口，不进入历史（本轮尚无备用执行逻辑与历史功能）。
4. **保存门禁**
   - 新选默认产品、更改当前产品对应凭据、启用/更换备用产品（配置模型字段）或更改已启用备用产品对应凭据时，必须存在该产品 + 当前凭据的“测试通过”状态才能保存；仅凭据验证通过不满足门禁；测试失败不满足门禁；旧产品通过状态不能解锁新产品。
   - 未更改 OCR 接口/凭据时（例如离线修改热键、自启动、自动复制、翻译配置，或关闭备用接口）允许直接保存；进程重启后测试状态为空但未改接口/凭据仍可保存。
   - 导入配置后清空测试状态，避免跨机器/配置包继承；导入保留所选产品，但之后在设置中切换接口或改凭据仍需在本机“测试此接口”通过。
5. **配置与重启兼容**
   - 配置正文仍为 `ConfigVersion = 2`，未新增配置字段；旧版升级仍映射到 `baidu.general-basic` / `tencent.general-basic`，保留原默认值。
   - 测试状态仅位于进程内存，不写入 `config.json`、不进入配置导出包、不写入诊断日志。
   - 同服务商切换产品不要求重新填写密钥；切换产品后重新选择同一产品仍使用同一套密钥输入框。
6. **错误与解析加固**
   - 百度/腾讯异常响应（非 JSON、根/字段类型异常、缺失 `words_result`/`TextDetections` 等）统一归为 `ProviderException("invalid_response")`；权限/额度错误保留官方错误码，不重试刷新（百度令牌 110/111 原有最多刷新重试一次逻辑不变），不自动切换其它产品。

#### 2.3 配置兼容性说明

- 本轮未改变 `ConfigVersion`、配置字段或加密方式，兼容 v1.3.0 C1/R1 的配置、导出 JSON（普通/加密）与旧 `.ocrp` 导入。
- R2 新选择的产品 ID（如 `baidu.accurate`、`tencent.general-accurate`）仅存在于 v1.3.1；若用户保存了新选择后回退到 v1.3.0，旧版会报未知接口 ID，需要先切回默认接口或恢复旧配置备份（见回退步骤）。

### 3. 验证

#### 3.1 环境与构建

- 环境：Windows 10.0.19045 x64；单显示器 1920×1080 @125%；Git Bash；单测/构建使用本机用户目录 .NET SDK 8.0.424（`C:\Users\Administrator\AppData\Local\Microsoft\dotnet\dotnet.exe`）；无真实 API Key。
- 构建命令：
  ```bat
  C:\Users\Administrator\AppData\Local\Microsoft\dotnet\dotnet.exe build OCRPlus.sln -c Release
  ```
  结果：**成功，0 错误，3 个既有警告**（`ScreenshotOverlayWindow.xaml.cs` CS8602 ×2、`ClipboardServiceTests.cs` xUnit1031 ×1，本轮未改动这两处）。
- 自动化测试命令：
  ```bat
  C:\Users\Administrator\AppData\Local\Microsoft\dotnet\dotnet.exe test OCRPlus.sln -c Release
  ```
  结果：**通过 256，失败 0，跳过 0**（基线 138 → 新增/展开 118 个测试用例；约 5 秒）。
  - 测试全程使用 `FakeHttpHandler` / 模拟 provider，无真实 API Key、无真实云端请求。
  - 说明：验证过程中一次全量运行曾出现现有 `ClipboardServiceTests` 因本机剪贴板瞬时占用失败，随后复跑及最终运行通过；本轮未改动剪贴板逻辑，记录为测试稳定性备注。

#### 3.2 隔离目录发布与 UI 冒烟

- 发布命令（不触碰 `publish/` 与用户配置）：
  ```bat
  dotnet publish src\OCRPlus\OCRPlus.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -o D:\Mine\Code\Zcode\OCR_run_v131
  ```
- 隔离产物：`D:\Mine\Code\Zcode\OCR_run_v131\OCRPlus.exe`（146,287,627 字节；SHA-256 前缀 `22e37dea24e2332fd7d487556662ffbe68129796f51f7ab09e770475f7c007a5`）。
- 隔离目录为全新空目录；首次启动生成独立 `config.json`（DPAPI 加密），未读取/修改项目根目录或 `publish/` 的配置与密钥。
- UI 自动化冒烟（PowerShell UIAutomation + Win32 对话框处理）结果：**42 PASS / 0 FAIL**，覆盖：
  - 首次启动引导窗口、进入设置页；标题与关于区版本为 `v1.3.1`，更新日志包含 v1.3.1；
  - 默认服务商“百度智能云”、默认产品“通用文字识别（标准版）”；产品信息展示接口 ID、实际 REST 路径/请求方式、用途、语言、坐标、权限、计费与共享额度说明、核验日期；
  - “测试此接口”弹出可能计费确认框，包含内置文字样图、真实调用与是否继续说明；选择否后不调用、测试状态仍为未测试；
  - 无密钥点击“验证凭据”立即给出明确失败提示，不写接口测试状态；
  - 切换服务商到腾讯云后产品重置为 `GeneralBasicOCR`，信息展示坐标、老客户提示与待账号实测；切换到 `GeneralAccurateOCR` 后信息更新为对应 Action/Version/Region、`ConfigID=MulOCR` 说明与相关接口提示；
  - 未测试新产品点击保存弹出保存门禁提示并保持设置窗；切回原默认产品（未变更接口/凭据）点击保存成功关闭；保存后进程继续驻留托盘，隔离目录写入 `config.json`，无 `crash.log`、未意外生成导出文件。
  - 冒烟截图（仅存于临时目录，未入仓库）：设置页百度默认、设置页腾讯高精度、测试确认框、保存门禁提示、全屏布局。
- 重启与单实例回归脚本结果：**7 PASS / 0 FAIL**：已有配置启动正常常驻且不重复弹出首次引导；第二实例被单实例互斥拦截，提示包含 `v1.3.1`，关闭提示后退出；第一实例不受影响；未生成 `crash.log`。
- 正式发布目录 `publish/` 保持原样（v1.2.9，未运行 `scripts\publish.bat`）；根目录用户导出文件 `OCRPlus-settings.json` 未修改/未提交，已加入 `.gitignore`。

### 4. 未验证项与遗留（明确标记，不得视为已通过）

1. **真实账号开通与权限（待账号验证）**：未登录百度智能云/腾讯云控制台，未验证账号是否已开通文字识别、各产品权限、欠费/停服/受限状态。
2. **真实云端调用与计费（未验证）**：全部请求-响应使用模拟 HTTP；未对真实免费额度、共享资源包规则、超额计费、实际账单进行测试；目录/UI 不写死额度数值。
3. **腾讯云老客户续费限制（待账号实测）**：`GeneralBasicOCR` 与 `GeneralFastOCR` 官方 API 概览列在“仅老客户续费相关接口”下；新账号能否开通/调用未实测，界面与目录已标“待账号实测”；不可用时需改选 `GeneralAccurateOCR`。
4. **腾讯云“验证凭据”空图片请求线上行为（未验证）**：官方无独立令牌校验端点；`ImageBase64=""` 最小请求的真实返回码、是否计入调用次数/计费未实测。当前只把 `AuthFailure*`/`UnauthorizedOperation`/响应格式异常判为凭据失败，其它业务错误视为鉴权通过且不标记接口测试通过。
5. **腾讯云语言/参数细节（未验证）**：`GeneralAccurateOCR` 的 `ConfigID=MulOCR` 多语种与 `GeneralBasicOCR` 的 `LanguageType` 完整枚举未逐项实测；首版固定发送默认通用参数（`GeneralBasicOCR` 发送 `auto`），不提供任意参数入口；`GeneralFastOCR` 请求参数表未列出 `LanguageType`，故不发送。
6. **百度产品控制台权限与计费子项（未验证）**：官方文档的端点/主要参数/响应字段已核对，账号级应用权限、价格与免费额度未逐一在控制台确认。
7. **真实云端“测试此接口”成功路径 UI**：未使用真实账号在隔离 UI 中完成一次通过的云端识别测试（避免未经用户确认产生费用）；Provider 请求构建/样图/通过判定由模拟 HTTP 测试覆盖，UI 确认框、无密钥失败、门禁保存均已实测。实际计费测试需用户在 v1.3.1 设置页主动点击并确认。
8. **浏览器链接可达性**：“计费说明”“产品文档”按钮代码通过系统默认浏览器打开目录中的官方链接，未逐一进行真实浏览器页面可达性测试。
9. **本轮未重测的旧功能**：F4 截图框选、Ctrl+Shift+F4 剪贴板识别、Ctrl+Shift+D 划词翻译、Esc 取消、托盘菜单退出、结果/翻译窗口交互本轮未改动亦未在隔离 UI 中逐项重测（沿用 v1.3.0 验证记录）；正式发布前仍应按需求文档第 8 节复测，尤其是真实截图/剪贴板/托盘退出路径。
10. **跨机器配置包导入 UI**：配置迁移/JSON 往返/加密往返/选择保留由自动化测试覆盖；本轮未在 UI 中完整走真实文件选择对话框的导入/导出流程（C1 已有回归记录）。
11. **备用接口与场景接口 UI**：属于 v1.4.0 R3，本轮未开发；保存门禁已对配置模型中的备用接口字段做校验，但设置页暂无备用/截图/剪贴板接口选择控件。

### 5. 回退步骤

1. **源码回退**：执行 `git checkout a0f8751 -- .` 或重置到基线提交 `a0f8751`；本轮新增的 R2 文件（`docs/ocr-provider-catalog.md`、`Services/OcrTestSample.cs`、`Services/OcrTestStatusStore.cs`、4 个 R2 测试文件、本报告）如回退版本不需要可一并移除。
2. **发布包回退**：`publish/` 未被本轮修改，仍为 v1.2.9；若后续按流程发布 v1.3.1 后需回退，恢复 v1.3.0 或 v1.2.9 发布目录即可。隔离测试目录 `D:\Mine\Code\Zcode\OCR_run_v131` 可在确认不需要后删除。
3. **配置与密钥**：
   - 本轮未修改/读取用户真实 `publish/config.json` 或根目录 `OCRPlus-settings.json`；它们保持原样。
   - 若用户在 v1.3.1 中保存了 R2 新选产品（如 `tencent.general-accurate`），回退到 v1.3.0 时旧版不认识这些产品 ID：先在 v1.3.1 设置中切回默认产品（百度“通用文字识别（标准版）”或腾讯“通用印刷体识别”）并保存，或先手动导出配置/备份 `config.json`；如旧版仍无法读取，可在备份后让旧版启动恢复窗口重置配置，再导入旧配置备份。仅使用默认接口的配置可直接被 v1.3.0 读取（`ConfigVersion` 仍为 2）。
   - 测试状态从不落盘，无需清理；回退/重启后自然清空。

---

## 四、v1.4.0（R3 + F1 + F2 + 窗口交互）

- 执行日期：2026-12-18
- 执行基线：v1.3.1 R2 提交 `bfb6041`
- 目标版本：v1.4.0，范围按 `OCRPlus-迭代需求.md`：**R3 分场景选择与可选备用接口、F1 智能合并换行、F2 截图直接翻译**，以及第 7 节随 v1.4.0 交付的结果窗布局/快捷键、翻译窗预览、延迟识别进度与失败反馈；未提前实现 F3、F4、F5。
- 交付结论：代码、文档、自动化测试、隔离目录构建与 UI 冒烟已完成；未执行正式发布，`publish/` 仍为 v1.2.9 未动。

### 1. 工作包与验收条目

| 交付项 | 内容 |
| --- | --- |
| 工作包 | R3 + F1 + F2 + 第 7 节 v1.4.0 交互；完成全部对应验收条目（真实账号/真实慢请求/多显示器等真机项明确列为未验证，见第 4 节） |
| R3 分场景/备用 | 默认/截图/剪贴板场景解析（场景空=继承默认）；备用关闭/启用/同主接口跳过；请求开始固定场景、主/备接口与配置快照；允许清单仅含已核实的硬额度/配额错误码；主接口允许错误切一次、备用失败立即结束、取消/超时/空结果/参数/鉴权/权限/限频/账号欠费/网络/响应异常不切换；跨服务商再次上传确认与费用提示；备用切换说明、翻译窗来源与进度提示显示实际服务商/产品（按用户后续要求，结果窗底部不显示服务商/产品，仅保留耗时与字数）；日志按接口 ID 与鉴权/测试/识别分开统计；保存门禁覆盖默认/场景/备用接口与对应凭据 |
| F1 合并换行 | 结果窗新增原文只读预览/返回编辑、合并换行、撤销合并；中文行内拼接、英文单词补空格；保留空行/列表/标题/引用/表格/代码块/句末边界；无法判断与 CRLF 边界保留；合并为可撤销编辑，后续用户编辑按顺序撤销不覆盖；重复合并幂等；自动复制仍用 OCR 原文 |
| F2 截图翻译 | 新增可配置动作/热键 `Shift+F4`（设置可改键/留空禁用，托盘菜单始终可用，启动热键冲突宽松跳过仅禁用该项）；复用框选、OCR 与翻译窗；成功且非空才打开翻译窗并传完整原文；不自动写剪贴板；取消框选不调用 OCR；空结果/OCR 失败不调用翻译；翻译失败保留可复制原文并只重试翻译；普通截图自动复制行为不变 |
| 窗口交互 | 结果窗自适应布局、耗时/字数（按用户要求不显示服务商/产品名称）、复制突出、Ctrl+Enter/Ctrl+T/Esc/Ctrl+Z/Ctrl+Y 与 IME 优先、Enter/Ctrl+C 保留；翻译窗原文总字数、>100 字展开/收起（只影响预览）、复制原文、重试翻译；延迟进度提示（300ms/2s/8s 阶段、取消/重试、不抢焦点、可关闭设置默认关闭）；失败/超时可重试、缺少配置可打开设置；重试复用内存图片、关闭释放 |
| 未纳入 | F3 固定区域重复识别、F4 OCR 历史、F5a/F5b 离线 OCR 等后续版本功能 |

### 2. 变更清单与行为说明

#### 2.1 文件清单

新增：

- `src/OCRPlus/Services/OcrProfileResolver.cs`：`OcrScene`/`OcrRoute` 解析、有效主接口集合、跨服务商备用判断、`OcrFallbackPolicy` 允许清单（附官方错误码核验日期 2026-12-18）。
- `src/OCRPlus/Services/TextProcessingService.cs`：F1 纯文本合并逻辑（不改写 OCR 原文）。
- `src/OCRPlus/Services/OcrProgressController.cs`：进度阶段阈值（300/2000/8000ms）、单次请求独立会话、取消/重试报告、旧任务隔离。
- `src/OCRPlus/Windows/OcrProgressWindow.xaml(.cs)`：延迟进度小窗（无焦点，基础/详情/长耗时阶段，取消/重试按钮）。
- `tests/OCRPlus.Tests/` 新增：`TextProcessingServiceTests.cs`、`OcrFallbackTests.cs`、`OcrProgressTests.cs`、`ResultWindowTests.cs`、`TranslateWindowTests.cs`、`V140ConfigAndPolicyTests.cs`、`V140DiagStatsTests.cs`。

修改：

- `src/OCRPlus/OCRPlus.csproj`：版本 `1.3.1` → `1.4.0`。
- `src/OCRPlus/AppController.cs`：R3 场景路由/备用调用与元数据传递；F2 截图翻译入口、托盘与热键（4 项绑定）；进度会话与重试/取消；失败结果窗重试/打开设置；请求快照与在途隔离；导入清空测试状态。
- `src/OCRPlus/Providers/ProviderFactory.cs`：新增按指定内置产品 ID 创建 OCR 服务商的重载。
- `src/OCRPlus/Providers/BaiduOcrProvider.cs` / `TencentOcrProvider.cs`：缺少凭据统一抛 `ProviderException("missing_config")`；测试接口/凭据验证/鉴权日志统计（`ocr_auth`/`ocr_test`，含接口 ID 与耗时/错误码，无正文/密钥）；百度令牌刷新日志。
- `src/OCRPlus/Services/OcrService.cs`：`OcrInvocation`/`OcrFallbackInfo`、备用单次切换与允许清单、取消/超时/替代检查、备用结果元数据（实际接口/产品、主接口错误码、切换说明、尝试次数）、逐次识别日志（op=ocr + iface）。
- `src/OCRPlus/Services/AppConfig.cs`：新增 `Hotkeys.ScreenshotTranslate`（默认 `Shift+F4`）与 `ShowProgressHint`（默认关闭），`Clone` 同步。
- `src/OCRPlus/Services/ConfigMigration.cs`：新热键 null 防御；保留既有 v2 校验（场景/备用 ID 与互斥规则）。
- `src/OCRPlus/Services/ConfigTransfer.cs`：新热键/进度设置导入导出/PrepareApply 同步；缺失凭据检查覆盖场景/备用服务商；跨服务商备用判断按所有场景有效主接口；导入摘要新增截图翻译热键、进度提示、备用接收方/额外费用提示。
- `src/OCRPlus/Services/OcrTestStatusStore.cs`：保存门禁扩展到截图/剪贴板场景接口与已启用备用接口（ID 或对应凭据变化需测试通过）。
- `src/OCRPlus/Services/DiagLog.cs`：新增接口 ID 字段；操作类型区分 `ocr_auth`/`ocr_test`/`ocr` 等，仅元数据。
- `src/OCRPlus/Services/TrayService.cs`：托盘新增“截图翻译（Shift+F4）”入口。
- `src/OCRPlus/Windows/SettingsWindow.xaml(.cs)`：场景接口/备用接口控件、默认继承与提示、测试门禁/跨服务商/费用确认、截图翻译热键框、进度提示开关、新字段草稿/保存/导入/重置、更新日志。
- `src/OCRPlus/Windows/ResultWindow.xaml(.cs)`：新布局（标题/原文预览/合并换行/撤销合并/正文/耗时·字数+切换说明/翻译·搜索·复制/失败重试·打开设置）；按用户后续反馈移除底部服务商/产品名称，仅显示耗时与字数（消息模式隐藏元数据）；`ResultEditHistory` 编辑与合并统一撤销顺序；可见全文复制/搜索/翻译；快捷键解析与 IME 优先。
- `src/OCRPlus/Windows/TranslateWindow.xaml(.cs)`：原文总字数、>100 字展开/收起（全文复制/翻译）、`复制原文`、失败 `重试翻译`（仅重试翻译）、OCR 来源与备用切换说明、自适应高度测量；内部可注入翻译 provider 便于测试。
- `src/OCRPlus/Windows/ScreenshotOverlayWindow.xaml`：补充窗口标题便于可访问性/自动化（几何逻辑未改）。
- `README.md`、`docs/ocr-provider-catalog.md`：v1.4.0 功能、热键、备用允许清单/官方错误码来源、默认设置、升级说明与目录结构。
- 测试更新：`TestInfrastructure.cs`（`TestClipboardBackend`/EnsureApp）、R2 provider 缺凭据断言、ConfigTransfer 跨服务商断言、HotkeyTests 新动作冲突、OcrTestStatusStore 场景门禁。

#### 2.2 行为变化

1. **R3 路由/备用**：默认/截图/剪贴板接口由配置解析：截图接口用于 F4、Shift+F4 截图翻译（及后续固定区域重复识别），剪贴板接口用于剪贴板图片识别；场景留空继承默认。备用仅在主动启用、与当前主接口不同且主接口返回允许清单错误时触发一次；切换前再次检查取消/超时/替代。请求使用开始时配置快照与预创建的主/备 provider，之后改设置不影响在途请求。
2. **备用允许清单**（核验 2026-12-18）：百度 `17`/`19`/`216604`；腾讯云 `FailedOperation.ResourcePackExhausted`/`FailedOperation.CountLimitError`/`LimitExceeded`/`ResourceUnavailable.ResourcePackageRunOut`。其它错误（含 `18` QPS、`4` 集群容量、`6` 权限、`110/111` 由百度适配器内部刷新重试、腾讯 `RequestLimitExceeded*`、未开通、账号欠费、`ResourceInsufficient` 等）不切换。不承诺免费额度用尽即切换，调用次数不能替代账单。
3. **费用/跨服务商确认**：设置保存启用/变更备用前展示接收方产品与额外费用提示；跨服务商需明确同意再次上传。导入摘要展示接收方与费用提示；未经本机确认的跨服务商备用保持关闭。
4. **F1**：结果窗默认显示可编辑原文；`原文` 只读预览初始 OCR 原文、再点 `返回编辑` 恢复草稿；`合并换行` 按保守规则合并；`撤销合并`/Ctrl+Z 与用户编辑统一按顺序撤销（合并后编辑先撤编辑再撤合并），不做覆盖式快照回滚；自动复制仍使用原始 OCR 文本。
5. **F2**：截图翻译成功且非空 → 只打开翻译窗，传递完整 OCR 原文，不自动写剪贴板；失败/空结果走结果失败窗，不调用翻译；翻译失败保留完整原文（复制原文），重试只调用翻译。
6. **进度/失败反馈**：`ShowProgressHint` 默认关闭以延续静默使用习惯；开启后 <300ms 不显示、300ms–<2s 基础提示、2s–<8s 显示实际产品/已用时间/取消、≥8s 显示长耗时提示并允许取消/重试；每个请求独立会话，旧任务计时器/结果不会清除新提示；成功/取消/被替代立即移除；自动复制成功仍静默。失败/超时在结果窗展示原因，可重试复用本次内存图片（用户主动触发，不自动重复计费），`missing_config` 提供打开设置；关闭结果窗释放重试回调/图片引用。
7. **配置兼容**：`ConfigVersion` 仍为 2（未新增必填字段）；旧配置/旧导出 JSON 缺 `ScreenshotTranslate` 时默认 `Shift+F4`，缺 `ShowProgressHint` 时默认关闭；`Ocr` 场景/备用字段沿用 R1 模型并已纳入保存/导入导出/迁移/摘要；测试状态仍只在本机进程内存。
8. **日志统计**：`op=ocr_auth`（鉴权/令牌刷新/凭据验证）、`op=ocr_test`（接口测试）、`op=ocr`（每次识别尝试，含备用尝试）附带 `iface=<稳定接口ID>`、耗时、长度（仅长度）、服务商、错误码；不写文本/密钥/原始异常正文。

#### 2.3 配置兼容性

- 旧版 `config.json`（v1/v2）与新字段兼容：不存在的字段用默认值；`ConfigVersion` 不变仍为 2；现有 DPAPI 加密与 C1 导入导出格式不变。
- 普通/加密 JSON 导出/导入与旧 `.ocrp` 兼容测试全部通过；新字段参与导出、`PrepareApply`、摘要与缺失凭据检查。
- 回退到 v1.3.1：配置中的 `ScreenshotTranslate`/`ShowProgressHint` 会被旧版忽略；场景/备用字段旧版模型已有但 UI 不暴露且运行时不使用（仅默认接口生效）。

### 3. 验证

- 环境：Windows 10.0.19045 x64；单显示器 1920×1080 @125%；.NET SDK 8.0.424（用户目录）；无真实 API Key，未调用真实云端。
- 构建命令：`dotnet build OCRPlus.sln -c Release` → **成功，0 错误，3 个既有警告**（`ScreenshotOverlayWindow.xaml.cs` CS8602 ×2、`ClipboardServiceTests.cs` xUnit1031 ×1）。
- 自动化测试：`dotnet test OCRPlus.sln -c Release` → **通过 344 / 失败 0 / 跳过 0**（v1.3.1 基线 256 → 新增/扩展 88 项；全部使用模拟 HTTP/Provider/临时目录/测试剪贴板后端，无真实 Key/云端请求；新增翻译窗异步结果高度回归测试）。
  - 新增覆盖摘要：TextProcessing 表格/CRLF/重复/边界；OcrFallback 场景继承、跨服务商判断、允许清单、单次切换、备用失败结束、非允许错误不切换、主备相同跳过、取消/替代不切换、日志接口 ID；OcrProgress 阶段阈值 100ms/500ms/3s/9s、延迟/阶段/更新产品/取消/旧会话隔离、进度窗交互与不抢焦点属性；ResultWindow 合并/撤销顺序/重做/预览/可见文本复制/快捷键解析/元数据/失败重试与打开设置；TranslateWindow >100 字计数/展开/全文复制/失败保留/重试只翻译；Config/Policy 新字段迁移与导入导出/备用摘要/门禁/缺失凭据/F2 策略；DiagStats 百度/腾讯 `ocr_auth`/`ocr_test`/`ocr` 分类与接口 ID、无文本密钥；Hotkey 新动作冲突仅禁用该项。
- 隔离发布：`OCR_run_v140\OCRPlus.exe`（旧目录因用户正在运行测试无法覆盖）；按用户后续修复（结果窗底部隐藏服务商/产品名称；修复翻译窗异步结果后高度测量偏小导致底部按钮裁切的历史问题，同步加固结果窗/进度窗高度测量）更新构建于 `D:\Mine\Code\Zcode\OCR_run_v140_fix\OCRPlus.exe`（146,340,875 字节，SHA-256 前缀 `3da7f2f33bf686786a82d84f26c4bf6fb92e9166c4bccc3fca8cfc86bf1c70fd`）；修改后 `dotnet test` 344 通过，未在更新构建上重跑 50 项 UI 冒烟（当前无运行实例时可复测）。
- 隔离 UI 冒烟：**50 PASS / 0 FAIL**——版本 v1.4.0、截图翻译默认热键 `Shift+F4`、进度提示默认关闭、场景/备用控件与 8 项产品列表、场景未测试门禁、备用启用自动选默认产品/费用提示/未测试门禁/取消后禁用、保存进度设置并解密校验配置持久化、Shift+F4 打开遮罩、Esc 取消不调用服务/不弹窗、Shift+F4 框选无密钥 OCR 失败只出现结果失败窗（不打开翻译窗）且展示缺少配置原因、点击打开设置成功并读取进度开启状态；无 crash.log。
- 重启/单实例检查：**7 PASS / 0 FAIL**（已有配置重启不弹首导、单实例提示含 v1.4.0 并退出、首实例正常、无 crash.log）。
- 视觉布局快照（临时渲染未入仓库）：结果窗长文本/备用说明/按钮布局、翻译窗 210 字折叠预览+来源/备用说明+失败重试/复制原文/复制译文按钮布局均可见无裁切。
- 说明：验证过程中现有 `ClipboardServiceTests` 因本机系统剪贴板瞬时占用偶发失败（重跑通过，本轮未改剪贴板逻辑），记录为环境波动；`publish/` 未触碰，根目录 `OCRPlus-settings.json` 未修改且保持忽略。

### 4. 未验证项与遗留（明确标记，未虚报通过）

1. **真实云端 F2 成功链路**：未使用真实 Key 走完 截图翻译 OCR 成功 → 只打开翻译窗 → 完整原文翻译成功；本次用模拟 Provider/单元测试覆盖完整原文传递、不自动复制、翻译失败保留原文与重试只翻译，隔离 UI 仅实测了 OCR 失败路径与取消路径。需真实 Key 复测。
2. **真实备用切换与费用**：允许清单来自官方错误码页（核验 2026-12-18），但未用真实账号触发百度 `17/19/216604` 或腾讯云额度/资源包错误码验证线上切换、备用成功/失败提示与真实计费；未验证账号欠费、后付费开启/关闭对错误码的影响。仅模拟 Provider/HTTP 覆盖。
3. **跨服务商备用同意/费用确认 UI 全流程**：单元测试覆盖跨服务商检测、导入保持关闭与摘要提示；设置页保存确认代码路径已实现，但隔离 UI 冒烟中无真实测试通过状态，未能走到“通过门禁后跨服务商确认”弹窗；需真实/受控测试状态复测一次。
4. **进度提示真实慢请求与焦点**：阶段阈值、会话隔离、取消/重试、窗口渲染已由单元/STA 测试覆盖，`ShowActivated=False`/`Focusable=False` 已断言；未在真实慢云端请求下人工观察 300ms/2s/8s 三阶段，未跨进程实测“不抢活动窗口焦点”；当前默认关闭进度提示（设置可开启）。
5. **多显示器/混合缩放/100% 与 150%**：本轮环境仅单显示器 1920×1080@125%；结果窗/翻译窗/进度窗/遮罩在多屏、负坐标、100/150% 缩放下未实测（遮罩几何逻辑未改，既有遗留仍在）。
6. **F3/F4/F5 等后续功能**：按范围未开发、未验证。F3 的“重新识别”按钮/重新抓屏未实现（结果窗仅提供复用内存图片的“重试”）；`F4 OCR 历史`、离线 OCR 未实现。
7. **旧功能真实 UI 回归**：普通 F4 鼠标框选与成功自动复制、`Ctrl+Shift+F4` 剪贴板成功识别、`Ctrl+Shift+D` 划词翻译成功/连续划词、托盘右键退出、热键冲突后重启的完整 UI 本轮未逐项真机复测；S3/S4/翻译/热键单元测试与既有报告仍通过，发布前按第 8 节复测。
8. **真实文件对话框导入导出/多 Windows 账户**：沿用 C1 报告未验证项；本轮只补充新字段/摘要/缺失凭据/旧 JSON 默认值的自动化往返。
9. **视觉/动画细调与真机输入法**：结果窗工具栏/翻译窗按钮/进度窗视觉效果只通过渲染快照检查；IME 选词拦截通过快捷键解析逻辑验证，未用真实中文输入法逐键人工测试。

### 5. 回退步骤

1. **源码回退**：`git checkout bfb6041 -- .`（或 `git revert` 本次提交）恢复到 v1.3.1 R2；新增 v1.4.0 文件（`OcrProfileResolver.cs`、`TextProcessingService.cs`、`OcrProgressController.cs`、`OcrProgressWindow.xaml(.cs)` 及对应测试）可按需删除；v1.2.9 基线备份仍在 `D:\Mine\Code\Zcode\OCR_baseline_v1.2.9\`。
2. **发布包回退**：`publish/` 未改动（仍 v1.2.9）；隔离目录 `D:\Mine\Code\Zcode\OCR_run_v140` 可在确认后删除。
3. **配置与密钥**：本轮未读取/修改用户 `publish\config.json` 或根目录 `OCRPlus-settings.json`。v1.4.0 配置仍为 `ConfigVersion=2`；回退 v1.3.1 可读取旧字段/场景备用字段（新字段忽略），界面不再展示场景/备用/进度设置；若已选 R2 非默认产品 ID 且回退到 v1.3.0 需先切回默认（同 v1.3.1 报告说明）。测试状态仅内存自然清空。
---

## 五、v1.4.1（F3 固定区域重复识别）

- 执行日期：2026-12-19
- 执行基线：v1.4.0（用户已确认通过，提交 `0ed9b9d`）
- 目标版本：v1.4.1，仅执行需求文档 **F3 固定区域重复识别**；未提前实现 F4/F5 等后续功能
- 交付结论：代码、文档、自动化测试、隔离构建与 UI 冒烟已完成；未执行正式发布，`publish/` 仍为 v1.2.9 未动。

### 1. 工作包与验收条目

| 交付项 | 内容 |
| --- | --- |
| 工作包 | F3：新增“重新识别上次区域”（默认 `Ctrl+Alt+R`，可改键/留空禁用，托盘入口始终可用）；只在当前进程内存记住最近一次有效框选区域与显示器布局/缩放信息；完成需求 F3 全部验收条目，真机多屏/真实 OCR 画面变化项列未验证 |
| 行为 | 普通截图（F4）与截图翻译（Shift+F4）框选成功后均更新区域；取消框选/剪贴板识别不更新；重复操作始终重新抓取当前屏幕并执行普通 OCR（不复用旧图片，不继承截图翻译）；首次使用、重启后、显示器布局或缩放变化、区域越界时提示并打开遮罩要求重新框选（不静默截取其它位置）；取消重新框选不调用服务；结果窗对有效屏幕区域结果显示“重新识别”（成功与失败窗均显示，剪贴板结果不显示），与失败窗“重试”（复用内存图片）区分；截图前隐藏本程序结果/翻译/进度窗并在截图后恢复，避免浮窗遮挡被抓入 |
| 未纳入 | F4 OCR 历史、F5a/F5b 离线 OCR 等后续版本功能 |

### 2. 变更清单与行为说明

新增：

- `src/OCRPlus/Services/ScreenshotRegionService.cs`：`MonitorLayout`/`ScreenLayoutInfo`（EnumDisplayMonitors + GetMonitorInfo + GetDpiForMonitor 获取显示器物理边界/有效 DPI 并生成稳定签名）、`ScreenshotRegionService`（进程内保存最近有效矩形与布局；`Remember`、`PrepareRecall` 返回 Ok/None/LayoutChanged/OutOfBounds、`CapturePng` 每次实时 GDI+ 截取当前屏幕区域，支持虚拟桌面负坐标；不缓存旧图片）。
- `tests/OCRPlus.Tests/ScreenshotRegionServiceTests.cs`：负坐标副屏区域、实时抓取 A→B、首次/无效/越界不保存、布局或缩放变化、拔出副屏 OutOfBounds、布局签名确定性、真实系统布局读取、重复动作场景/普通 OCR 策略。

修改：

- `src/OCRPlus/OCRPlus.csproj`：版本 `1.4.0` → `1.4.1`。
- `src/OCRPlus/AppController.cs`：`OcrActionKind.RepeatLastRegion`（场景=截图、普通 OCR 投递/自动复制/结果窗）；`RepeatLastRegion()`（无效/首次/重启/布局变化/越界 → Toast + 打开遮罩要求重新框选；有效 → 隐藏本程序浮窗 → 实时截取当前屏幕区域 → 恢复窗口 → 普通 OCR）；`BeginScreenshot` 对普通截图/截图翻译统一在框选成功时更新最近区域，并在截图遮罩捕获前隐藏结果/翻译/进度浮窗；成功/失败结果窗传入“重新识别”回调（剪贴板来源不传）；托盘与热键绑定新增“重新识别上次区域”。
- `src/OCRPlus/Windows/ResultWindow.xaml(.cs)`：底栏新增“重新识别”按钮（仅传入有效屏幕区域回调时显示；点击先关闭当前窗再调用重新截屏）；`ShowText`/`ShowFailure` 支持可选 repeatAction；消息模式同样支持重新识别按钮并与“重试/打开设置”共存。
- `src/OCRPlus/Windows/SettingsWindow.xaml(.cs)`：热键区新增“重新识别上次区域”输入框（可改键/留空禁用），草稿/保存/重置/规范化同步；更新日志加入 v1.4.1。
- `src/OCRPlus/Services/AppConfig.cs`：`HotkeySettings.RepeatLastRegion = "Ctrl+Alt+R"`，`Clone` 同步。
- `src/OCRPlus/Services/ConfigMigration.cs`：新热键 null 防御。
- `src/OCRPlus/Services/ConfigTransfer.cs`：热键导入导出/PrepareApply/导入摘要同步（旧配置缺字段默认 `Ctrl+Alt+R`）。
- `src/OCRPlus/Services/TrayService.cs`：托盘菜单新增“重新识别上次区域（Ctrl+Alt+R）”。
- `src/OCRPlus/Services/Native.cs`：新增 `FlushComposition()`（DwmFlush）用于隐藏浮窗后等待合成刷新。
- `README.md`：F3 功能说明、默认热键 `Ctrl+Alt+R`、重复识别与重试区别、升级说明与目录结构。
- 测试更新：V140ConfigAndPolicyTests（新热键默认/往返/摘要）、ResultWindowTests（有效区域显示重新识别、点击关闭并回调、失败窗重试+重新识别共存）、Hotkey/Config 相关现有断言保持。

### 3. 验证

- 环境：Windows 10.0.19045 x64；单显示器 1920×1080 @125%；.NET SDK 8.0.424；无真实 API Key，未调用真实云端。
- 构建：`dotnet build OCRPlus.sln -c Release` → **0 错误 / 3 个既有警告**（`ScreenshotOverlayWindow.xaml.cs` CS8602 ×2、`ClipboardServiceTests.cs` xUnit1031 ×1）。
- 自动化测试：`dotnet test OCRPlus.sln -c Release` → **通过 352 / 失败 0 / 跳过 0**（v1.4.0 基线 344 → 新增/扩展 8 项；全部使用模拟/临时目录/假布局与假截屏回调，无真实 Key/云端请求）。
- 隔离发布：`D:\Mine\Code\Zcode\OCR_run_v141\OCRPlus.exe`（146,353,163 字节，SHA-256 前缀 `229157991743ea97bbf34718b98b4fdab6b1c6322e60b75cba9f9613e5cd875f`）。
- 隔离 UI 冒烟：**36 PASS / 0 FAIL**——版本 v1.4.1、设置页默认热键 `Ctrl+Alt+R` 并持久化、首次 `Ctrl+Alt+R` 无区域时打开遮罩要求重选、取消后再次热键仍要求重选、取消不产生结果/翻译窗、Shift+F4 框选后保存区域并触发普通 OCR 失败路径（不打开翻译窗）、结果失败窗显示“重新识别”按钮、点击按钮关闭当前窗并直接重新截屏（不再打开遮罩）、`Ctrl+Alt+R` 直接重新截屏、普通 F4 框选同样更新区域并可重复识别、重启后区域不持久化并重新要求框选、无 crash.log。
- 重启/单实例检查：**7 PASS / 0 FAIL**（已有配置重启常驻、单实例提示含 v1.4.1 并退出、首实例正常、无 crash.log）。
- 说明：曾新增一个在 STA 测试中通过 `AppController.ClipboardOcr` 弹窗验证“剪贴板不更新区域”的用例，在完整套件偶发触发 WPF 测试宿主 `HwndSubclass` 崩溃，已移除该不稳定用例（保留独立的 `ScreenshotRegionServiceTests` 8 项）；剪贴板不更新区域由代码路径（`ClipboardOcr` 不调用 Remember）与自动化策略覆盖，未做 UI 级剪贴板更新验证。

### 4. 未验证项与遗留（明确标记，未虚报通过）

1. **真实多显示器/混合缩放/副屏拔出**：本机仅单显示器 1920×1080@125%；负坐标区域、100%/150% 混合缩放、布局/DPI 变化与拔出副屏后的要求重选由 `ScreenshotRegionService` 单元测试（构造布局/假截屏）覆盖，未在真实多屏/多 DPI 硬件上实测。
2. **同一区域 A→B 真实 OCR 结果**：单元测试用假截屏回调验证每次重新抓取并得到新内容 B；隔离 UI 冒烟因无真实 Key 只验证到“重新发起 OCR 调用/失败结果窗”，未验证真实云端识别出的新文字内容。
3. **本程序浮窗遮挡排除的像素级验证**：实现了截图前 Hide 全部 ResultWindow/TranslateWindow/OcrProgressWindow + DWM 刷新 + 截图后无激活恢复；未做像素级对比测试证明浮窗完全不在抓取图中（单显示器 UI 冒烟未构造叠放文字场景）。
4. **真实剪贴板图片识别不更新区域**：代码路径已保证 `ClipboardOcr` 不调用 Remember；因测试宿主 WPF 崩溃风险未保留 UI/STA 弹窗用例，未做真实剪贴板图片 UI 冒烟。
5. **重启后 Toast 提示文字**：重启后 `Ctrl+Alt+R` 打开遮罩要求重新框选已验证；托盘气泡“尚未记录上次框选区域，请先框选”在隔离冒烟中未逐字验证。
6. **旧功能真机 UI 回归**：F4/Ctrl+Shift+F4/Ctrl+Shift+D/托盘退出/热键冲突重启/多显示器截图遮罩等仍沿用前序报告未验证项；本轮仅回归 F3 相关与既有自动化测试。
7. **F4/F5 等后续功能**：按范围未开发、未验证。

### 5. 回退步骤

1. **源码回退**：`git checkout 0ed9b9d -- .`（或 `git revert` 本次提交）恢复到 v1.4.0；可删除新增 `src/OCRPlus/Services/ScreenshotRegionService.cs` 与 `tests/OCRPlus.Tests/ScreenshotRegionServiceTests.cs`；v1.2.9 基线备份仍在 `D:\Mine\Code\Zcode\OCR_baseline_v1.2.9\`。
2. **发布包回退**：`publish/` 未改动（仍 v1.2.9）；隔离目录 `D:\Mine\Code\Zcode\OCR_run_v141` 可在确认后删除。
3. **配置与密钥**：本轮未读取/修改用户 `publish\config.json` 或根目录 `OCRPlus-settings.json`。配置仍为 `ConfigVersion=2`，仅新增可选热键 `Hotkeys.RepeatLastRegion`（缺省 `Ctrl+Alt+R`）；回退 v1.4.0 会忽略该字段；最近框选区域仅进程内存，重启/回退自然清空，无历史文件或临时文件残留。

---

## 六、v1.5.0（F4 OCR 历史记录）

- 执行日期：2026-12-19
- 执行基线：v1.4.1（用户已确认通过，提交 `15652a8`）
- 目标版本：v1.5.0，仅执行需求文档 **F4 OCR 历史记录**；未提前实现 F5a/F5b 等后续功能
- 交付结论：代码、文档、自动化测试、隔离构建与 UI 冒烟已完成；未执行正式发布，`publish/` 仍为 v1.2.9 未动。

### 1. 工作包与验收条目

| 交付项 | 内容 |
| --- | --- |
| 工作包 | F4：默认关闭的本地 OCR 历史记录；设置页开关/说明/清空；托盘历史窗口（最近 50 条、关键词内存搜索、复制、单条删除、全部清空）；只记录成功 OCR 原始文本、时间与来源动作（含截图翻译 OCR 阶段）；独立 DPAPI 文件 `ocr_history.dat`，不进入配置导出包与诊断日志；关闭即停写并询问清除/保留；清空清理应用管理的临时/备份文件；损坏/不可写不影响 OCR 并提示保存失败 |
| 行为 | 仅 `OcrOutcome.Success` 且为当前有效请求时，在进入结果/翻译分支前记录一次原始 OCR 文本；取消、失败、空文本、被替代/迟到结果不记录；不记录划词翻译、译文、用户编辑/合并/复制/搜索/重试翻译与接口测试。来源动作映射为 截图识别 / 剪贴板识别 / 截图翻译 / 重新识别上次区域。关闭开关并保存后立即停止后续写入；存在记录时关闭开关或导入关闭配置会询问是否清除（是=保存/导入应用时清空，否=保留在本机并明确提示，取消=保持开启）；设置页与历史窗清空均需确认。文件回读校验后原子替换，损坏文件不静默覆盖；损坏或不可写时 `Add` 返回 `Failed`，由托盘 Toast 提示且不影响 OCR 结果展示 |
| 未纳入 | F5a/F5b 离线 OCR 等后续版本功能 |

### 2. 变更清单与行为说明

新增：

- `src/OCRPlus/Services/HistoryService.cs`：`HistorySaveOutcome`（Disabled/Saved/Failed）、`OcrHistoryEntry`（Id/Timestamp/Text/Source）；线程安全内存列表 + 独立 DPAPI 加密文件 `ocr_history.dat`；最多保留最近 50 条；`Add` 关闭时忽略、成功时写 `.tmp` → DPAPI 加密 → 回读解密/JSON/条数校验 → 原子 `File.Move(overwrite)`；损坏文件标记 `IsCorrupt/LoadError`、`Add` 返回失败且不覆盖原文件；`Search` 内存不区分大小写匹配原文/来源动作；`Delete` 单条删除并持久化（最后一条删除时清理文件）；`Clear` 删除主文件与 `.tmp`/`.bak`；`HasExistingData` 覆盖内存记录与主/临时/备份文件；`Reload` 重启加载。
- `src/OCRPlus/Windows/HistoryWindow.xaml(.cs)`：历史窗口（仅通过 `HistoryService` 访问数据），搜索框、状态行（显示/总数/上限、关闭提示、加载错误）、列表（时间/来源/原文）、复制选中、删除选中、全部清空（确认）、关闭（Esc）；`HistoryListItem` 包装。
- `tests/OCRPlus.Tests/HistoryServiceTests.cs`：9 项——默认关闭不建文件；51 条裁剪为最新 50、DPAPI 密文不落明文、内存大小写不敏感搜索；重启重载后搜索/单条删除/清空并清理 `.tmp`/`.bak`；关闭立即停写并保留数据；损坏文件不覆盖、Add 失败、清空后恢复；目录不可写返回失败不抛出；历史数据不进入明文/加密配置导出且路径受保护；四类来源动作标签；历史窗口搜索/复制/单条删除 STA 交互。

修改：

- `src/OCRPlus/OCRPlus.csproj`：版本 `1.4.1` → `1.5.0`。
- `src/OCRPlus/Services/AppConfig.cs`：新增 `EnableHistory`（默认 `false`），`Clone` 同步。
- `src/OCRPlus/Services/AppPaths.cs`：新增 `HistoryFile`（配置目录下 `ocr_history.dat`）。
- `src/OCRPlus/Services/ConfigService.cs`：`IsProtectedPath` 新增 `ocr_history.dat` 及 `.tmp`/`.bak`。
- `src/OCRPlus/Services/ConfigTransfer.cs`：导出/导入/旧格式迁移/`PrepareApply`/摘要加入可选字段 `EnableHistory`；摘要注明“历史数据不进入配置包”；历史文件内容不参与导出。
- `src/OCRPlus/Services/TrayService.cs`：托盘菜单“设置…”前新增“OCR 历史记录…”。
- `src/OCRPlus/AppController.cs`：新增 `HistoryService History`（构造器可注入）；`Start` 加载开关并 `Reload`；`TryApplySettings` 保存后立即同步 `History.Enabled`；`OpenHistory` 单例窗口；`HandleOcrResult` 在取消判断之后、自动复制/截图翻译分支之前对成功结果调用一次 `RecordHistory`；`HistorySourceLabel` 映射四种动作；`RecordHistory` 保存失败时 Toast 提示。
- `src/OCRPlus/Windows/SettingsWindow.xaml(.cs)`：常规页新增历史记录开关、保存内容/清理规则说明与“清空历史记录…”按钮；关闭且已有记录时 Yes/No/Cancel 询问（是=待保存时清空，否=提示仍保留在本机，取消=恢复开启）；保存成功后执行待清空；清空按钮需确认并清空；导入配置若关闭历史且已有记录则询问清除/保留；草稿/保存/重置/规范 JSON/更新日志（v1.5.0）同步。
- `README.md`：新增 F4 功能说明、升级说明、目录结构；修正两处已过时的“后续版本”表述。
- `tests/OCRPlus.Tests/V140ConfigAndPolicyTests.cs`：配置默认关闭、导出/加密导出/导入/合并/摘要包含 `EnableHistory`。

#### 2.1 行为说明

1. **记录范围**：只有成功且非空、当前请求仍有效的 OCR 结果记录一次原始文本；截图翻译在 OCR 阶段记录“截图翻译”；失败/超时/取消/被替代/迟到结果、剪贴板/划词译文、后续合并/编辑/复制/搜索/翻译/重试翻译和接口测试均不记录。空结果不新增记录。
2. **存储与上限**：独立 `ocr_history.dat` 使用当前用户 DPAPI 加密，最多保留最近 50 条（第 51 条写入后裁剪最旧）；搜索仅在内存中进行，不引入数据库；导出配置只含开关，不含历史；诊断日志不写文本。
3. **关闭与清空**：关闭开关并保存后立即停止后续写入；已有记录时在设置页关闭会询问是否同时清除，选择“否”会明确提示记录仍在本机保存；清空设置页/历史窗均需确认；清空同时删除主文件与 `.tmp`/`.bak`。导入关闭历史的配置且本机已有记录时同样询问。
4. **故障处理**：历史文件损坏或目录不可写时 OCR 仍照常展示结果；`HistoryService` 返回 `Failed`（不抛异常、不覆盖损坏文件），`AppController` 通过托盘 Toast 提示“OCR 识别成功，但历史记录保存失败”；损坏文件需在设置/历史窗确认清空后恢复写入。
5. **配置兼容**：`ConfigVersion` 仍为 2；旧配置/旧导出缺少 `EnableHistory` 时默认关闭。回退到 v1.4.1 时忽略该字段，不读取 `ocr_history.dat`。

### 3. 验证

- 环境：Windows 10.0.19045 x64；单显示器 1920×1080 @125%；.NET SDK 8.0.424（用户目录 `dotnet.exe`）；无真实 API Key，未调用真实云端。
- 构建：`dotnet build OCRPlus.sln -c Release` → **0 错误 / 2 个既有警告**（`ScreenshotOverlayWindow.xaml.cs` CS8602 ×2）。
- 自动化测试：`dotnet test OCRPlus.sln -c Release` → **通过 361 / 失败 0 / 跳过 0**（v1.4.1 基线 352 → 新增 9 项；全部使用临时目录/DPAPI 本机用户/模拟剪贴板，不读取真实配置与密钥）。
  - 新增覆盖摘要：历史默认关闭不建文件；51 条保留最新 50、密文不落明文、内存搜索；重启加载/搜索/删除/清空并清理临时/备份文件；关闭停写与重新开启；损坏文件失败不覆盖、清空恢复；不可写目录失败；配置导出不含历史且保护路径；来源动作标签；历史窗口搜索/复制/单条删除。
- 隔离发布：`D:\Mine\Code\Zcode\OCR_run_v150\OCRPlus.exe`（146,369,547 字节，SHA-256 `31609a065fcef9c1e8d09bc46db90ce38c82f85dd258226f9f710e436bb64c26`）。
- 隔离 UI 冒烟：**25 PASS / 0 FAIL**——首次欢迎与设置窗版本 v1.5.0；默认关闭；更新日志包含 v1.5.0；清空按钮存在；设置页说明保存内容与清理规则；预置 DPAPI 加密历史文件后开启再关闭弹出 Yes/No/Cancel 询问，选择“否”提示“历史记录已保留在本机…”，文件保留且开关保持关闭；点击“清空历史记录…”弹出确认，确认后提示已清空且历史文件删除；重新开启并保存后设置窗关闭，解密配置确认 `EnableHistory=true`，无成功 OCR 前不创建历史文件；进程存活且无 `crash.log`。
  - 说明：冒烟中 WPF 开关触发原生 MessageBox 时 UIA Toggle 调用会因模态框阻塞；改为纯 Win32 读取对话框文本/点击按钮后通过，未改动产品代码。
- 重启/单实例检查：**7 PASS / 0 FAIL**（已有配置重启不弹首导、单实例提示含 v1.5.0 并退出、首实例正常、无 `crash.log`）。
- 说明：`publish/` 未改动（仍 v1.2.9）；根目录 `OCRPlus-settings.json` 未读取/修改且保持忽略；未使用真实密钥。

### 4. 未验证项与遗留（明确标记，未虚报通过）

1. **真实 OCR 成功自动写入历史**：无真实 Key，未端到端验证“成功识别 → 历史列表出现一条原文/时间/来源动作”；`HistoryService` 写入/裁剪/搜索/删除与窗口 STA 交互已测，`AppController` 记录点与来源标签由代码审查和标签测试覆盖，需真实 Key 复测成功、失败、取消、截图翻译 OCR 阶段、重试/编辑不重复记录。
2. **保存失败 Toast 真机提示**：服务层损坏/不可写返回 `Failed` 已测；完整 OCR 成功且写入失败时的结果窗 + 托盘 Toast 实际弹出未真机验证。
3. **托盘菜单打开历史窗口**：WinForms NotifyIcon 右键菜单“OCR 历史记录…”未做 UI 自动化点击；`HistoryWindow` 本身搜索/复制/单条删除由 STA 测试覆盖；历史窗“全部清空”确认框未单独 STA 测试（设置页清空确认流程已在 UI 冒烟验证）。
4. **导入配置关闭历史并询问清除/保留**：代码已实现，未做 UI 自动化；字段导入导出、摘要与默认值已自动化覆盖。
5. **跨用户 DPAPI/手动损坏真实文件**：损坏与解密失败在服务层按同一异常路径处理并有单元测试；未在真实多 Windows 账户或手工破坏用户目录文件上实测。
6. **旧功能与既有多显示器/真实 Key 遗留**：沿用前五章未验证项；本轮未重新逐项真机回归普通 F4/Ctrl+Shift+F4/Ctrl+Shift+D/遮挡排除等。
7. **F5a/F5b 等后续功能**：按范围未开发、未验证。

### 5. 回退步骤

1. **源码回退**：`git checkout 15652a8 -- .`（或 `git revert` 本次提交）恢复到 v1.4.1；可删除新增 `src/OCRPlus/Services/HistoryService.cs`、`src/OCRPlus/Windows/HistoryWindow.xaml(.cs)`、`tests/OCRPlus.Tests/HistoryServiceTests.cs`；v1.2.9 基线备份仍在 `D:\Mine\Code\Zcode\OCR_baseline_v1.2.9\`。
2. **发布包回退**：`publish/` 未改动（仍 v1.2.9）；隔离目录 `D:\Mine\Code\Zcode\OCR_run_v150` 可在确认后删除。
3. **配置与密钥**：本轮未读取/修改用户 `publish\config.json` 或根目录 `OCRPlus-settings.json`。配置仍为 `ConfigVersion=2`，仅新增可选 `EnableHistory`（默认关闭）；回退 v1.4.1 会忽略该字段，且不再读取或写入 `ocr_history.dat`；若已生成历史文件，回退不会自动删除，用户可按需手动删除该独立文件（历史数据不进入配置导出包或诊断日志）。

---

## 七、F5a 离线 OCR 技术验证（技术验证，无版本号）

- 执行日期：2026-12-19
- 执行基线：v1.5.0 F4（commit `ac89353`；F4 隔离包待用户测试确认）
- 目标：执行需求文档 **F5a 先验证识别质量和部署成本**；独立原型验证，不修改主程序依赖、版本号、`publish/`，不开展 F5b 集成
- 交付结论：PaddleOCR PP-OCRv6 small ONNX + ONNX Runtime 1.32.0 CPU 方案在选定检测缩放配置（`Det.limit_type=max`、`Det.limit_side_len=960`）下达到进入 F5b 的全部可测条件；详细报告见 `docs/offline-ocr-evaluation.md`。

### 1. 工作包与验收条目

| 交付项 | 内容 |
| --- | --- |
| 工作包 | F5a：优先验证 PaddleOCR 模型 + ONNX Runtime CPU 方案；若部署成本过高再比较 Windows 系统 OCR；记录候选引擎、模型版本、许可、分发条件和运行环境 |
| 样本 | 按用户确认“你自己搞样本吧我不整”，由程序渲染 **60 张 1920×1080 合成截图**（中文/英文/中英混排/小字号/深色界面/多行文本各 10 张），无敏感信息；参考文本共 7789 字符；渲染器逐行断言无越界，本次执行者按组联系表人工检查无裁切/重叠/缺字；未由第三方人工校对 |
| 方法 | 统一换行为 LF、逐行去行尾空白、保留大小写/标点/内部空格，换行计入参考字符；CER=总编辑距离/总参考字符数；1920×1080 预热 5 张后测 P50/P95；记录首次加载、峰值/空闲内存、组件体积、失败样本；未剔除困难样本 |
| 未纳入 | F5b 本地 `LocalOcrProvider` 接入、可选组件打包、主程序改动与验收；Windows 系统 OCR 对比未触发（主方案已达标且部署成本可接受） |

### 2. 交付物与变更清单

新增（仅文档/评测资产，无主程序代码改动）：

- `docs/offline-ocr-evaluation.md`：F5a 完整评估报告（候选/许可/分发条件、环境、样本与测量方法、三组检测缩放对比、分组 CER/延迟、重复运行、首次加载、内存、组件体积、最差样本、离线证据、进入 F5b 条件、未验证项与下一步）。
- `docs/offline-ocr-samples/`：60 张固定 1920×1080 PNG + `reference.json`（每张参考文本、尺寸、字体/字号、SHA-256）+ `README.md`（来源/校对/评分口径/固定性/复现方法）+ `render_samples.py`（渲染脚本）+ `evaluate.py`（评测脚本副本）。
- `docs/offline-ocr-results.json`：所选配置第 1 次完整运行的逐样本结果（原文/参考/编辑距离/耗时/置信度、模型哈希、内存/时序、离线证据）。

未修改：`src/OCRPlus/` 主程序代码、`OCRPlus.csproj` 版本号（仍 1.5.0）、`publish/`（仍 v1.2.9）、`publish\config.json` 与根目录 `OCRPlus-settings.json`。原型环境位于仓库外 `D:\Mine\Code\Zcode\OCR_f5a_eval`（独立 venv，不纳入主工程依赖）。

### 3. 验证

- 环境：Windows 10 专业版 10.0.19045 x64；Intel Core i7-8550U（4 核 / 8 逻辑处理器，1.80GHz）；15.9 GiB RAM；Python 3.13.12；独立原型 RapidOCR 3.10.1 + ONNX Runtime 1.32.0（CPUExecutionProvider）+ OpenCV headless 5.1.0.95 + NumPy 2.5.5 + Pillow 13.0.0。
- 模型：`PP-OCRv6_det_small.onnx`（9,929,594 B，SHA-256 `090f04ab…1ff94f`）、`PP-OCRv6_rec_small.onnx`（21,234,383 B，SHA-256 `6f327246…3c14884`）、`ch_ppocr_mobile_v2.0_cls_mobile.onnx`（585,532 B，SHA-256 `e47acedf…9d6215c`）；3 个模型合计 **31,749,509 B（30.28 MiB）**；哈希与 `default_models.yaml` 注册值及 `MODEL_LICENSES.md` 一致。RapidOCR 代码与自带模型 Apache-2.0，ONNX Runtime MIT；包内 `MODEL_LICENSES.md` 声明上游权重版权归百度/PaddleOCR 并允许按 Apache-2.0 分发；正式发布前仍需项目方复核完整第三方许可。
- 检测缩放对比（同一 60 张样本、1920×1080）：

| 配置 | 总体 CER | 编辑/参考字符 | P50 | P95 | 最大 | 失败样本 | 峰值工作集 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 默认 `min/736` | 8.50% | 662/7789 | 2130 ms | 2786 ms | 3656 ms | 3（小字号空输出） | 519.2 MB |
| `max/1280` | 2.94% | 229/7789 | 1126 ms | 1613 ms | 1646 ms | 1（`small_08` 空输出） | 309.5 MB |
| **`max/960`（选定）** | **1.45%** | **113/7789** | **810 ms** | **1330 ms** | **1655 ms** | **0** | **353.7 MB** |

- 选定配置分组结果：中文 0.67%（5/742）、英文 0.00%（0/1862）、中英混排 1.46%（10/683）、小字号 3.87%（34/879）、深色界面 5.44%（50/919）、多行文本 0.52%（14/2704）；各组失败样本均为 0；总体平均置信度 0.9921。
- 重复运行（独立进程）：CER 三次均为 1.45%；P50 810.0 / 798.1 / 800.2 ms，P95 1329.8 / 1258.3 / 1276.8 ms，最大 1655.2 / 1648.4 / 1597.8 ms，失败均 0；峰值工作集 353.7 / 354.0 / 354.2 MB；识别输出确定性一致。
- 首次加载：导入 1.52 s（其中 RapidOCR 导入 1.18 s）+ 引擎构造 0.03 s + 3 个 ONNX 会话加载 0.546 s（det 0.257 / cls 0.067 / rec 0.223）→ 脚本开始到模型加载完成 **2.10 s**；加载后首张推理 **711 ms**；到首张结果约 2.81 s（不含 `python.exe` 启动；另测本机 venv `python -c pass` 启动约 232 ms）。重复运行模型加载 0.486–0.546 s、首张推理 699–718 ms。
- 内存（第 1 次）：模型加载后空闲工作集 130.27 MB，相对导入 Pillow/NumPy 后（33.30 MB）空闲增量 **+96.97 MB**（相对脚本启动 23.58 MB 为 +106.69 MB；仅 3 个会话加载为 +68.75 MB）；全程峰值工作集 **353.72 MB**，峰值 Pagefile/提交 552.89 MB。
- 组件体积：3 个模型 30.28 MiB；ONNX Runtime Python 包 52.17 MiB；OpenCV headless 125.81 MiB、NumPy 30.93 MiB、Pillow 15.42 MiB、site-packages 304.54 MiB、venv 306.07 MiB（后几项为 Python 原型依赖，不代表 F5b C# 可选组件体积；F5b 需实测 C# ONNX Runtime 原生包与组件总大小）。
- 失败样本与最差质量：选定配置失败样本 0；最差为 `dark_09`（38.89%，单行命令行被拆成两个框并改变顺序）、`small_01`（22.22%，11–13px 小字号漏检 1 行）、`small_06`（7.59%，中英/数字间空格丢失）、`mixed_02`（5.49%）、`dark_10`（5.00%）、`multiline_07`（3.69%，多出噪点“0”）。全部计入总体 CER，未剔除。
- 离线证据：`evaluate.py --offline` 安装 audit hook 禁止 socket/DNS/HTTP 并设置无效代理；负面对照 `socket.getaddrinfo("example.com", 80)` 与 `requests.get("https://example.com")` 均被阻止；60/60 完成且评测期间无网络访问；3 个模型首次加载日志均为 `File exists and is valid`（本地哈希校验，无下载）。**当前会话非管理员，未物理断网适配器**，已在报告明确列为限制与 F5b 复测项。
- 进入 F5b 条件判定：模型可合法分发（满足，附许可义务）；断网可用（进程级禁用网络下满足，物理断网待 F5b 验收机复测）；总体 CER 1.45% ≤8%（满足）；P95 1.33 s ≤2 s（满足，常规截图 1920×1080 上界）。结论：**建议进入 F5b**，并采用 `Det.limit_type=max`、`Det.limit_side_len=960`，不得直接沿用 RapidOCR 默认 `min/736`。

### 4. 未验证项与遗留（明确标记，未虚报通过）

1. **物理断网**：无管理员权限未禁用网络适配器；以进程级 audit hook + 无效代理 + 负面对照证明零网络访问，模型校验仅本地；需在 F5b 无凭据/物理断网验收机复测。
2. **样本代表性**：60 张为合成截图（无照片/复杂背景/旋转倾斜/手写/低对比度/复杂两栏表格等），参考文本由渲染源文本生成并经本次执行者人工检查联系表，**未由第三方人工校对**；不能由 1.45% 推断所有真实桌面截图表现；F5b 宜补充真实脱敏截图或更复杂样本复测并如实标注。
3. **Windows 系统 OCR 未比较**：主方案达标且部署成本可接受，未触发需求中的“部署成本过高再比较”条件；若 F5b 发现体积/部署不可接受再评估。
4. **C# 原生实现未测**：Python 原型的组件体积、冷启动、空闲/峰值内存与延迟不等同于 F5b C# 实现（Microsoft.ML.OnnxRuntime、C# 前后处理）；C# 包体积、会话加载、P95、内存与 Python 原型一致性回归需在 F5b 实测。
5. **其他模型/硬件/缓存**：仅测 current PP-OCRv6 small + PP-OCRv4 cls；未测 tiny/medium/server 模型或量化；仅一台 i7-8550U 4C/8T、15.9 GiB、Windows 10 x64；模型文件处于系统文件缓存中，未测冷磁盘首次读取；未覆盖低端 CPU、Win11、多屏/高 DPI 输入与后台高负载。
6. **F5b 功能未开始**：`LocalOcrProvider`、可选组件安装/校验/按需加载、无凭据断网验收、翻译联网前确认、模拟服务零云端请求计数、卸载组件后基础版启动等均未实现/未验证。
7. **既有遗留**：v1.5.0 F4 及之前各章未验证项（真实 Key 成功链路等）保持不变；本轮未修改主程序，未重新运行 `dotnet test`（无源码变更，基线 361 通过）。

### 5. 回退步骤

1. **交付物回退**：本轮无主程序代码、配置或版本号变更；如需撤销 F5a 文档/样本，可删除 `docs/offline-ocr-evaluation.md`、`docs/offline-ocr-samples/`、`docs/offline-ocr-results.json` 并回退本章报告修改（或 `git revert` 本次提交）；不会影响 v1.5.0 F4 功能与构建。
2. **原型环境**：仓库外 `D:\Mine\Code\Zcode\OCR_f5a_eval`（含独立 `.venv` 约 306 MiB、结果 JSON、联系表与日志）可在确认后删除，不影响主程序。
3. **发布与配置**：`publish/` 未改动（仍 v1.2.9）；未读取/修改用户配置与密钥；本轮未引入任何运行时依赖或后台服务，回退无需清理配置或模型文件。

---

## 八、v1.6.0（F5b 离线 OCR 接入）

- 执行日期：2026-12-19
- 执行基线：v1.5.0 F4（`ac89353`）+ F5a 离线 OCR 技术验证（`3657a89`，结论为建议进入 F5b）
- 目标版本：v1.6.0，仅执行需求文档 **F5b 通过验证后接入主程序**；不改变默认 OCR 服务商，不把离线 OCR 设为默认
- 交付结论：代码、文档、自动化测试、离线组件包、隔离单文件构建、UI 冒烟与无组件启动检查已完成；未执行正式发布，`publish/` 仍为 v1.2.9 未动。

### 1. 工作包与验收条目

| 交付项 | 内容 |
| --- | --- |
| 工作包 | F5b：实现本地 `IOcrProvider`；基础版继续单文件发布；提供独立可选组件与离线安装说明，校验组件版本与完整性；未启用时不加载模型；升级保留原服务商；本地 OCR 缺少模型/内存不足/识别失败给出本地错误且禁止自动上传；本地 OCR 仅覆盖识别，后续翻译联网前明确告知目标服务商并确认，拒绝后保留原文不发送；无云端凭据下普通截图/剪贴板/固定区域识别可用，模拟服务计数确认本地识别及拒绝翻译零云端请求；卸载组件后基础版仍可启动 |
| 已完成 | 本地 Provider + C# PP-OCRv6/ONNX Runtime 推理流水线；组件 `component.json` 版本/模型与文件 SHA-256/许可/运行库完整性校验；按需加载与释放；设置页本地 OCR 选项/状态/验证组件/测试本地组件；本地错误码与云端备用隔离；本地 OCR 翻译前确认（拒绝保留原文）；离线组件构建脚本、离线安装说明、许可文件；隔离单文件构建与组件 zip；测试/冒烟 |
| 未完成/待验 | 物理断网适配器验收（当前会话无管理员权限，未物理断网；已验证无云端凭据、本地组件与零模拟云端请求）；本地 OCR 来源翻译选择「是」后的真实云端翻译成功链路；真实低内存机器；`%APPDATA%\OCRPlus\offline-ocr` 回退安装路径；组件下载构建分支；其余列第 4 节 |

### 2. 变更清单与行为说明

新增：

- `src/OCRPlus/Providers/LocalOcrComponent.cs`：组件目录定位（exe 同级 `offline-ocr` → `%APPDATA%\OCRPlus\offline-ocr`）；`component.json` 校验（schema=`ocrplus-offline-ocr-component`、apiVersion=1、componentVersion=1.0.0、minAppVersion ≤ 当前版本）；3 个模型内置期望大小/SHA-256 与清单/实际文件三方一致；许可文件（RapidOCR、MODEL_LICENSES、ONNX Runtime）与 MSVC 运行库 4 个 DLL 存在/哈希校验；`Inspect` 轻量状态（不哈希/不加载模型）与 `Validate` 完整校验；错误码 `local_component_missing` / `local_component_invalid` / `local_component_incompatible` / `local_component_corrupt`。
- `src/OCRPlus/Providers/LocalOcrEngine.cs`：C# 复刻 RapidOCR 3.10.1 PP-OCRv6 small 推理流水线（ONNX Runtime CPU）：PNG 解码为 BGR、全局预处理/纵向 padding、检测长边上限 960（`max/960`）、DB 后处理（阈值 0.3、2x2 膨胀、8 连通域凸包+最小外接矩形、box_score、unclip 1.6、clamp/过滤）、透视裁切、PP-OCRv4 方向分类（48×192，>0.9 旋转 180°）、PP-OCRv6 识别（48 高动态宽、按宽高比排序批量 6、模型内嵌字符表 CTC 解码、text_score=0.5 过滤）、中心 y/x 排序输出。包含 ONNX Runtime 原生 DLL 解析器（优先本程序/NATIVE_DLL_SEARCH_DIRECTORIES，避免命中旧版 System32 `onnxruntime.dll`）与组件自带 MSVC 运行库预加载（解决旧系统 `msvcp140.dll` 14.00 无法初始化 ONNX Runtime 的问题）。
- `src/OCRPlus/Providers/LocalOcrProvider.cs`：实现 `IOcrProvider`（Name=本地 OCR，ProfileId=local.ppocrv6）；构造不校验/不加载模型；首次识别/测试在后台线程校验组件并加载 3 个 ONNX 会话，复用会话直至释放；`ValidateCredentialsAsync` 只校验组件完整性；`TestProfileAsync` 校验内置样图并实际本机识别；本地错误统一 `ProviderException`（`local_component_*`、`local_out_of_memory`、`local_ocr_error`、`empty_result`、`invalid_sample`）；无任何网络调用；`Dispose` 释放会话（进行中的请求完成后释放）；低可用内存预检（<256 MB → `local_out_of_memory`）与 OOM/推理异常包装。
- `tests/OCRPlus.Tests/LocalOcrTests.cs`（6 项）：组件版本/清单/哈希/运行库/许可校验；Provider 懒加载、组件校验不加载模型、复用/释放、OOM/通用错误/低内存/组件缺失/无效样图/空结果/取消；本地失败不触发云端备用且零模拟 HTTP 请求、本地成功率零云端请求；本地 OCR 翻译确认拒绝返回 false、目标服务商名称、不调用翻译工厂/Provider/HTTP；本地配置迁移/导出导入/缺失凭据/备用摘要/保存门禁/BuildKey；ProviderFactory 本地路由与缓存。
- `tests/OCRPlus.Tests/LocalOcrModelTests.cs`（1 项，环境变量门控）：设置 `OCRPLUS_OFFLINE_COMPONENT_DIR` 指向含正式 `component.json` 的离线组件时，先调用生产 `LocalOcrComponent.Validate`，再用 C# 引擎跑全部 60 张 F5a 固定样本（预热 3 张后单次遍历），断言失败 0、CER ≤8%、P95 ≤2 秒；未设置环境变量时不加载模型直接返回。
- `docs/offline-ocr-install.md`：离线组件内容/版本/模型 SHA-256、离线安装（解压到 exe 同级或 `%APPDATA%\OCRPlus`）、验证/测试/保存、卸载、行为限制、许可与维护者构建说明。
- `docs/offline-ocr-component/`：`LICENSE-RapidOCR.txt`、`MODEL_LICENSES.md`、`LICENSE-ONNXRuntime.txt`、`ThirdPartyNotices-ONNXRuntime.txt`、`NOTICE-MSVC-Runtime.txt`（组件打包用许可源文件）。
- `scripts/build-offline-component.ps1`：校验/复制 3 个模型（支持 `-ModelSource` 本地源或从 ModelScope 固定 URL 下载并校验大小/SHA-256）、复制 `-RuntimeSource` 的 4 个 VC 运行库 DLL、复制许可文件与安装说明、生成 `component.json`（列出所有文件大小与 SHA-256）并可打包 `OCRPlus-offline-ocr-1.0.0.zip`（解压含顶层 `offline-ocr/`）。

修改：

- `src/OCRPlus/OCRPlus.csproj`：版本 `1.5.0` → `1.6.0`；新增 `Microsoft.ML.OnnxRuntime` 1.32.0 引用；新增 `<RuntimeIdentifier>win-x64</RuntimeIdentifier>`（保证原生 onnxruntime.dll 正确进入输出/单文件）。
- `src/OCRPlus/Providers/OcrProfileCatalog.cs`：新增 `LocalPpOcrV6 = "local.ppocrv6"`（Provider=`Local`，显示名 `本地 OCR · PP-OCRv6 small（离线）`）；`NormalizeProvider`/`ForProvider`/`ProviderDisplayName`/`IsLocalProvider`/`IsLocalProfile` 支持 Local。
- `src/OCRPlus/Providers/ProviderFactory.cs`：按 Local 产品创建 `LocalOcrProvider`（缓存键不含云端凭据）；替换缓存或 `ResetCache` 时释放旧 OCR/翻译 Provider（本地模型随配置切换/退出释放）。
- `src/OCRPlus/Services/OcrTestStatusStore.cs`：本地接口 BuildKey 不含云端凭据；本地默认/场景/备用接口不要求云端接口测试门禁（允许无组件/无凭据保存并由本地错误提示）；凭据变更对 Local 恒为 false；云端逻辑保持不变。
- `src/OCRPlus/Services/OcrProfileResolver.cs`：备用为本地离线 OCR 时不视为跨服务商上传（`IsCrossProviderFallback` 返回 false）。
- `src/OCRPlus/Services/ConfigTransfer.cs`：备用为本地的摘要提示改为“不上传图片、不产生云端费用”；本地接口配置可正常导出/导入；缺失凭据检查不会要求本地 OCR 的云端凭据。
- `src/OCRPlus/AppController.cs`：`TranslateText` 增加 `localOcrSource` 参数并返回 bool；本地来源发送前用 MessageBox 明确告知目标翻译服务商（默认 `Config.TranslateProvider` → 百度翻译/腾讯云机器翻译），拒绝/异常返回 false 且不创建翻译窗、不请求；确认结果写诊断日志 `translate_consent`（仅 accepted/declined 元数据）；截图翻译 OCR 成功且本地来源被拒绝时保留原文并在结果窗展示（不自动复制、不发送翻译）；注入翻译 Provider 工厂便于测试；Shutdown/Dispose 调用 `ProviderFactory.ResetCache()` 释放本地模型。
- `src/OCRPlus/Windows/ResultWindow.xaml.cs`：`ShowText`/ShowMessage 记录 `_localOcrSource`（按 `OcrProfileCatalog.IsLocalProfile(info.ProfileId)`），点击翻译/`Ctrl+T` 时传入 `localOcrSource`；拒绝时结果窗与原文保留。
- `src/OCRPlus/Windows/SettingsWindow.xaml(.cs)`：服务商下拉新增「本地 OCR（离线）」；新增本地 OCR 面板与组件目录/状态说明；本地产品信息、隐藏计费/文档按钮、按钮变为「验证组件」/「测试本地组件」（测试本地不弹计费确认）；`BuildDraft`/`ApplyConfigToUi`/`UpdateOcrPanelVisibility` 等三服务商映射；备用为本地时的提示/保存确认文案；更新日志 v1.6.0；翻译区新增本地 OCR 翻译确认说明。
- `tests/OCRPlus.Tests/OcrProfileCatalogTests.cs`：目录 8 项（含本地），本地元数据校验，Local 映射/显示名/工厂路由。
- `tests/OCRPlus.Tests/OCRPlus.Tests.csproj`：`RuntimeIdentifier=win-x64` 使测试输出正确加载 ONNX Runtime 原生库。
- `docs/offline-ocr-evaluation.md`：追加第 8 节 F5b C# 原生实现复测结果与差异说明。
- `README.md`：新增本地离线 OCR 章节、首次使用/升级说明、目录结构、F5b 功能与组件安装说明链接。

#### 2.1 行为说明

1. **默认与升级**：默认 OCR 仍为 `baidu.general-basic`（旧版配置迁移/加载逻辑不变，`ConfigVersion` 仍为 2）；只有用户在设置中手动选择「本地 OCR（离线）」并保存才切换；配置导出/导入保留 `local.ppocrv6` 选择。
2. **单一组件契约**：`offline-ocr/` 组件 14 个文件（`component.json` + 3 个 ONNX 模型 + 4 个 MSVC 运行库 DLL + 6 个许可/Notice/README 文件），版本 1.0.0 / apiVersion 1 / minAppVersion 1.6.0；模型 + 运行库 + 许可均按清单与实际字节校验；任一缺失/大小/哈希不符或版本不兼容均给出本地错误。
3. **按需加载与释放**：设置页仅 `Inspect` 看目录/清单/文件大小；「验证组件」只做完整哈希校验不创建 ONNX 会话；「测试本地组件」/实际识别才创建 3 个会话；切换回云端 Provider、导入/变更配置、退出程序时释放会话（进行中的识别完成后释放）。
4. **错误隔离**：本地错误码不在 `OcrFallbackPolicy` 任何允许清单内，本地 OCR 失败（缺组件/损坏/不兼容/内存不足/推理异常/空结果）不会触发备用接口，不会自动上传图片；结果窗展示本地错误文字。
5. **本地 OCR 后翻译**：截图翻译 OCR 成功且为本地来源 → 确认框（告知目标翻译服务商）；选择「否」→ 结果窗显示原文、不创建翻译窗、不发送请求；结果窗翻译/`Ctrl+T` 同理保留结果窗。选择「是」后按原翻译窗流程请求翻译（仍由所选云端翻译 Provider 完成）。划词翻译不经过本地 OCR，维持原行为。
6. **基础版单文件**：`OCRPlus.exe` 仍为单文件自包含（内置 ONNX Runtime，模型不在 exe 内）；`offline-ocr/` 独立可选；删除组件后 exe 正常启动，若配置指向本地 OCR 则触发识别时返回“未安装离线 OCR 组件”本地错误。

### 3. 验证

- 环境：Windows 10 专业版 10.0.19045 x64；Intel Core i7-8550U 4C/8T；15.9 GiB RAM；.NET SDK 8.0.424（用户目录）；ONNX Runtime 1.32.0（NuGet `Microsoft.ML.OnnxRuntime`）；无真实云端 Key，未调用真实云端。
- 构建：`dotnet build OCRPlus.sln -c Release` → **0 错误 / 2 个既有警告**（`ScreenshotOverlayWindow.xaml.cs` CS8602 ×2；`RuntimeIdentifier` 与解析器调整后无新增编译/单文件警告）。
- 自动化测试：`dotnet test OCRPlus.sln -c Release` → **通过 368 / 失败 0 / 跳过 0**（F5a/F4 基线 361 → 新增 7 项：`LocalOcrTests` 6 项 + 环境变量门控真实模型回归 1 项；无真实 Key/云端请求）。
- C# 真实模型回归（环境变量门控）：以正式构建的 `offline-ocr` 组件运行 `LocalOcrModelTests` → 生产组件校验通过；60/60 张 F5a 固定样本 0 失败、**总体 CER 1.28%（100/7789）**、预热 3 张后 **P50 810 ms / P95 1147 ms / 最大 1670 ms**；分组 CER：中文 0.40%、英文 0.00%、中英混排 1.46%、小字号 1.25%、深色 6.96%、多行 0.44%（均计入总体，未剔除；与 F5a Python 原型 1.45% / P95 1330 ms 的对比见 `docs/offline-ocr-evaluation.md` 第 8 节）。
- 离线组件包：`D:\Mine\Code\Zcode\OCR_f5a_eval\built\offline-ocr`（14 文件，32,892,645 字节 / 31.37 MiB；含 3 模型 31,749,509 字节、4 个 MSVC 运行库 14.44、许可与清单）；zip `D:\Mine\Code\Zcode\OCR_run_v160\OCRPlus-offline-ocr-1.0.0.zip`（27,440,471 字节，SHA-256 `186adc7d9a39301c001d2f3c67fa8798154d2dd1bc9a8aac68fdecde00d41525`）。
- 隔离发布：`D:\Mine\Code\Zcode\OCR_run_v160\OCRPlus.exe`（单文件自包含，**79,241,956 字节**，SHA-256 `5dff316396f51aba7f986d0b9a8d2ec0275d23a94f34fccc35941808e53cc537`）；目录同时放置独立 `offline-ocr\` 组件与 zip；已删除多余 `.lib`/`.pdb`。本机 `C:\Windows\System32` 存在旧版 `onnxruntime.dll`（2.8KB 系统组件）与旧版 `msvcp140.dll`（14.00.24215），单文件 exe 通过解析器优先加载自带 ONNX Runtime 原生库、组件预加载自带 VC 运行库后成功运行本地 OCR。
- UI 冒烟（隔离 v1.6.0，有组件）：**29 PASS / 0 FAIL**——首次欢迎/设置 v1.6.0、更新日志 v1.6.0、服务商下拉 3 项含本地、选择本地后产品为 `PP-OCRv6 small（离线）`、组件状态已安装 v1.0.0、验证组件通过、测试本地组件通过、保存关闭、配置持久化 `local.ppocrv6`/`OcrProvider=Local` 且无云端凭据；剪贴板图片（`chinese_01.png`）本地 OCR 成功并正确返回中文原文（`项目周报摘要…`）；结果窗点击「翻译」弹出「本地 OCR 翻译确认」框，文案明确告知「百度翻译」/不会上传图片/保留原文，点击「否」后无翻译窗、结果窗保留原文；显示 `OFFLINETEST2026` 文本窗口后 F4 框选普通截图本地 OCR 成功；`Ctrl+Alt+R` 固定区域重复识别本地 OCR 成功；进程存活且无 crash.log。
- 基础版/缺失组件冒烟：`OCR_run_v160_nocomp` 仅复制 `OCRPlus.exe` 与已有本地配置 → **5 PASS / 0 FAIL**——无 `offline-ocr` 基础版正常启动、已有配置不弹首导、剪贴板识别返回本地错误“未安装离线 OCR 组件（缺少 offline-ocr 文件夹）…”、进程存活、无 crash.log。
- 重启/单实例检查：**7 PASS / 0 FAIL**（已有配置重启常驻、不弹首导、单实例提示含 v1.6.0 并退出、首实例正常、无 crash.log）。
- 模拟服务计数（自动化）：`LocalFailure_DoesNotTriggerCloudFallback_AndZeroCloudRequests` 用 `FakeHttpHandler` 替换 `TencentCloudClient.Http`，本地缺失/成功链路及备用均 0 请求、备用 Provider 0 调用；`TranslationConsent_RefusalKeepsSourceAndSendsZeroRequests` 拒绝翻译时不调用翻译工厂/Provider、0 HTTP 请求；本地缺失/OOM/低内存/损坏/版本不兼容均由单元测试覆盖。
- 说明：`publish/` 未触碰（仍为 v1.2.9）；根目录 `OCRPlus-settings.json` 未读取/修改且保持忽略；组件包使用 F5a 已核验的 3 个模型与本地可再分发 VC 运行库；未使用真实密钥。

### 4. 未验证项与遗留（明确标记，未虚报通过）

1. **物理断网机器验收**：当前无管理员权限，未禁用网络适配器/物理断网；已用无云端凭据配置、本地组件离线路径、单元测试模拟 HTTP 计数 0 与组件校验证明本地识别不依赖云端，但“无云端凭据且物理断网”整机验收仍需在目标机器复测（普通截图、剪贴板、固定区域识别均须通过）。
2. **本地 OCR 翻译选择「是」后的真实链路**：UI 冒烟只验证了确认框与拒绝路径（0 请求、保留原文）；选择「是」后由真实云端翻译服务成功翻译未验证（无真实凭据/未联网调用）；翻译窗自身逻辑沿用既有测试。腾讯云翻译服务商名称/确认文案由单元测试覆盖，UI 确认框仅实测默认百度翻译。
3. **真实低内存环境**：`local_out_of_memory` 由预检查逻辑（可注入 false）、OOM 异常包装单元测试覆盖，未在真实低内存机器上观察系统级加载失败行为。
4. **组件损坏/版本不兼容/哈希不符的 UI 路径**：`LocalOcrComponent` 的版本、清单、哈希、缺失许可/运行库校验由单元测试覆盖；UI 冒烟仅实测“有效组件”与“完全删除组件目录”两种；`%APPDATA%\OCRPlus\offline-ocr` 回退路径未 UI 实测。
5. **组件构建脚本下载分支与官方再分发条款**：本次组件用本地已有模型（F5a 哈希一致）与本地 VC 运行库 14.44 构建；脚本“省略 `-ModelSource` 自动从 ModelScope 下载”分支未实际执行验证；MSVC 运行库来自本地 Python 环境，正式发布前项目方需复核 Microsoft 可再分发条款与许可清单（当前附 NOTICE 说明与官方链接）。
6. **真实桌面截图与多环境**：本地 OCR UI 冒烟使用合成中文样本及简单显示窗口（ASCII 文本），未覆盖真实复杂桌面截图、多显示器/混合 DPI、Win11、其他 CPU/低端机；C# 引擎与 Python 原型在 60 张固定样本上指标接近（CER 1.28% vs 1.45%，P95 1147ms vs 1330ms），但 C# 引擎检测/裁切为实现复刻而非 OpenCV 原实现，深色界面偶发将装饰圆点识别为“●”，任意真实图片质量需进一步抽测。
7. **其他未测**：本地 OCR 取消发生在推理进行中时，C# ONNX `Run` 不中断但 `OcrService.WaitAsync` 已保证迟到结果丢弃（与云端 Provider 机制一致），未专门测大图长耗时取消；本地 OCR 作为备用接口触发路径（主云端额度错误→切换本地）逻辑允许但未真实验证；配置从 v1.5.0/旧版升级并保存本地 OCR 后若回退旧版会因未知接口 ID 被拒绝（见回退说明）。
8. **既有遗留**：真实云端 Key 成功链路、真实额度错误备用切换、F4 历史及之前各章未验证项保持不变。

### 5. 回退步骤

1. **源码回退**：`git checkout 3657a89 -- .`（或 `git revert` 本次提交）恢复到 F5a 文档状态（主程序仍为 v1.5.0 F4 `ac89353`）；可删除新增 `src/OCRPlus/Providers/LocalOcrComponent.cs`、`LocalOcrEngine.cs`、`LocalOcrProvider.cs`、`tests/OCRPlus.Tests/LocalOcrTests.cs`、`LocalOcrModelTests.cs`、`docs/offline-ocr-install.md`、`docs/offline-ocr-component/`、`scripts/build-offline-component.ps1`；保留 F5a 的 `docs/offline-ocr-evaluation.md`、`docs/offline-ocr-samples/`、`docs/offline-ocr-results.json`。
2. **发布包/组件回退**：`publish/` 未改动（仍 v1.2.9）；隔离目录 `D:\Mine\Code\Zcode\OCR_run_v160`、`OCR_run_v160_nocomp` 及组件构建目录 `OCR_f5a_eval\built` 可在确认后删除；基础版与组件本就是独立文件，删除 `offline-ocr\` 即卸载组件。
3. **配置与密钥**：未读取/修改用户 `publish\config.json` 或根目录 `OCRPlus-settings.json`。F5b 未新增配置字段，`ConfigVersion` 仍为 2；**注意**：若用户已保存 `local.ppocrv6` 为默认/场景接口后再回退到不识别该 ID 的旧版（v1.5.0 及更早），旧版会因“未知的 OCR 接口 ID：local.ppocrv6”拒绝加载配置（需先在旧版恢复窗口导入或重置，或手动改回 `baidu.general-basic`/`tencent.general-basic`）；回退前建议先导出配置备份。组件目录与运行库删除后不影响基础版启动。

---

## 九、v1.6.1（离线 OCR 组件在线下载/卸载 + 本地 OCR 翻译确认开关）

- 执行日期：2026-12-19
- 执行基线：v1.6.0 F5b（commit `3254bc5`）
- 目标：按用户追加要求完成两项增强：① 离线 OCR 组件下载源设为 GitHub 仓库 `ZLlier/OCR-Plus` 的 Release，设置页增加下载安装与卸载按钮；② 本地 OCR 结果翻译前的确认弹窗增加设置项，可关闭后不再每次弹出
- 交付结论：代码、文档、自动化测试、隔离构建与 UI 冒烟已完成；未执行正式发布，`publish/` 仍为 v1.2.9 未动。

### 1. 工作包与验收条目

| 交付项 | 内容 |
| --- | --- |
| 需求① | 设置页本地 OCR 面板新增「下载并安装组件」/「重新下载安装组件」/「取消下载」与「卸载组件」按钮；默认下载源固定为 `https://github.com/ZLlier/OCR-Plus/releases/latest/download/OCRPlus-offline-ocr-1.0.0.zip`（仓库 `ZLlier/OCR-Plus` Release 最新版资产）；下载后校验组件版本/模型/运行库/许可 SHA-256 再安装，失败不破坏已有组件；支持运行中卸载 |
| 需求② | 设置项 `ConfirmLocalOcrTranslation`（默认开启）：关闭后本地 OCR 结果翻译不再弹窗，直接打开翻译窗并发送原文到当前所选翻译服务商；默认开启保持原有确认流程；旧配置缺少字段默认开启；配置导出/导入/摘要包含该设置 |
| 未纳入 | 真正的 GitHub Release 资产创建/上传（需用户测试确认后按发布流程执行）；离线组件版本仍为 1.0.0（模型/运行配置不变） |

### 2. 变更清单与行为说明

新增：

- `src/OCRPlus/Services/OfflineOcrInstaller.cs`：
  - 下载源常量 `GitHubRepo = "ZLlier/OCR-Plus"`、`AssetFileName = "OCRPlus-offline-ocr-1.0.0.zip"`、`DefaultDownloadUrl = https://github.com/ZLlier/OCR-Plus/releases/latest/download/OCRPlus-offline-ocr-1.0.0.zip`；环境变量 `OCRPLUS_OFFLINE_COMPONENT_URL` 可覆盖（镜像/内网/测试）。
  - `InstallAsync`：校验 URL；下载到临时 zip（5 分钟超时、最大 128MB、流式进度 `OfflineOcrInstallProgress`、支持取消）；安全解压到目标同级暂存目录（拒绝绝对路径/`..` 目录穿越，解压上限 256MB）；要求压缩包内含 `offline-ocr/component.json`；调用生产 `LocalOcrComponent.ValidateCore` 校验版本 1.0.0/apiVersion 1/minApp 1.6.0、3 个模型 SHA-256、全部清单文件、许可与运行库；通过后若已有组件先改名备份，再移动新组件到目标目录（失败恢复旧组件），旧备份清理；失败/取消清理临时 zip 与暂存目录。
  - `ChooseTargetDirectory`：已有组件则更新其所在位置；否则优先可写的 exe 同级 `offline-ocr`，不可写则 `%APPDATA%\OCRPlus\offline-ocr`。
  - `Uninstall`：仅允许删除已知安装位置/名为 `offline-ocr` 的目录；删除整个组件目录；失败提示退出程序或手动删除。
  - 诊断/错误消息不涉及密钥；无新增第三方依赖（使用 `HttpClient` + `ZipArchive`）。
- 自动化测试（`LocalOcrTests.cs` 新增 2 项）：`OfflineInstaller_DownloadValidateInstallReplaceUninstallAndErrors`（FakeHttpHandler 提供 zip：下载/进度/校验/安装/替换；篡改模型 zip 校验失败且不破坏旧组件；HTTP 404 明确提示；恶意路径 zip 拒绝；卸载及重复卸载；拒绝非 offline-ocr 目录）；`LocalTranslationConfirmSetting_DefaultTransferAndPolicy`（默认开启、Clone、策略函数、导出/导入关闭值、摘要、旧 JSON 缺字段默认开启）。

修改：

- `src/OCRPlus/OCRPlus.csproj`：版本 `1.6.0` → `1.6.1`。
- `src/OCRPlus/Services/AppConfig.cs`：新增 `ConfirmLocalOcrTranslation`（默认 `true`），`Clone` 同步。
- `src/OCRPlus/Services/ConfigTransfer.cs`：`PortableSettings`/`PortableConfig` 新增 `ConfirmLocalOcrTranslation`（默认 `true`）；导出/导入/旧格式转换/`PrepareApply` 同步；导入摘要新增“本地 OCR 结果翻译前确认：开/关”。
- `src/OCRPlus/AppController.cs`：新增 `NeedsLocalOcrTranslationConfirmation(localOcrSource, cfg)`；`TranslateText` 仅当本地来源且该设置为 true 时调用确认框；关闭时写诊断日志 `translate_consent`=`skipped_setting` 并直接继续翻译；默认开启行为与原 v1.6.0 一致（拒绝返回 false、保留原文、不发送请求）。
- `src/OCRPlus/Providers/LocalOcrEngine.cs`：`PreloadMsvcRuntime` 改为先把组件 `runtime/` 下的 4 个 MSVC 运行库 DLL 复制到 `%TEMP%\OCRPlus\runtime-14.44.35208\` 再从缓存加载，避免锁住 `offline-ocr\runtime\` 文件，从而支持程序运行中卸载/重装组件；复制失败仍回退直接加载组件文件。
- `src/OCRPlus/Windows/SettingsWindow.xaml(.cs)`：
  - 本地 OCR 面板新增 `InstallOfflineComponentBtn`（未安装显示「下载并安装组件」，已安装显示「重新下载安装组件」，下载中显示「取消下载」）、`UninstallOfflineComponentBtn`（未安装或测试/安装中禁用）；面板说明下载源与校验流程；状态/进度写入本地组件信息区（按 150ms 节流显示 MB/百分比）；下载安装前 `ProviderFactory.ResetCache()` 释放模型；卸载前确认框（说明将删除的文件夹与基础版仍可用）并 `ResetCache()`；安装/卸载后刷新组件状态与按钮。
  - 翻译区新增 `ConfirmLocalTranslationCb`（默认勾选）+ 说明文字（关闭后视为同意直接发送原文到当前翻译服务商；划词翻译不受影响）；草稿/应用/规范化 JSON 同步；更新日志新增 v1.6.1。
  - `SetOcrTestBusy`、验证/测试按钮处理增加 `_localInstallBusy` 互斥保护；切换服务商/加载配置时清理本地安装提示。
- `README.md`、`docs/offline-ocr-install.md`：补充程序内下载安装/卸载、GitHub Release 资产要求、环境变量覆盖、翻译确认开关说明。
- 测试更新：`LocalOcrTests.cs` 新增 2 项后总数 370；`LocalOcrModelTests.cs` 真实模型回归保持通过。

#### 2.1 行为说明

1. **下载安装流程**：设置页「本地 OCR（离线）」→「下载并安装组件」→ 下载 `OCRPlus-offline-ocr-1.0.0.zip`（GitHub Release 最新版资产）→ 校验组件版本/清单/模型/运行库/许可 SHA-256 → 安装到 `offline-ocr\`；下载中可点「取消下载」；校验失败或下载失败不会覆盖现有组件；成功后需再点「验证组件/测试本地组件」并保存设置。
2. **卸载流程**：设置页「卸载组件」→ 确认 → 释放本地 OCR 会话 → 删除 `offline-ocr\` 文件夹；基础版 exe 仍可启动，配置不改动；运行库改为从临时缓存加载，因此模型已加载过也可在运行中卸载（本次 UI 冒烟已实测）。
3. **检查更新/重新安装**：已安装时按钮为「重新下载安装组件」，重复下载校验通过后替换旧组件目录。
4. **翻译确认开关**：默认开启（保持既有隐私确认）；关闭并保存后，本地 OCR 结果翻译（截图翻译/结果窗翻译）直接打开翻译窗发送原文，不再每次弹窗；该决定随配置导出/导入，旧配置/旧导出缺字段默认开启；划词翻译不经过本地 OCR，行为不变。
5. **真实下载前提**：当前 GitHub 仓库尚无 Release（API 查询返回 `[]`），需在用户测试确认后按发布流程创建 Release 并上传 `OCRPlus-offline-ocr-1.0.0.zip` 资产；在此之前点击下载会返回“HTTP 404，请确认 GitHub Release 已发布并上传 ...”。测试使用环境变量指向本地 HTTP 模拟资产验证完整流程。

### 3. 验证

- 环境：Windows 10 专业版 10.0.19045 x64；i7-8550U 4C/8T；15.9 GiB；.NET SDK 8.0.424；ONNX Runtime 1.32.0；无真实云端 Key。
- 构建：`dotnet build OCRPlus.sln -c Release` → **0 错误 / 3 个既有警告**（`ScreenshotOverlayWindow.xaml.cs` CS8602 ×2 + `ClipboardServiceTests.cs` xUnit1031 ×1；无新增警告）。
- 自动化测试：`dotnet test OCRPlus.sln -c Release` → **通过 370 / 失败 0 / 跳过 0**（v1.6.0 的 368 → +2）。
- 真实模型回归（环境变量门控）：正式组件 + `LocalOcrModelTests` 仍通过（60/60 样本、CER 1.28%、P95 1147ms、0 失败；运行库缓存改法未影响识别）。
- 隔离发布：`D:\Mine\Code\Zcode\OCR_run_v161\OCRPlus.exe`（单文件自包含，**79,250,873 字节**，SHA-256 `649d3ec2fb58da3a92998bb8203f7020115590aa7ab33835418789369fb523b4`）；目录含 `offline-ocr\` 组件与同版 `OCRPlus-offline-ocr-1.0.0.zip`（27,440,471 字节，SHA-256 未变 `186adc7d…00d41525`）。
- UI 冒烟（隔离 v1.6.1，启动本地 HTTP 服务模拟 GitHub Release 资产并通过 `OCRPLUS_OFFLINE_COMPONENT_URL` 指向）：**39 PASS / 0 FAIL**——设置版本 v1.6.1/更新日志、选择本地 OCR 后初始未安装/下载按钮存在/卸载按钮存在但禁用/翻译确认默认开启；点击「下载并安装组件」→ 进度与成功状态 → `offline-ocr\component.json` 存在、状态 v1.0.0、按钮变「重新下载安装组件」、卸载按钮可用；验证组件通过、测试本地组件通过（加载模型与运行库）；点击「卸载组件」→ 确认框说明正确 → 点击是 → 提示已卸载、`offline-ocr\` 文件夹在运行中被删除、状态未安装；再次下载安装成功；取消勾选翻译确认并保存 → 解密配置 `local.ppocrv6` + `ConfirmLocalOcrTranslation=false`；剪贴板中文样本本地 OCR 成功；点击结果窗「翻译」→ 不再弹确认框、直接打开翻译窗；进程存活、无 crash.log。
- 无组件基础版冒烟：**5 PASS / 0 FAIL**（仅 exe 启动、已有配置不弹首导、缺少组件返回本地错误、存活、无 crash.log）。
- 重启/单实例检查：**7 PASS / 0 FAIL**（含版本 v1.6.1、不弹首导、单实例提示与退出、无 crash.log）。
- 说明：`publish/` 未触碰（仍 v1.2.9）；根目录 `OCRPlus-settings.json` 未读取/修改；测试用 HTTP 服务仅本机回环临时使用。

### 4. 未验证项与遗留（明确标记，未虚报通过）

1. **真实 GitHub Release 下载**：仓库当前无 Release/资产；真实 GitHub 最新版资产下载未执行（UI 冒烟用本地 HTTP 服务 + 环境变量覆盖验证下载/安装/校验/卸载全流程及 404 提示文案）。需在按发布流程创建 GitHub Release 并上传 `OCRPlus-offline-ocr-1.0.0.zip` 后，用真实地址再点一次下载验收；国内网络访问 GitHub 的稳定性未测。
2. **取消下载 UI**：下载中按钮变「取消下载」与 `CancellationToken` 路径已实现，但 UI 冒烟本地回环下载过快，未实际点击取消验证中途取消后的临时文件清理（单元测试覆盖了取消异常到结果对象，未单独 UI 测）。
3. **默认开启确认框的 v1.6.1 UI 复测**：v1.6.1 冒烟验证了设置默认勾选、关闭后不弹窗直开翻译窗；默认勾选时的实际弹窗流程沿用 v1.6.0 UI 冒烟与 `NeedsLocalOcrTranslationConfirmation(true, 默认配置)=true` 单元测试，未在 v1.6.1 单独再点一次弹窗。
4. **关闭确认后的真实云端翻译成功**：无真实翻译凭据；UI 冒烟只验证不弹窗且翻译窗正常打开（随后显示缺少配置错误），未验证真实云端翻译成功返回。
5. **已有组件覆盖安装/并发**：替换安装逻辑与旧组件保留/失败恢复由单元测试（含损坏包不覆盖）覆盖；未实测“本地 OCR 正在识别时并发点击重新下载安装/卸载”的并发场景（UI 层在设置页单线程操作且操作前释放缓存）。
6. **`%APPDATA%\OCRPlus\offline-ocr` 安装/卸载路径**：选择逻辑与卸载白名单已实现，未在 exe 目录不可写的真实环境下 UI 实测。
7. **既有未验证项**：物理断网整机验收、真实低内存、MSVC 许可正式复核、C# 引擎真实复杂截图质量、`local.ppocrv6` 回退旧版配置注意事项等（见第八、七章）。

### 5. 回退步骤

1. **源码回退**：`git checkout 3254bc5 -- .`（或 `git revert` 本次提交）恢复到 v1.6.0 F5b；可删除 `src/OCRPlus/Services/OfflineOcrInstaller.cs`；`LocalOcrEngine.cs` 运行库预加载改回从组件目录加载；`SettingsWindow` 移除本地组件安装/卸载按钮与翻译确认复选框；`README.md`/`docs/offline-ocr-install.md` 回退对应说明。
2. **发布包/组件回退**：`publish/` 未改动（仍 v1.2.9）；隔离目录 `D:\Mine\Code\Zcode\OCR_run_v161`、`OCR_run_v161_nocomp` 可在确认后删除；离线组件格式未变（仍 1.0.0），可与 v1.6.0 exe 互用（minAppVersion=1.6.0）。
3. **配置与密钥**：未读取/修改用户 `publish\config.json` 或根目录 `OCRPlus-settings.json`。配置仍为 `ConfigVersion = 2`，仅新增可选 `ConfirmLocalOcrTranslation`（默认 true）；回退到 v1.6.0 会忽略该字段并恢复“每次确认”行为；`local.ppocrv6` 回退到 v1.5.0 及更早版本的兼容注意事项同第八章。

## 十、v1.6.2（界面精简 + 浅色/深色主题 + 内置使用说明 + 新图标）

- 执行日期：2026-12-19
- 执行基线：v1.6.1（commit `4cb7d2f`）
- 目标：按用户要求完成界面美术优化：① 设置页精简（方案 A：单页精简 + 内置帮助窗口收纳长说明）；② 设置页与结果/翻译/历史/进度工作窗体统一参考主流风格的圆角卡片化美术，并同时支持浅色与深色主题；③ 增加主题设置项并随配置保存/导出；④ 软件图标采用用户选定的方案 A（蓝色渐变圆角方块 + 白色扫描框角 + 三条白色文字行 + 琥珀色圆点）。
- 交付结论：代码、文档、自动化测试、隔离构建、UI 冒烟与浅/深色实机截图核验已完成；未执行正式发布，`publish/` 仍为 v1.2.9 未动。

### 1. 交付条目

| 交付项 | 内容 |
| --- | --- |
| 设置页精简（方案 A） | 设置页改为单页卡片布局；原内嵌长说明与更新日志移除，收进新的内置「使用说明」窗口；保留控件、简短副标题、动态状态与风险提示（测试状态、保存门禁、备用接口提示、跨服务商确认、本地组件状态与安装结果） |
| 内置使用说明 | 新增 `HelpWindow` + `HelpContent`：12 个章节（快速上手、OCR 产品与计费、场景与备用接口、本地离线 OCR、翻译与本地 OCR 翻译确认、热键、OCR 历史记录、常规选项、外观主题、配置与数据、隐私与诊断日志、更新日志），离线可用；设置页右上「? 使用说明」、各卡片「?」、「查看更新日志」直达对应章节；底部提供 GitHub README 链接 |
| 主题设置与双主题 | 设置页「常规」卡片顶部新增「外观」下拉：跟随系统 / 浅色 / 深色（默认跟随系统）；新增 `ThemeManager` 调色板与动态资源，设置页/使用说明/结果窗/翻译窗/历史窗/进度窗统一跟随；切换即时预览，保存后保持，取消/关闭恢复原主题；配置新增可选 `Theme` 并随导出/导入/摘要同步 |
| 美术与窗口框架 | `App.xaml` 统一按钮（普通/主按钮/图标/链接/问号/置顶）、输入框、下拉框、复选框、列表、卡片、提示气泡等浅/深双主题样式；设置/帮助/历史窗改用自定义无边框圆角窗口框架与标题栏（拖拽/关闭/投影），保证深色主题下标题栏也同步变深 |
| 软件图标 A | `IconFactory` 用 GDI+ 重绘方案 A 图标（256 视图坐标）；新增多尺寸 `src/OCRPlus/Assets/OCRPlus.ico`（16–256）配置为 `ApplicationIcon`；托盘图标同样按方案 A 绘制 |
| 未纳入 | 正式发布/GitHub Release 资产上传（仍需用户测试确认后按流程执行）；离线组件格式不变（1.0.0）；未引入任何新第三方依赖 |

### 2. 变更清单与行为说明

新增：

- `src/OCRPlus/Services/ThemeManager.cs`：
  - 主题常量 `FollowSystem="System"` / `Light` / `Dark`；`Normalize`、`DisplayName`、`IsDark`、`ThemeChanged`；`IsSystemDark()` 读取 `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme`。
  - `Apply(themeSetting)`：解析主题（跟随系统时读注册表）→ 将 24 个颜色键（AppBg/PanelBg/PanelBg2/HeaderBg/Border/BorderSoft/TextPrimary/TextSecondary/TextMuted/Accent/AccentHover/AccentSoft/ButtonBg/ButtonHover/ButtonBorder/InputBg/InputBorder/ChipBg/ChipText/Success/Danger/Warning/SelectionBg）写入 `Application.Current.Resources`；跟随系统时启动 3 秒 `DispatcherTimer` 检测系统切换；调用 `ApplyWindowChromeAll`；触发 `ThemeChanged`。
  - `ApplyWindowChrome(Window)` 尝试 DWM `DWMWA_USE_IMMERSIVE_DARK_MODE`（属性 20/19，用于标准标题栏窗口）；`ApplyWindowChromeAll` 仅在 UI 线程且窗口已加载时调用（避免测试跨线程访问）。
  - `SetForeground` 通过资源引用设置文本/控件/边框颜色，替换原先硬编码 `Brushes.*` 状态色。
  - 浅色调色板主色 `#2F6BFF`、背景 `#F7F9FC`；深色调色板主色 `#5B9CFF`、背景 `#0F172A`、面板 `#162033`。
- `src/OCRPlus/Services/HelpContent.cs`：`HelpSection(Key, Title, Body)`、`Sections` 12 章、`Get(key)` 找不到时回落快速上手、`Changelog` 含 v1.6.2～v1.0.0 全部条目。
- `src/OCRPlus/Windows/HelpWindow.xaml(.cs)`：780×620 无边框圆角窗口（投影、标题栏拖拽/关闭、跟随主题）；左侧 `SectionList` 章节导航、右侧 `TitleText`/`ContentText` 可滚动正文；`SelectSection(key)` 供设置页按 Tag 定位章节；底部 GitHub 文档链接与关闭按钮。
- `src/OCRPlus/Assets/OCRPlus.ico`：方案 A 多尺寸图标（16–256，46,142 字节）。
- 测试：`tests/OCRPlus.Tests/HelpWindowTests.cs`（章节完整性/Changelog/HelpWindow 默认与切换章节）；`tests/OCRPlus.Tests/ThemeAndIconTests.cs`（默认主题、Clone、DisplayName/Normalize、导出/导入深色与摘要、旧 JSON 缺 Theme 默认跟随系统、非法主题规范化、STA 测试下浅/深调色板资源与图标非空）。

修改：

- `src/OCRPlus/OCRPlus.csproj`：`Version` 1.6.1 → 1.6.2；新增 `<ApplicationIcon>Assets\OCRPlus.ico</ApplicationIcon>`。
- `src/OCRPlus/App.xaml`：重写为浅/深双主题动态资源（默认浅色键值）；定义统一控件样式（FlatButton/PrimaryButton/FlatIconButton/LinkButton/HelpDotButton/PinToggleButton/CardBorder/TextBox/PasswordBox/ComboBox/ComboBoxItem/CheckBox/ListBox/ListBoxItem/ToolTip 及标题栏按钮）；修复 ListBoxItem 自定义模板的 `ContentPresenter` 绑定（支持 `ContentTemplate` 与 `DisplayMemberPath`）。
- `src/OCRPlus/Services/AppConfig.cs`：新增 `Theme`（默认 `System`），`Clone` 同步。
- `src/OCRPlus/Services/ConfigTransfer.cs`：`PortableSettings`/`PortableConfig` 新增 `Theme`（默认 `System`），导入/导出/旧格式转换/`PrepareApply` 规范化；导入摘要新增“界面主题：跟随系统/浅色/深色”。
- `src/OCRPlus/AppController.cs`：启动加载配置后与保存设置应用草稿后立即 `ThemeManager.Apply(Config.Theme)`，使主题即时生效。
- `src/OCRPlus/Windows/SettingsWindow.xaml(.cs)`：
  - 窗口改为自定义无边框圆角 640×790（含投影/标题栏拖拽/关闭；按 `SystemParameters.WorkArea` 自动收缩，避免小屏超出），标题栏显示 `OCR+ 设置 v1.6.2` 与「? 使用说明」「✕」。
  - 内容改为卡片分区（OCR 识别、翻译、热键、常规、数据与关于）；移除旧 `ChangelogText` 与长说明文本块；保留所有既有控件 `x:Name`、事件和保存门禁逻辑；产品卡显示紧凑摘要与「详情 ›」「计费说明」「产品文档」；各卡片「?」按钮 Tag 指向帮助章节。
  - 「常规」卡片顶部新增「外观」行（`ThemeCb` + `?`）；选择变化即时预览主题；保存时写入草稿；取消/关闭时恢复已保存主题；重置默认预览跟随系统。
  - 状态文字颜色改用 `ThemeManager.SetForeground`；本地 OCR 面板复用 v1.6.1 的下载/安装/卸载/验证/测试按钮与逻辑并精简显示（目录/状态/动态结果）。
- `src/OCRPlus/Windows/ResultWindow.xaml`、`TranslateWindow.xaml`、`OcrProgressWindow.xaml`：硬编码颜色改为 `DynamicResource` 主题键，保留全部控件名与事件；结果/翻译窗体按 mockup 统一圆角、按钮层级与深/浅配色；`OcrProgressWindow` 保留 `ButtonPanel`。
- `src/OCRPlus/Windows/HistoryWindow.xaml(.cs)`：改为 `DynamicResource` 主题配色 + 自定义无边框圆角 590×670 窗口（标题栏拖拽/关闭）；列表模板、搜索框、按钮、文字颜色跟随主题。
- `src/OCRPlus/Services/IconFactory.cs`：重写为方案 A 绘制逻辑（`DrawIconBitmap(int size)` 使用 GDI+ 绘制渐变圆角方块、高光、白色扫描框四角、三条白色圆角文字行、琥珀色圆点），托盘图标由 128px 图缩放 32px 生成 `HICON`。
- `README.md`：新增「界面外观与内置说明（v1.6.2）」章节、升级说明 v1.6.2、目录结构补充 ThemeManager/HelpContent/HelpWindow/Assets/IconFactory 注释、首屏功能列表补充主题与内置说明。
- 测试数量：370 → 373（新增 HelpWindowTests 1 项、ThemeAndIconTests 2 项）。

#### 2.1 行为说明

1. **设置页与帮助**：设置页不再内嵌更新日志；右上「? 使用说明」打开帮助窗口默认显示快速上手；各卡片「?」直接跳到对应章节（如外观 → 外观主题、本地 OCR 进度 → 本地离线 OCR）；数据与关于区的「查看更新日志」跳到帮助窗口更新日志（含 v1.6.2 条目）；帮助窗口完全离线。
2. **主题切换**：默认「跟随系统」读取 Windows 应用主题并在运行中每 3 秒检查切换；手动选浅色/深色会立即预览整个设置页与已打开的工作窗口；点击「取消」或右上「✕」关闭设置页会恢复原主题，点击「保存并应用」才写入配置；配置导出/导入包含 `Theme`，旧配置/旧导出缺失该字段默认跟随系统，非法值按跟随系统处理。
3. **窗口框架**：由于本机 Windows 10 19045 上 DWM 深色标题栏属性返回成功但标准标题栏未变色，设置/帮助/历史窗改为自定义无边框圆角标题栏（拖拽、关闭、投影），标题栏颜色随主题变化；结果/翻译/进度窗原本就是自绘无边框窗，仅替换主题资源。
4. **历史窗尺寸**：历史窗外框由原来的 560×620 可调整大小改为固定 590×670 无边框圆角（自定义框架下未实现拖拽缩放）；搜索/复制/单条删除/清空逻辑与控件名保持不变。
5. **图标**：exe 资源图标与托盘图标都使用方案 A；窗口左上角标题栏仍为文字标题（不显示小图标）。
6. **离线与翻译流程**：v1.6.1 的本地组件下载/安装/卸载/验证/测试与翻译确认开关逻辑未改，仅所在设置页样式与文案精简；本次 UI 冒烟已重新覆盖安装/卸载/验证/测试/翻译确认关闭后直开翻译窗的完整流程。

### 3. 遇到的问题与处理（含过程问题）

1. **DWM 深色标题栏在 Win10 19045 不生效**：测试 `DwmSetWindowAttribute(20)` 返回 `0`（成功）但标准 WPF 标题栏仍为白色，属性 19 返回失败。处理：设置/帮助/历史窗改为自定义无边框圆角窗口框架（`WindowStyle=None AllowsTransparency=True` + 自绘标题栏/拖拽/关闭/投影），视觉核验深色标题栏正常；代价是这几个窗口需要自绘标题栏且历史窗不再支持调整大小（如不可接受可恢复标准标题栏并接受 Win10 深色标题栏不变或增加自定义缩放手柄）。
2. **帮助窗口左侧章节显示对象名而非标题（UI 冒烟发现）**：自定义 `ListBoxItem` 模板的 `ContentPresenter` 未显式绑定 `ContentTemplate`，导致 `DisplayMemberPath` 在模板下未生效，UIA 读到 `HelpSection { ... }` 全文。处理：HelpWindow 增加显式 `ItemTemplate`（TextBlock 绑定 Title）与 `ItemContainerStyle` 设置 `AutomationProperties.Name`；同时 App.xaml 的 ListBoxItem 模板 `ContentPresenter` 显式模板绑定 `Content/ContentTemplate/ContentStringFormat`，避免其它列表复用踩坑。
3. **ThemeAndIconTests 跨线程访问失败**：xUnit 顺序执行但每个 STA 测试新建独立线程，`Application.Current` 由先前线程创建；`ThemeManager.Apply` 内访问 `Application.Current.Windows` 抛出“调用线程无法访问此对象”。处理：`ApplyWindowChromeAll` 先检查 `app.Dispatcher.CheckAccess()` 再访问 `Windows`（应用内始终 UI 线程调用，不影响功能）。
4. **全量测试偶发剪贴板用例失败**：其中一次全量运行 `ClipboardServiceTests.GetImagePng_WhenClipboardHasOnlyText_ReturnsNull` 失败，单独运行与随后全量重跑均通过（373/373），判断为本机剪贴板被其他程序短暂占用导致的既有测试环境偶发失败；未修改该测试，如实记录。
5. **当前窗口高度适配**：设置页在 1080p/125% 下 790 逻辑高度可完整显示，但 768p 屏幕会超出；已按 `SystemParameters.WorkArea` 自动限制高度/宽度，最小 560×520，内容可滚动。

### 4. 验证

- 环境：Windows 10 专业版 10.0.19045 x64；i7-8550U 4C/8T；15.9 GiB；.NET SDK 8.0.424；无真实云端 Key。
- 构建：`dotnet build OCRPlus.sln -c Release` → **0 错误 / 2 个既有警告**（`ScreenshotOverlayWindow.xaml.cs` CS8602 ×2；无新增警告）。
- 自动化测试：`dotnet test OCRPlus.sln -c Release` → **通过 373 / 失败 0 / 跳过 0**（v1.6.1 的 370 → +3；环境变量门控的 60 样本真实模型回归本轮未重跑，UI 冒烟已实际加载本地组件完成识别与测试）。
- 隔离发布：`D:\Mine\Code\Zcode\OCR_run_v162\OCRPlus.exe`（单文件自包含，**79,356,632 字节**，SHA-256 `de6002e96b66313222c9e6f387d25084515316a5ee20bfc8af717bff8b80379f`）；目录含 `offline-ocr\` 组件与同版 `OCRPlus-offline-ocr-1.0.0.zip`（27,440,471 字节，SHA-256 未变 `186adc7d…00d41525`）。
- UI 冒烟（隔离 v1.6.2，本地 HTTP 模拟组件下载 + 真实本地模型加载）：**47 PASS / 0 FAIL**——
  - 设置窗口版本 v1.6.2；存在「外观」主题下拉且默认跟随系统、选项含跟随系统/浅色/深色；选择深色可预览；
  - 点击「? 使用说明」打开帮助窗口，默认快速上手、12 个章节含本地离线 OCR/外观主题/更新日志、切到更新日志含 v1.6.2、可关闭；设置页已移除旧内嵌更新日志文本；
  - 本地 OCR 面板：初始未安装、下载安装成功、状态 v1.0.0、按钮变化、验证组件通过、测试本地组件通过（识别返回 14 字）、运行中卸载确认与删除文件夹、再次下载安装成功、翻译确认默认开启并取消勾选、保存后解密配置 `local.ppocrv6` + `ConfirmLocalOcrTranslation=false` + `Theme=Dark`；
  - 剪贴板中文样本本地 OCR 成功；结果窗点击「翻译」不再弹确认框并直接打开翻译窗；流程后进程存活、无 `crash.log`。
- 无组件基础版冒烟（仅复制 exe + 配置，无 `offline-ocr\`）：**5 PASS / 0 FAIL**（正常启动、不弹首导、缺少组件返回本地错误、进程存活、无 crash.log）。
- 单实例检查：**7 PASS / 0 FAIL**（已有配置常驻、不弹首导、第二实例被拦截并提示当前版本 v1.6.2、关闭提示后第二实例退出、第一实例存活、无 crash.log）。
- 实机截图核验（物理坐标截屏，DPI 125%）：设置页浅色/深色（含「常规 → 外观」深色实拍）、帮助窗口深色/浅色、结果窗深色、翻译窗深色均正常渲染；方案 A 图标在 exe 与托盘已应用（图标候选对比图保存在临时目录）。
- 说明：`publish/` 未触碰（仍 v1.2.9）；根目录 `OCRPlus-settings.json` 未读取/修改；测试用 HTTP 服务仅本机回环临时使用；测试后已移除隔离目录测试配置。

### 5. 未验证项与遗留（明确标记，未虚报通过）

1. **跟随系统在运行中实际随 Windows 切换**：`ThemeManager` 读取注册表 + 3 秒定时器逻辑已实现，单测验证了 Apply 的浅/深调色板与资源键，UI 冒烟验证了下拉切换预览、保存持久化；未在运行中实际修改 Windows 系统浅/深设置观察自动跟随。
2. **历史窗/进度窗的深色实拍**：历史窗与进度窗已改用同一套 `DynamicResource` 主题键，且既有单元测试构造窗口通过；本轮实机截图覆盖了设置、帮助、结果、翻译窗，未单独截取深色历史窗与深色进度窗的画面。
3. **自定义标题栏拖拽**：设置/帮助/历史窗标题栏的拖拽 `DragMove()` 与关闭按钮已接线，UI 冒烟验证了关闭按钮；自动化未模拟鼠标拖拽移动窗口，需人工拖动确认手感。
4. **小屏适配**：Width/Height 按 `SystemParameters.WorkArea` 收缩的逻辑已加入，但本机为 1080p/125%，未在 768p 小屏实机验证收缩后滚动与按钮可达性。
5. **历史窗尺寸行为变化**：历史窗从原 560×620 可调整大小变为固定 590×670 无边框；若用户需要可调整大小需后续加缩放手柄。
6. **真实 GitHub Release 下载**：仓库仍无 Release 资产，v1.6.2 沿用 v1.6.1 本地 HTTP 模拟验证下载/安装/校验/卸载；正式创建 Release 并上传 `OCRPlus-offline-ocr-1.0.0.zip` 后仍需真实地址点一次下载验收。
7. **真实云端 OCR/翻译成功路径**：无真实凭据；冒烟中翻译窗显示“尚未配置百度翻译 APP ID/密钥”的错误状态（深色渲染正常），未验证真实翻译成功返回。
8. **既有未验证项沿用**：物理断网验收、真实低内存、MSVC 许可正式复核、真实复杂截图质量、`%APPDATA%` 组件目录 UI 实测、取消下载 UI 实测等（见第七、八、九章）。

### 6. 回退步骤

1. **源码回退**：`git checkout 4cb7d2f -- .`（或 `git revert` 本次提交）恢复到 v1.6.1；同时删除新增文件 `src/OCRPlus/Services/ThemeManager.cs`、`src/OCRPlus/Services/HelpContent.cs`、`src/OCRPlus/Windows/HelpWindow.xaml(.cs)`、`src/OCRPlus/Assets/OCRPlus.ico`、`tests/OCRPlus.Tests/HelpWindowTests.cs`、`tests/OCRPlus.Tests/ThemeAndIconTests.cs`；`OCRPlus.csproj` 恢复版本 1.6.1 并移除 `ApplicationIcon`；`App.xaml`、设置/结果/翻译/历史/进度窗 XAML 与 IconFactory 回退到 v1.6.1；`README.md` 移除 v1.6.2 章节。
2. **发布包/组件回退**：`publish/` 未改动（仍 v1.2.9）；隔离目录 `D:\Mine\Code\Zcode\OCR_run_v162`、`OCR_run_v162_nocomp` 可在确认后删除；离线组件格式未变（仍 1.0.0，可与 v1.6.0/v1.6.1 exe 互用）。
3. **配置与密钥**：未读取/修改用户 `publish\config.json` 或根目录 `OCRPlus-settings.json`。配置仍为 `ConfigVersion = 2`，仅新增可选 `Theme`（默认 `System`，非法值规范化）；回退到 v1.6.1 及更早版本时旧版本忽略未知 `Theme` 字段并恢复浅色界面；旧导出 JSON 缺少 `Theme` 时 v1.6.2 导入默认跟随系统。设置页旧版内嵌更新日志/长说明在回退后恢复显示，无数据丢失。

### 7. v1.6.2 用户审核反馈整改（2026-12-19 晚）

用户查看实机截图后提出 5 点问题并审核通过整改方向（要求先出示意图审核、改完统一按钮右对齐等高）：
① 深色模式右侧滚动条需统一主题化；② 问号太多，只保留右上角「? 使用说明」；③ 底部「取消」按钮被拉得过长；④「常规」各项括号里的长说明精简或删除，说明放使用帮助；⑤ 深浅主题下主按钮过亮/部分浅色字体反光，要求整体色号与字体协调。用户补充要求底部三个按钮等高且全部右对齐。

处理与变更：

- **示意图**：生成 `ocrplus_v162_fix_mockup.png`（临时目录）供用户审核；用户确认方向并追加“底部三按钮等高且全部右对齐”。
- **滚动条主题化**：`App.xaml` 新增全局 `ScrollBar` 隐式样式（`ScrollTrackButton`、`ScrollThumbStyle`、竖向/横向模板；宽/高 10px、滑块圆角、轨道透明无箭头），滑块色新增主题键 `ScrollThumb` / `ScrollThumbHover`（浅色 `#B8C4D4/#9EACBF`，深色 `#3A4E6E/#4C6489`）；设置/帮助/历史/进度/结果/翻译及下拉列表滚动区域统一生效。
- **只保留右上角帮助入口**：移除 `SettingsWindow` 所有 `HelpDotButton`（OCR 卡片、场景与备用、翻译、翻译确认、热键、常规、外观、历史、数据与关于）以及本地 OCR 面板「说明」文字链接；删除 `App.xaml` 中不再使用的 `HelpDotButton` 样式；右上角 `HelpBtn`「? 使用说明」保留，产品卡「详情 ›」「计费说明」「产品文档」与「查看更新日志」保留。
- **底部按钮整改**：`SettingsWindow` 底部由 `DockPanel`（末子元素被拉伸）改为右对齐 `StackPanel`；「恢复默认」「取消」「保存并应用」全部右对齐、等高 32px、紧凑宽度（MinWidth 88/76/108 + 8px 间距）。
- **文案精简**：常规复选框改为「识别后自动复制到剪贴板」「显示识别进度提示」「保存 OCR 历史记录」「开机自启动」；移除翻译标题后的「服务商与本地 OCR 翻译确认」、热键标题后的「点击输入框后按组合键，留空 = 禁用」、数据与关于区的导出/备份提示句；动态状态/风险提示保留。
- **整体调色（`ThemeManager.cs` + `App.xaml` 默认资源）**：
  - 新增 `PrimaryBg` / `PrimaryHover` / `PrimaryText` 主题键；`PrimaryButton` 使用主按钮色而非亮 Accent，白字对比更稳；CheckBox 勾选态使用主按钮色与主题勾选色。
  - 浅色：`AppBg #F5F7FB`、`PanelBg2 #F8FAFC`、`HeaderBg #FAFBFD`、`Border #D8E1EC`、`BorderSoft #E8EEF5`、`TextPrimary #172033`、`TextSecondary #465266`、`TextMuted #5F6E82`（原 `#8B97A9` 过浅）、`Accent #245FD1`、`AccentHover #1D4FB5`、`PrimaryBg #245FD1`、`PrimaryHover #1D4FB5`、`ButtonBg #EEF2F8`、`ButtonHover #E2E9F3`、`ButtonBorder #D3DDE9`、`InputBorder #CFD9E6`、`ChipText #295BA8`、`Success #0A7D63`、`Danger #C53030`、`Warning #9A5B00`、`ScrollThumb #B8C4D4`。
  - 深色：`TextPrimary #DCE5F2`（非纯白）、`TextSecondary #A9B7CC`、`TextMuted #8291A8`、`Accent #6FA6FF`（链接/焦点）、`AccentHover #8AB8FF`、`PrimaryBg #3B6CCB`（原亮蓝降低饱和与亮度）、`PrimaryHover #4A7DDC`、`PrimaryText #F5F8FF`、`PanelBg2 #1A263B`、`HeaderBg #121D30`、`ButtonBg #223149`、`ButtonHover #2C3F5C`、`ButtonBorder #354968`、`InputBg #101B2E`、`InputBorder #344966`、`ChipBg #20365A`、`ChipText #A9C8F4`、`Success #3CCB9F`、`Danger #F28B82`、`Warning #E9B85C`、`SelectionBg #20365C`、`ScrollThumb #3A4E6E`。
- **其余窗口接入主题**：`FirstRunWindow`、`PasswordDialog`、`ConfigRecoveryWindow` 改用 `DynamicResource` 主题色（背景、正文、次要文字、错误色、按钮去掉硬编码 `#EEE`），`ConfigRecoveryWindow` 代码创建的文字/按钮改用 `ThemeManager.SetForeground` 与主题按钮样式；三个窗口 `Loaded` 调用 `ThemeManager.ApplyWindowChrome`。
- **测试**：新增 `tests/OCRPlus.Tests/SettingsLayoutTests.cs`（STA 窗口回归：仅 HelpBtn 含问号、常规标签精确内容、底部三按钮等高 32px/紧凑宽度/间距 8px/顶边对齐/全部靠右、滚动条宽度 10px；支持 `OCRPLUS_CAPTURE_SETTINGS_DIR` 时用 `RenderTargetBitmap` 导出浅/深窗口渲染图）；`ThemeAndIconTests` 更新浅色背景/弱提示/主按钮颜色断言并增加新主题键存在性检查。

验证：

- 构建：`dotnet build OCRPlus.sln -c Release` → **0 错误 / 3 个既有警告**（`ScreenshotOverlayWindow.xaml.cs` CS8602 ×2 + `ClipboardServiceTests.cs` xUnit1031 ×1；本次未新增警告）。
- 自动化测试：`dotnet test OCRPlus.sln -c Release` → **374 通过 / 0 失败 / 0 跳过**（原 373 + `SettingsLayoutTests` 1 项）。
- 渲染与实机截图核验：离屏渲染图 `settings_light.png` / `settings_dark.png` 与实机截图 `v162fix_final_settings_light.png`、`v162fix_final_settings_dark_general.png`、`v162fix_final_help_dark.png`、`v162fix_final_help_light.png`、`v162fix_final_translate_dark.png`、`v162_actual_result_dark.png` 均确认：无卡片问号、只有右上角帮助入口、深色滚动条无白底竖条、底部三按钮等高且全部右对齐、常规无括号、主按钮柔和且浅色字体清晰。
- UI 冒烟（`D:\Mine\Code\Zcode\OCR_run_v162_fix`，本地 HTTP 模拟组件下载 + 真实本地模型）：**47 PASS / 0 FAIL**（与第九章相同的主题/帮助/本地 OCR 安装-验证-测试-运行中卸载-重装/翻译确认关闭/剪贴板本地 OCR/翻译直开窗全流程）。
- 无组件基础版冒烟：**5 PASS / 0 FAIL**；单实例：**7 PASS / 0 FAIL**；均无 `crash.log`。
- 隔离构建：`D:\Mine\Code\Zcode\OCR_run_v162_fix\OCRPlus.exe`，**79,356,512 字节**，SHA-256 `12b64fff34c7bfcb0a0d2b47e77733ee218e6eed270e8d0b212b7861f35fae04`；目录含 `offline-ocr\` 组件与同版 `OCRPlus-offline-ocr-1.0.0.zip`（27,440,471 字节，SHA 未变）。
- **过程问题（如实记录）**：首次覆盖发布到 `OCR_run_v162` 失败，原因是用户当时仍运行旧测试实例 `OCR_run_v162\OCRPlus.exe`（`GenerateBundle` 文件被占用）；该命令后续清理语句误删了旧目录 `config.json`（旧目录仅保留 `ocr_history.dat` 与旧 exe）。未终止用户进程，改为在全新目录 `OCR_run_v162_fix` 构建与验证；已向用户说明旧目录配置被误删、可在新目录重新填写/测试。后续发布/测试均避免操作旧目录文件。

未验证项沿用第 5 节（系统主题运行中自动跟随实拍、历史/进度深色实拍、标题栏拖拽自动化、768p 小屏、真实 GitHub Release 下载、真实云端翻译成功、历史窗缩放等）；另外自定义滚动条滑块拖拽拖动未自动化（滚轮滚动已实机验证）。

回退：本次整改提交位于 `v1.6.2` 最终提交；回退到整改前版本可 `git checkout 488d04a -- .` 并删除 `tests/OCRPlus.Tests/SettingsLayoutTests.cs`；其余回退注意同第 6 节。`publish/` 仍未动（v1.2.9）。

### 8. v1.6.2 正式发布与清理（2026-12-19 晚）

用户确认“好准备发布。处理完之后收拾一下项目的过程缓存文件，清理一下。”后执行正式发布：

- **正式发布包**：运行 `scripts\publish.bat` 更新 `publish\`；`publish\OCRPlus.exe` **79,356,513 字节**，SHA-256 `7599bfd254bc4fa246075c9de23294c837558cc4bee3349e9c614c3c50307b5a`；文件版本 1.6.2.0，ProductVersion `1.6.2+853047a530892968dc2431186101716d049faf42`。`publish\config.json`（806 字节，mtime 未变）与 `publish\config.json.bak`（774 字节，mtime 未变）未被读取或修改；清理发布目录时移除了 dotnet publish 产生的 `onnxruntime.lib` / `onnxruntime_providers_shared.lib` 两个非必需导入库及旧 `crash.log`，保留 `OCRPlus.pdb`。
- **发布前复核**：将 `publish\OCRPlus.exe` 复制到全新临时目录（无配置、无组件）执行完整 UI 冒烟：**47 PASS / 0 FAIL**（首启引导、设置 v1.6.2、主题、帮助窗口、本地组件本地 HTTP 模拟下载/安装/验证/测试/运行中卸载/重装、翻译确认关闭、剪贴板本地 OCR、翻译直开窗；无 crash.log），确认正式发布 exe 可直接工作。
- **GitHub Release**：创建公开 Release `OCR+ v1.6.2`（tag `v1.6.2` → commit `853047a`）：https://github.com/ZLlier/OCR-Plus/releases/tag/v1.6.2
  - 资产 `OCRPlus.exe`：79,356,513 字节，GitHub API digest `sha256:7599bfd254bc4fa246075c9de23294c837558cc4bee3349e9c614c3c50307b5a`（与本地发布 exe 一致）
  - 资产 `OCRPlus-offline-ocr-1.0.0.zip`：27,440,471 字节，SHA-256 `186adc7d9a39301c001d2f3c67fa8798154d2dd1bc9a8aac68fdecde00d41525`（与本地一致；文件名固定，供设置页下载）
  - `releases/latest` API 返回 v1.6.2，两个资产 state=uploaded、大小与摘要均正确。
- **网络验证限制（如实记录）**：本机 `api.github.com` 可访问（Release 创建/上传/查询成功），但直接访问 `github.com` 的 Release 下载地址（`/releases/latest/download/...`）多次出现连接超时/重置，未能从本机实际下载浏览器端资产；GitHub 存储端完整性以 API 返回的 sha256 digest 校验为准。设置页内置下载使用同一 `github.com` 最新版地址，若用户所在网络无法直连 GitHub，下载按钮可能超时失败；可用浏览器/代理访问 Release 手动下载 zip，或用 `OCRPLUS_OFFLINE_COMPONENT_URL` 指向镜像/内网地址；后续可考虑增加镜像/重试小迭代。
- **过程缓存清理**：删除仓库外旧隔离构建/测试目录 `OCR_run_v130_c1`、`OCR_run_v131`、`OCR_run_v140`、`OCR_run_v140_fix`、`OCR_run_v141`、`OCR_run_v150`、`OCR_run_v160`、`OCR_run_v160_nocomp`、`OCR_run_v161`、`OCR_run_v161_nocomp`、`OCR_run_v162`、`OCR_run_v162_fix`、`OCR_run_v162_fix_nocomp`、`OCR_run_v162_nocomp`、`OCR_publish_check`，以及原型评测缓存 `OCR_f5a_eval`（657MB，`.venv`/probe/built；最终评测脚本副本与结果已在 `docs/offline-ocr-samples/evaluate.py`、`docs/offline-ocr-evaluation.md`、`docs/offline-ocr-results.json` 保留）；删除仓库内 `src/OCRPlus/bin|obj`、`tests/OCRPlus.Tests/bin|obj` 构建缓存；删除临时目录中本轮及前几轮的 `ocrplus*`、`v162*`、`f5b*`、`v1xx` 冒烟脚本/截图/日志/本地 HTTP 临时目录及 `%TEMP%\OCRPlus` 运行库缓存。保留：`publish\config.json`、`publish\config.json.bak`、根目录 `OCRPlus-settings.json`（用户文件，未读取/未修改）、`OCR_baseline_v1.2.9` 基线备份（275KB）。`git status` 工作区干净（仅忽略的 publish/ 与用户导出文件）。
- **未验证沿用**：真实浏览器端 GitHub 下载（网络限制见上）、运行中系统主题自动跟随实拍、历史/进度深色实拍、标题栏/滚动条拖拽自动化、768p 小屏、真实云端翻译成功等。

## 十一、v1.6.3（热键提示同步、热键录制与冲突修复）

- 执行日期：2026-12-19
- 执行基线：v1.6.2 正式发布版（commit `853047a`，tag `v1.6.2`，publish 已为 v1.6.2，Release 已创建）
- 用户反馈：① 托盘右键菜单里的热键提示与设置页实际热键不一致（设置页为 Alt+S / Ctrl+Shift+S 等，托盘仍显示 F4 / Shift+F4，且剪贴板/划词无提示），要求要么不显示要么显示正确；② 全局热键冲突没有做好；③ 热键输入不顺或与按键不符。
- 结论：已完成修复并构建隔离测试版 `D:\Mine\Code\Zcode\OCR_run_v163\OCRPlus.exe`；**按发布约定尚未覆盖 `publish/`、未创建 v1.6.3 GitHub Release**，待用户测试确认后再发布。

### 1. 问题定位

1. **托盘提示写死默认值**：`TrayService` 构造菜单时把「截图识别（F4）」「截图翻译（Shift+F4）」「重新识别上次区域（Ctrl+Alt+R）」写死在文字里，后两项无提示，完全不读取配置/生效热键。
2. **录制显示与按键不符**：`HotkeyBox_PreviewKeyDown` 直接用 WPF `Key.ToString()`：数字键变成 `D1` 等而不是 `1`；未处理 `Key.ImeProcessed` / `Key.DeadCharProcessed`，中文输入法激活时可能录到 `ImeProcessed` 或错键；Alt 组合依赖 `Keyboard.Modifiers`，未显式按 `Key.System` 补 Alt；Backspace/Delete 会被当成热键而不是清空；没有即时重复提示。
3. **设置页打开时旧全局热键拦截录制（输入不顺/冲突体验差）**：设置页打开期间本程序旧热键（如默认 `F4`、`Ctrl+Alt+R` 或当前生效的组合）仍处于 `RegisterHotKey` 注册状态，用户尝试重新录制旧组合时按键被系统先送给本程序触发旧动作/遮罩，而不是进入输入框；保存失败恢复旧热键后也会继续拦截。
4. **系统占用提示不明确**：`HotkeySet` 注册失败的提示只含组合键、不含动作名；校验逻辑本身（重复/系统占用/失败回滚）已有测试覆盖。

### 2. 变更清单

- `src/OCRPlus/Services/HotkeyManager.cs`：
  - 新增 `FormatCombo(ModifierKeys, Key)` / `FormatCombo(string?)` / `FormatKey(Key)`：数字键 `D0–D9` 显示为 `0–9`，字母/F 键/小键盘/方向/翻页/Enter/Backspace/Esc/Space 等统一友好名称；已有热键文本可规范化显示（如 `ctrl+alt+r`→`Ctrl+Alt+R`、`Ctrl+D1`→`Ctrl+1`、`Ctrl+Return`→`Ctrl+Enter`）。
  - `TryParse` 增加别名（Backspace/Enter/Return/Esc/Escape/Space/Tab/Delete/Insert/Home/End/PageUp/PageDown/方向键）与纯数字无效判断；保持原有配置兼容。
  - `HotkeySet` 新增 `Suspend()`（临时注销全部热键但保留绑定列表）、`GetActiveCombo(name)`（读取当前真正生效的组合，未注册/留空返回 null）；`TryReplace`/`ApplyInitial` 的系统冲突错误消息改为包含动作名、组合键与“可能被其他程序占用，请更换组合键”。
- `src/OCRPlus/Services/TrayService.cs`：菜单前 5 项热键提示动态更新：构造与每次 `ContextMenuStrip.Opening` 时通过 `Func<string,string?>` 读取生效热键，用 `FormatCombo` 规范化显示；留空禁用/启动冲突未注册时只显示动作名、不显示括号。新增 `FormatMenuText(title, combo)` 供测试。
- `src/OCRPlus/AppController.cs`：
  - `TrayService` 传入 `activeHotkey: name => _hotkeySet?.GetActiveCombo(name)`。
  - 新增 `SuspendHotkeysForSettings()` / `ResumeHotkeysAfterSettings()`；`OpenSettings()` 打开设置页前暂停热键，设置页 `Closed` 后按当前已生效 `Config` 恢复注册。
- `src/OCRPlus/Windows/SettingsWindow.xaml`：5 个热键输入框增加 `InputMethod.IsInputMethodEnabled="False"`（禁用输入法拦截）；补充短 tooltip「Esc/Backspace 清空」；热键卡片底部新增默认隐藏的 `HotkeyStatusText`（仅冲突/非法时显示红字）。
- `src/OCRPlus/Windows/SettingsWindow.xaml.cs`：
  - 录制逻辑重写：兼容 `Key.System`（Alt 组合并显式补 Alt）、`Key.ImeProcessed`、`Key.DeadCharProcessed`；忽略单独修饰键与重复按键；`Esc/Backspace/Delete` 清空；使用 `HotkeyManager.FormatCombo` 生成规范文本；每次修改后 `UpdateHotkeyValidation()` 即时显示重复/非法提示。
  - `Save_Click` 在保存门禁前先做热键校验并显示错误；保存失败弹窗后重新 `SuspendHotkeysForSettings()`，避免恢复的旧热键再次拦截；`ImportConfig_Click` 导入成功/失败后也重新暂停热键。
  - `ApplyConfigToUi` 末尾刷新热键校验提示。
- `src/OCRPlus/Services/HelpContent.cs`：更新日志新增 v1.6.3；热键章节补充设置页暂停热键、数字键显示、IME/Alt、Backspace/Delete 清空、即时重复提示说明。
- `src/OCRPlus/OCRPlus.csproj`：`Version` 1.6.2 → 1.6.3。
- `tests/OCRPlus.Tests/HotkeyTests.cs` 新增 5 项：数字键/别名/规范化格式；`GetActiveCombo` 仅返回已注册项；`Ctrl+D1` 与 `Ctrl+1` 判重；托盘菜单文字显示/留空不显示；系统冲突错误包含动作名与组合键。`HelpWindowTests` 增加 v1.6.3 更新日志断言。
- `README.md`：新增「热键修复（v1.6.3）」章节与升级说明 v1.6.3。

### 3. 验证

- 构建：`dotnet build OCRPlus.sln -c Release` → **0 错误 / 3 个既有警告**（`ScreenshotOverlayWindow.xaml.cs` CS8602 ×2 + `ClipboardServiceTests.cs` xUnit1031 ×1）。
- 自动化测试：`dotnet test OCRPlus.sln -c Release` → **379 通过 / 0 失败 / 0 跳过**（v1.6.2 的 374 → +5）。
- 隔离构建：`D:\Mine\Code\Zcode\OCR_run_v163\OCRPlus.exe`（单文件自包含，约 79.36MB；目录无配置/无离线组件，仅 exe）。
- **v1.6.3 热键 UI 冒烟（真实 exe + 真实键盘事件 + 真实 RegisterHotKey 占用）：21 PASS / 0 FAIL**：
  - 首次启动欢迎窗、设置页版本 v1.6.3；
  - 录制 Alt+S 显示 `Alt+S`；录制 Shift+4 显示 `Shift+4`（不再出现 D4）；录制 Ctrl+Shift+S 显示 `Ctrl+Shift+S`；
  - 录制 Alt+S 到剪贴板项与截图识别重复 → 热键区下方即时红字提示「热键重复：截图识别 与 剪贴板图片识别 都使用 Alt+S」；Backspace 清空输入并消除提示；
  - 录制 Ctrl+Shift+Alt+F10 后由外部窗口真实注册占用该组合 → 点击保存弹出警告「热键注册失败（重新识别上次区域：Ctrl+Shift+Alt+F10），可能被其他程序占用，请更换组合键」；设置窗保持打开；解密配置确认热键仍为默认，未写入失败草稿；
  - 关闭警告后重新录制 Ctrl+Alt+R（旧热键在设置页打开期间已暂停，不再被拦截）成功；保存后设置关闭；配置持久化 `ScreenshotOcr=Alt+S`、`ScreenshotTranslate=Shift+4`、`RepeatLastRegion=Ctrl+Alt+R`、`ClipboardOcr=Ctrl+Shift+S`、`TranslateSelection=Ctrl+Shift+D`；
  - 保存关闭后恢复全局热键：真实按 Alt+S 打开「OCR+ 截图选区」遮罩、Esc 关闭；真实按 Shift+4 再次打开遮罩；流程后进程存活、无 crash.log。

### 4. 未验证项与遗留

1. **托盘菜单实际右键弹出画面**：菜单文字生成逻辑、规范化函数与生效热键查询均有单元测试；未自动化真实右键托盘图标截图（NotifyIcon 菜单弹出依赖系统托盘/UIA），需用户实际点一次托盘右键确认（应显示 截图识别（Alt+S）、截图翻译（Shift+4）、重新识别上次区域（Ctrl+Alt+R）、剪贴板图片识别（Ctrl+Shift+S）、划词翻译（Ctrl+Shift+D））。
2. **中文输入法激活状态下录制**：已在 XAML 禁用热键框输入法并在代码处理 `ImeProcessed/DeadCharProcessed`，但冒烟环境未专门切换到中文输入法候选状态实测。
3. **设置页打开期间暂停全局热键**：这是有意的行为约定（避免旧热键拦截录制）；设置页开着时全局热键不触发，保存/取消/关闭后按当前配置恢复。若用户希望设置页打开时其他热键仍生效，可后续改为仅录制框聚焦时暂停。
4. **既有未验证项沿用**：真实云端翻译/OCR 成功链路、物理断网、历史/进度深色实拍、标题栏/滚动条拖拽自动化、768p 小屏、GitHub 直连下载等（见第十、九章）。

### 5. 发布与回退

- 尚未执行正式发布：`publish/` 仍为 v1.6.2，`v1.6.3` 尚未创建 GitHub Release/publish 更新；待用户测试 `OCR_run_v163\OCRPlus.exe` 确认后，再按流程发布 v1.6.3（更新 publish、创建 Release、上传 `OCRPlus.exe` 与 `OCRPlus-offline-ocr-1.0.0.zip` 资产）。
- 源码回退：删除 v1.6.3 提交即可回到 v1.6.2 代码；配置格式未新增字段，旧配置无缝兼容，无数据迁移/回退清理。

### 6. 发布完成（用户回复“通过”后）

- 用户测试确认 v1.6.3 后执行 `scripts\publish.bat`：`publish\OCRPlus.exe` 更新为 **79,359,609 字节**，SHA-256 `ed7673150af5a3cb3e1f5b7f057d0c485ad51164a8d5cd0224800eda3e2983a9`，FileVersion 1.6.3.0，ProductVersion `1.6.3+ff17f89…`（与隔离测试目录 `OCR_run_v163` 同一 SHA-256）；发布前后 `publish\config.json`（1270 B，mtime 1797685661）与 `publish\config.json.bak`（774 B，mtime 1786719468）大小与 mtime 均未变化，未读取/未修改；清理 publish 中 dotnet publish 产生的 import lib 与 crash.log，保留 pdb。
- GitHub Release v1.6.3 已创建并发布：https://github.com/ZLlier/OCR-Plus/releases/tag/v1.6.3 （tag `v1.6.3` → commit `ff17f89`），先建草稿上传两个资产后再发布，避免 latest 短暂缺少离线组件。
  - `OCRPlus.exe`：79,359,609 B，API digest `sha256:ed7673150af5a3cb3e1f5b7f057d0c485ad51164a8d5cd0224800eda3e2983a9`，state=uploaded。
  - `OCRPlus-offline-ocr-1.0.0.zip`：27,440,471 B，SHA-256 `186adc7d9a39301c001d2f3c67fa8798154d2dd1bc9a8aac68fdecde00d41525`，state=uploaded（组件此前清理时删除，本次通过 GitHub Release API 从 v1.6.2 资产分区段重新下载 27,440,471 B 并校验 SHA 一致后重新上传，确保 latest 资产完整）。
  - GitHub API 确认 `releases/latest` 返回 v1.6.3 且两个资产摘要与本地一致。本机 `github.com` 直连仍受限，未能从浏览器端实测下载（与第十章相同）。
- 清理：删除临时下载的分段文件、release body/JSON、下载脚本与构建缓存；`OCR_run_v163` 因用户测试实例仍在运行暂不删除（退出后可手动删除或下次清理）。`publish\config.json(.bak)`、根目录 `OCRPlus-settings.json`、`OCR_baseline_v1.2.9` 保留。
