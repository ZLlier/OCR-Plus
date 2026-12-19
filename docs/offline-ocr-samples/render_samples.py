# -*- coding: utf-8 -*-
"""Render fixed synthetic OCR evaluation screenshots (F5a).

The reference text for each image is exactly the list of rendered text lines;
the renderer asserts every line fits inside its content area so no clipping occurs.
Requires Windows fonts + Pillow.
"""
from __future__ import annotations

import hashlib
import json
import sys
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

OUT_DIR = Path(sys.argv[1]) if len(sys.argv) > 1 else Path("samples")

FONT_FILES = {
    "yahei": "C:/Windows/Fonts/msyh.ttc",
    "yahei-bold": "C:/Windows/Fonts/msyhbd.ttc",
    "simsun": "C:/Windows/Fonts/simsun.ttc",
    "simhei": "C:/Windows/Fonts/simhei.ttf",
    "deng": "C:/Windows/Fonts/Deng.ttf",
    "deng-bold": "C:/Windows/Fonts/Dengb.ttf",
    "segoe": "C:/Windows/Fonts/segoeui.ttf",
    "segoe-bold": "C:/Windows/Fonts/segoeuib.ttf",
    "arial": "C:/Windows/Fonts/arial.ttf",
    "arial-bold": "C:/Windows/Fonts/arialbd.ttf",
    "calibri": "C:/Windows/Fonts/calibri.ttf",
    "calibri-bold": "C:/Windows/Fonts/calibrib.ttf",
    "georgia": "C:/Windows/Fonts/georgia.ttf",
    "georgia-bold": "C:/Windows/Fonts/georgiab.ttf",
    "consolas": "C:/Windows/Fonts/consola.ttf",
    "consolas-bold": "C:/Windows/Fonts/consolab.ttf",
}
FONT_LABELS = {
    "yahei": "Microsoft YaHei", "yahei-bold": "Microsoft YaHei Bold",
    "simsun": "SimSun", "simhei": "SimHei", "deng": "DengXian", "deng-bold": "DengXian Bold",
    "segoe": "Segoe UI", "segoe-bold": "Segoe UI Bold",
    "arial": "Arial", "arial-bold": "Arial Bold",
    "calibri": "Calibri", "calibri-bold": "Calibri Bold",
    "georgia": "Georgia", "georgia-bold": "Georgia Bold",
    "consolas": "Consolas", "consolas-bold": "Consolas Bold",
}
_font_cache: dict[tuple[str, int], ImageFont.FreeTypeFont] = {}


def get_font(key: str, size: int) -> ImageFont.FreeTypeFont:
    cache_key = (key, size)
    if cache_key not in _font_cache:
        _font_cache[cache_key] = ImageFont.truetype(FONT_FILES[key], size)
    return _font_cache[cache_key]


def bold_variant(key: str) -> str:
    return key + "-bold" if (key + "-bold") in FONT_FILES else key


# Each sample: group, id, layout, theme, width/height, fonts/sizes, accent, lines
# line tuple: (style, text) where style in title/body/muted/code
SAMPLES: list[dict] = []


def add(group, sid, lines, *, layout="window", theme="light", w=1920, h=1080,
        body_font="yahei", title_font="yahei-bold", code_font="consolas",
        body_size=20, title_size=26, code_size=18, accent="#2563EB",
        bg=None, panel=None, line_spacing=1.62):
    SAMPLES.append(dict(group=group, id=sid, lines=lines, layout=layout, theme=theme,
                        w=w, h=h, body_font=body_font, title_font=title_font,
                        code_font=code_font, body_size=body_size, title_size=title_size,
                        code_size=code_size, accent=accent, bg=bg, panel=panel,
                        line_spacing=line_spacing))


