# OCR+ 离线 OCR 组件安装说明（v1.6.0 / F5b，v1.6.1 支持程序内下载与卸载）

离线 OCR 是**独立可选组件**：不安装时基础版 OCRPlus.exe 仍可单文件正常启动和使用云端 OCR；安装后可在设置中选择「本地 OCR（离线）」进行本机识别，无需云端凭据、不上传图片。

## 组件包

组件包文件名：`OCRPlus-offline-ocr-1.0.0.zip`

解压后得到 `offline-ocr/` 目录：

```text
offline-ocr/
├── component.json                 # 组件清单：schema/apiVersion/componentVersion/文件大小与 SHA-256
├── models/
│   ├── PP-OCRv6_det_small.onnx    # 文本检测模型
│   ├── PP-OCRv6_rec_small.onnx    # 文本识别模型
│   └── ch_ppocr_mobile_v2.0_cls_mobile.onnx # 方向分类模型（PP-OCRv4）
├── runtime/
│   ├── msvcp140.dll
│   ├── msvcp140_1.dll
│   ├── vcruntime140.dll
│   └── vcruntime140_1.dll
├── LICENSE-RapidOCR.txt           # RapidOCR Apache-2.0
├── MODEL_LICENSES.md              # PaddleOCR/模型归属与 Apache-2.0 声明
├── LICENSE-ONNXRuntime.txt        # ONNX Runtime MIT
├── ThirdPartyNotices-ONNXRuntime.txt
├── NOTICE-MSVC-Runtime.txt
└── README.txt
```

- 组件版本：`1.0.0`；接口版本 `apiVersion = 1`；最低应用版本 `1.6.0`。
- 模型 SHA-256 固定校验（程序内置期望值 + `component.json`）：
  - `PP-OCRv6_det_small.onnx`：`090f04abcd9d9a7498bc4ebf677e4cb9bdce1fe4197ddb7e529f1ef44e1ff94f`
  - `PP-OCRv6_rec_small.onnx`：`6f327246b50388f3c176ae304bd95767ea6dc0c9ae92153ef8cbe210b3c14884`
  - `ch_ppocr_mobile_v2.0_cls_mobile.onnx`：`e47acedf663230f8863ff1ab0e64dd2d82b838fceb5957146dab185a89d6215c`
- 三个模型合计约 30.28 MiB。ONNX Runtime 运行时已随单文件基础版打包，组件只需要模型、运行库和许可文件。

## 程序内下载安装 / 卸载（v1.6.1+，需联网）

