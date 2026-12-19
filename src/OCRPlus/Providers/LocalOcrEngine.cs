using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace OCRPlus.Providers;

/// <summary>BGR 24bpp 图像缓冲（与 RapidOCR/OpenCV 的 BGR 通道顺序一致）。</summary>
internal sealed class BgrImage
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Data { get; }

    public BgrImage(int width, int height, byte[]? data = null)
    {
        Width = width;
        Height = height;
        Data = data ?? new byte[width * height * 3];
    }
}

/// <summary>
/// F5b 本地 OCR 推理引擎（C# 复刻 RapidOCR 3.10.1 的 PP-OCRv6 small 检测/方向分类/识别流水线，
/// 使用 ONNX Runtime CPU）。只处理本机图片，不包含任何网络调用。
/// 验证配置：Det.limit_type=max、Det.limit_side_len=960，其余参数与 docs/offline-ocr-evaluation.md 一致。
/// </summary>
internal sealed class LocalOcrEngine : ILocalOcrEngine
{
    private const int DetLimitSideLen = 960;
    private const float DetThresh = 0.3f;
    private const float DetBoxThresh = 0.5f;
    private const int DetMaxCandidates = 1000;
    private const float DetUnclipRatio = 1.6f;
    private const float TextScore = 0.5f;
    private const int MaxSideLen = 2000;
    private const int MinSideLen = 30;
    private const int MinHeight = 30;
    private const float WidthHeightRatio = 8f;

    static LocalOcrEngine()
    {
        // 部分 Windows 10 系统的 System32\onnxruntime.dll 是旧版系统组件；显式从本程序目录/单文件解压目录加载自带运行时，
        // 避免默认搜索命中系统同名 DLL 导致版本不匹配崩溃。
        try
        {
            NativeLibrary.SetDllImportResolver(typeof(InferenceSession).Assembly, ResolveOrtNative);
        }
        catch (InvalidOperationException)
        {
            // 已注册过解析器（同进程多次静态初始化不会发生，防御处理）
        }
    }

    private static IntPtr ResolveOrtNative(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        _ = assembly;
        if (!libraryName.Equals("onnxruntime", StringComparison.OrdinalIgnoreCase) &&
            !libraryName.Equals("onnxruntime_providers_shared", StringComparison.OrdinalIgnoreCase))
            return IntPtr.Zero;
        string fileName = libraryName + ".dll";
        var dirs = new List<string>();
        void AddDir(string? dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            if (!dirs.Contains(dir, StringComparer.OrdinalIgnoreCase)) dirs.Add(dir!);
        }
        AddDir(AppContext.BaseDirectory);
        if (AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") is string searchDirs)
        {
            foreach (string dir in searchDirs.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                AddDir(dir);
        }
        // 开发/测试输出中 native 资产可能位于 runtimes/win-x64/native
        foreach (string dir in dirs.ToArray())
        {
            AddDir(Path.Combine(dir, "runtimes", "win-x64", "native"));
        }
        foreach (string dir in dirs)
        {
            string candidate = Path.Combine(dir, fileName);
            if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out var handle))
                return handle;
        }
        return IntPtr.Zero;
    }

    private readonly InferenceSession _det;
    private readonly InferenceSession _cls;
    private readonly InferenceSession _rec;
    private readonly string[] _characters;
    private readonly string _detInputName;
    private readonly string _clsInputName;
    private readonly string _recInputName;
    private bool _disposed;

    public LocalOcrEngine(string componentDirectory)
    {
        string detPath = LocalOcrComponent.ModelPath(componentDirectory, LocalOcrComponent.DetFile);
        string clsPath = LocalOcrComponent.ModelPath(componentDirectory, LocalOcrComponent.ClsFile);
        string recPath = LocalOcrComponent.ModelPath(componentDirectory, LocalOcrComponent.RecFile);

        PreloadMsvcRuntime(componentDirectory);
        var options = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            EnableCpuMemArena = false,
        };
        try
        {
            _det = new InferenceSession(detPath, options);
            _cls = new InferenceSession(clsPath, options);
            _rec = new InferenceSession(recPath, options);
        }
        catch (Exception ex) when (ex is OutOfMemoryException || ex.Message.Contains("memory", StringComparison.OrdinalIgnoreCase))
        {
            DisposeSessions();
            throw new LocalOcrComponentException("local_out_of_memory",
                "本机可用内存不足，无法加载离线 OCR 模型。请关闭部分程序后重试。");
        }
        catch (Exception ex)
        {
            DisposeSessions();
            throw new LocalOcrComponentException("local_ocr_error",
                $"离线 OCR 模型加载失败：{ex.Message}");
        }

