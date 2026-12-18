# OCR+ 内置 OCR 产品目录核验记录（v1.3.1 / R2；含 v1.4.0 / R3 备用允许清单）

- 核验日期：2026-12-18
- 适用版本：OCR+ v1.3.1（工作包 R2）
- 源码目录定义：`src/OCRPlus/Providers/OcrProfileCatalog.cs`
- 说明：本文件记录对百度智能云文字识别与腾讯云 OCR 官方文档的核对结果；官方文档、权限、额度与计费可能随账号和时间调整，请以官方页面与账号控制台为准。

## 1. 范围与约束

- 设置页先选择服务商（百度智能云 / 腾讯云），再选择该服务商的内置产品。
- 首版不支持自定义 URL、签名脚本或任意请求 JSON；实际请求的端点、Action、版本、地域与参数均由内置目录决定。
- 内置目录共 7 项：百度智能云 4 项、腾讯云 3 项，满足“百度至少三种、腾讯至少两种”。
- 候选产品只表示官方文档中存在并可适配，**不代表账号已经开通**。
- 各产品免费额度、资源包共享规则与计费范围均以实际账号为准；程序不写死“1000 次”，也不假定各产品独享额度。
- 含位置/坐标的接口首版仍忽略坐标字段，只输出可编辑纯文本。
- 接口测试状态仅保存在当前进程内存，不写入本地配置、不随配置导出包跨机器继承；切换产品/服务商或更改凭据后自动失效。

## 2. 百度智能云文字识别

认证与请求方式：

- 鉴权：OAuth 2.0 获取 `access_token`，端点 `https://aip.baidubce.com/oauth/2.0/token`。
- OCR 请求：`POST https://aip.baidubce.com{Endpoint}?access_token=...`，`application/x-www-form-urlencoded`。
- 服务端明确返回令牌失效错误码 `110` / `111` 时最多刷新并重试一次；其它错误直接返回。
- 百度官方入口：文字识别文档 <https://ai.baidu.com/ai-doc/OCR/>；计费说明 <https://ai.baidu.com/ai-doc/OCR/9k3h7xuv6>。

| 默认 | 稳定 ID | 产品名称 | 端点路径（REST 2.0） | 坐标能力 | 官方文档 | 核验状态 |
| --- | --- | --- | --- | --- | --- | --- |
| 默认 | `baidu.general-basic` | 通用文字识别（标准版） | `/rest/2.0/ocr/v1/general_basic` | 否 | <https://ai.baidu.com/ai-doc/OCR/zk3h7xz52> | 已核对文档 |
| 候选 | `baidu.general` | 通用文字识别（标准含位置版） | `/rest/2.0/ocr/v1/general` | 是 | <https://ai.baidu.com/ai-doc/OCR/vk3h7y58v> | 已核对文档 |
| 候选 | `baidu.accurate-basic` | 通用文字识别（高精度版） | `/rest/2.0/ocr/v1/accurate_basic` | 否 | <https://ai.baidu.com/ai-doc/OCR/1k3h7y3db> | 已核对文档 |
| 候选 | `baidu.accurate` | 通用文字识别（高精度含位置版） | `/rest/2.0/ocr/v1/accurate` | 是 | <https://ai.baidu.com/ai-doc/OCR/tk3h7y2aq> | 已核对文档 |

逐项字段核对摘要：