# ---------------- Chinese (10) ----------------
CN_FONTS = ["yahei", "simsun", "deng"]
CN_ACCENTS = ["#2563EB", "#0F766E", "#7C3AED", "#C2410C", "#BE123C", "#0369A1", "#4D7C0F", "#9333EA", "#B45309", "#0E7490"]
add("chinese", "chinese_01", [
    ("title", "项目周报摘要"),
    ("body", "本周完成了界面调整、配置迁移与自动化测试。"),
    ("body", "下周计划处理历史记录导出问题，并补充异常提示。"),
    ("body", "负责人：林晓舟 日期：2026年12月19日"),
], layout="window", body_font=CN_FONTS[0], accent=CN_ACCENTS[0])
add("chinese", "chinese_02", [
    ("title", "天气提醒"),
    ("body", "今日多云转晴，最高气温 12℃，夜间最低 3℃。"),
    ("body", "北风三到四级，外出请注意添衣并携带雨具。"),
], layout="dialog", body_font=CN_FONTS[1], accent=CN_ACCENTS[1], body_size=21, title_size=27)
add("chinese", "chinese_03", [
    ("body", "城市图书馆新馆于本月正式开放，设有阅览区、自习室和儿童活动空间。"),
    ("body", "开放时间为每日九点至二十一点，读者可凭身份证免费办理借阅证。"),
    ("body", "馆方提醒，闭馆前半小时停止入馆，请合理安排出行时间。"),
], layout="panel", body_font=CN_FONTS[2], accent=CN_ACCENTS[2], body_size=21)
add("chinese", "chinese_04", [
    ("title", "通知与权限"),
    ("body", "允许应用在后台运行，并在启动时恢复上次打开的页面。"),
    ("body", "关闭后将不再接收消息提醒，直到下次手动打开应用。"),
    ("body", "修改此设置不会影响已经保存的本地数据。"),
], layout="window", body_font=CN_FONTS[0], accent=CN_ACCENTS[3], body_size=20)
add("chinese", "chinese_05", [
    ("body", "张明：下午的评审会改到三点半，会议室还是三楼东侧。"),
    ("body", "李悦：收到，我会提前把测试报告发到群里。"),
    ("body", "张明：好的，记得附上最新的性能数据，谢谢。"),
], layout="dialog", body_font=CN_FONTS[1], accent=CN_ACCENTS[4], body_size=21)
add("chinese", "chinese_06", [
    ("title", "便携式蓝牙音箱"),
    ("body", "支持蓝牙 5.3 连接，内置 4000mAh 电池。"),
    ("body", "连续播放约 12 小时，充电时间约 2.5 小时。"),
    ("body", "防护等级 IPX5，重量 420 克，提供一年有限保修。"),
], layout="panel", body_font=CN_FONTS[2], accent=CN_ACCENTS[5], body_size=20)
add("chinese", "chinese_07", [
    ("title", "保存失败"),
    ("body", "无法写入配置文件，请检查目标文件夹是否具有写入权限。"),
    ("body", "你可以重试，或选择其他位置保存后再手动导入。"),
], layout="dialog", body_font=CN_FONTS[0], accent=CN_ACCENTS[6], body_size=21, title_size=27)
add("chinese", "chinese_08", [
    ("body", "清晨的河面浮着一层薄雾，岸边的柳枝在微风里轻轻摆动。"),
    ("body", "远处传来几声船笛，码头上的工人开始整理缆绳和木箱。"),
    ("body", "太阳升起以后，街道渐渐热闹起来，早点铺子飘出淡淡的热气。"),
], layout="window", body_font=CN_FONTS[1], accent=CN_ACCENTS[7], body_size=21)
add("chinese", "chinese_09", [
    ("title", "行程安排"),
    ("body", "第一天：抵达杭州，入住西湖附近酒店，傍晚自由活动。"),
    ("body", "第二天：参观博物馆与灵隐寺，下午乘船游览湖区。"),
    ("body", "第三天：早餐后返回，预计中午十二点到达车站。"),
], layout="panel", body_font=CN_FONTS[2], accent=CN_ACCENTS[8], body_size=20)
add("chinese", "chinese_10", [
    ("title", "番茄鸡蛋面"),
    ("body", "准备两个番茄、三个鸡蛋和适量面条，番茄切块备用。"),
    ("body", "热锅倒油炒散鸡蛋盛出，再下番茄翻炒出汁并加水煮开。"),
    ("body", "放入面条煮熟，加入炒好的鸡蛋，最后用盐和葱花调味。"),
], layout="window", body_font=CN_FONTS[0], accent=CN_ACCENTS[9], body_size=20)

