# OCR+ v1.3.0 补修（C1 + R1）执行报告

> 基线：v1.3.0（commit `d84d59c`，S1～S4 已实现）｜本轮范围：S1～S4 回归、**C1**、**R1**
> 执行日期：2026-12-18 ｜ 环境：Windows 10.0.19045 x64、单显示器 1920×1080 @125%、.NET SDK 8.0.424（用户目录）、无真实 API Key
> 关联文档：`README.md`、`OCRPlus-迭代需求.md`、前序报告 `OCRPlus-v1.3.0-执行报告.md`（其中配置备份/导出相关行为已被本报告 C1 取代）

---

## 1. C1 复现记录（先复现，后修复）

### 1.1 复现步骤（使用测试配置 A / B）

| 步骤 | 核对项 | 修复前实际结果 |
| --- | --- | --- |
| 1. 配置 A（百度 OCR + 腾讯翻译 + 模拟密钥 + 自定义热键 + 自适应开关），在设置页点击「保存并应用」 | 文件生成、磁盘持久化 | 通过（`config.json` 正常保存） |
| 2. 点击「导出配置…」→ 选择路径 → 在密码框输入密码并点击「确定」 | 文件生成、密码框 | **第一种差异：点击确定后没有生成任何导出文件**（对话框按取消处理） |
| 3. 通过代码直接调用旧 `ConfigTransfer.Export` 生成加密 `.ocrp` 文件，再在设置页点击「导入配置…」选择该文件 → 密码框输入正确密码 → 确定 | 密码框、解密、设置页 | **同一原因：密码框确定后直接返回，未执行解密与导入** |
| 4. 未加密（DPAPI 本机包）`.ocrp` 导入 | 导入、应用、重启持久化 | 该路径无密码框，可继续执行；但由于步骤 2 无法从界面导出，完整流程无法走通 |

### 1.2 根因与证据

- 根因：`Windows/PasswordDialog.xaml.cs` 的 `Ok_Click` 只调用了 `Close()`，**没有设置 `DialogResult = true`**；WPF 的 `ShowDialog()` 在未设置 `DialogResult` 关闭时返回 `false`。
- 设置页 `ExportConfig_Click` / `ImportConfig_Click` 均使用 `if (pwd.ShowDialog() != true) return;`，因此点击「确定」一律被当作取消：导出永远不生成文件；加密 `.ocrp` 导入永远不执行解密与导入。
- 复现证据（修复前自动化 STA 复现测试）：模拟点击 `PasswordDialog` 的「确定」按钮后打印 `ShowDialog result=False`；该复现测试已在修复后转为回归测试 `PasswordDialogTests`（断言确定返回 `true`、取消返回 `false`、空密码/两次不一致被拒绝）。
- 同时确认旧 `ConfigTransfer` 还存在按提示文字 `err.Contains("需要密码")` 判断是否弹密码框的脆弱做法，已在 C1 重构为结构化状态 `ConfigTransferStatus`。
- 未发现其他未定位的导入导出差异。

### 1.3 修复

- `PasswordDialog`：`Ok_Click` 设置 `DialogResult = true`，`Cancel_Click` 设置 `DialogResult = false`；增加「确认密码」输入行（导出包含密钥时必填并校验非空、两次一致），错误信息内联显示。
- `ConfigTransfer` 改为全新 C1 流程（见第 3 节）。

---

## 2. 工作包

