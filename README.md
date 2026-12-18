# OCR+ — 轻量屏幕 OCR / 划词翻译小工具

参考天若OCR的思路，用现代技术栈（C# .NET 8 + WPF）重做的轻量常驻托盘工具：**全局热键截图识别文字、剪贴板图片识别、划词翻译**，支持百度 / 腾讯两家的 OCR 与翻译接口，可自由切换、自由组合。

- 单文件便携 exe，双击即用，无需安装运行时
- 常驻系统托盘，全部功能由热键 / 托盘菜单触发
- 所有热键可自定义；识别后可一键复制或自动进剪贴板
- API Key 经 Windows DPAPI 加密存储，不落明文；支持导出/导入配置（可设密码跨机器迁移）

## 功能与默认热键

| 功能 | 默认热键 | 说明 |
|---|---|---|
| 截图识别 | `F4` | 屏幕框选区域 → 识别 → 悬浮窗展示 |
| 剪贴板图片识别 | `Ctrl+Shift+F4` | 复制任意图片后一键识别，无需重新截图 |
| 划词翻译 | `Ctrl+Shift+D` | 选中任意文字 → 自动翻译，悬浮窗展示 |

所有热键可在设置中修改（点击输入框后按下组合键，留空 = 禁用）。保存时会校验重复与系统占用，失败自动恢复原设置。

**结果窗**：文本**可直接编辑修正**（改完再复制/翻译/搜索），支持置顶、Esc 关闭，带**百度搜索**按钮。
**翻译窗**：方向自动判断（中英），可点击顶部语言徽章手动切换 **中文 / English / 日本語 / 한국어**；换向可反向翻译回原文语言（原文语言无法确认时会禁用换向并提示原因）。
**识别反馈**：识别中不显示浮条；识别失败或未识别到文字时在结果窗中提示；自动复制成功与手动复制均静默完成。

## 内置 OCR 产品（v1.3.1 / R2）

设置页的 OCR 识别区先选服务商，再选内置产品；首版不接受自定义 URL、签名脚本或任意请求 JSON。每项产品展示用途、语言及坐标能力、权限要求、计费说明链接、官方文档链接、核验日期与最近测试状态。

| 服务商 | 默认产品 | 其它可选产品 |
|---|---|---|
| 百度智能云 | 通用文字识别（标准版，`general_basic`） | 标准含位置版（`general`）、高精度版（`accurate_basic`）、高精度含位置版（`accurate`） |
| 腾讯云 | 通用印刷体识别（`GeneralBasicOCR`） | 高精度版（`GeneralAccurateOCR`）、高速版（`GeneralFastOCR`） |

- 含位置/坐标的接口首版仍只输出可编辑纯文本（忽略坐标字段）。
- **验证凭据**：百度仅获取 OAuth 令牌；腾讯发送空图片最小鉴权请求；不执行识别，不代表接口测试通过，不写入测试状态。
- **测试此接口**：提示可能计费，经用户确认后用运行时生成的完整 PNG 文字样图（`OCR TEST 12345`，无敏感信息）实际调用所选产品，要求返回非空文字才判定通过；截断/无效样图直接失败。测试仅调用所选产品，不触发备用接口，不进入历史（备用与历史属于后续版本）。
- **保存门禁**：新选接口或更改当前接口对应凭据后，必须先通过「测试此接口」才能保存为默认接口；启用或更改备用接口（配置模型与门禁已支持，备用界面属于后续 v1.4.0 R3）同样需要对应产品测试通过。成功后重启保留所选产品，同服务商切换产品无需重填密钥。未更改接口/凭据时（例如离线修改热键、自启动等，或关闭备用接口）仍可直接保存。
- **测试状态仅存在于当前进程内存**：不写入 `config.json`、不进入配置导出包、不跨机器继承；切换产品或修改凭据后自动失效。
- 各产品的官方文档链接、核验日期（2026-12-18）、参数白名单、权限/计费说明与未实测缺口见 [`docs/ocr-provider-catalog.md`](docs/ocr-provider-catalog.md)。

## 首次使用

1. 启动后弹出引导页，点击按钮直达服务商申请页：
   - **百度 OCR**：https://console.bce.baidu.com/ai/#/ai/ocr/overview/index
   - **腾讯云 OCR**：https://console.cloud.tencent.com/ocr
   - **百度翻译**：https://api.fanyi.baidu.com/manage/developer
   - **腾讯云翻译**：https://console.cloud.tencent.com/tmt
2. 在设置中填写 Key（OCR 与翻译的服务商可分别选择，如 OCR 用百度、翻译用腾讯）。
   OCR 需先选择**服务商**，再选择该服务商下的**产品接口**（内置百度 4 个、腾讯云 3 个通用识别产品，详见 `docs/ocr-provider-catalog.md`）。
   可先点击「验证凭据」检查 Key 是否可用；确认要切换产品后点击「测试此接口」，按提示确认可能计费后，用内置文字样图实际调用所选产品，测试通过后才能保存为默认接口。