| 产品 ID | 用途 | 语言能力 | 权限要求 | 计费/额度 | 核实到的响应字段 |
| --- | --- | --- | --- | --- | --- |
| `baidu.general-basic` | 日常屏幕/截图文字识别，速度与精度均衡 | 默认 `CHN_ENG`；支持 `ENG`、`JAP`、`KOR`、`FRE`、`SPA`、`POR`、`GER`、`ITA`、`RUS` | 百度智能云控制台创建应用并开通文字识别；使用 API Key / Secret Key | 以账号实际免费额度和计费为准，见计费链接 | `words_result[].words`（另有 `probability` 等；不含位置） |
| `baidu.general` | 标准精度并返回文字位置坐标 | 同标准版多语种 | 同上 | 同上 | `words_result[].words`、`words_result[].location` |
| `baidu.accurate-basic` | 识别准确率要求较高的文字截图 | 默认 `CHN_ENG`；支持 `auto_detect` 及多语种 | 同上 | 同上 | `words_result[].words`（高精度版；不含位置） |
| `baidu.accurate` | 高精度并返回文字位置坐标 | 默认 `CHN_ENG`；支持 `auto_detect` 及多语种 | 同上 | 同上 | `words_result[].words`、`words_result[].location` 等 |

程序允许参数（按产品白名单过滤，只从以下列表与实际请求交集发送）：

- `baidu.general-basic`：`image`、`url`、`pdf_file`、`pdf_file_num`、`ofd_file`、`ofd_file_num`、`language_type`、`detect_direction`、`detect_language`、`paragraph`、`probability`
- `baidu.general`：在标准版基础上增加 `recognize_granularity`、`vertexes_location`（去掉 `detect_language`）
- `baidu.accurate-basic`：`image`、`url`、`pdf_file`、`pdf_file_num`、`ofd_file`、`ofd_file_num`、`language_type`、`detect_direction`、`paragraph`、`probability`、`multidirectional_recognize`
- `baidu.accurate`：`image`、`url`、`pdf_file`、`pdf_file_num`、`ofd_file`、`ofd_file_num`、`language_type`、`detect_direction`、`paragraph`、`probability`、`recognize_granularity`、`eng_granularity`、`vertexes_location`、`char_probability`、`multidirectional_recognize`

实际发送的公共识别参数为 `image`（Base64 PNG）、`language_type=CHN_ENG`、`detect_direction=true`、`paragraph=false`，并再次按所选产品白名单过滤。含位置接口返回的 `location` 等字段不会进入识别文本。

百度智能云控制台账号开通、应用权限与计费子项未在本机登录账号实测，属于待账号核验项（见第 5 节）。

## 3. 腾讯云 OCR

认证与请求方式：

- API 根地址：`https://ocr.tencentcloudapi.com/`，POST JSON，`TC3-HMAC-SHA256` 签名。
- 服务名 `ocr`，接口版本 `Version=2018-11-19`，默认地域 `Region=ap-guangzhou`。
- 请求头 `X-TC-Action` 使用所选产品的 Action；官方 API 概览：<https://cloud.tencent.com/document/api/866/33515>。
- 计费说明：<https://cloud.tencent.com/document/product/866/17619>。
- 腾讯云 OCR 与机器翻译共用同一套 SecretId / SecretKey。

| 默认 | 稳定 ID | 产品名称 / Action | Version | 默认 Region | 坐标能力 | 官方文档 | 可用性核验状态 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 默认 | `tencent.general-basic` | 通用印刷体识别（`GeneralBasicOCR`） | `2018-11-19` | `ap-guangzhou` | 是（`TextDetections` 含 `Polygon` / `ItemPolygon` 等） | <https://cloud.tencent.com/document/api/866/33526> | 文档已核对；API 概览列在“仅老客户续费相关接口”，新账号可用性**待账号实测** |
| 候选 | `tencent.general-accurate` | 通用文字识别（高精度版，`GeneralAccurateOCR`） | `2018-11-19` | `ap-guangzhou` | 是（`Polygon` / `ItemPolygon` 等） | <https://cloud.tencent.com/document/api/866/34937> | 文档已核对；列于“通用文字识别相关接口”，权限/额度以账号控制台为准 |
| 候选 | `tencent.general-fast` | 通用印刷体识别（高速版，`GeneralFastOCR`） | `2018-11-19` | `ap-guangzhou` | 是（`TextDetections` 含 `Polygon` / `ItemPolygon` 等） | <https://cloud.tencent.com/document/api/866/33525> | 文档已核对；API 概览列在“仅老客户续费相关接口”，新账号可用性**待账号实测** |

