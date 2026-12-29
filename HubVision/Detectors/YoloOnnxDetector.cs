using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HubVision.Models;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
namespace HubVision.Detectors
{
    /// <summary>
    /// YOLO ONNX 推理器（YOLOv8/v11 检测模型）。
    /// 输入尺寸、类别名均从模型元数据动态读取，不写死——换模型不改代码。
    /// </summary>
    public class YoloOnnxDetector : IDisposable
    {
        private InferenceSession _session;
        private string _inputName;
        private int _inW = 640, _inH = 640;   // 模型输入尺寸（从元数据读）
        /// <summary>模型是否已加载</summary>
        public bool IsLoaded => _session != null;
        /// <summary>类别名（从模型元数据读，读不到回退COCO 80类）</summary>
        public string[] ClassNames { get; private set; } = COCO80;
        /// <summary>置信度阈值：低于此分数的框丢弃</summary>
        public float ConfidenceThreshold { get; set; } = 0.5f;
        /// <summary>NMS 的 IoU 阈值：重叠超过此值判为重复框删除</summary>
        public float IouThreshold { get; set; } = 0.45f;
        /// <summary>模型输入尺寸（仅用于日志显示）</summary>
        public int InputWidth => _inW;
        public int InputHeight => _inH;
        // ==================== 加载模型 ====================
        public void LoadModel(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                throw new FileNotFoundException("模型文件不存在", path);
            _session?.Dispose();
            _session = new InferenceSession(path);
            // 输入名与输入尺寸：从元数据动态读，不写死
            var inputMeta = _session.InputMetadata.First();
            _inputName = inputMeta.Key;
            var dims = inputMeta.Value.Dimensions;   // 形如 [1,3,640,640]
            if (dims.Length >= 4 && dims[2] > 0 && dims[3] > 0)
            {
                _inH = dims[2];
                _inW = dims[3];
            }
            // 类别名：ultralytics 导出的模型把 names 嵌在元数据里，形如
            // "{0: 'person', 1: 'bicycle', ...}" —— 正则解析出 序号→名字
            if (_session.ModelMetadata.CustomMetadataMap.TryGetValue("names", out var namesRaw))
            {
                var pairs = Regex.Matches(namesRaw, @"(\d+)\s*:\s*'([^']+)'")
                                 .Select(m => (int.Parse(m.Groups[1].Value), m.Groups[2].Value))
                                 .OrderBy(p => p.Item1)
                                 .ToArray();
                if (pairs.Length > 0)
                    ClassNames = pairs.Select(p => p.Item2).ToArray();
            }
        }
        // ==================== 推理主流程 ====================
        public DetectOutcome Detect(Bitmap image)
        {
            if (!IsLoaded) return DetectOutcome.Fail("模型未加载");
            if (image == null) return DetectOutcome.Fail("图像为空");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var results = RunInference(image);
                sw.Stop();
                var annotated = DrawAnnotations(image, results);
                return new DetectOutcome
                {
                    Ok = results.Count > 0,
                    Count = results.Count,
                    ElapsedMs = sw.Elapsed.TotalMilliseconds,
                    AnnotatedImage = annotated
                };
            }
            catch (Exception ex)
            {
                sw.Stop();
                return DetectOutcome.Fail(ex.Message);
            }
        }
        /// <summary>真推理：预处理→Tensor→Run→解析→NMS→坐标反算</summary>
        private List<DetectionResult> RunInference(Bitmap image)
        {
            // ---- 1. Letterbox：等比缩放到输入尺寸，边缘填灰，记录变换参数 ----
            float scale = Math.Min((float)_inW / image.Width, (float)_inH / image.Height);
            int newW = (int)Math.Round(image.Width * scale);
            int newH = (int)Math.Round(image.Height * scale);
            int padX = (_inW - newW) / 2;
            int padY = (_inH - newH) / 2;
            using var letterboxed = new Bitmap(_inW, _inH, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(letterboxed))
            {
                g.Clear(Color.FromArgb(114, 114, 114));   // YOLO 标准填灰值
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
                g.DrawImage(image, padX, padY, newW, newH);
            }
            // ---- 2. Bitmap → Tensor：RGB、归一化0~1、NCHW布局 ----
            var tensor = new DenseTensor<float>(new[] { 1, 3, _inH, _inW });
            var rect = new Rectangle(0, 0, _inW, _inH);
            var bmpData = letterboxed.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                unsafe
                {
                    byte* basePtr = (byte*)bmpData.Scan0;
                    int stride = bmpData.Stride;
                    int chH = _inH * _inW;   // 单通道平面大小，NCHW按通道分平面
                    for (int y = 0; y < _inH; y++)
                    {
                        byte* row = basePtr + y * stride;
                        int rowBase = y * _inW;
                        for (int x = 0; x < _inW; x++)
                        {
                            int i = rowBase + x;
                            int p = x * 3;
                            tensor[0, 0, y, x] = row[p + 2] / 255f;  // R（BMP是BGR序）
                            tensor[0, 1, y, x] = row[p + 1] / 255f;  // G
                            tensor[0, 2, y, x] = row[p] / 255f;      // B
                        }
                    }
                }
            }
            finally { letterboxed.UnlockBits(bmpData); }
            // ---- 3. 推理 ----
            var inputs = NamedOnnxValue.CreateFromTensor(_inputName, tensor);   // NamedOnnxValue不可Dispose，随作用域释放
            using var outputs = _session.Run(new[] { inputs });
            var output = (DenseTensor<float>)outputs.First().Value;   // 形状 [1, 4+nc, 8400]
            int ch = output.Dimensions[1];     // 4 + 类别数
            int anchors = output.Dimensions[2];// 8400
            int nc = ch - 4;
            if (nc != ClassNames.Length)
                ClassNames = Enumerable.Range(0, nc).Select(i => "class" + i).ToArray(); // 兜底
            // ---- 4. 解析 + 置信度过滤 ----
            var candidates = new List<DetectionResult>();
            for (int a = 0; a < anchors; a++)
            {
                // 找最大类别分数
                float best = 0; int bestCls = -1;
                for (int c = 0; c < nc; c++)
                {
                    float s = output[0, 4 + c, a];
                    if (s > best) { best = s; bestCls = c; }
                }
                if (best < ConfidenceThreshold) continue;
                float cx = output[0, 0, a], cy = output[0, 1, a];
                float w = output[0, 2, a], h = output[0, 3, a];
                // ---- 6. 坐标反算：除缩放、减偏移，还原到原图 ----
                float x1 = (cx - w / 2 - padX) / scale;
                float y1 = (cy - h / 2 - padY) / scale;
                float bw = w / scale, bh = h / scale;
                candidates.Add(new DetectionResult(ClassNames[bestCls], best,
                    new Rectangle((int)Math.Max(0, x1), (int)Math.Max(0, y1),
                                  (int)bw, (int)bh)));
            }
            // ---- 5. NMS：按分数降序，重叠IoU超阈值的删掉 ----
            return NMS(candidates);
        }
        private static List<DetectionResult> NMS(List<DetectionResult> boxes)
        {
            var sorted = boxes.OrderByDescending(b => b.Score).ToList();
            var keep = new List<DetectionResult>();
            while (sorted.Count > 0)
            {
                var best = sorted[0];
                keep.Add(best);
                sorted.RemoveAt(0);
                // 删除与已保留最优框重叠过大的
                sorted.RemoveAll(b => IoU(best.Box, b.Box) > 0.45f);
            }
            return keep;
        }
        private static float IoU(Rectangle a, Rectangle b)
        {
            int ix = Math.Max(0, Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left));
            int iy = Math.Max(0, Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top));
            float inter = (float)ix * iy;
            float union = a.Width * (float)a.Height + b.Width * (float)b.Height - inter;
            return union <= 0 ? 0 : inter / union;
        }
        /// <summary>在图像副本上画检测框和标签（不动原图）</summary>
        private Bitmap DrawAnnotations(Bitmap src, List<DetectionResult> results)
        {
            var bmp = new Bitmap(src);
            using var g = Graphics.FromImage(bmp);
            foreach (var r in results)
            {
                using var pen = new Pen(Color.Lime, 3);
                g.DrawRectangle(pen, r.Box);
                string label = $"{r.ClassName} {r.Score:F2}";
                using var font = new Font("宋体", 16, FontStyle.Bold);
                var size = g.MeasureString(label, font);
                var bg = new Rectangle(r.Box.X, Math.Max(0, r.Box.Y - (int)size.Height - 4),
                                       (int)size.Width + 6, (int)size.Height + 4);
                using var bgBrush = new SolidBrush(Color.Lime);
                g.FillRectangle(bgBrush, bg);
                using var textBrush = new SolidBrush(Color.Black);
                g.DrawString(label, font, textBrush, bg.X + 3, bg.Y + 2);
            }
            return bmp;
        }
        public void Dispose()
        {
            _session?.Dispose();
            _session = null;
        }
        // COCO 80 类兜底表（正常情况下类别名从模型元数据读，不会用到这张表）
        private static readonly string[] COCO80 =
        {
            "person","bicycle","car","motorcycle","airplane","bus","train","truck","boat","traffic light",
            "fire hydrant","stop sign","parking meter","bench","bird","cat","dog","horse","sheep","cow",
            "elephant","bear","zebra","giraffe","backpack","umbrella","handbag","tie","suitcase","frisbee",
            "skis","snowboard","sports ball","kite","baseball bat","baseball glove","skateboard","surfboard",
            "tennis racket","bottle","wine glass","cup","fork","knife","spoon","bowl","banana","apple",
            "sandwich","orange","broccoli","carrot","hot dog","pizza","donut","cake","chair","couch",
            "potted plant","bed","dining table","toilet","tv","laptop","mouse","remote","keyboard","cell phone",
            "microwave","oven","toaster","sink","refrigerator","book","clock","vase","scissors","teddy bear",
            "hair drier","toothbrush"
        };
    }
}