        _detInputName = FirstInputName(_det);
        _clsInputName = FirstInputName(_cls);
        _recInputName = FirstInputName(_rec);
        _characters = ReadCharacters(_rec);
    }

    /// <summary>
    /// 预加载组件自带的新版 MSVC 运行库（旧版 Windows 的 System32\msvcp140.dll 可能过旧，
    /// 无法初始化新版 ONNX Runtime 原生库）。必须先于加载 onnxruntime.dll 调用。
    /// 先复制到进程缓存目录再加载，避免锁住 offline-ocr 组件目录中的运行库文件，从而支持运行中卸载/重装组件。
    /// </summary>
    private static void PreloadMsvcRuntime(string componentDirectory)
    {
        string cacheDir = Path.Combine(Path.GetTempPath(), "OCRPlus", "runtime-14.44.35208");
        try { Directory.CreateDirectory(cacheDir); } catch { }
        foreach (string rel in LocalOcrComponent.RequiredRuntimeFiles)
        {
            string? source = null;
            try { source = LocalOcrComponent.ModelPath(componentDirectory, rel); } catch { }
            if (string.IsNullOrWhiteSpace(source) || !File.Exists(source)) continue;
            string fileName = Path.GetFileName(rel);
            string cached = Path.Combine(cacheDir, fileName);
            try
            {
                var srcInfo = new FileInfo(source);
                bool needCopy = !File.Exists(cached) || new FileInfo(cached).Length != srcInfo.Length;
                if (needCopy)
                {
                    string tmp = cached + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    File.Copy(source, tmp, overwrite: true);
                    try { File.Move(tmp, cached, overwrite: true); }
                    catch
                    {
                        try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                    }
                }
                if (File.Exists(cached) && NativeLibrary.TryLoad(cached, out _)) continue;
            }
            catch
            {
                // 缓存复制/加载失败时回退为直接加载组件目录文件
            }
            try { NativeLibrary.Load(source); } catch { /* 后续 ONNX Runtime 加载会给出本地错误 */ }
        }
    }

    private static string FirstInputName(InferenceSession session)
        => session.InputMetadata.Keys.FirstOrDefault()
           ?? throw new LocalOcrComponentException("local_ocr_error", "离线 OCR 模型缺少输入节点。");

    private void DisposeSessions()
    {
        try { _det?.Dispose(); } catch { }
        try { _cls?.Dispose(); } catch { }
        try { _rec?.Dispose(); } catch { }
    }

    private static string[] ReadCharacters(InferenceSession rec)
    {
        string? meta = null;
        try
        {
            if (rec.ModelMetadata.CustomMetadataMap.TryGetValue("character", out var value))
                meta = value;
        }
        catch
        {
            // 下面统一按错误处理
        }
        if (string.IsNullOrEmpty(meta))
            throw new LocalOcrComponentException("local_component_corrupt",
                "离线 OCR 识别模型缺少字符表，请重新安装组件。");

        var lines = meta.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList();
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        var chars = new List<string>(lines.Count + 2) { "blank" };
        chars.AddRange(lines);
        chars.Add(" "); // 与 RapidOCR CTCLabelDecode 一致：特殊字符 " " 在末尾，blank 在 0
        return chars.ToArray();
    }

    public string Recognize(byte[] imagePng, CancellationToken ct)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(LocalOcrEngine));
        ct.ThrowIfCancellationRequested();
        if (imagePng == null || imagePng.Length == 0)
            throw new LocalOcrComponentException("local_ocr_error", "本地 OCR 未收到有效图片。");

        BgrImage original;
        try
        {
            original = DecodePng(imagePng);
        }
        catch (Exception ex)
        {
            throw new LocalOcrComponentException("local_ocr_error", $"图片解码失败：{ex.Message}");
        }
        if (original.Width < 4 || original.Height < 4)
            throw new LocalOcrComponentException("local_ocr_error", "图片尺寸过小，无法识别。");

        string text = RecognizeImage(original, ct);
        return text;
    }

    private string RecognizeImage(BgrImage original, CancellationToken ct)
    {
        // 1) 全局预处理（等效 resize_image_within_bounds: max_side=2000, min_side=30）
        int preH = original.Height, preW = original.Width;
        BgrImage pre = original;
        if (Math.Max(preH, preW) > MaxSideLen)
        {
            double ratio = (double)MaxSideLen / Math.Max(preH, preW);
            int rh = RoundTo32((int)(preH * ratio));
            int rw = RoundTo32((int)(preW * ratio));
            pre = ImageOps.Resize(pre, Math.Max(32, rw), Math.Max(32, rh));
        }
        preH = pre.Height; preW = pre.Width;
        if (Math.Min(preH, preW) < MinSideLen)
        {
            double ratio = (double)MinSideLen / Math.Min(preH, preW);
            int rh = RoundTo32((int)(preH * ratio));
            int rw = RoundTo32((int)(preW * ratio));
            pre = ImageOps.Resize(pre, Math.Max(32, rw), Math.Max(32, rh));
        }
        double preprocessRatioH = (double)original.Height / pre.Height;
        double preprocessRatioW = (double)original.Width / pre.Width;

        // 2) 纵向 padding（等效 apply_vertical_padding，普通比例不触发）
        int padTop = 0, padLeft = 0;
        if (pre.Height <= MinHeight || pre.Width / (double)pre.Height > WidthHeightRatio)
        {
            int newH = Math.Max((int)(pre.Width / WidthHeightRatio), MinHeight) * 2;
            int paddingH = (int)(Math.Abs(newH - pre.Height) / 2.0);
            if (paddingH > 0)
            {
                var padded = new BgrImage(pre.Width, pre.Height + paddingH * 2);
                for (int y = 0; y < pre.Height; y++)
                    Buffer.BlockCopy(pre.Data, y * pre.Width * 3, padded.Data, (y + paddingH) * pre.Width * 3, pre.Width * 3);
                pre = padded;
                padTop = paddingH;
            }
        }
        int paddedH = pre.Height, paddedW = pre.Width;

        // 3) 检测预处理：limit_type=max, limit_side_len=960
        double detRatio = Math.Max(paddedH, paddedW) > DetLimitSideLen
            ? (double)DetLimitSideLen / Math.Max(paddedH, paddedW)
            : 1.0;
        int detH = RoundTo32((int)(paddedH * detRatio));
        int detW = RoundTo32((int)(paddedW * detRatio));
        if (detH <= 0 || detW <= 0)
            throw new LocalOcrComponentException("local_ocr_error", "检测缩放尺寸无效。");
        BgrImage detImg = (detH == paddedH && detW == paddedW) ? pre : ImageOps.Resize(pre, detW, detH);
        float[] detInput = ImageOps.NormalizeChw(detImg);
        var detTensor = new DenseTensor<float>(detInput, new[] { 1, 3, detH, detW });
        float[] detOut;
        int[] detOutDims;
        RunSingle(_det, _detInputName, detTensor, out detOut, out detOutDims);
        ct.ThrowIfCancellationRequested();

        if (detOutDims.Length < 4)
            throw new LocalOcrComponentException("local_ocr_error", "检测模型输出格式异常。");
        int predH = detOutDims[2];
        int predW = detOutDims[3];

        // 4) DB 后处理 → 候选框（坐标已映射到 padded/preprocessed 图像坐标系）
        var boxes = DetPostProcess(detOut, predW, predH, paddedW, paddedH, paddedH, paddedW);
        if (boxes.Count == 0) return "";
        ct.ThrowIfCancellationRequested();

        // 5) 按框裁切文字区域（从 padded/preprocessed 图像裁切）
        var crops = new List<BgrImage>(boxes.Count);
        var mappedCenters = new List<(double cy, double cx)>(boxes.Count);
        foreach (var box in boxes)
        {
            crops.Add(ImageOps.CropQuad(pre, box));
            double cx = box.Average(p => p.X);
            double cy = box.Average(p => p.Y);
            double mx = (cx - padLeft) * preprocessRatioW;
            double my = (cy - padTop) * preprocessRatioH;
            mappedCenters.Add((my, mx));
        }

        // 6) 方向分类（PP-OCRv4 cls mobile, 48x192），必要时旋转 180°
        for (int i = 0; i < crops.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (Classify180(crops[i]))
                crops[i] = ImageOps.Rotate180(crops[i]);
        }

        // 7) 识别（PP-OCRv6 small，动态宽度，按宽高比排序分批）
        var texts = RecognizeCrops(crops, ct);

        // 8) 过滤空结果与低于 text_score 的结果，按中心 y/x 排序（与评测脚本一致）
        var lines = new List<(double cy, double cx, string text)>();
        for (int i = 0; i < texts.Count; i++)
        {
            var (txt, score) = texts[i];
            if (string.IsNullOrEmpty(txt) || string.IsNullOrWhiteSpace(txt)) continue;
            if (score < TextScore) continue;
            lines.Add((mappedCenters[i].cy, mappedCenters[i].cx, txt));
        }
        lines.Sort((a, b) =>
        {
            int c = a.cy.CompareTo(b.cy);
            if (c != 0) return c;
            return a.cx.CompareTo(b.cx);
        });
        return string.Join("\n", lines.Select(l => l.text));
    }

    private static int RoundTo32(int v) => (int)Math.Round(v / 32.0, MidpointRounding.ToEven) * 32;

    // ---------------- ONNX helpers ----------------

    private static void RunSingle(InferenceSession session, string inputName, DenseTensor<float> input,
        out float[] output, out int[] dims)
    {
        try
        {
            using var results = session.Run(new[] { NamedOnnxValue.CreateFromTensor(inputName, input) });
            var first = results.First();
            var tensor = first.AsTensor<float>();
            dims = tensor.Dimensions.ToArray();
            output = first.AsEnumerable<float>().ToArray();
        }
        catch (OutOfMemoryException)
        {
            throw new LocalOcrComponentException("local_out_of_memory",
                "本机可用内存不足，离线 OCR 识别失败。请关闭部分程序后重试。");
        }
        catch (Exception ex) when (ex.Message.Contains("memory", StringComparison.OrdinalIgnoreCase) ||
                                   ex.Message.Contains("alloc", StringComparison.OrdinalIgnoreCase))
        {
            throw new LocalOcrComponentException("local_out_of_memory",
                "本机可用内存不足，离线 OCR 识别失败。请关闭部分程序后重试。");
        }
        catch (Exception ex)
        {
            throw new LocalOcrComponentException("local_ocr_error", $"离线 OCR 推理失败：{ex.Message}");
        }
    }

    private bool Classify180(BgrImage crop)
    {
        const int clsH = 48, clsW = 192;
        int w = crop.Width, h = crop.Height;
        if (w <= 0 || h <= 0) return false;
        // PP-OCRv4 cls: crop_long_lines=true，长行取中间 4:1 区域
        int keepW = (int)Math.Ceiling(h * (double)clsW / clsH);
        BgrImage use = crop;
        if (w > keepW)
        {
            int left = (w - keepW) / 2;
            use = ImageOps.SliceColumns(crop, left, Math.Min(keepW, w - left));
            w = use.Width;
        }
        double ratio = w / (double)h;
        int resizedW = Math.Min(clsW, (int)Math.Ceiling(clsH * ratio));
        if (resizedW <= 0) return false;
        BgrImage resized = ImageOps.Resize(use, resizedW, clsH);
        float[] norm = ImageOps.NormalizeChw(resized, clsW, clsH);
        var tensor = new DenseTensor<float>(norm, new[] { 1, 3, clsH, clsW });
        try
        {
            using var results = _cls.Run(new[] { NamedOnnxValue.CreateFromTensor(_clsInputName, tensor) });
            var output = results.First().AsTensor<float>().ToArray();
            if (output.Length < 2) return false;
            // 与 ClsPostProcess 一致：argmax + raw max score > 0.9 才认为 180°
            return output[1] > output[0] && output[1] > 0.9f;
        }
        catch (Exception ex)
        {
            throw new LocalOcrComponentException("local_ocr_error", $"离线 OCR 方向分类失败：{ex.Message}");
        }
    }

    private List<(string Text, float Score)> RecognizeCrops(List<BgrImage> crops, CancellationToken ct)
    {
        int n = crops.Count;
        var results = new (string Text, float Score)[n];
        if (n == 0) return new List<(string, float)>();

        // 按宽度比升序排序（与 RapidOCR 一致，有利于同批 padding 宽度相近）
        var order = Enumerable.Range(0, n).OrderBy(i => crops[i].Width / (double)crops[i].Height).ToArray();
        const int RecH = 48, RecBatchNum = 6, BaseWhRatio = 320 / 48;
        for (int beg = 0; beg < n; beg += RecBatchNum)
        {
            ct.ThrowIfCancellationRequested();
            int end = Math.Min(n, beg + RecBatchNum);
            int count = end - beg;
            double maxWhRatio = BaseWhRatio;
            for (int k = beg; k < end; k++)
            {
                var c = crops[order[k]];
                maxWhRatio = Math.Max(maxWhRatio, c.Width / (double)c.Height);
            }
            int imgW = (int)(RecH * maxWhRatio);
            if (imgW <= 0) continue;
            int batchLen = count * 3 * RecH * imgW;
            float[] batch = new float[batchLen];
            for (int k = 0; k < count; k++)
            {
                var crop = crops[order[beg + k]];
                double ratio = crop.Width / (double)crop.Height;
                int resizedW = Math.Min(imgW, (int)Math.Ceiling(RecH * ratio));
                if (resizedW <= 0) continue;
                BgrImage resized = ImageOps.Resize(crop, resizedW, RecH);
                int offset = k * 3 * RecH * imgW;
                // 归一化到 CHW，右侧补 0（RapidOCR 使用零填充）
                for (int y = 0; y < RecH; y++)
                {
                    int srcRow = y * resizedW * 3;
                    for (int x = 0; x < resizedW; x++)
                    {
                        int si = srcRow + x * 3;
                        int di = offset + y * imgW + x;
                        batch[di] += (resized.Data[si] * (2f / 255f) - 1f);
                        batch[di + RecH * imgW] += (resized.Data[si + 1] * (2f / 255f) - 1f);
                        batch[di + 2 * RecH * imgW] += (resized.Data[si + 2] * (2f / 255f) - 1f);
                    }
                }
            }
            var tensor = new DenseTensor<float>(batch, new[] { count, 3, RecH, imgW });
            float[] logits;
            int[] dims;
            RunSingle(_rec, _recInputName, tensor, out logits, out dims);
            if (dims.Length < 3)
                throw new LocalOcrComponentException("local_ocr_error", "识别模型输出格式异常。");
            int timeSteps = dims[1];
            int classes = dims[2];
            if (classes != _characters.Length)
                throw new LocalOcrComponentException("local_component_corrupt",
                    $"离线 OCR 识别模型字符表与模型输出不一致（{classes} != {_characters.Length}）。请重新安装组件。");

            for (int b = 0; b < count; b++)
            {
                var sb = new System.Text.StringBuilder();
                int baseIdx = b * timeSteps * classes;
                int prev = -1;
                double scoreSum = 0;
                int kept = 0;
                for (int t = 0; t < timeSteps; t++)
                {
                    int row = baseIdx + t * classes;
                    int best = 0;
                    float bestVal = logits[row];
                    for (int c = 1; c < classes; c++)
                    {
                        float v = logits[row + c];
                        if (v > bestVal) { bestVal = v; best = c; }
                    }
                    if (best != 0 && best != prev)
                    {
                        sb.Append(_characters[best]);
                        scoreSum += bestVal;
                        kept++;
                    }
                    prev = best;
                }
                string txt = sb.ToString();
                float score = kept > 0 ? (float)Math.Round(scoreSum / kept, 5) : 0f;
                results[order[beg + b]] = (txt, score);
            }
        }
        return results.ToList();
    }

    // ---------------- DB detection postprocess ----------------

    private static List<PointF[]> DetPostProcess(float[] pred, int predW, int predH,
        int destW, int destH, int clipH, int clipW)
    {
        // segmentation = pred > 0.3; 2x2 dilation（cv2.dilate 默认 anchor 等效：向右/下扩展）
        bool[] seg = new bool[predW * predH];
        for (int i = 0; i < seg.Length; i++) seg[i] = pred[i] > DetThresh;
        bool[] dil = new bool[predW * predH];
        for (int y = 0; y < predH; y++)
        {
            for (int x = 0; x < predW; x++)
            {
                if (!seg[y * predW + x]) continue;
                dil[y * predW + x] = true;
                if (x + 1 < predW) dil[y * predW + x + 1] = true;
                if (y + 1 < predH)
                {
                    dil[(y + 1) * predW + x] = true;
                    if (x + 1 < predW) dil[(y + 1) * predW + x + 1] = true;
                }
            }
        }

        // 8 连通分量 → 凸包 → minAreaRect（等效 findContours + minAreaRect）
        var visited = new bool[predW * predH];
        var boxes = new List<PointF[]>();
        var stack = new Stack<int>();
        int candidates = 0;
        for (int sy = 0; sy < predH && candidates < DetMaxCandidates; sy++)
        {
            for (int sx = 0; sx < predW && candidates < DetMaxCandidates; sx++)
            {
                int start = sy * predW + sx;
                if (!dil[start] || visited[start]) continue;
                candidates++;
                var pts = new List<(int X, int Y)>();
                visited[start] = true;
                stack.Push(start);
                while (stack.Count > 0)
                {
                    int p = stack.Pop();
                    int px = p % predW, py = p / predW;
                    pts.Add((px, py));
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            int nx = px + dx, ny = py + dy;
                            if (nx < 0 || ny < 0 || nx >= predW || ny >= predH) continue;
                            int np = ny * predW + nx;
                            if (!dil[np] || visited[np]) continue;
                            visited[np] = true;
                            stack.Push(np);
                        }
                    }
                }

                if (!MiniBoxFromPoints(pts, out var box1, out float side1)) continue;
                if (side1 < 3f) continue;

                float score = BoxScoreFast(pred, predW, predH, box1);
                if (score < DetBoxThresh) continue;

                // unclip：对矩形按 distance = area * unclip_ratio / perimeter 向外扩张
                double area = PolygonArea(box1);
                double perimeter = PolygonPerimeter(box1);
                if (perimeter <= 1e-6) continue;
                double distance = area * DetUnclipRatio / perimeter;
                var box2 = OrderMiniBox(ExpandRectangle(box1, distance));
                double w1 = Distance(box1[0], box1[1]);
                double h1 = Distance(box1[0], box1[3]);
                float side2 = (float)(Math.Min(w1, h1) + 2.0 * distance);
                if (side2 < 5f) continue;

                // 缩放到 dest 尺寸（round 采用 ToEven，对应 np.round）
                var scaled = new PointF[4];
                for (int i = 0; i < 4; i++)
                {
                    double x = Math.Round(box2[i].X / predW * destW, MidpointRounding.ToEven);
                    double y = Math.Round(box2[i].Y / predH * destH, MidpointRounding.ToEven);
                    x = Math.Min(Math.Max(x, 0), destW);
                    y = Math.Min(Math.Max(y, 0), destH);
                    scaled[i] = new PointF((float)x, (float)y);
                }

                // filter_det_res: order_points_clockwise + clip + min size
                var ordered = OrderPointsClockwise(scaled);
                for (int i = 0; i < 4; i++)
                {
                    ordered[i] = new PointF(
                        Math.Min(Math.Max((int)ordered[i].X, 0), clipW - 1),
                        Math.Min(Math.Max((int)ordered[i].Y, 0), clipH - 1));
                }
                int rectW = (int)Distance(ordered[0], ordered[1]);
                int rectH = (int)Distance(ordered[0], ordered[3]);
                if (rectW <= 3 || rectH <= 3) continue;
                boxes.Add(ordered);
            }
        }
        return boxes;
    }

    private static float BoxScoreFast(float[] pred, int w, int h, PointF[] box)
    {
        float minX = box.Min(p => p.X), maxX = box.Max(p => p.X);
        float minY = box.Min(p => p.Y), maxY = box.Max(p => p.Y);
        int xmin = Clip((int)Math.Floor(minX), 0, w - 1);
        int xmax = Clip((int)Math.Ceiling(maxX), 0, w - 1);
        int ymin = Clip((int)Math.Floor(minY), 0, h - 1);
        int ymax = Clip((int)Math.Ceiling(maxY), 0, h - 1);
        if (xmax < xmin || ymax < ymin) return 0f;

        var poly = box.Select(p => new PointF(
            (float)(int)(p.X - xmin), (float)(int)(p.Y - ymin))).ToArray();
        double sum = 0;
        int count = 0;
        for (int y = ymin; y <= ymax; y++)
        {
            for (int x = xmin; x <= xmax; x++)
            {
                float lx = x - xmin, ly = y - ymin;
                if (!PointInPolygon(poly, lx, ly)) continue;
                sum += pred[y * w + x];
                count++;
            }
        }
        return count > 0 ? (float)(sum / count) : 0f;
    }

    private static bool PointInPolygon(PointF[] poly, float x, float y)
    {
        bool inside = false;
        int n = poly.Length;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            float xi = poly[i].X, yi = poly[i].Y;
            float xj = poly[j].X, yj = poly[j].Y;
            bool intersect = ((yi > y) != (yj > y)) &&
                             (x < (xj - xi) * (y - yi) / (yj - yi + 1e-12f) + xi);
            if (intersect) inside = !inside;
        }
        return inside;
    }

    /// <summary>点集凸包 + 最小外接矩形；按 RapidOCR get_mini_boxes 规则返回矩形四角点与短边。</summary>
    private static bool MiniBoxFromPoints(IReadOnlyList<(int X, int Y)> pts, out PointF[] box, out float side)
    {
        box = Array.Empty<PointF>();
        side = 0;
        if (pts.Count == 0) return false;
        var hull = ConvexHull(pts);
        if (hull.Count == 0) return false;
        if (hull.Count == 1)
        {
            box = Enumerable.Repeat(new PointF(hull[0].X, hull[0].Y), 4).ToArray();
            side = 0;
            return true;
        }
        if (hull.Count == 2)
        {
            var p0 = new PointF(hull[0].X, hull[0].Y);
            var p1 = new PointF(hull[1].X, hull[1].Y);
            box = new[] { p0, p1, p1, p0 };
            side = 0;
            return true;
        }

        double bestArea = double.MaxValue;
        PointF[] bestCorners = Array.Empty<PointF>();
        double bestW = 0, bestH = 0;
        for (int i = 0; i < hull.Count; i++)
        {
            var a = hull[i];
            var b = hull[(i + 1) % hull.Count];
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-9) continue;
            double ux = dx / len, uy = dy / len;
            double vx = -uy, vy = ux;
            double minU = double.MaxValue, maxU = double.MinValue, minV = double.MaxValue, maxV = double.MinValue;
            foreach (var p in hull)
            {
                double pu = p.X * ux + p.Y * uy;
                double pv = p.X * vx + p.Y * vy;
                if (pu < minU) minU = pu;
                if (pu > maxU) maxU = pu;
                if (pv < minV) minV = pv;
                if (pv > maxV) maxV = pv;
            }
            double w = maxU - minU, h = maxV - minV;
            double area = w * h;
            if (area < bestArea)
            {
                bestArea = area;
                bestW = w; bestH = h;
                double cu = (minU + maxU) / 2, cv = (minV + maxV) / 2;
                double cx = cu * ux + cv * vx;
                double cy = cu * uy + cv * vy;
                double hu = w / 2, hv = h / 2;
                var c1 = new PointF((float)(cx - hu * ux - hv * vx), (float)(cy - hu * uy - hv * vy));
                var c2 = new PointF((float)(cx + hu * ux - hv * vx), (float)(cy + hu * uy - hv * vy));
                var c3 = new PointF((float)(cx + hu * ux + hv * vx), (float)(cy + hu * uy + hv * vy));
                var c4 = new PointF((float)(cx - hu * ux + hv * vx), (float)(cy - hu * uy + hv * vy));
                bestCorners = new[] { c1, c2, c3, c4 };
            }
        }
        if (bestCorners.Length != 4) return false;
        box = OrderMiniBox(bestCorners);
        side = (float)Math.Min(bestW, bestH);
        return true;
    }

    /// <summary>按 RapidOCR get_mini_boxes 的排序逻辑排列四角点（TL,TR,BR,BL）。</summary>
    private static PointF[] OrderMiniBox(PointF[] corners)
    {
        var sorted = corners.OrderBy(p => p.X).ToArray();
        int i1, i2, i3, i4;
        if (sorted[1].Y > sorted[0].Y) { i1 = 0; i4 = 1; } else { i1 = 1; i4 = 0; }
        if (sorted[3].Y > sorted[2].Y) { i2 = 2; i3 = 3; } else { i2 = 3; i3 = 2; }
        return new[] { sorted[i1], sorted[i2], sorted[i3], sorted[i4] };
    }

    private static List<(int X, int Y)> ConvexHull(IReadOnlyList<(int X, int Y)> input)
    {
        var pts = input.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        if (pts.Count <= 1) return pts;
        static long Cross((int X, int Y) o, (int X, int Y) a, (int X, int Y) b)
            => (long)(a.X - o.X) * (b.Y - o.Y) - (long)(a.Y - o.Y) * (b.X - o.X);
        var lower = new List<(int X, int Y)>();
        foreach (var p in pts)
        {
            while (lower.Count >= 2 && Cross(lower[^2], lower[^1], p) <= 0) lower.RemoveAt(lower.Count - 1);
            lower.Add(p);
        }
        var upper = new List<(int X, int Y)>();
        for (int i = pts.Count - 1; i >= 0; i--)
        {
            var p = pts[i];
            while (upper.Count >= 2 && Cross(upper[^2], upper[^1], p) <= 0) upper.RemoveAt(upper.Count - 1);
            upper.Add(p);
        }
        lower.RemoveAt(lower.Count - 1);
        upper.RemoveAt(upper.Count - 1);
        lower.AddRange(upper);
        return lower;
    }

    private static double PolygonArea(PointF[] p)
    {
        double a = 0;
        for (int i = 0; i < p.Length; i++)
        {
            var p1 = p[i];
            var p2 = p[(i + 1) % p.Length];
            a += (double)p1.X * p2.Y - (double)p2.X * p1.Y;
        }
        return Math.Abs(a) / 2.0;
    }

    private static double PolygonPerimeter(PointF[] p)
    {
        double l = 0;
        for (int i = 0; i < p.Length; i++)
            l += Distance(p[i], p[(i + 1) % p.Length]);
        return l;
    }

    private static PointF[] ExpandRectangle(PointF[] box, double distance)
    {
        // box 为矩形四角：以中心为基准向外扩张 distance（等效 pyclipper round offset 后的最小外接矩形）
        float cx = box.Average(p => p.X);
        float cy = box.Average(p => p.Y);
        // 边向量：box[0]→box[1] 与 box[0]→box[3]
        double ex = box[1].X - box[0].X, ey = box[1].Y - box[0].Y;
        double fx = box[3].X - box[0].X, fy = box[3].Y - box[0].Y;
        double elen = Math.Sqrt(ex * ex + ey * ey);
        double flen = Math.Sqrt(fx * fx + fy * fy);
        var result = new PointF[4];
        for (int i = 0; i < 4; i++)
        {
            float sx = box[i].X >= cx ? 1 : -1;
            float sy = box[i].Y >= cy ? 1 : -1;
            // 更稳健：根据点相对中心的向量在两条边方向上的符号扩展
            double vx = box[i].X - cx, vy = box[i].Y - cy;
            if (elen < 1e-9 || flen < 1e-9) { result[i] = box[i]; continue; }
            double ux = ex / elen, uy = ey / elen;
            double vx2 = fx / flen, vy2 = fy / flen;
            double du = vx * ux + vy * uy;
            double dv = vx * vx2 + vy * vy2;
            du += Math.Sign(du == 0 ? sx : du) * distance;
            dv += Math.Sign(dv == 0 ? sy : dv) * distance;
            result[i] = new PointF((float)(cx + du * ux + dv * vx2), (float)(cy + du * uy + dv * vy2));
        }
        return result;
    }

    private static PointF[] OrderPointsClockwise(PointF[] pts)
    {
        var sorted = pts.OrderBy(p => p.X).ThenBy(p => p.Y).ToArray();
        var left = sorted.Take(2).OrderBy(p => p.Y).ToArray();
        var right = sorted.Skip(2).Take(2).OrderBy(p => p.Y).ToArray();
        // tl, tr, br, bl
        return new[] { left[0], right[0], right[1], left[1] };
    }

    private static int Clip(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;

    private static double Distance(PointF a, PointF b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    // ---------------- image decode/ops ----------------

    private static BgrImage DecodePng(byte[] png)
    {
        using var ms = new MemoryStream(png, writable: false);
        using var src = new Bitmap(ms);
        int w = src.Width, h = src.Height;
        Bitmap? converted = null;
        Bitmap work = src;
        try
        {
            if (src.PixelFormat != PixelFormat.Format24bppRgb)
            {
                converted = new Bitmap(w, h, PixelFormat.Format24bppRgb);
                using var g = Graphics.FromImage(converted);
                g.Clear(Color.White);
                g.DrawImageUnscaled(src, 0, 0);
                work = converted;
            }
            var data = new byte[w * h * 3];
            var rect = new Rectangle(0, 0, w, h);
            var bd = work.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                int rowBytes = w * 3;
                for (int y = 0; y < h; y++)
                {
                    Marshal.Copy(bd.Scan0 + y * bd.Stride, data, y * rowBytes, rowBytes);
                }
            }
            finally
            {
                work.UnlockBits(bd);
            }
            return new BgrImage(w, h, data);
        }
        finally
        {
            converted?.Dispose();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DisposeSessions();
    }
}

/// <summary>本地 OCR 所需的基础图像操作（BGR 24bpp）：缩放、裁剪、旋转、归一化。</summary>
internal static class ImageOps
{
    public static BgrImage Resize(BgrImage src, int newW, int newH)
    {
        if (newW == src.Width && newH == src.Height) return src;
        var dst = new BgrImage(newW, newH);
        double scaleX = (double)src.Width / newW;
        double scaleY = (double)src.Height / newH;
        for (int y = 0; y < newH; y++)
        {
            double fy = (y + 0.5) * scaleY - 0.5;
            int y0 = (int)Math.Floor(fy);
            double ay = fy - y0;
            int iy0 = Math.Clamp(y0, 0, src.Height - 1);
            int iy1 = Math.Clamp(y0 + 1, 0, src.Height - 1);
            for (int x = 0; x < newW; x++)
            {
                double fx = (x + 0.5) * scaleX - 0.5;
                int x0 = (int)Math.Floor(fx);
                double ax = fx - x0;
                int ix0 = Math.Clamp(x0, 0, src.Width - 1);
                int ix1 = Math.Clamp(x0 + 1, 0, src.Width - 1);
                int i00 = (iy0 * src.Width + ix0) * 3;
                int i10 = (iy0 * src.Width + ix1) * 3;
                int i01 = (iy1 * src.Width + ix0) * 3;
                int i11 = (iy1 * src.Width + ix1) * 3;
                int o = (y * newW + x) * 3;
                double w00 = (1 - ax) * (1 - ay), w10 = ax * (1 - ay), w01 = (1 - ax) * ay, w11 = ax * ay;
                for (int c = 0; c < 3; c++)
                {
                    double v = src.Data[i00 + c] * w00 + src.Data[i10 + c] * w10 +
                               src.Data[i01 + c] * w01 + src.Data[i11 + c] * w11;
                    dst.Data[o + c] = (byte)Math.Clamp((int)Math.Round(v), 0, 255);
                }
            }
        }
        return dst;
    }

    public static BgrImage Rotate180(BgrImage src)
    {
        var dst = new BgrImage(src.Width, src.Height);
        int rowBytes = src.Width * 3;
        for (int y = 0; y < src.Height; y++)
        {
            int srcRow = y * rowBytes;
            int dstRow = (src.Height - 1 - y) * rowBytes;
            for (int x = 0; x < src.Width; x++)
            {
                int si = srcRow + x * 3;
                int di = dstRow + (src.Width - 1 - x) * 3;
                dst.Data[di] = src.Data[si];
                dst.Data[di + 1] = src.Data[si + 1];
                dst.Data[di + 2] = src.Data[si + 2];
            }
        }
        return dst;
    }

    public static BgrImage SliceColumns(BgrImage src, int left, int width)
    {
        width = Math.Max(1, Math.Min(width, src.Width - left));
        var dst = new BgrImage(width, src.Height);
        for (int y = 0; y < src.Height; y++)
            Buffer.BlockCopy(src.Data, (y * src.Width + left) * 3, dst.Data, y * width * 3, width * 3);
        return dst;
    }

    /// <summary>按四角点透视裁切文字区域（INTER_LINEAR + border replicate；竖长结果旋转 90°）。</summary>
    public static BgrImage CropQuad(BgrImage src, PointF[] box)
    {
        int cropW = Math.Max(1, (int)Math.Max(Dist(box[0], box[1]), Dist(box[2], box[3])));
        int cropH = Math.Max(1, (int)Math.Max(Dist(box[0], box[3]), Dist(box[1], box[2])));
        // 求 dst 矩形 (1,1? 用 OpenCV warpPerspective 坐标 0..w/h) 到 src 四边形的单应矩阵 H（dst→src）
        double[] srcX = { box[0].X, box[1].X, box[2].X, box[3].X };
        double[] srcY = { box[0].Y, box[1].Y, box[2].Y, box[3].Y };
        double[] dstX = { 0, cropW, cropW, 0 };
        double[] dstY = { 0, 0, cropH, cropH };
        if (!TryHomography(dstX, dstY, srcX, srcY, out var h))
            throw new LocalOcrComponentException("local_ocr_error", "文字区域裁切变换失败。");
        var dst = new BgrImage(cropW, cropH);
        for (int y = 0; y < cropH; y++)
        {
            for (int x = 0; x < cropW; x++)
            {
                double w = h[6] * x + h[7] * y + h[8];
                if (Math.Abs(w) < 1e-12) w = 1e-12;
                double sx = (h[0] * x + h[1] * y + h[2]) / w;
                double sy = (h[3] * x + h[4] * y + h[5]) / w;
                SampleBilinear(src, sx, sy, dst.Data, (y * cropW + x) * 3);
            }
        }
        if (cropH * 1.0 / cropW >= 1.5)
            return Rotate90CcW(dst);
        return dst;
    }

    private static BgrImage Rotate90CcW(BgrImage src)
    {
        // np.rot90(img)：out[y, x] = src[x, srcW - 1 - y]
        var dst = new BgrImage(src.Height, src.Width);
        for (int y = 0; y < dst.Height; y++)
        {
            for (int x = 0; x < dst.Width; x++)
            {
                int sy = x;
                int sx = src.Width - 1 - y;
                int si = (sy * src.Width + sx) * 3;
                int di = (y * dst.Width + x) * 3;
                dst.Data[di] = src.Data[si];
                dst.Data[di + 1] = src.Data[si + 1];
                dst.Data[di + 2] = src.Data[si + 2];
            }
        }
        return dst;
    }

    private static void SampleBilinear(BgrImage src, double x, double y, byte[] dst, int di)
    {
        int x0 = (int)Math.Floor(x);
        int y0 = (int)Math.Floor(y);
        double ax = x - x0, ay = y - y0;
        int ix0 = Math.Clamp(x0, 0, src.Width - 1);
        int ix1 = Math.Clamp(x0 + 1, 0, src.Width - 1);
        int iy0 = Math.Clamp(y0, 0, src.Height - 1);
        int iy1 = Math.Clamp(y0 + 1, 0, src.Height - 1);
        int i00 = (iy0 * src.Width + ix0) * 3;
        int i10 = (iy0 * src.Width + ix1) * 3;
        int i01 = (iy1 * src.Width + ix0) * 3;
        int i11 = (iy1 * src.Width + ix1) * 3;
        double w00 = (1 - ax) * (1 - ay), w10 = ax * (1 - ay), w01 = (1 - ax) * ay, w11 = ax * ay;
        for (int c = 0; c < 3; c++)
        {
            double v = src.Data[i00 + c] * w00 + src.Data[i10 + c] * w10 +
                       src.Data[i01 + c] * w01 + src.Data[i11 + c] * w11;
            dst[di + c] = (byte)Math.Clamp((int)Math.Round(v), 0, 255);
        }
    }

    private static bool TryHomography(double[] xs, double[] ys, double[] xd, double[] yd, out double[] h)
    {
        // 4 组对应点求解 8 个未知数（h[8]=1）
        double[,] a = new double[8, 9];
        for (int i = 0; i < 4; i++)
        {
            double x = xs[i], y = ys[i], u = xd[i], v = yd[i];
            int r = i * 2;
            a[r, 0] = x; a[r, 1] = y; a[r, 2] = 1;
            a[r, 3] = 0; a[r, 4] = 0; a[r, 5] = 0;
            a[r, 6] = -u * x; a[r, 7] = -u * y; a[r, 8] = u;
            r++;
            a[r, 0] = 0; a[r, 1] = 0; a[r, 2] = 0;
            a[r, 3] = x; a[r, 4] = y; a[r, 5] = 1;
            a[r, 6] = -v * x; a[r, 7] = -v * y; a[r, 8] = v;
        }
        for (int col = 0; col < 8; col++)
        {
            int pivot = col;
            for (int r = col + 1; r < 8; r++)
                if (Math.Abs(a[r, col]) > Math.Abs(a[pivot, col])) pivot = r;
            if (Math.Abs(a[pivot, col]) < 1e-12) { h = Array.Empty<double>(); return false; }
            if (pivot != col)
                for (int c = col; c < 9; c++) (a[col, c], a[pivot, c]) = (a[pivot, c], a[col, c]);
            double div = a[col, col];
            for (int c = col; c < 9; c++) a[col, c] /= div;
            for (int r = 0; r < 8; r++)
            {
                if (r == col) continue;
                double f = a[r, col];
                if (Math.Abs(f) < 1e-15) continue;
                for (int c = col; c < 9; c++) a[r, c] -= f * a[col, c];
            }
        }
        h = new double[9];
        for (int i = 0; i < 8; i++) h[i] = a[i, 8];
        h[8] = 1.0;
        return true;
    }

    /// <summary>按 RapidOCR resize_norm_img 生成 CHW float 输入；outW/outH 大于图像时右侧/下方补 0。</summary>
    public static float[] NormalizeChw(BgrImage img, int outW = 0, int outH = 0)
    {
        int w = img.Width, h = img.Height;
        if (outW <= 0) outW = w;
        if (outH <= 0) outH = h;
        float[] data = new float[3 * outH * outW];
        int plane = outH * outW;
        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int si = (row + x) * 3;
                int di = y * outW + x;
                data[di] = img.Data[si] * (2f / 255f) - 1f;
                data[plane + di] = img.Data[si + 1] * (2f / 255f) - 1f;
                data[2 * plane + di] = img.Data[si + 2] * (2f / 255f) - 1f;
            }
        }
        return data;
    }

    private static double Dist(PointF a, PointF b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}