# ---------------- English (10) ----------------
EN_FONTS = ["segoe", "arial", "calibri", "georgia"]
add("english", "english_01", [
    ("title", "Weekly Update"),
    ("body", "The new settings page is ready for review."),
    ("body", "Please verify the keyboard shortcuts and export flow."),
    ("body", "Send feedback by Friday so we can plan the next release."),
], body_font=EN_FONTS[0], body_size=21, title_size=28, accent="#2563EB")
add("english", "english_02", [
    ("body", "Your backup finished successfully at 09:42 UTC."),
    ("body", "12 files were updated and 0 conflicts were found."),
    ("body", "Open the activity log to inspect each processed document."),
], layout="dialog", body_font=EN_FONTS[1], body_size=21, accent="#0F766E")
add("english", "english_03", [
    ("title", "Connection Problem"),
    ("body", "Connection timed out while contacting the update service."),
    ("body", "Check your network connection and try again in a few minutes."),
    ("body", "Your existing settings have not been changed."),
], layout="panel", body_font=EN_FONTS[2], body_size=22, title_size=28, accent="#C2410C")
add("english", "english_04", [
    ("body", "Remote teams often rely on short written updates to stay aligned."),
    ("body", "A clear summary should mention decisions, open questions, and next steps."),
    ("body", "Keeping each note concise makes it easier for others to respond."),
], body_font=EN_FONTS[3], body_size=21, accent="#7C3AED")
add("english", "english_05", [
    ("body", "Order #A-2048 has been shipped via standard delivery."),
    ("body", "Estimated arrival: December 21, between 10:00 and 14:00."),
    ("body", "You can track the parcel from the Orders page at any time."),
], layout="dialog", body_font=EN_FONTS[0], body_size=21, accent="#0369A1")
add("english", "english_06", [
    ("title", "Password Reminder"),
    ("body", "Use a unique passphrase for every account you create."),
    ("body", "Never share verification codes with anyone, even support staff."),
    ("body", "Enable two-factor authentication whenever the service offers it."),
], layout="panel", body_font=EN_FONTS[1], body_size=20, title_size=27, accent="#BE123C")
add("english", "english_07", [
    ("body", "Light rain is expected across the coast tomorrow morning."),
    ("body", "Winds will remain gentle, with a high of 18 degrees Celsius."),
    ("body", "Drivers should allow extra time for the morning commute."),
], body_font=EN_FONTS[2], body_size=22, accent="#0E7490")
add("english", "english_08", [
    ("title", "Exporting Settings"),
    ("body", "To export a configuration, open Settings and choose Export."),
    ("body", "Select whether credentials should be included, then enter a password."),
    ("body", "The resulting file can be imported on another computer."),
], layout="dialog", body_font=EN_FONTS[0], body_size=20, title_size=27, accent="#4D7C0F")
add("english", "english_09", [
    ("title", "Design Review Notes"),
    ("body", "The layout should keep actions close to the content they affect."),
    ("body", "Avoid placing important controls below long scrollable regions."),
    ("body", "We will test the updated dialog at 100% and 150% scaling."),
], layout="panel", body_font=EN_FONTS[3], body_size=20, title_size=27, accent="#9333EA")
add("english", "english_10", [
    ("body", "Ocean currents move heat from the tropics toward the poles."),
    ("body", "Changes in water temperature can influence weather patterns far inland."),
    ("body", "Scientists use drifting sensors to collect long-term measurements."),
], body_font=EN_FONTS[0], body_size=21, accent="#B45309")

# ---------------- Mixed Chinese/English (10) ----------------
add("mixed", "mixed_01", [
    ("body", "按 Ctrl+Enter 复制当前内容并关闭窗口。"),
    ("body", "需要重新识别时，点击 Repeat 按钮或使用快捷键。"),
], layout="dialog", body_size=21, accent="#2563EB")
add("mixed", "mixed_02", [
    ("title", "OCR 设置"),
    ("body", "默认引擎：PaddleOCR PP-OCRv6（ONNX Runtime CPU）"),
    ("body", "输出格式：纯文本 UTF-8，保留标点与大小写。"),
    ("body", "离线模式下不会上传图片到云端服务。"),
], layout="window", body_size=20, title_size=26, accent="#0F766E")
add("mixed", "mixed_03", [
    ("body", "打开 config.json 后，将 EnableHistory 设置为 true。"),
    ("body", "保存文件并重启 OCRPlus.exe，修改即可生效。"),
], layout="panel", body_size=21, accent="#7C3AED")
add("mixed", "mixed_04", [
    ("body", "今天的 stand-up 会议改到 10:30，会议链接已更新。"),
    ("body", "请提前查看 Jira 看板上的 task 列表并更新进度。"),
], layout="dialog", body_size=21, accent="#C2410C")
add("mixed", "mixed_05", [
    ("body", "This update adds undo support (Ctrl+Z) for merged lines."),
    ("body", "新增“撤销合并”按钮，可恢复合并前的换行。"),
], layout="window", body_size=20, accent="#BE123C")
add("mixed", "mixed_06", [
    ("body", "调用 OcrService.StartAsync 时传入 PNG 字节与场景路由。"),
    ("body", "若主接口返回额度错误，最多切换一次 fallback。"),
], layout="panel", body_size=20, accent="#0369A1")
add("mixed", "mixed_07", [
    ("body", "Version 1.5.0 已修复窗口高度不足导致的按钮裁切。"),
    ("body", "请在 Settings → About 中查看完整更新日志。"),
], layout="dialog", body_size=20, accent="#4D7C0F")
add("mixed", "mixed_08", [
    ("body", "API 请求失败（HTTP 429）：请稍后重试或检查配额。"),
    ("body", "错误码 RateLimitExceeded 不会触发备用接口切换。"),
], layout="window", body_size=20, accent="#9333EA")
add("mixed", "mixed_09", [
    ("body", "打开 README.md，搜索“离线 OCR”章节并阅读说明。"),
    ("body", "示例命令：dotnet build OCRPlus.sln -c Release"),
], layout="panel", body_size=20, accent="#B45309")
add("mixed", "mixed_10", [
    ("body", "邮箱里收到一封主题为 Project Plan 的会议邀请。"),
    ("body", "请确认附件中的 budget_v2.xlsx 是否为最新版本。"),
], layout="dialog", body_size=21, accent="#0E7490")