> **额度与计费**：各产品免费额度、资源包共享规则与价格均以服务商账号实际为准（程序不写死额度，也不假定各产品独享额度）。
> 腾讯云 `GeneralBasicOCR` / `GeneralFastOCR` 在官方 API 概览中列为“仅老客户续费相关接口”，新账号可用性以腾讯云控制台为准（当前标为待账号实测）；如不可用可改选 `GeneralAccurateOCR`。

## 配置保存 / 导入导出 / 迁移

- 程序内部只维护一份主配置 `config.json`（DPAPI 加密，含全部 Key；优先 exe 同目录，不可写时使用 `%APPDATA%\OCRPlus`；每次只写一个目录）
- 保存配置时先写同目录临时文件并回读校验，再原子替换主配置；失败时保留原文件并清理临时文件
- **已停止自动备份轮换**：不再创建或更新 `config.json.bak`。已有旧备份仅用于兼容恢复，不会被自动删除或覆盖
- 主配置缺失或损坏时**不会静默回退**：启动恢复窗口会明确列出来源（旧备份 / 旧目录配置），经用户确认后才恢复；也可在恢复窗口导入配置或重置设置（重置前会确认，且确认前不会写入默认值）
- 停止自动备份后，磁盘损坏或误保存无法自动撤销，重要变更前请手动导出配置
- 设置页「导出配置」：
  - 默认导出 `OCRPlus-settings.json`（UTF-8 JSON，**不含 API 密钥**，可免密码跨机导入并保留目标机全部凭据；新机器缺少凭据时会提示填写）
  - 勾选「包含 API 密钥（需要密码）」并输入确认非空密码后，导出加密 JSON（PBKDF2 + AES-GCM），用于完整迁移凭据；忘记密码无法恢复
  - 只导出已生效配置；有未保存编辑时会提示先保存，不会隐式应用草稿
- 设置页「导入配置」：默认筛选 JSON，保留旧版 `.ocrp` 只读兼容选项；按内容自动识别格式；仅加密文件请求密码；普通 JSON 若混入凭据字段会被拒绝；确认摘要（服务商、接口、热键、自启动、备用接口、密钥处理方式）后统一应用，失败自动回滚
- 旧版 `.ocrp` 仅支持导入（兼容原 Windows 用户的 DPAPI 无密码包与跨机密码包），不再提供旧格式导出
- OCR 接口测试状态不写入配置、不随导出/导入迁移；导入后所选产品会保留，但测试状态需在新机器/新凭据上重新进行「测试此接口」

## 升级说明

- **v1.3.1 / R2**：新增百度 4 个、腾讯云 3 个内置 OCR 产品选择与单项测试；旧版默认接口保持不变（百度 `baidu.general-basic`、腾讯 `tencent.general-basic`）；测试状态仅保存在当前进程内存，不随配置包迁移；切换产品/凭据需要测试通过后才能保存为默认接口。详细核验记录与缺口见 `docs/ocr-provider-catalog.md`。
- **v1.3.0 补修 / 接口配置模型**：配置正文升级到 `ConfigVersion = 2`，旧版配置自动迁移（百度 → `baidu.general-basic`，腾讯 → `tencent.general-basic`，保留原密钥、翻译服务商、开关与热键）；旧 `.ocrp` 仅支持导入；导出改为 JSON（默认不含密钥）；自动备份已停止，旧 `config.json.bak` 仅保留用于用户确认后的兼容恢复。
- **v1.3.0**：旧版诊断日志位于 `%TEMP%\ocrplus_translate.log`，其中可能包含之前版本的选中/翻译文本片段；
  新版已默认关闭诊断日志且不会读取旧日志，升级后请手动删除该旧文件。
- 新版诊断日志默认关闭；如需排查问题，可设置环境变量 `OCRPLUS_DIAG=1` 后启动，
  日志输出到 `%TEMP%\ocrplus_diag.log`，仅记录操作类型、耗时、长度、服务商和错误码，不记录文本内容。

## 开发构建

需要 .NET 8 SDK：

```bat
dotnet build src\OCRPlus\OCRPlus.csproj
dotnet test OCRPlus.sln -c Release
```

发布单文件 exe（win-x64，self-contained，约 60-90MB，含运行时）：

```bat
scripts\publish.bat
```

产物在 `publish\OCRPlus.exe`，最终用户无需安装 .NET。

## 目录结构

