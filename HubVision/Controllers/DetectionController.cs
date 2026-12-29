using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using HubVision.Detectors;
using HubVision.Helpers;
using HubVision.Models;
namespace HubVision.Controllers
{
    /// <summary>
    /// 检测流程控制器：封装单次检测、连续检测（生产者-消费者队列）、阈值同步。
    /// 界面(Form1)只做按钮转调，检测状态机与线程模型都在本类内。
    ///
    /// 线程规矩：
    /// - 相机SDK回调线程只允许向 _detectQueue 投递帧（EnqueueFrame）
    /// - 检测在后台Task里跑，回UI一律 BeginInvoke
    /// - 单次检测完成后的停采集在UI线程执行，避免SDK回调里调Stop的死锁
    /// </summary>
    public class DetectionController
    {
        private readonly YoloOnnxDetector _detector;
        private readonly PictureBox _pic;          // 结果标注图贴这里
        private readonly UiLogger _log;            // 检测日志
        private readonly Action<int> _stopCamera;  // 停采集（UI线程执行）
        private volatile bool _detectOnce = false;
        private volatile bool _detectContinuous = false;
        private CancellationTokenSource _detectCts;
        // 检测帧队列：容量2，满时丢最旧帧，防推理慢于帧率导致堆积
        private readonly BlockingCollection<Bitmap> _detectQueue = new BlockingCollection<Bitmap>(2);
        /// <summary>连续检测是否运行中</summary>
        public bool IsContinuous => _detectContinuous;
        public DetectionController(YoloOnnxDetector detector, PictureBox pic, UiLogger log,
                                   Action<int> stopCamera)
        {
            _detector = detector;
            _pic = pic;
            _log = log;
            _stopCamera = stopCamera;
        }
        /// <summary>同步置信度/IoU阈值（UI线程调用，从界面控件读）</summary>
        public void SyncThresholds(float conf, float iou)
        {
            _detector.ConfidenceThreshold = conf;
            _detector.IouThreshold = iou;
        }
        /// <summary>触发单次检测：只置标志（相机采集启动由Form1负责），帧由相机回调送入OnFrame</summary>
        public bool TriggerOnce()
        {
            if (_detectContinuous) return false; // 连续检测中忽略
            _detectOnce = true;
            return true;
        }
        /// <summary>启动连续检测：消费Task + 置连续标志</summary>
        public void StartContinuous()
        {
            if (_detectContinuous) return;
            _detectContinuous = true;
            _detectCts = new CancellationTokenSource();
            Task.Run(() => DetectLoop(_detectCts.Token));
            _log.Log("信息", "连续检测已启动");
        }
        /// <summary>停止连续检测</summary>
        public void Stop()
        {
            if (!_detectContinuous) return;
            _detectContinuous = false;
            _detectCts?.Cancel();
            _log.Log("信息", "连续检测已停止");
        }
        /// <summary>
        /// 相机回调线程调用：把新帧送进检测流程。
        /// 单次模式走独立Task（DetectLoop没跑，进队列没人消费）；连续模式进队列。
        /// 本方法必须把frame的所有权接过来（调用方不再用这帧做检测用途）。
        /// </summary>
        public void OnFrame(Bitmap frame, int cameraId)
        {
            if (_detectOnce)
            {
                _detectOnce = false;
                var once = (Bitmap)frame.Clone();
                Task.Run(() => RunSingleDetect(once, cameraId));
            }
            else if (_detectContinuous)
            {
                var clone = (Bitmap)frame.Clone();
                if (!_detectQueue.TryAdd(clone)) clone.Dispose(); // 满了丢这帧
            }
        }
        // 单次检测：后台Task跑推理，完了BeginInvoke回UI贴图+日志+自动停采集
        private void RunSingleDetect(Bitmap frame, int camId)
        {
            var outcome = _detector.Detect(frame);
            frame.Dispose();
            if (outcome.Error != null)
            {
                _pic.BeginInvoke(new Action(() => _log.Log("错误", "检测异常：" + outcome.Error)));
                return;
            }
            var oc = outcome;
            try
            {
                _pic.BeginInvoke(new Action(() =>
                {
                    ShowOutcome(oc);
                    // 检测完成自动停采集（UI线程里调，遵守"回调里不Stop"的死锁规矩）
                    if (!_detectContinuous) _stopCamera(camId);
                }));
            }
            catch (ObjectDisposedException) { oc.AnnotatedImage?.Dispose(); }
        }
        // 连续检测消费循环：阻塞等队列，检测完回UI
        private void DetectLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                Bitmap frame;
                try { frame = _detectQueue.Take(token); }
                catch (OperationCanceledException) { break; }
                var outcome = _detector.Detect(frame);
                frame.Dispose(); // 检测完立即还内存，标注图另有一份
                if (outcome.Error != null)
                {
                    _pic.BeginInvoke(new Action(() => _log.Log("错误", "检测异常：" + outcome.Error)));
                    continue;
                }
                var oc = outcome;
                try
                {
                    _pic.BeginInvoke(new Action(() => ShowOutcome(oc)));
                }
                catch (ObjectDisposedException) { oc.AnnotatedImage?.Dispose(); }
            }
        }
        // 贴图+写日志（必须在UI线程）
        private void ShowOutcome(DetectOutcome oc)
        {
            var old = _pic.Image;
            _pic.Image = oc.AnnotatedImage;
            old?.Dispose();
            _log.Log(oc.Ok ? "信息" : "警告",
                $"检出 {oc.Count} 个目标 | {(oc.Ok ? "OK" : "NG")} | {oc.ElapsedMs:F0} ms");
        }
    }
}