# ---------------- Small font (10) ----------------
add("small", "small_01", [
    ("title", "常规设置"),
    ("body", "启动时恢复上次会话，并在后台保持托盘图标可见。"),
    ("body", "保存历史记录前请确认存储位置具有写入权限。"),
    ("body", "自动复制功能默认开启，可在高级选项中单独关闭。"),
    ("body", "更改语言或主题后，部分界面需要重新打开才能生效。"),
], layout="window", body_size=12, title_size=14, accent="#2563EB")
add("small", "small_02", [
    ("title", "隐私与数据"),
    ("body", "诊断日志默认关闭，开启后仅记录操作类型、耗时和错误码。"),
    ("body", "日志不会包含识别文本、原文、译文或 API 密钥。"),
    ("body", "历史记录使用 Windows DPAPI 加密，仅当前用户可解密。"),
    ("body", "清空历史记录会同时删除临时文件与备份文件。"),
], layout="dialog", body_size=11, title_size=13, accent="#0F766E")
add("small", "small_03", [
    ("body", "快捷键冲突时，保存操作会失败并恢复之前的注册状态。"),
    ("body", "留空某个热键输入框即可禁用对应动作，不影响托盘入口。"),
    ("body", "修改热键后无需重启程序，新的组合键会立即生效。"),
], layout="panel", body_size=12, accent="#7C3AED")
add("small", "small_04", [
    ("body", "更新检查：当前版本已是最新，无需下载额外组件。"),
    ("body", "上次检查时间：2026-12-19 09:30，检查结果：正常。"),
    ("body", "如需手动安装，请先退出正在运行的程序再替换可执行文件。"),
    ("body", "配置文件位于程序目录，迁移时请连同加密数据一并备份。"),
], layout="window", body_size=11, accent="#C2410C")
add("small", "small_05", [
    ("body", "无法连接翻译服务，请确认网络状态后重试当前请求。"),
    ("body", "原文已经保留在窗口中，你可以复制原文或稍后重新翻译。"),
    ("body", "翻译失败不会影响已完成的 OCR 结果，也不会重复写入历史。"),
], layout="dialog", body_size=12, accent="#BE123C")
add("small", "small_06", [
    ("body", "接口名称：百度通用文字识别（标准版） 状态：可用"),
    ("body", "平均耗时：842 毫秒 最近调用：今天 09:28:16"),
    ("body", "本月已用：126 次 剩余额度请以服务商控制台为准"),
], layout="panel", body_size=11, accent="#0369A1")
add("small", "small_07", [
    ("body", "第一次使用请先在设置中填写服务商凭据并完成接口测试。"),
    ("body", "测试通过之前无法保存新的默认接口或场景接口配置。"),
    ("body", "测试仅验证所选产品，不会自动触发备用接口或识别请求。"),
], layout="window", body_size=13, accent="#4D7C0F")
add("small", "small_08", [
    ("body", "截图后会先隐藏本程序的结果窗、翻译窗和进度窗。"),
    ("body", "等待窗口合成刷新完成，再抓取当前屏幕区域的内容。"),
    ("body", "如果显示器布局或缩放发生变化，需要重新框选识别区域。"),
], layout="dialog", body_size=11, accent="#9333EA")
add("small", "small_09", [
    ("body", "进度提示在识别超过三百毫秒后出现，完成时会自动消失。"),
    ("body", "耗时超过两秒时显示当前产品与已用时间，并允许取消。"),
    ("body", "重试会复用内存中的图片，取消后不会显示迟到的结果。"),
], layout="panel", body_size=12, accent="#B45309")
add("small", "small_10", [
    ("body", "导出配置时可选择是否包含 API 密钥，包含密钥必须设置密码。"),
    ("body", "导入配置会提示将要应用的选项，确认后才会替换当前设置。"),
    ("body", "历史记录数据不会进入导出包，也不会写入诊断日志文件。"),
], layout="window", body_size=12, accent="#0E7490")

# ---------------- Dark UI (10) ----------------
add("dark", "dark_01", [
    ("body", "Build completed successfully in 4.2s"),
    ("body", "0 errors, 2 warnings, 148 tests passed"),
    ("body", "Artifacts written to output/release/win-x64"),
], layout="terminal", theme="dark", body_font="consolas", code_font="consolas",
    body_size=18, accent="#22C55E", bg="#0F172A", line_spacing=1.65)
add("dark", "dark_02", [
    ("body", "终端会话已连接到本地服务。"),
    ("body", "正在加载模型：PP-OCRv6_det_small.onnx"),
    ("body", "加载完成，开始处理待识别的截图。"),
], layout="window", theme="dark", body_font="yahei", body_size=20,
    accent="#38BDF8", bg="#111827", panel="#1E293B")
