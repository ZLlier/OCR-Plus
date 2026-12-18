# OCR+ v1.3.1（R2）执行报告

- 执行日期：2026-12-18
- 执行基线：v1.3.0 补修提交 `a0f8751`（C1、R1 已通过）
- 目标版本：v1.3.1，仅执行需求文档中的 **R2（内置百度和腾讯多种 OCR 接口，支持选择与单独测试）**；未提前实现 R3、F1、F2、F4、F5 等功能
- 交付结论：R2 代码、文档、自动化测试、隔离目录构建与 UI 冒烟验证已完成，未执行正式发布（`publish/` 保持 v1.2.9 未动）

## 1. 工作包与验收条目

| 交付项 | 内容 |
| --- | --- |
| 工作包 | R2；基线 v1.3.0（`a0f8751`）；目标版本 v1.3.1 |
| 完成条目 | 1. 官方文档核验与内置产品目录（百度 4 个、腾讯云 3 个），附链接与核验日期 2026-12-18；2. 设置页先选服务商再选产品，无自定义 URL/签名脚本/JSON；3. 每项展示接口/用途/语言/坐标/权限/计费链接/核验日期/最近测试状态；4. 区分“验证凭据”与“测试此接口”，测试前提示可能计费，确认后使用内置完整 PNG 文字样图实际调用所选产品；5. 保存门禁（默认接口与配置模型中的备用接口）、凭据/产品参数变更后重新测试、未变更时离线可保存无关设置；6. 测试状态仅进程内存，不写入配置/导出包；7. 每个产品参数白名单、路径/Action/版本/地域一致性与成功/空结果/权限不足/额度错误/异常响应测试；8. 重启与导入后选择保持、同服务商切换无需重填密钥；9. 版本号 1.3.1、README、核验文档、执行报告 |
| 未纳入/未完成条目 | 备用接口 UI、分场景接口选择、OCR 历史、合并换行、截图翻译等属于后续 v1.4.0 R3/F1/F2/F4，本轮未开发（R2 仅实现配置模型中的备用保存门禁） |
| 真实账号实测 | 未进行（没有读取/使用用户真实 API 密钥，也未调用真实云端接口），所有云端行为由模拟 HTTP 测试覆盖；未验证项见第 4 节 |

## 2. 变更清单与行为说明

### 2.1 文件清单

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

### 2.2 行为变化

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

### 2.3 配置兼容性说明

- 本轮未改变 `ConfigVersion`、配置字段或加密方式，兼容 v1.3.0 C1/R1 的配置、导出 JSON（普通/加密）与旧 `.ocrp` 导入。
- R2 新选择的产品 ID（如 `baidu.accurate`、`tencent.general-accurate`）仅存在于 v1.3.1；若用户保存了新选择后回退到 v1.3.0，旧版会报未知接口 ID，需要先切回默认接口或恢复旧配置备份（见回退步骤）。

## 3. 验证

### 3.1 环境与构建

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

### 3.2 隔离目录发布与 UI 冒烟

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

## 4. 未验证项与遗留（明确标记，不得视为已通过）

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

## 5. 回退步骤

1. **源码回退**：执行 `git checkout a0f8751 -- .` 或重置到基线提交 `a0f8751`；本轮新增的 R2 文件（`docs/ocr-provider-catalog.md`、`Services/OcrTestSample.cs`、`Services/OcrTestStatusStore.cs`、4 个 R2 测试文件、本报告）如回退版本不需要可一并移除。
2. **发布包回退**：`publish/` 未被本轮修改，仍为 v1.2.9；若后续按流程发布 v1.3.1 后需回退，恢复 v1.3.0 或 v1.2.9 发布目录即可。隔离测试目录 `D:\Mine\Code\Zcode\OCR_run_v131` 可在确认不需要后删除。
3. **配置与密钥**：
   - 本轮未修改/读取用户真实 `publish/config.json` 或根目录 `OCRPlus-settings.json`；它们保持原样。
   - 若用户在 v1.3.1 中保存了 R2 新选产品（如 `tencent.general-accurate`），回退到 v1.3.0 时旧版不认识这些产品 ID：先在 v1.3.1 设置中切回默认产品（百度“通用文字识别（标准版）”或腾讯“通用印刷体识别”）并保存，或先手动导出配置/备份 `config.json`；如旧版仍无法读取，可在备份后让旧版启动恢复窗口重置配置，再导入旧配置备份。仅使用默认接口的配置可直接被 v1.3.0 读取（`ConfigVersion` 仍为 2）。
   - 测试状态从不落盘，无需清理；回退/重启后自然清空。