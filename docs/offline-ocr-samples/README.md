# F5a 离线 OCR 固定评测样本

本目录包含 **60 张无敏感信息的合成截图** 与固定参考文本，用于 `F5a` 离线 OCR 技术验证（`docs/offline-ocr-evaluation.md`）。

## 来源与校对

- 用户确认“你自己搞样本吧我不整”，样本全部由 `render_samples.py` 程序化渲染，不使用任何真实用户截图或真实凭据；文本为虚构内容。
- 图片统一为 **1920×1080**（按需求“常规截图以不超过 1920×1080 为准”取上界），共 6 组、每组 10 张：
  - `chinese`：中文（界面卡片/通知/段落，20–27px）
  - `english`：英文（Segoe UI / Arial / Calibri / Georgia，19–28px）
  - `mixed`：中英混排（含快捷键、接口名、路径与数字，20–26px）
  - `small`：小字号（11–13px 设置/说明/错误文本）
  - `dark`：深色界面（终端/IDE/聊天/深色卡片，16–20px）
  - `multiline`：多行文本（5–9 行段落/列表，18–20px）
- 校对方式：渲染脚本逐行断言文本宽度不超过内容区宽度、总高度不越界；渲染完成后按组生成联系表，本次执行者逐组人工检查 60 张图片，无裁切、重叠、缺字或装饰元素遮挡文字。参考文本即渲染源文本，逐行一一对应。**未由第三方人工校对**。
- 这些是合成样本，不等同于真实桌面截图（无照片、复杂背景、手写、旋转、低对比度等复杂场景）；该限制已在评估报告中明确列出。

## 参考文本与评分口径

- 固定参考文本见 `reference.json`，每张图片记录 `id / group / file / width / height / reference / sha256 / fonts / font_sizes_px`。
- 规范化按需求执行：统一换行为 `\n`；逐行去掉行尾空白；**保留大小写、标点和内部空格**；换行保留并计入参考字符总数。
- 字符错误率（CER）= 所有样本的编辑距离（Unicode 字符级 Levenshtein）总和 ÷ 参考字符总数。总体与分组分别计算；不得剔除困难样本。

## 固定性与校验

- 60 张 PNG 的总大小约 2.0 MiB；`reference.json` 中记录每张 PNG 的 SHA-256。
- 变更任何样本或参考文本都必须同步更新 `reference.json`，并视为新的样本集重新评估，不能沿用本报告结论。
- 参考字符总数：7789（含换行）。

## 复现

渲染样本（Windows 字体 + Pillow 13.0.0）：

```powershell
python -m venv .venv
.venv\Scripts\python.exe -m pip install pillow==13.0.0
.venv\Scripts\python.exe render_samples.py .
```

重新运行评测（独立原型环境，不修改主程序依赖）：

```powershell
.venv\Scripts\python.exe -m pip install rapidocr==3.10.1 onnxruntime==1.32.0 pillow==13.0.0
.venv\Scripts\python.exe evaluate.py . results.json --offline --limit-type max --limit-side-len 960
```

说明：

- `evaluate.py` 使用 RapidOCR 3.10.1 的 onnxruntime 引擎与随包自带的 3 个 ONNX 模型；`--offline` 会安装 Python audit hook 禁止进程内 socket/DNS/HTTP 访问，并将代理指向不可用地址。
- 本次评测中 `evaluate.py` 通过 RapidOCR 内部懒惰加载入口分别计时 3 个 ONNX 会话的首次加载；在正式集成原型（F5b）中应使用公开 API/自建会话加载。
- 不同 Pillow/字体版本渲染像素可能略有差异；以本目录 PNG 与 `reference.json` 的 SHA-256 为准。
- 详细逐样本结果见 `docs/offline-ocr-results.json`（所选配置的第 1 次完整运行）。