add("dark", "dark_03", [
    ("body", "陈默：今晚的版本已经打包，麻烦帮忙做一次回归。"),
    ("body", "王宁：好的，我先检查设置页和历史记录的交互。"),
    ("body", "陈默：重点看一下关闭历史时的提示，以及重启后的数据。"),
], layout="dialog", theme="dark", body_font="yahei", body_size=19,
    accent="#A78BFA", bg="#0B1220", panel="#151F32")
add("dark", "dark_04", [
    ("code", "const timeout = 15000;"),
    ("code", "if (!request.IsCurrent(id)) return;"),
    ("code", "logger.Info(\"ocr done\", elapsedMs);"),
], layout="terminal", theme="dark", body_font="consolas", code_font="consolas",
    body_size=19, code_size=19, accent="#F59E0B", bg="#0B1220", line_spacing=1.65)
add("dark", "dark_05", [
    ("body", "Settings saved. 正在重新注册全局热键……"),
    ("body", "Hotkey F4 registered successfully."),
    ("body", "Hotkey Shift+F4 registered successfully."),
], layout="window", theme="dark", body_font="yahei", body_size=19,
    accent="#34D399", bg="#18181B", panel="#232327")
add("dark", "dark_06", [
    ("body", "网络已断开，离线识别模式已启用。"),
    ("body", "图片只在本机处理，不会上传到云端。"),
    ("body", "本地模型版本：PP-OCRv6 small（Apache-2.0）"),
], layout="dialog", theme="dark", body_font="yahei", body_size=19,
    accent="#FBBF24", bg="#121212", panel="#1E1E1E")
add("dark", "dark_07", [
    ("body", "Connection lost. Retrying in 5 seconds..."),
    ("body", "Attempt 2 of 5 failed: host unreachable."),
    ("body", "Cached data will be used until the network returns."),
], layout="window", theme="dark", body_font="segoe", body_size=20,
    accent="#F87171", bg="#0F172A", panel="#1E293B")
add("dark", "dark_08", [
    ("body", "下载完成：60 张样本已保存到本地目录。"),
    ("body", "正在计算字符错误率并汇总延迟数据。"),
    ("body", "评估结果将写入 docs/offline-ocr-evaluation.md。"),
], layout="dialog", theme="dark", body_font="yahei", body_size=19,
    accent="#60A5FA", bg="#111827", panel="#1F2937")
add("dark", "dark_09", [
    ("body", "$ python evaluate.py --samples docs/offline-ocr-samples"),
    ("body", "loaded 60 samples"),
    ("body", "warmup done, starting benchmark..."),
], layout="terminal", theme="dark", body_font="consolas", code_font="consolas",
    body_size=18, accent="#4ADE80", bg="#1E1E1E", line_spacing=1.65)
add("dark", "dark_10", [
    ("body", "提醒：你有 3 条未读消息（2 条来自项目组）。"),
    ("body", "Project Alpha 的截止日期调整为 12 月 24 日。"),
    ("body", "请在本周内完成 review 并回复确认。"),
], layout="window", theme="dark", body_font="yahei", body_size=19,
    accent="#F472B6", bg="#172033", panel="#22304A")