```
src/OCRPlus/
├── App.xaml / App.xaml.cs        # 应用入口（单实例 + 崩溃日志 + 启动编排）
├── AppController.cs              # 编排中心：托盘、热键接线、功能入口
├── Services/
│   ├── AppPaths.cs               # 配置路径（exe 同目录，回退 %APPDATA%）
│   ├── AppConfig.cs              # 配置模型（含 Ocr 接口配置）
│   ├── ConfigMigration.cs        # 配置正文版本迁移（v1→v2）与接口配置校验
│   ├── ConfigService.cs          # 单份主配置原子保存 / 显式恢复候选（不自动备份轮换）
│   ├── ConfigTransfer.cs         # JSON 配置导入导出（普通/加密/旧 .ocrp 兼容）
│   ├── Dpapi.cs / Native.cs      # DPAPI 加解密 / Win32 工具
│   ├── OcrService.cs             # OCR 请求序号/取消/超时/耗时统计
│   ├── OcrTestSample.cs          # R2 内置完整 PNG 文字样图与 PNG 完整性校验
│   ├── OcrTestStatusStore.cs     # R2 进程内接口测试状态 + 保存门禁（不落盘/不导出）
│   ├── TranslationService.cs     # 翻译请求取消/序号校验 + 划词异步捕获
│   ├── DiagLog.cs                # 脱敏诊断日志（默认关闭）
│   ├── HotkeyManager.cs          # 全局热键（RegisterHotKey）+ 热键集合校验/回滚
│   ├── TrayService.cs / IconFactory.cs
│   ├── AutoStartService.cs       # 开机自启动（HKCU Run 键）
│   └── ClipboardService.cs       # 剪贴板读写（重试、序号检测、写入反馈）
├── Providers/                    # 服务商可插拔层
│   ├── IOcrProvider.cs / ITranslateProvider.cs / ProviderException.cs
│   ├── OcrProfileCatalog.cs      # 内置 OCR 产品目录：ID/用途/语言/坐标/权限/文档与计费链接/参数白名单（R1/R2）
│   ├── BaiduOcrProvider.cs / TencentOcrProvider.cs
│   ├── BaiduTranslateProvider.cs / TencentTranslateProvider.cs
│   ├── TencentCloudClient.cs     # 腾讯云 TC3-HMAC-SHA256 签名客户端
│   └── ProviderFactory.cs        # 按接口配置/凭据复用服务商 + 语言方向工具
└── Windows/
    ├── ScreenshotOverlayWindow   # 全屏选区遮罩（位图合成，物理像素）
    ├── ResultWindow              # 识别结果悬浮窗（可编辑/搜索/扩展槽位）
    ├── TranslateWindow           # 翻译悬浮窗（多语言方向/换向）
    ├── ConfigRecoveryWindow      # 启动配置不可用时的显式恢复窗口
    ├── ConfigImportFlow          # 导入配置共享交互流程
    └── SettingsWindow / FirstRunWindow / PasswordDialog
docs/ocr-provider-catalog.md      # R2 官方文档核验记录、参数白名单、未实测缺口
tests/OCRPlus.Tests/              # xUnit 自动化测试（模拟服务商/HTTP，无需真实 Key）
```

## 扩展新服务商 / 新功能

- **新 OCR / 翻译服务商**：实现 `IOcrProvider` / `ITranslateProvider`，
  在 `ProviderFactory` 中按配置名注册，设置窗口加一个面板即可。
- **新增内置 OCR 产品**：先核对官方文档与控制台（名称、路径/Action、版本、地域、允许参数、响应字段、权限、计费），
  在 `Providers/OcrProfileCatalog.cs` 增加 `OcrEndpointDefinition` 并更新参数白名单映射，同时更新 `docs/ocr-provider-catalog.md` 与测试；不要把免费额度写成固定数字，首版仍不接受自定义 URL、签名脚本或任意请求 JSON。
- **识别结果上的新按钮**（表格识别 / 公式识别 / 二维码 / 识图搜索等）：
  `ResultWindow.AddAction(name, handler)` 预留了按钮槽位，直接注册即可，无需改结果窗。

## 常见问题

- **划词翻译会覆盖剪贴板**：划词翻译的实现是模拟 Ctrl+C 取选中文本（与天若等同类工具一致），
  会临时改写剪贴板中的文本内容。已加剪贴板序号检测，未选中时不会误翻译旧内容。
- **热键无效**：保存设置时会校验热键重复与被其它程序占用，失败会恢复原热键注册与原配置并给出提示；换一个组合键即可。
- **单实例**：程序只能运行一个实例，再次启动会提示已运行（并显示版本号，便于确认是否旧实例）。
- **升级后行为不变**：说明运行的是旧实例——先右键托盘图标退出，再启动新版。
- **调试**：诊断日志默认关闭（设置 `OCRPLUS_DIAG=1` 启用，写入 `%TEMP%\ocrplus_diag.log`，不含文本内容）；旧版 `%TEMP%\ocrplus_translate.log` 可手动删除；崩溃日志在 exe 旁 `crash.log`。

## 致谢

思路参考 [天若OCR](https://github.com/AnyListen/tianruoocr)（已停止维护）。