逐项字段核对摘要：

| 产品 ID | 用途 | 语言能力 | 权限要求 | 计费/额度 | 核实到的响应字段 |
| --- | --- | --- | --- | --- | --- |
| `tencent.general-basic` | 腾讯云通用印刷体识别基础接口 | `LanguageType` 默认 `zh`（中英混合），支持 `auto`、`mix` 及多种语言；本工具发送 `auto` | 腾讯云控制台开通文字识别并授权；使用 SecretId / SecretKey | 以账号实际免费额度/资源包和计费为准，见计费链接；不假定产品独享额度 | `TextDetections[].DetectedText`、`Confidence`、`Polygon`、`ItemPolygon`、`Language`、`Angle`/`Angel`、`PdfPageSize`、`RequestId` |
| `tencent.general-accurate` | 腾讯云通用文字识别高精度版 | 默认通用识别；官方文档支持通过 `ConfigID=MulOCR` 启用多语种（100+ 语言）；请求参数表未列出 `LanguageType`。本工具首版使用默认 `ConfigID`（不发送 `LanguageType` / `ConfigID`） | 同上 | 同上 | `TextDetections[].DetectedText`、`Confidence`、`Polygon`、`ItemPolygon`、`Angle`、`RequestId` |
| `tencent.general-fast` | 腾讯云速度更快的通用印刷体识别 | 响应返回 `Language`；请求参数表未列出 `LanguageType` | 同上 | 同上 | `TextDetections[].DetectedText` 等、`Language`、`Angle`/`Angel`、`PdfPageSize`、`RequestId` |

程序允许参数（按产品白名单过滤）：

- `tencent.general-basic`：`ImageBase64`、`ImageUrl`、`LanguageType`、`IsPdf`、`PdfPageNumber`、`IsWords`、`Scene`
- `tencent.general-accurate`：`ImageBase64`、`ImageUrl`、`IsWords`、`EnableDetectSplit`、`IsPdf`、`PdfPageNumber`、`EnableDetectText`、`ConfigID`、`WordsType`
- `tencent.general-fast`：`ImageBase64`、`ImageUrl`、`IsPdf`、`PdfPageNumber`

实际发送参数为 `ImageBase64`（Base64 PNG），仅当产品白名单包含 `LanguageType` 时额外发送 `LanguageType=auto`（当前仅 `tencent.general-basic`）。`TextDetections` 中坐标字段忽略，只拼接 `DetectedText` 为纯文本。

## 4. “验证凭据”与“测试此接口”的行为约定

| 操作 | 百度智能云 | 腾讯云 | 是否写入测试状态 | 是否可能计费 |
| --- | --- | --- | --- | --- |
| 验证凭据 | 仅调用 OAuth 令牌端点获取 `access_token`，不请求 OCR 接口 | 发送 `ImageBase64=""` 的最小请求，仅按返回码判断鉴权：`AuthFailure*` / `UnauthorizedOperation` / 响应格式异常视为失败；其它业务错误说明鉴权通过 | 否 | 否（但腾讯会发起一次 API 请求，是否计费以官方为准） |
| 测试此接口 | 用户确认“可能计费”后，用内置完整 PNG 文字样图实际调用所选产品 | 同左，使用所选 Action / Version / Region | 通过/失败写入当前进程内存状态（不落盘） | 是，提示可能产生费用 |
| 保存门禁 | 选择新产品或更改所选产品对应凭据后，必须存在该产品+当前凭据的“测试通过”状态，才允许保存为默认接口；配置模型中的备用接口启用/更换/凭据变化也按同一门禁校验（R2 设置页只开放默认产品选择，备用界面属于 v1.4.0 R3）；未改动接口/凭据时允许保存热键等无关设置 | 同左 | 仅当前进程有效，不随配置包跨机器继承 | — |

内置测试样图：