# ---------------- Multi-line text (10) ----------------
add("multiline", "multiline_01", [
    ("body", "在远程协作中，清晰的文字记录能够减少重复沟通。"),
    ("body", "每次讨论结束后，最好把结论、负责人和完成时间写下来。"),
    ("body", "如果任务发生变化，应及时更新文档并通知相关成员。"),
    ("body", "对于尚未确定的问题，可以单独列出并标注需要谁来确认。"),
    ("body", "简短而具体的描述通常比长篇说明更容易执行。"),
    ("body", "坚持记录几周之后，团队就能积累一份可靠的决策档案。"),
], layout="window", w=1920, h=1080, body_font="yahei", body_size=19, accent="#2563EB")
add("multiline", "multiline_02", [
    ("body", "Good documentation explains not only what the software does, but also why."),
    ("body", "When a decision is written down, future readers can understand the trade-offs."),
    ("body", "Short paragraphs and consistent headings make long pages easier to scan."),
    ("body", "Examples should be realistic, minimal, and safe to share with other people."),
    ("body", "If a document becomes outdated, update it or mark the missing details clearly."),
    ("body", "Clear writing saves time for both the authors and the people who follow them."),
], layout="dialog", w=1920, h=1080, body_font="segoe", body_size=19, accent="#0F766E")
add("multiline", "multiline_03", [
    ("body", "离线 OCR 验证需要固定样本、参考文本和可重复的测量脚本。"),
    ("body", "样本应覆盖中文、英文、中英混排、小字号、深色界面和多行文本。"),
    ("body", "每个分组至少准备 10 张图片，并记录生成方式与校验信息。"),
    ("body", "测试前先预热模型，再统计 P50、P95、峰值内存和组件体积。"),
    ("body", "字符错误率按编辑距离总和除以参考字符总数计算。"),
    ("body", "如果指标没有达标，应在报告中说明原因并提出下一轮验证方案。"),
], layout="panel", w=1920, h=1080, body_size=19, accent="#7C3AED")
add("multiline", "multiline_04", [
    ("body", "周六上午，社区中心将举办旧书交换活动。"),
    ("body", "居民可以携带保存完好的书籍到一楼大厅登记。"),
    ("body", "每本参加交换的书都会获得一张编号卡片。"),
    ("body", "活动开始后，大家可凭卡片挑选自己感兴趣的图书。"),
    ("body", "现场还设置了阅读角，供家长和孩子一起休息。"),
    ("body", "请勿携带杂志、练习册或严重破损的图书入场。"),
    ("body", "活动时间为九点至十二点，无需提前报名。"),
    ("body", "结束后剩余书籍将统一捐赠给社区图书室。"),
], layout="window", w=1920, h=1080, body_font="simsun", body_size=19, accent="#C2410C")
add("multiline", "multiline_05", [
    ("body", "The library will extend its opening hours during the exam period."),
    ("body", "From next Monday, the reading rooms will stay open until midnight."),
    ("body", "Students must bring their ID cards to enter after 10 p.m."),
    ("body", "Group study rooms can be reserved online up to three days in advance."),
    ("body", "Food and drinks are allowed only in the lounge on the ground floor."),
    ("body", "Library staff ask visitors to keep phone calls short and quiet."),
    ("body", "Regular opening hours will resume at the end of the month."),
], layout="dialog", w=1920, h=1080, body_font="arial", body_size=19, accent="#BE123C")
add("multiline", "multiline_06", [
    ("body", "设置页中的每个选项都会在保存前进行校验。"),
    ("body", "如果热键已被其他程序占用，界面会显示具体原因。"),
    ("body", "用户可以修改组合键，也可以清空输入框来禁用该功能。"),
    ("body", "保存失败时，程序会恢复到修改前的配置与热键状态。"),
    ("body", "涉及接口或凭据的更改还需要先通过接口测试。"),
    ("body", "启用备用接口前，程序会提示可能产生的额外费用。"),
    ("body", "所有确认步骤都完成后，新的设置才会真正生效。"),
], layout="panel", w=1920, h=1080, body_font="deng", body_size=19, accent="#0369A1")
add("multiline", "multiline_07", [
    ("body", "导出配置文件时，请先确认当前没有未保存的修改。"),
    ("body", "导出的 JSON 文件包含界面设置、热键和场景路由。"),
    ("body", "默认情况下不会包含 API 密钥，适合直接分享给同事。"),
    ("body", "如果勾选“包含密钥”，必须输入密码并妥善保管导出文件。"),
    ("body", "导入时会显示摘要，包括 OCR 接口、备用策略与历史记录开关。"),
    ("body", "跨服务商的备用接口需要在本机再次确认后才会启用。"),
    ("body", "历史记录保存在独立的 DPAPI 文件中，不会进入配置包。"),
    ("body", "确认应用后，程序会重新注册热键并刷新托盘菜单。"),
], layout="window", w=1920, h=1080, body_font="yahei", body_size=19, accent="#4D7C0F")
add("multiline", "multiline_08", [
    ("body", "Please read the following instructions carefully before using the device."),
    ("body", "Keep the unit away from water, direct sunlight, and strong magnetic fields."),
    ("body", "Clean the surface with a soft dry cloth; do not use chemical solvents."),
    ("body", "If the device becomes unusually hot, stop using it and contact support."),
    ("body", "Warranty coverage excludes damage caused by accidental drops or liquid spills."),
], layout="dialog", w=1920, h=1080, body_font="calibri", body_size=20, accent="#9333EA")
add("multiline", "multiline_09", [
    ("body", "清晨六点，街道上还没有多少行人。"),
    ("body", "早点铺子的蒸笼冒着白气，老板正在整理桌椅。"),
    ("body", "第一班公交车缓缓进站，车灯照亮了潮湿的路面。"),
    ("body", "一位老人提着菜篮走下车，慢慢向菜市场方向走去。"),
    ("body", "路口的值班员吹响口哨，示意车辆礼让行人。"),
    ("body", "太阳从楼顶后面升起来，天空渐渐变得明亮。"),
    ("body", "学生们背着书包经过，讨论着昨天的数学作业。"),
    ("body", "公园门口传来音乐声，晨练的人们已经排好了队伍。"),
    ("body", "这座城市的一天，就在这样平静的节奏里开始了。"),
], layout="panel", w=1920, h=1080, body_font="yahei", body_size=18, accent="#B45309")
add("multiline", "multiline_10", [
    ("body", "To prepare the evaluation dataset, follow these steps:"),
    ("body", "1. Render 10 screenshots for each of the six categories."),
    ("body", "2. Save the exact reference text in reference.json."),
    ("body", "3. Verify that every image matches its reference without clipping."),
    ("body", "4. Run the offline test on a machine with fixed hardware."),
    ("body", "5. Report CER, latency, memory usage, and any failed samples."),
], layout="window", w=1920, h=1080, body_font="segoe", body_size=19, accent="#0E7490")


