# OCR+ v1.3.0（S1～S4）执行报告

> **注：后续 C1（单份配置与 JSON 导入导出）与 R1（接口配置模型）补修已由 `OCRPlus-v1.3.0-补修执行报告.md` 记录；本报告中关于自动备份轮换、旧 .ocrp 导出及旧配置行为的部分已被 C1 取代。**

> 基线版本：v1.2.9 ｜ 本轮范围：仅 v1.3.0 的 S1～S4 ｜ 执行日期：2026-12-18
> 执行环境：Windows 10.0.19045 x64、单显示器 1920×1080（系统缩放 125%）、.NET SDK 8.0.424（用户目录安装）、无真实 API Key

---

## 1. 工作包

| 交付项 | 填写内容 |
| --- | --- |
| 工作包 | **S1 日志与配置恢复**：完成。日志脱敏/默认关闭、旧日志升级说明、配置临时文件校验+原子替换、仅有效主配置轮换备份、首次保存/备份恢复分别处理、旧配置缺字段兼容，均已实现并验证。<br>**S2 百度鉴权复用**：完成。按凭据复用鉴权状态（跨实例共享）、凭据更换/导入配置失效、并发首次刷新单飞、合并重复请求/解析逻辑、令牌失效最多刷新并重试一次、其它错误直返、模拟 HTTP 计数验证（10 次识别 1 次鉴权、并发冷启动 1 次鉴权、过期/换密钥/刷新失败/连续失效）。<br>**S3 OCR 请求顺序与剪贴板**：完成。新增 `OcrService`（请求序号/取消/超时/耗时/结果分类）、截图与剪贴板识别共用调度、仅最新有效任务应用结果/报错/自动复制、服务商忽略取消时拦截迟到结果、请求开始记录剪贴板序号、自动复制前序号变化或写入失败时保留新内容并在结果窗展示文本供手动复制；模拟 Provider 与剪贴板占用验证通过。<br>**S4 划词、翻译和热键**：完成。划词改为可取消异步等待（剪贴板委托保持在调用方 STA/UI 上下文）、超时/空文本/取消不发送翻译、每次翻译开始清空旧译文与换向缓存并在等待时禁用复制与换向、错误提示不可复制、两家语言代码映射（百度 jp/kor/auto 仅来源；腾讯 ja/ko/auto 仅来源）、来源无法确认时禁用换向并说明原因、移除"译文与原文相同就猜来源重试"、保存热键前校验内部重复与系统冲突且失败恢复旧注册与旧配置、留空禁用保持。<br>**未完成/未纳入本轮**：F1～F5b 与 v1.4.0 的可见进度提示、结果窗布局与快捷键（按"不提前开发后续版本功能"未实施；S3 仅提供状态与取消接口）。S1～S4 的验收勾选项全部完成（真机 UI 人工项见"遗留"）。 |
| 变更 | **新增文件**：`src/OCRPlus/Services/OcrService.cs`（请求序号/取消/超时/耗时/结果分类与脱敏日志）、`src/OCRPlus/Services/TranslationService.cs`（翻译请求取消/代际校验/耗时统计 + 可取消异步划词捕获）、`src/OCRPlus/Providers/ProviderException.cs`（携带服务商错误码）；`tests/OCRPlus.Tests/`（xUnit 测试工程，已加入 `OCRPlus.sln`）；`OCRPlus-v1.3.0-执行报告.md`（本文件）。<br>**修改文件**：`AppController.cs`（接入 OcrService/TranslationService/HotkeySet；异步划词；自动复制序号保护；设置/导入统一应用与失败回滚；Toast/日志改为元数据）、`OCRPlus.csproj`（版本 1.3.0 + InternalsVisibleTo）、`Services/DiagLog.cs`（默认关闭；仅 op/durationMs/length/provider/errorCode；新文件 `%TEMP%\ocrplus_diag.log`）、`Services/ConfigService.cs`（同目录临时文件+回读校验+原子替换；仅有效主配置轮换备份；恢复失败保护备份；支持目录参数便于测试）、`Services/ClipboardService.cs`（序号读取、`TrySetText` 返回成功、`TrySetTextIfUnchanged` 返回 Written/Changed/Failed、内部后端抽象便于模拟占用）、`Services/HotkeyManager.cs`（`Validate` + `HotkeySet` 原子替换/回滚/宽松初始化）、`Services/AppConfig.cs`（`Clone()`）、`Providers/BaiduOcrProvider.cs`（凭据键控鉴权缓存+单飞刷新+最多一次失效重试+合并请求解析+可注入 HttpClient + 错误码异常）、`Providers/ProviderFactory.cs`（按服务商+凭据复用实例、`ResetCache`；LanguageHelper 增加 `DetectSource`、`DetectTarget` 改用来源判定）、`Providers/BaiduTranslateProvider.cs` / `Providers/TencentTranslateProvider.cs`（源/目标分别映射语言代码；移除 no-op 猜测重试）、`Providers/TencentCloudClient.cs`（错误改抛 `ProviderException`）、`Windows/TranslateWindow.xaml(.cs)`（使用 TranslationService、清空旧译文/换向缓存、等待时禁用复制/换向、错误不可复制、来源未知禁用换向并说明、状态文案）、`Windows/ResultWindow.xaml.cs`（复制失败提示）、`Windows/SettingsWindow.xaml.cs`（草稿式保存 + TryApplySettings 失败提示 + 导入失败提示 + 恢复默认不改运行配置 + 关于页更新日志）、`README.md`（v1.3.0 交互/热键说明修正、升级说明与旧日志清理、测试命令、目录结构）。<br>**行为变化**：诊断日志默认关闭且脱敏；配置写入具备原子性与备份保护；OCR/翻译请求可取消、旧结果不覆盖新结果；自动复制不再覆盖用户期间复制的新剪贴板内容，写入失败时把文本展示在结果窗；划词不再阻塞 UI 线程，等待期间禁用复制/换向，错误不可复制；热键保存失败自动恢复旧配置与旧注册；腾讯日/韩代码修正为 ja/ko；移除同文重试的猜测逻辑。<br>**配置兼容性**：`AppConfig` 字段集与默认值未变，配置路径与 DPAPI 机制未变；旧版配置缺少字段可正常加载（测试覆盖）；配置导出/导入格式未变；凭据变更/导入配置会使旧服务商实例与百度鉴权缓存失效。 |
| 验证 | **命令与结果**：<br>· `dotnet --list-sdks`（系统 PATH 的 dotnet）：无 SDK 输出（既有环境限制）。<br>· `C:\Users\Administrator\AppData\Local\Microsoft\dotnet\dotnet.exe --list-sdks`：`8.0.424 [C:\Users\Administrator\AppData\Local\Microsoft\dotnet\sdk]`。<br>· `dotnet build OCRPlus.sln -c Release`：**0 错误，4 个警告**（与基线相同：`ConfigTransfer.cs` AesGcm 构造过时 ×2、`ScreenshotOverlayWindow.xaml.cs` 可空解引用 ×2，均为既有警告）。<br>· `dotnet test OCRPlus.sln -c Release`：**通过 90 / 失败 0 / 跳过 0 / 总计 90**（约 3 秒，xUnit；禁用并行保证剪贴板/热键/静态状态测试稳定）。<br>**测试分布**：S1 配置 9 + 日志 4；S2 百度 9；S3 OCR 服务 10 + 剪贴板 7；S4 翻译/划词 11 + 语言与映射 31 + 热键 9。测试全部使用模拟 HTTP Handler / 模拟 Provider / 临时目录 / 测试剪贴板后端，不读取真实 Key、不覆盖用户配置、不访问云端。<br>**隔离目录可执行回归**（`D:\Mine\Code\Zcode\OCR_run_v130\OCRPlus.exe`，独立发布，未触碰 `publish\`）：<br>· 首次启动：显示"欢迎使用 OCR+"引导窗，生成 694 字节 `config.json`（DPAPI 可解，`FirstRunDone=True`），进程存活，无 `crash.log`。<br>· 二次启动：仅托盘存活、无可见窗口，无 `crash.log`。<br>· F4 → 1536×864 遮罩窗口出现；Esc → 遮罩关闭；进程存活。<br>· 剪贴板放图后触发 `Ctrl+Shift+F4`（无 Key）：结果窗 460×174 正常出现（识别失败信息走结果窗消息模式），进程存活、无 `crash.log`。<br>· 无选区触发 `Ctrl+Shift+D`：不打开翻译窗，进程存活。<br>· 单实例：第二个进程显示"OCR+ 已在运行"对话框（454×194），首实例不受影响。<br>· UI Automation：Notepad 选中英文触发划词 → 翻译窗 400×190 出现，错误信息显示在译文区，`CopyBtn` 与 `SwapBtn` 均 `IsEnabled=False`，进程存活、无 `crash.log`。<br>**语言代码依据（S4）**：百度翻译开放平台通用文本翻译文档（fanyi-api.baidu.com/doc/21）：zh/en/**jp**/**kor**，`auto` 仅用于来源；腾讯云机器翻译 TextTranslate 文档与语言列表（cloud.tencent.com/document/product/551/15619、15620）：zh/en/**ja**/**ko**，`auto` 仅用于来源。代码中源/目标分别映射，并已用测试固定。<br>**真机环境**：Windows 10.0.19045 x64、单显示器 1920×1080 @125%、无真实 API Key（云端成功路径未用真实密钥验证）。 |
| 遗留 | **未验证项（明确标记，未虚报通过）**：<br>1. 真实百度/腾讯 Key 的云端 OCR 成功路径、自动复制成功静默路径、真实翻译成功路径（结果窗与翻译窗成功态按钮启用、换向前后语义）——因按约定不读取真实 Key 且测试环境无 Key，仅通过模拟 HTTP/Provider 验证逻辑与失败路径；需用户用真实 Key 真机复测。<br>2. "切换语言后立即换向"、"连续划词只展示最后一条"的 UI 级验证，以及纯数字/日文/韩文在真实翻译窗中的端到端表现（语言识别与映射已有单元测试；UI 交互需真机复测）。<br>3. 热键系统冲突后重启的完整 UI 路径：`HotkeySet` 回滚与 `ApplyInitial` 跳过冲突已自动化测试；设置页弹窗提示与重启恢复持久化配置需人工确认。<br>4. 多显示器/混合缩放（100%/150%/负坐标）下的选区与悬浮窗定位（S1～S4 未改动遮罩几何逻辑；本机单显示器）。<br>5. 设置页保存/取消/恢复默认与配置导入导出的手工 UI 流程（配置服务、导入导出逻辑沿用原有实现，其原子写入与恢复由单元测试覆盖）。<br>**阻塞原因**：无真实 API Key（不得读取真实密钥）；单显示器环境；本轮不启动真实 WPF 窗体的自动化边界（S3/S4 核心逻辑已用模拟 Provider 覆盖）。<br>**对下一包影响**：S2/S3/S4 接口已就绪——`IOcrProvider/ITranslateProvider` 未改签名；`OcrService.Start/IsCurrent/CancelCurrent`（结果区分 Success/Empty/Cancelled/Timeout/Error，含 ProviderName/DurationMs/ErrorCode）可供 F2/F3/F4 复用；`TranslationService.Start/CaptureSelectionAsync` 可供 F2 截图翻译复用；`ProviderException.ErrorCode` 可供错误日志；`DiagLog` 结构化元数据接口可供后续模块沿用。`ClipboardService` 内部后端可测试抽象已就位。未创建 F1/F3/F4/F5 模块。 |
| 回退 | **源码恢复**：开工前已将 v1.2.9 基线源码、脚本、解决方案与文档备份到 `D:\Mine\Code\Zcode\OCR_baseline_v1.2.9\`（不含 `publish` 密钥配置）。回退时将 `OCR_baseline_v1.2.9\src`、`scripts`、`OCRPlus.sln`、`README.md` 覆盖回 `D:\Mine\Code\Zcode\OCR\`，并删除 `tests\`、`src\OCRPlus\Services\OcrService.cs`、`Services\TranslationService.cs`、`Providers\ProviderException.cs` 及本报告（或直接整目录替换）。<br>**发布包回退**：本轮**未修改 `publish\`**（其中 `OCRPlus.exe` 仍为 v1.2.9，`config.json`/`config.json.bak` 原样保留）。若后续发布 v1.3.0 后需回退：保留升级前的 `publish\OCRPlus.exe` 与 `publish\config.json` 副本，回退时覆盖还原即可；旧版配置为同格式 DPAPI 文件，可由 v1.2.9 直接读取。<br>**旧配置副本**：升级前配置即当前 `publish\config.json`（806 字节，未改动）；正式发布新版本前建议再复制一份备份。<br>**测试产物清理**：可删除隔离回归目录 `D:\Mine\Code\Zcode\OCR_run_v130`（测试用发布 exe 与无 Key 默认配置）。`publish\crash.log` 在 2026-12-18 13:12 追加的一条为正在运行的旧 v1.2.9 退出时既有的 C++/CLI 静态析构噪声，不是本轮代码产生。 |

---

## 2. 模块职责迁移（对应需求第 6 节）

| 工作包 | 已迁移职责 | 保留在 `AppController` 的逻辑 |
| --- | --- | --- |
| S2 | `ProviderFactory` 按服务商+凭据复用服务商实例并在凭据变化/导入后清空缓存；`BaiduOcrProvider` 负责凭据键控的鉴权缓存、单飞刷新、令牌失效重试（一次）与统一请求解析 | 仅选择服务商与在配置应用后触发缓存失效 |
| S3 | `OcrService` 管理请求序号、取消、超时、耗时与结果分类；`ClipboardService` 负责剪贴板序号、写入重试与失败/变更反馈 | 触发动作（截图/剪贴板/重复识别预留）、窗口定位信息、结果展示与自动复制前的请求有效性/剪贴板校验 |
| S4 | `TranslationService` 统一翻译请求取消、代际校验、耗时/错误分类与划词异步捕获；各翻译 Provider 负责服务商语言代码映射；`HotkeyManager/HotkeySet` 负责热键校验与原子替换/回滚 | 热键绑定动作与设置/导入提交编排、窗口显示与按钮状态 |
| F1/F2/F3/F4/F5 | 未开工（本轮不提前开发） | — |

---

## 3. 验证命令记录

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