- 运行时由 `Services/OcrTestSample.cs` 生成 640×180 PNG，内容为纯文字 `OCR TEST 12345`，不含账号、密钥或用户截图等敏感信息。
- 测试前校验完整 PNG 结构（8 字节签名、IHDR 尺寸、各 chunk 边界、`IEND` 位于文件末尾）；截断或损坏图片直接判为失败，不发起请求。
- 测试要求识别结果非空且至少包含一个字母或数字，否则判为失败；仅获取令牌不能标记接口测试通过。
- 测试仅调用所选产品的端点/Action，不触发备用接口（R2 尚未启用备用接口逻辑），不写入 OCR 历史（F4 尚未实现）。
- 当前进程内每个产品或凭据变化都会改变测试状态键：键包含接口 ID、服务商、端点/Action、版本、地域、允许参数，以及对应服务商的凭据指纹（SHA-256，不保存/导出明文凭据）。

## 4.1 R3 备用接口切换允许清单（v1.4.0 补充，核验日期 2026-12-18）

R3 仅在主接口明确返回下列**已核实的硬额度/配额错误码**时，才取消当前任务并最多尝试一次备用接口；其它错误一律停止，不切换：

| 服务商 | 允许切换的错误码 | 官方含义 | 官方来源 |
| --- | --- | --- | --- |
| 百度智能云 | `17` | Open api daily request limit reached（每日请求量超限） | <https://ai.baidu.com/ai-doc/OCR/dk3h7y5vr> |
| 百度智能云 | `19` | Open api total request limit reached（总请求量超限） | 同上 |
| 百度智能云 | `216604` | Insufficient available quota（可用配额不足） | 同上 |
| 腾讯云 | `FailedOperation.ResourcePackExhausted` | 资源包余量已用尽，请充值或开启后付费 | <https://cloud.tencent.com/document/api/866/34937>、<https://cloud.tencent.com/document/product/866/33528> |
| 腾讯云 | `FailedOperation.CountLimitError` | 今日次数达到限制 | <https://cloud.tencent.com/document/product/866/33528> |
| 腾讯云 | `LimitExceeded` | 超过配额限制 | 同上 |
| 腾讯云 | `ResourceUnavailable.ResourcePackageRunOut` | 账号资源包耗尽 | <https://cloud.tencent.com/document/api/866/34937>、<https://cloud.tencent.com/document/product/866/33528> |

明确**不切换**的错误（未核实为可切换硬额度耗尽，或属于不应切换类型）：

- 百度：`18`（QPS 限频，临时性）、`4`（服务集群容量限制，建议重试）、`6`（未开通/无权限）、`110`/`111`（令牌失效，仍由 S2 在百度适配器内最多刷新重试一次）、`missing_config`、参数/响应异常与网络错误。
- 腾讯云：`RequestLimitExceeded*`（频率限制）、`FailedOperation.UnOpenError`（服务未开通）、`AuthFailure*` / `UnauthorizedOperation`（鉴权/权限）、`ResourceUnavailable.InArrears` / `FailedOperation.ArrearsError` / `FailedOperation.ServiceStopArrears`（账号欠费，按账号级问题不自动换产品）、`ResourceInsufficient`（描述较宽泛未核实）、`ResourcesSoldOut.ChargeStatusException`（计费状态异常）、`invalid_response`、参数/响应异常与网络错误。
- 取消、超时、空结果、主备相同、服务商忽略取消后的迟到结果均不触发备用；每个任务最多切换一次，备用失败立即结束；离线/无网络错误不会触发云端备用。

补充说明：

- 免费额度用完后服务商可能直接按量计费，不一定返回上述错误码，因此程序**不承诺“额度用尽即切换”**；调用次数日志也不能替代服务商账单。
- 备用接口启用/变更前展示接收方与可能的额外费用；跨服务商备用须用户明确同意再次上传图片；导入配置时未经本机确认的跨服务商备用保持关闭。
- 本清单核验自官方错误码页面，真实账号下各错误码的触发条件、欠费/资源包策略与计费行为仍未实测（见第 5 节）。