def rounded(draw, box, radius, fill, outline=None, width=1):
    draw.rounded_rectangle(box, radius=radius, fill=fill, outline=outline, width=width)


def draw_chrome(draw, w, theme, layout, accent, bg, panel, border):
    if layout == "dialog":
        return
    bar = "#FFFFFF" if theme == "light" else ("#1A2335" if bg != "#1E1E1E" else "#262626")
    bar_h = 52 if layout != "terminal" else 46
    draw.rectangle([0, 0, w, bar_h], fill=bar)
    draw.line([0, bar_h, w, bar_h], fill=border, width=1)
    dot_colors = ["#FF5F57", "#FEBC2E", "#28C840"]
    if theme == "dark":
        dot_colors = ["#5B6472", "#5B6472", "#5B6472"] if layout == "terminal" else ["#7F1D1D", "#78350F", "#14532D"]
    for i, c in enumerate(dot_colors):
        cx = 34 + i * 28
        cy = bar_h // 2
        draw.ellipse([cx - 7, cy - 7, cx + 7, cy + 7], fill=c)


def render_sample(spec):
    w, h = spec["w"], spec["h"]
    theme = spec["theme"]
    light_bg = spec["bg"] or ("#EEF2F6" if spec["layout"] != "dialog" else "#E2E8F0")
    dark_bg = spec["bg"] or "#111827"
    bg = light_bg if theme == "light" else dark_bg
    if theme == "light":
        panel = spec["panel"] or "#FFFFFF"
        border = "#DCE3EC"
        text = "#111827"
        title_col = spec["accent"]
        muted = "#6B7280"
        shadow = "#D5DDE8"
    else:
        panel = spec["panel"] or "#1B2433"
        border = "#2E3A4E" if bg != "#1E1E1E" else "#3A3A3A"
        text = "#E5E7EB"
        title_col = spec["accent"]
        muted = "#9CA3AF"
        shadow = "#070B12"

    img = Image.new("RGB", (w, h), bg)
    draw = ImageDraw.Draw(img)
    draw_chrome(draw, w, theme, spec["layout"], spec["accent"], bg, panel, border)

    layout = spec["layout"]
    if layout == "window":
        px, py, pw, ph = 80, 110, w - 160, h - 172
        rounded(draw, [px + 5, py + 6, px + pw + 5, py + ph + 6], 18, shadow)
        rounded(draw, [px, py, px + pw, py + ph], 18, panel, border, 1)
        draw.rounded_rectangle([px, py, px + 12, py + ph], radius=5, fill=spec["accent"])
        cx0, cy0 = px + 86, py + 68
        cw, ch = pw - 160, ph - 120
    elif layout == "dialog":
        pw = min(w - 300, 1480)
        px = (w - pw) // 2
        py = 150
        ph = h - 300
        rounded(draw, [px + 6, py + 7, px + pw + 6, py + ph + 7], 20, shadow)
        rounded(draw, [px, py, px + pw, py + ph], 20, panel, border, 1)
        draw.rounded_rectangle([px + 36, py + 44, px + 44, py + 132], radius=4, fill=spec["accent"])
        cx0, cy0 = px + 86, py + 66
        cw, ch = pw - 160, ph - 120
    elif layout == "panel":
        draw.rectangle([0, 0, 20, h], fill=spec["accent"])
        px, py, pw, ph = 64, 84, w - 128, h - 150
        rounded(draw, [px + 5, py + 6, px + pw + 5, py + ph + 6], 18, shadow)
        rounded(draw, [px, py, px + pw, py + ph], 18, panel, border, 1)
        cx0, cy0 = px + 86, py + 68
        cw, ch = pw - 160, ph - 120
    else:  # terminal
        px, py, pw, ph = 50, 50, w - 100, h - 100
        cx0, cy0 = 80, 104
        cw, ch = w - 160, h - 160

    # Decorative shapes inside panel (never text), away from the text column.
    if layout != "terminal":
        top_right_x = px + pw - 62
        rounded(draw, [top_right_x - 96, py + 38, top_right_x, py + 56], 9,
                "#E8EDF4" if theme == "light" else "#334155")
        if spec["group"] == "small":
            for k in range(2):
                yy = py + 132 + k * 62
                rounded(draw, [px + pw - 148, yy, px + pw - 56, yy + 32], 16,
                        "#E5E7EB" if theme == "light" else "#374151")
                rounded(draw, [px + pw - 110, yy + 4, px + pw - 62, yy + 28], 12, spec["accent"])
        elif spec["group"] in ("dark", "multiline"):
            rounded(draw, [px + pw - 178, py + 116, px + pw - 62, py + 128], 6,
                    "#E5E7EB" if theme == "light" else "#334155")
            rounded(draw, [px + pw - 178, py + 116, px + pw - 134, py + 128], 6, spec["accent"])

    ref_lines = []
    y = cy0
    body_font_key = spec["body_font"]
    for idx, (style, line_text) in enumerate(spec["lines"]):
        if style == "title":
            fkey = spec["title_font"] if spec["body_font"] in ("yahei", "deng") else bold_variant(body_font_key)
            fsize = spec["title_size"]
            color = title_col if theme == "light" or style == "title" else text
            if theme == "dark":
                color = title_col
            if spec["group"] == "small":
                color = title_col
            step = round(fsize * 1.5)
            gap_after = 10
        elif style == "muted":
            fkey = body_font_key
            fsize = max(10, spec["body_size"] - 2)
            color = muted
            step = round(fsize * spec["line_spacing"])
            gap_after = 0
        elif style == "code":
            fkey = spec["code_font"]
            fsize = spec["code_size"]
            color = "#FDE68A" if theme == "dark" and spec["id"] == "dark_04" else text
            step = round(fsize * spec["line_spacing"])
            gap_after = 0
        else:
            fkey = body_font_key
            fsize = spec["body_size"]
            color = text
            step = round(fsize * spec["line_spacing"])
            gap_after = 2
        font = get_font(fkey, fsize)
        width = draw.textlength(line_text, font=font)
        if width > cw:
            raise ValueError(f"{spec['id']} line {idx+1} too wide: {width:.1f} > {cw} ({line_text})")
        if y + fsize > cy0 + ch:
            raise ValueError(f"{spec['id']} vertical overflow at line {idx+1}")
        draw.text((cx0, y), line_text, font=font, fill=color)
        ref_lines.append(line_text)
        y += step + gap_after
    if y - cy0 > ch + 12:
        raise ValueError(f"{spec['id']} total text height overflow: {y-cy0:.1f} > {ch}")

    # Subtle footer bar to look like a window (no text)
    if layout in ("window", "terminal"):
        draw.line([cx0, h - 46, w - cx0, h - 46], fill=border, width=1)
    return img, "\n".join(ref_lines)


