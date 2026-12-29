using HubVision.Interface;
using HubVision.Models;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
namespace HubVision
{
    /// <summary>
    /// 相机抽象基类
    /// </summary>
    public abstract class CameraBase : ICamera
    {
        // 相机列表
        protected List<string> _cameraNames = new();
        // 帧到达事件：参数(相机编号, 图像)。回调模式下SDK线程触发，订阅方需自行封送到UI线程
        public event Action<int, Bitmap> FrameReady;
        // 品牌类在回调里调用这个，把新帧抛给订阅者
        protected void RaiseFrameReady(int cameraId, Bitmap frame)
        {
            if (frame == null) return;
            FrameReady?.Invoke(cameraId, frame);
        }
        // 品牌名
        public abstract string Brand { get; }
        // 相机数量
        public int CameraCount => _cameraNames.Count;
        // 判断相机是否真的已打开（基类不知道各品牌怎么存设备，交给子类判断）
        public virtual bool IsConnected(int cameraId) => false;
        // 枚举相机
        public List<string> Enumerate()
        {
            try
            {
                _cameraNames = DoEnumerate();
                LogInfo($"枚举完成，发现{_cameraNames.Count}台相机");
                return _cameraNames;
            }
            catch (Exception ex)
            {
                LogError($"枚举异常: {ex.Message}");
                return new List<string>();
            }
        }
        // 连接相机
        public bool Connect(int cameraId)
        {
            if (cameraId < 0 || cameraId >= _cameraNames.Count)
            {
                LogError($"相机ID{cameraId}无效");
                return false;
            }
            try
            {
                bool ok = DoConnect(cameraId);
                LogInfo(ok ? $"相机{cameraId}已打开" : $"相机{cameraId}打开失败");
                return ok;
            }
            catch (Exception ex)
            {
                LogError($"相机{cameraId}打开异常: {ex.Message}");
                return false;
            }
        }
        // 取消连接
        public void Disconnect(int cameraId)
        {
            try
            {
                if (IsConnected(cameraId)) DoDisconnect(cameraId);
            }
            catch (Exception ex)
            {
                LogError($"相机{cameraId}关闭异常: {ex.Message}");
            }
        }
        // 取消全部连接
        public void DisconnectAll()
        {
            for (int i = 0; i < _cameraNames.Count; i++)
            {
                // 只关闭真正打开过的，避免越界
                if (IsConnected(i)) DoDisconnect(i);
            }
            LogInfo("所有相机已关闭");
        }
        public void SetContinuousMode(int cameraId)
        {
            try { DoSetContinuousMode(cameraId); }
            catch (Exception ex) { LogError($"设置连续模式失败: {ex.Message}"); }
        }
        public void SetSingleMode(int cameraId)
        {
            try { DoSetSingleMode(cameraId); }
            catch (Exception ex) { LogError($"设置单次模式失败: {ex.Message}"); }
        }
        public void StartGrabbing(int cameraId)
        {
            try { DoStartGrabbing(cameraId); }
            catch (Exception ex) { LogError($"开始采集失败: {ex.Message}"); }
        }
        public void StopGrabbing(int cameraId)
        {
            try { DoStopGrabbing(cameraId); }
            catch (Exception ex) { LogError($"停止采集失败: {ex.Message}"); }
        }
        // 抓取一帧图像（返回null表示失败，调用方负责Dispose）
        public Bitmap GrabFrame(int cameraId)
        {
            try { return DoGrabFrame(cameraId); }
            catch (Exception ex)
            {
                LogError($"抓图失败: {ex.Message}");
                return null;
            }
        }
        public CameraParams GetImageParam(int cameraId)
        {
            try { return DoGetImageParam(cameraId); }
            catch (Exception ex)
            {
                LogError($"读取参数失败: {ex.Message}");
                return null;
            }
        }
        public void ApplyImageParam(int cameraId, CameraParams p)
        {
            try { DoApplyImageParam(cameraId, p); }
            catch (Exception ex) { LogError($"应用参数失败: {ex.Message}"); }
        }
        protected void LogInfo(string m) => Console.WriteLine($"[{Brand}]{m}");
        protected void LogError(string m) => Console.WriteLine($"[{Brand}] 错误: {m}");
        protected abstract List<string> DoEnumerate();
        protected abstract bool DoConnect(int cameraId);
        protected abstract void DoDisconnect(int cameraId);
        protected abstract void DoSetContinuousMode(int cameraId);
        protected abstract void DoSetSingleMode(int cameraId);
        protected abstract void DoStartGrabbing(int cameraId);
        protected abstract void DoStopGrabbing(int cameraId);
        protected abstract Bitmap DoGrabFrame(int cameraId);
        protected abstract CameraParams DoGetImageParam(int cameraId);
        protected abstract void DoApplyImageParam(int cameraId, CameraParams param);
    }
}