## 5. 未验证项与缺口（待账号/环境实测）

以下项目无法在无真实账号、无密钥的环境下核实，明确标记为**待验证**，不得视为已通过：

1. **真实账号开通与权限**：未登录用户的百度智能云/腾讯云控制台，未验证各账号是否已开通文字识别、是否具备对应产品权限、是否欠费或受限。
2. **真实云端请求与计费**：全部自动化测试使用模拟 HTTP 响应；未对真实计费、免费额度、资源包共享规则、超额计费与实际账单进行实测。目录与界面只注明“以账号实际为准”，不写死额度数字。
3. **腾讯云老客户续费限制**：`GeneralBasicOCR` 与 `GeneralFastOCR` 在官方 API 概览中列于“仅老客户续费相关接口”；新账号是否可开通/调用尚未实测，界面与目录已标“待账号实测”。如账号不可用，应在设置中改选 `GeneralAccurateOCR`。
4. **腾讯云“验证凭据”空图片最小请求**：官方未提供独立令牌校验接口；`ImageBase64=""` 的实际线上返回码（如具体参数/解码错误码）及是否计入调用次数/计费未实测。当前逻辑只把 `AuthFailure*` / `UnauthorizedOperation` / 响应格式异常判为凭据失败，其它业务错误视为鉴权已通过、但明确提示“未执行识别”，且不标记接口测试通过。
5. **腾讯云语言参数细节**：`GeneralAccurateOCR` 的 `ConfigID=MulOCR` 多语种与 `GeneralBasicOCR` 的 `LanguageType` 完整枚举未逐项实测；本工具首版固定只发送默认通用参数（`GeneralBasicOCR` 发送 `auto`），不提供任意参数入口。`GeneralFastOCR` 请求参数表未列出 `LanguageType`，故不发送该参数。
6. **百度智能云产品权限与计费子项**：官方文档已核对端点与主要参数/响应字段，但账号级应用权限、各产品价格与免费额度未在控制台逐一确认。
7. **控制台/浏览器交互**：设置页“计费说明”“产品文档”按钮只验证了链接来自目录且在代码中通过系统默认浏览器打开，未逐一进行真实浏览器页面可达性测试。
8. **多显示器/DPI 与真实识别效果**：R2 未改动截图与结果窗交互；真实图片在 7 个产品上的识别精度、速度、坐标效果未做跨账号对比。
9. **R3 真实备用切换与费用**：未使用真实账号触发百度 17/19/216604 或腾讯云额度/资源包错误码来验证线上切换、实际计费与备用结果；仅通过模拟 HTTP/Provider 验证切换规则、取消拦截、最多一次与日志统计。跨服务商“再次上传”确认与费用提示已在设置保存/导入摘要中实现并由自动化/隔离 UI 冒烟覆盖，真实账号额度状态仍需实测。
10. **v1.4.0 进度提示实时观感**：进度窗口的显示阶段/取消/重试由单元测试与 STA 窗口测试覆盖；真实云端慢请求下 300ms/2s/8s 阈值、跨显示器定位与“不抢焦点”建议在真机账号环境复测（默认关闭以保持静默）。

## 6. 维护约定

- 官方文档或控制台核验更新时，同时更新 `OcrProfileCatalog.cs`、本文件与本文件中的核验日期，并运行 `dotnet test OCRPlus.sln -c Release` 确认目录/请求白名单/测试状态测试通过。
- 新增加候选产品前，必须先确认其官方文档中的名称、端点/Action、版本、地域、允许参数、响应字段、权限与计费范围；无法确认的必须标为待验并记录缺口。
- 不得在源码或界面中硬编码免费额度数值（例如“1000 次”），不得假设不同产品独享额度。
- 产品能力、参数白名单变化会改变测试状态键（`OcrTestStatusStore.BuildKey`），旧测试状态自动失效，需要重新“测试此接口”。