def main():
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    samples_meta = []
    expected_counts = {"chinese": 10, "english": 10, "mixed": 10, "small": 10, "dark": 10, "multiline": 10}
    counts = {k: 0 for k in expected_counts}
    for spec in SAMPLES:
        img, reference = render_sample(spec)
        path = OUT_DIR / f"{spec['id']}.png"
        img.save(path, format="PNG", optimize=True)
        sha = hashlib.sha256(path.read_bytes()).hexdigest()
        counts[spec["group"]] += 1
        used_fonts = []
        for style, _ in spec["lines"]:
            if style == "title":
                key = spec["title_font"] if spec["body_font"] in ("yahei", "deng") else bold_variant(spec["body_font"])
            elif style == "code":
                key = spec["code_font"]
            else:
                key = spec["body_font"]
            label = FONT_LABELS.get(key, key)
            if label not in used_fonts:
                used_fonts.append(label)
        sizes = [spec["title_size"]] if any(s == "title" for s, _ in spec["lines"]) else []
        sizes += [spec["body_size"]] + ([spec["code_size"]] if any(s == "code" for s, _ in spec["lines"]) else [])
        samples_meta.append({
            "id": spec["id"],
            "group": spec["group"],
            "file": path.name,
            "width": spec["w"],
            "height": spec["h"],
            "reference": reference,
            "sha256": sha,
            "fonts": used_fonts,
            "font_sizes_px": sorted(set(sizes)),
            "theme": spec["theme"],
        })
    if counts != expected_counts:
        raise SystemExit(f"group count mismatch: {counts}")
    manifest = {
        "schema": "ocrplus-f5a-samples-v1",
        "created": "2026-12-19",
        "origin": "synthetic screenshots rendered with Pillow; reference text is the exact rendered source lines; no real user data or secrets",
        "normalization": "newlines normalized to LF; trailing whitespace stripped per line; case and punctuation preserved",
        "groups": list(expected_counts.keys()),
        "group_counts": counts,
        "samples": samples_meta,
    }
    (OUT_DIR / "reference.json").write_text(
        json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"rendered {len(samples_meta)} samples into {OUT_DIR}")
    for g in expected_counts:
        chars = sum(len(s["reference"]) for s in samples_meta if s["group"] == g)
        print(f"  {g}: {counts[g]} images, {chars} reference chars")


if __name__ == "__main__":
    main()