1. 打开设置 → OCR 识别 → 服务商选择「本地 OCR（离线）」。
2. 点击「下载并安装组件」：程序从 GitHub 仓库 `ZLlier/OCR-Plus` 的 Release 最新版下载 `OCRPlus-offline-ocr-1.0.0.zip`（`https://github.com/ZLlier/OCR-Plus/releases/latest/download/OCRPlus-offline-ocr-1.0.0.zip`）；下载中按钮变为「取消下载」，可取消。
3. 下载完成后程序把 zip 解压到目标目录同级暂存目录，校验 `component.json` 版本、3 个模型 SHA-256、许可与运行库，再安装到 `OCRPlus.exe` 同级 `offline-ocr\`（exe 目录不可写时为 `%APPDATA%\OCRPlus\offline-ocr\`）；校验失败不会破坏已有组件。
4. 安装成功后点击「验证组件」「测试本地组件」确认，再保存设置。
5. 点击「卸载组件」并确认后，程序释放本地 OCR 模型会话并删除 `offline-ocr\` 文件夹；基础版可继续启动，不会删除配置。
6. 下载地址可用环境变量 `OCRPLUS_OFFLINE_COMPONENT_URL` 覆盖（镜像/内网/测试）；正式发布时需在 GitHub Release 上传 `OCRPlus-offline-ocr-1.0.0.zip` 资产。GitHub 访问不稳定时会提示下载失败，仍可使用下方离线安装方式。

## 安装（离线手动）

1. 退出正在运行的 OCR+（托盘图标右键 → 退出）。（也可在设置页点「下载并安装组件」，见上一节。）
2. 把 `OCRPlus-offline-ocr-1.0.0.zip` 解压到 `OCRPlus.exe` 所在目录，确保得到同级 `offline-ocr\` 文件夹（不要重命名）。
   - 若程序目录不可写、配置回退到 `%APPDATA%\OCRPlus`，也可将 `offline-ocr\` 放到 `%APPDATA%\OCRPlus\offline-ocr\`。
3. 启动 OCR+ → 托盘右键「设置…」→ OCR 识别 → 服务商选择「本地 OCR（离线）」。
4. 点击「验证组件」：程序检查 `component.json` 的版本/文件清单并计算模型 SHA-256（不加载模型、不联网）。
5. 点击「测试本地组件」：使用内置文字样图执行一次本机识别（无网络、无费用）。通过后可保存设置（本地 OCR 不强制测试门禁，但建议测试确认组件完整）。
6. 选择本地 OCR 作为默认/截图/剪贴板接口并「保存并应用」。升级已有配置不会改变原服务商，只有手动选择本地 OCR 才会切换。

## 卸载

- 程序内：设置页本地 OCR 面板点击「卸载组件」并确认，程序释放模型会话后删除 `offline-ocr\` 文件夹（支持运行中卸载）。
- 手动：关闭 OCR+ 后删除 `offline-ocr\` 文件夹即可。

基础版单文件 exe 不受影响，仍可正常启动并使用云端 OCR；若配置仍指向本地 OCR，触发识别时会显示本地错误提示（不会自动上传图片或切换云端）。

## 行为与限制

- **只在本机识别**：本地 OCR 不包含任何网络调用，不需要 API Key；缺少组件、组件版本不兼容、文件损坏、可用内存不足或识别失败时只返回本地错误，且本地错误不会触发云端备用接口。
- **按需加载**：未选择本地 OCR 或未验证/测试/识别时不读取模型、不加载 ONNX 会话；切换回云端服务商或退出程序时释放模型会话。
- **联网翻译确认**：本地 OCR 结果在发起翻译前，默认会明确提示目标翻译服务商（百度翻译/腾讯云机器翻译）并请求确认；拒绝后保留原文，不发送翻译请求。设置页「翻译」区可关闭「本地 OCR 结果翻译前提示目标服务商并确认」（默认开启）；关闭后视为已同意直接发送原文到当前所选翻译服务商，不再每次弹窗。翻译仍由所选云端翻译服务完成，需要网络与对应凭据。
- **与 F5a 评测配置一致**：检测模型输入长边上限 960（`Det.limit_type=max`、`Det.limit_side_len=960`），其余参数见 `docs/offline-ocr-evaluation.md`。
- **语言**：PP-OCRv6 small 内置中英文与常见标点字符表；不保证其它语种/手写/旋转/复杂表格。

## 许可与再分发

- RapidOCR 3.10.1 代码与自带模型：Apache-2.0（见 `LICENSE-RapidOCR.txt`；模型权重版权归百度/PaddleOCR 权利人，见 `MODEL_LICENSES.md`）。
- ONNX Runtime 1.32.0：MIT（见 `LICENSE-ONNXRuntime.txt` 与 `ThirdPartyNotices-ONNXRuntime.txt`）。
- MSVC 运行库：Microsoft Visual C++ Redistributable（见 `NOTICE-MSVC-Runtime.txt`）。
- 正式发布前请项目方复核第三方许可与再分发条款；本文件不构成法律意见。

## 维护者：构建组件包

仓库 `scripts/build-offline-component.ps1` 用于生成 `offline-ocr/` 与 zip：

```powershell
# 已有本地模型与 VC 运行库时（离线构建）
powershell -ExecutionPolicy Bypass -File scripts\build-offline-component.ps1 `
  -ModelSource D:\path\to\models `
  -RuntimeSource D:\path\to\vc-runtime-dlls `
  -OutDir dist\offline-ocr `
  -ZipPath dist\OCRPlus-offline-ocr-1.0.0.zip

# 允许联网时省略 -ModelSource，脚本会从 RapidOCR 注册的 ModelScope 固定 URL 下载并校验 SHA-256
powershell -ExecutionPolicy Bypass -File scripts\build-offline-component.ps1 `
  -RuntimeSource D:\path\to\vc-runtime-dlls `
  -OutDir dist\offline-ocr
```

- `-ModelSource` 目录需包含 3 个与清单同名的 `.onnx` 文件；脚本校验文件大小与 SHA-256，不符即失败。
- `-RuntimeSource` 目录需包含 `msvcp140.dll`、`msvcp140_1.dll`、`vcruntime140.dll`、`vcruntime140_1.dll`（建议从 Microsoft 官方 `vc_redist.x64.exe` 或 Visual Studio 可再分发目录获取）。
- 脚本从 `docs/offline-ocr-component/` 复制许可文件，生成 `component.json`（列出所有文件大小与 SHA-256）并可选打包 zip（解压得到 `offline-ocr/` 目录）。