| 交付项 | 填写内容 |
| --- | --- |
| 工作包 | **S1～S4 回归**：通过（S1 按 C1 调整：取消日常备份轮换，改为单份有效主配置；备份相关旧测试已按 C1 更新）。<br>**C1 简化配置保存与导入导出**：完成。C1.1 单份主配置/原子写入/停止备份轮换/显式恢复流程（恢复窗口显示来源并需确认；无副本时可导入/重置；确认重置前不写入默认值）；C1.2 导出单一选项（默认不含密钥 JSON；勾选「包含 API 密钥（需要密码）」需输入并确认非空密码，密文 Base64 放入同一种 JSON；普通 JSON 白名单字段；导出路径保护与先校验后替换）；C1.3 导入自动识别（默认筛选 JSON、保留 `.ocrp`、按内容校验格式、误选内部 `config.json` 明确提示、仅加密文件请求密码、结构化状态、普通 JSON 混入凭据拒绝、解密/迁移/校验后摘要确认一次、复用设置应用入口并失败回滚、跨服务商备用策略默认关闭）；C1.4 验收项对应自动化测试见第 4 节。<br>**R1 接口配置模型**：完成。`ConfigVersion=2`（缺失/0/1 视为旧版自动迁移）；百度 `baidu.general-basic`、腾讯 `tencent.general-basic` 映射；`Ocr` 对象新增 `DefaultProfileId`、`ScreenshotProfileId`、`ClipboardProfileId`、`FallbackProfileId`、`EnableFallback`；凭据仍存原 `Baidu`/`Tencent` 块；`Clone/保存/加载/导入/导出` 同步；未知版本或接口 ID 给出明确错误且不静默改投；迁移在内存完成、校验后按 C1 原子保存且不生成常驻迁移副本；迁移前后模拟请求路径/Action/参数比对通过。<br>**未纳入本轮**：R2（v1.3.1 内置产品目录）、R3（v1.4.0 分场景选择/备用切换）、F1～F5b；未提前实现。 |
| 变更 | **新增文件**：`src/OCRPlus/Providers/OcrProfileCatalog.cs`（内置接口 ID 目录与旧服务商映射）、`src/OCRPlus/Services/ConfigMigration.cs`（v1→v2 迁移与接口配置校验）、`src/OCRPlus/Windows/ConfigRecoveryWindow.xaml(.cs)`（启动配置显式恢复窗口）、`src/OCRPlus/Windows/ConfigImportFlow.cs`（导入共享交互：文件选择/密码仅加密文件请求/摘要确认）、`tests/OCRPlus.Tests/ConfigMigrationTests.cs`、`ConfigTransferTests.cs`、`PasswordDialogTests.cs`；`OCRPlus-v1.3.0-补修执行报告.md`。<br>**修改文件**：`Windows/SettingsWindow.xaml(.cs)`（数据区新增默认不选的「包含 API 密钥（需要密码）」复选框；导出默认 `OCRPlus-settings.json` JSON、固定文件名、覆盖确认、未保存修改拒绝导出；导入改走结构化 `ConfigImportFlow`；保存/恢复默认使用接口模型字段；更新日志）、`Windows/PasswordDialog.xaml(.cs)`（确认密码与 `DialogResult` 修复）、`Services/ConfigTransfer.cs`（重写为 C1 新 JSON 格式 + 旧 `.ocrp` 只读兼容 + 结构化状态 + 原子导出 + `PrepareApply`/导入摘要/凭据缺失检查）、`Services/ConfigService.cs`（单份主配置、临时文件+回读校验+原子替换、停止备份轮换、`LoadMain` 状态化、恢复候选、`IsProtectedPath`）、`Services/AppConfig.cs`（`ConfigVersion`、`OcrProfileSettings`、`Clone` 同步）、`AppController.cs`（启动先解析配置、不可用时显示恢复窗口、运行期初始化拆分；保存/导入失败回滚保持不变）、`Providers/ProviderFactory.cs`（按 `Ocr.DefaultProfileId` 选服务商与缓存键，兼容旧 `OcrProvider` 回退）、`Providers/TencentCloudClient.cs`（修复发现的一个潜在缺陷：`StringContent` 的 mediaType 不能带 `; charset=utf-8`，否则构造即抛 `FormatException`；改为 `application/json` 由 `StringContent` 自动追加 charset，与签名 canonical header 一致）、`tests/OCRPlus.Tests/ConfigServiceTests.cs`（按 C1 重写）、`README.md`（配置保存/导入导出/迁移说明与升级说明）、`OCRPlus-迭代需求.md`（用户新增需求原文，随提交保留）。<br>**行为变化**：① `config.json` 仅维护一份，不再自动创建/轮换 `config.json.bak`（已有旧备份保留不删）；主配置缺失/损坏/版本不受支持时不再静默回退，启动进入恢复窗口，用户确认后才恢复/导入/重置；② 导出改为带 `Format: OCRPlusSettings` / `Version: 1` 的 JSON，默认 `Settings` 不含任何凭据；勾选包含密钥时 `EncryptedPayload` 加密整份可迁移配置；旧 `.ocrp` 不再导出、仅支持导入；③ 导入需确认摘要后一次应用，失败回滚；普通 JSON 混入凭据字段拒绝；跨服务商备用接口默认关闭；④ 配置正文升级 `ConfigVersion=2`，旧版自动迁移并映射接口 ID；⑤ 修复腾讯云请求构造缺陷（`FormatException`，此前模拟请求测试首次暴露）。<br>**配置兼容性**：旧版 `config.json`（缺 `ConfigVersion`/`Ocr`）可加载并在内存迁移为 v2 后原子写回（保留密钥、翻译服务商、热键、开关；无 `.bak`/`.tmp` 残留）；旧 `.ocrp`（type 0 DPAPI / type 1 密码 AES）继续可导入并迁移；旧 `config.json.bak` 与 `%APPDATA%\OCRPlus\config.json` 仅作为显式恢复候选；配置导出/导入外层格式为本次新增，旧版程序不识别新的 JSON 导出文件（按需求仅要求旧版文件导入兼容）。 |
| 验证 | **构建**：`dotnet build OCRPlus.sln -c Release` → **0 错误 / 3 个警告**（2 个既有 `ScreenshotOverlayWindow` 可空警告 + 1 个测试分析器 `xUnit1031` 提示；原 `ConfigTransfer` 的 2 个 `SYSLIB0053` 警告已随 AES-GCM 构造修正消除）。<br>**自动化测试**：`dotnet test OCRPlus.sln -c Release` → **通过 138 / 失败 0 / 跳过 0 / 总计 138**（约 5 秒；全部使用模拟 HTTP/Provider/临时目录/测试剪贴板后端，不读取真实 Key、不访问云端）。分布：S1 日志 4；S2 百度 9；S3 OCR 服务 10 + 剪贴板 7；S4 翻译/划词 11 + 语言与映射 31 + 热键 9；**C1/R1 新增/改写 57**（ConfigService 18（含 Theory 行）、ConfigMigration 17、ConfigTransfer 21、PasswordDialog 1）。<br>**C1 关键测试覆盖**：10 次连续保存仅单份主配置；校验/替换失败保留旧配置并清理临时文件；普通/加密 JSON 导出内容检查（无凭据字段与值）；普通 JSON 在已有凭据/新机器导入（保留目标机凭据、检测缺失凭据）；加密 JSON 往返凭据一致；旧 OCRP type 0/1 导入（含错误密码、损坏、截断）；误选内部 `config.json` 明确提示；未知外层版本、未知 ConfigVersion/接口 ID、普通 JSON 混入凭据；受保护导出路径；导出写失败保持已有文件；跨服务商备用关闭；导入后再保存/重载无备份残留；`PasswordDialog` 确定/取消/空密码/密码不一致。<br>**R1 关键测试覆盖**：两家旧配置映射与字段保留、重复加载幂等、未知版本/接口 ID 错误、`Clone`、服务商按接口 ID 选择、旧版与迁移后百度/腾讯模拟请求的路径/Action/版本/参数逐项一致（含 `GeneralBasicOCR` / `general_basic`、`language_type` 等）。<br>**隔离目录可执行回归**（`D:\Mine\Code\Zcode\OCR_run_v130_c1\OCRPlus.exe`，独立发布，未触碰 `publish\`）：<br>· 全新安装：启动存活，仅生成 `config.json`（DPAPI，`ConfigVersion=2`、`DefaultProfileId=baidu.general-basic`、`OcrProvider=Baidu`、`FirstRunDone=True`），无 `.bak`/`.tmp`/`crash.log`。<br>· 旧版 Tencent 配置启动：自动迁移为 `ConfigVersion=2`、`DefaultProfileId=tencent.general-basic`、`SecretId=SID_SIM` 保留；目录只有 `config.json` 与 exe；无 `crash.log`。<br>· 主配置损坏（垃圾字节）+ 有效旧备份：启动显示配置恢复窗口；**打开窗口期间主配置字节未被改写**（无静默回退/覆盖）；通过 UI Automation 点击「从此来源恢复」后应用存活、`config.json` 恢复为 v2 且 `OcrApiKey=AK_BAK`、旧备份字节未变、无 `crash.log`。<br>**复现证据**：见第 1 节（修复前 ShowDialog 返回 False；修复后 PasswordDialogTests 断言通过）。 |
| 遗留 | **未验证项（明确标记，未虚报通过）**：<br>1. 设置页「导出配置…/导入配置…」中真实 Windows 文件保存/打开对话框的手工交互（默认文件名、覆盖确认、取消路径）：核心逻辑（ConfigTransfer/密码框/导入确认与合并/原子应用）已被自动化覆盖，文件对话框本身未做 UI 自动化，需人工确认一次。<br>2. 配置恢复窗口的「导入配置…」「重置设置」按钮的完整 UI 路径（恢复窗口显示、源确认恢复已做 UI 自动化；导入/重置涉及文件对话框与 MessageBox 确认，未自动化）。<br>3. 设置页导入遇到热键冲突时失败回滚的完整 UI 路径：`HotkeySet.TryReplace` 回滚、`TryApplySettings` 保存失败回滚已有单元测试/代码路径覆盖，但设置窗口弹窗与 UI 状态保持未做自动化 UI 测试。<br>4. “跨 Windows 用户”加密 JSON 往返：AES-GCM + PBKDF2 加解密路径不依赖 DPAPI，已在本机自动化测试验证密码往返；未在第二个 Windows 账户实际执行。<br>5. 真实旧版 v1.2.9 程序产生的 `.ocrp` 文件：按旧版实现格式构造同结构样本（DPAPI 与密码两型）测试并迁移成功，未用旧二进制实际导出样本（旧导出版本本身存在 PasswordDialog 缺陷，界面上无法完成密码导出）。<br>6. 旧备份恢复后重复迁移/再次保存/重启的完整路径：单元测试覆盖迁移幂等、恢复候选、保存/重载；隔离回归覆盖损坏主配置→确认恢复。<br>7. R2/R3 功能（v1.3.1/v1.4.0）按范围未开发、未验证。<br>**阻塞原因**：真实文件对话框/多 Windows 账户 UI 交互超出当前自动化范围；本轮仅交付 C1/R1 范围。<br>**对下一包影响**：R1 配置模型已稳定（`Ocr.DefaultProfileId` 等字段、`ConfigVersion=2`、`OcrProfileCatalog` 支持继续增加内置接口 ID）；R2 只需扩展 `OcrProfileCatalog`/Provider 请求构建与设置页产品选择；`ConfigMigration` 负责继续校验未知 ID；C1 导入导出流程已支持新字段自动往返（字段均在 `PortableSettings/PortableConfig` 与 `CanonicalJson` 中同步）。`ProviderFactory` 已按接口 ID 缓存；`TencentCloudClient.Http` 可注入便于后续模拟测试。 |
| 回退 | **源码回退**：本轮变更前 v1.3.0 已推送 GitHub `main`（commit `d84d59c`）；可 `git checkout d84d59c -- .`（或 `git revert` 本次补修提交）恢复到 C1/R1 之前状态；v1.2.9 基线备份仍在 `D:\Mine\Code\Zcode\OCR_baseline_v1.2.9\`。<br>**发布包回退**：本轮**未修改 `publish\`**（`OCRPlus.exe` 仍为 v1.2.9，`publish\config.json` 806 字节原样保留）；正式发布前建议先复制一份 `publish\config.json` 作为升级前配置副本。隔离回归目录 `D:\Mine\Code\Zcode\OCR_run_v130_c1` 可直接删除。<br>**配置回退**：新版本启动会把旧配置升级为 `ConfigVersion=2` 并原子写回（不创建备份）；若需回退到 v1.2.9 程序，预先留存的旧配置样本可覆盖 `publish\config.json`（v1.2.9 可读取旧字段；v2 配置包含新增 `Ocr` 字段与 `ConfigVersion`，v1.2.9 会忽略未知字段并读取 `OcrProvider`，仍可工作）。本机用户现有 `publish\config.json` 未触动。 |

---

## 3. C1/R1 实现要点补充

- **配置文件行为**：`config.json`（DPAPI 加密，程序目录或 `%APPDATA%\OCRPlus`）；`config.json.bak` 不再创建/轮换，仅作为恢复候选；临时文件 `config.json.tmp` 同目录写入、回读解密/反序列化/迁移校验后 `File.Move` 原子替换，`finally` 清理；导出使用 `目标路径 + .tmp` 同规则校验后替换。
- **恢复流程**：`ConfigService.LoadMain` 返回结构化状态 `Ok / Missing / Corrupt / Unsupported`；主配置可读时绝不看备份；`Missing` 且无任何配置 → 全新安装默认初始化；`Missing/Corrupt` 且存在有效旧备份/旧目录配置 → `ConfigRecoveryWindow` 展示来源、路径、时间与摘要，点击对应恢复按钮（即确认）才写入；`Unsupported`（未知版本/接口 ID）显示明确错误、不提供旧备份自动恢复；窗口同时提供导入配置/重置设置/退出；重置前有确认且确认前不写默认值。
- **导出 JSON 格式**：
  - 普通：`{ "Format": "OCRPlusSettings", "Version": 1, "Settings": { ConfigVersion, OcrProvider, TranslateProvider, Ocr { DefaultProfileId, ScreenshotProfileId, ClipboardProfileId, FallbackProfileId, EnableFallback }, Hotkeys { ScreenshotOcr, ClipboardOcr, TranslateSelection }, AutoCopyAfterOcr, AutoStart } }`（无任何凭据字段，无 FirstRunDone）。
  - 包含密钥：`{ "Format": "OCRPlusSettings", "Version": 1, "EncryptedPayload": "<Base64(salt16+nonce12+tag16+AES-GCM cipher)>" }`；明文为不含 `FirstRunDone` 的完整可迁移配置（含 Baidu/Tencent 凭据），PBKDF2-SHA256 100k + AES-GCM。
- **导入结构状态**：`Ok / NeedPassword / WrongPassword / DecryptFailed / InternalConfigFile / InvalidFormat / UnsupportedFormatVersion / UnsupportedConfig / CredentialsNotAllowed / InvalidPath / ReadFailed / WriteFailed / InvalidArgument`；密码提示仅由 `NeedPassword` 触发，不再通过提示文字判断。
- **导入应用**：`PrepareApply` 普通 JSON 保留本机凭据、含密钥文件替换凭据、保留本机 `FirstRunDone`、跨服务商备用强制关闭并提示；`BuildImportSummary` 展示服务商/接口、翻译服务商、截图/剪贴板/备用接口、热键、自启动、自动复制、密钥处理方式与提示。
- **R1 校验**：`ConfigMigration.Normalize` 校验 `DefaultProfileId` 必填且为内置 ID、场景/备用 ID 若填写必须为内置 ID、启用备用必须指定备用 ID；`OcrProvider` 与 profile 服务商保持同步（兼容字段仅展示/旧版读取）。
- **顺带修复的既有缺陷**：`TencentCloudClient` 构造请求内容时 `StringContent(..., "application/json; charset=utf-8")` 会抛 `FormatException`（mediaType 不能含参数），导致腾讯云 OCR/翻译请求在发送前失败；已改为 `new StringContent(payload, Encoding.UTF8, "application/json")`（实际头仍为 `application/json; charset=utf-8`，与签名串一致）。该问题由 R1「迁移前后模拟请求比对」测试首次触发。

## 4. 验证命令记录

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