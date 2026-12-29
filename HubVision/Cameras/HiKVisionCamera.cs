using HubVision.Interface;
using HubVision.Models;
using MvCamCtrl.NET;
using MvCameraControl;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
namespace HubVision
{
    /// <summary>
    /// 海康相机
    /// </summary>
    public class HiKVisionCamera : CameraBase
    {
        // 设备类型：枚举时用（GigE + USB + GenTL）
        readonly DeviceTLayerType enumTLayerType =
            DeviceTLayerType.MvGigEDevice | DeviceTLayerType.MvUsbDevice |
            DeviceTLayerType.MvGenTLGigEDevice | DeviceTLayerType.MvGenTLCXPDevice |
            DeviceTLayerType.MvGenTLCameraLinkDevice | DeviceTLayerType.MvGenTLXoFDevice;
        // 已打开的相机列表（索引对应枚举顺序；null=该索引未打开）
        private readonly List<IDevice> _devices = new();
        // 设备信息列表（枚举结果）
        private List<IDeviceInfo> _deviceInfos = new();
        // 保护设备列表的锁（取图线程和UI线程会同时访问）
        private readonly object _lock = new();
        // SDK初始化标记：整个进程只初始化/销毁一次（static=全局一份，不属于某台相机）
        private static bool _sdkInitialized = false;
        // SDK初始化：首次枚举前调用
        private static void EnsureSdkInit()
        {
            if (_sdkInitialized) return;
            SDKSystem.Initialize();
            _sdkInitialized = true;
        }
        // SDK销毁：进程退出时由管理类调用
        public static void ShutdownSdk()
        {
            if (!_sdkInitialized) return;
            SDKSystem.Finalize();
            _sdkInitialized = false;
        }
        // 覆盖父类的虚实现
        public override string Brand => "海康";

        /// <summary>
        /// 判断相机是否连接
        /// </summary>
        /// <param name="cameraId">相机编号</param>
        /// <returns></returns>
        public override bool IsConnected(int cameraId)
        {
            lock (_lock)
                return cameraId >= 0 && cameraId < _devices.Count
                    && _devices[cameraId] != null && _devices[cameraId].IsConnected;
        }
        // 枚举相机
        protected override List<string> DoEnumerate()
        {
            EnsureSdkInit(); // 第一次用相机前必然先枚举，在这里兜底初始化SDK
            var names = new List<string>();
            int nRet = DeviceEnumerator.EnumDevices(enumTLayerType, out _deviceInfos);
            if (nRet != MvError.MV_OK)
            {
                LogError($"枚举失败，错误码: 0x{nRet:X}");
                _deviceInfos = new List<IDeviceInfo>();
                return names;
            }
            // ManufacturerName=厂家名，ModelName=型号，SerialNumber=序列号
            foreach (var info in _deviceInfos)
                names.Add($"{info.ManufacturerName} {info.ModelName}({info.SerialNumber})");
            return names;
        }
        // 连接相机
        protected override bool DoConnect(int cameraId)
        {
            IDevice dev = null;
            try
            {
                dev = DeviceFactory.CreateDevice(_deviceInfos[cameraId]);
                int nRet = dev.Open();
                if (nRet != MvError.MV_OK)
                {
                    dev.Dispose(); // 打开失败必须释放，否则设备句柄泄漏
                    LogError($"打开失败，错误码: 0x{nRet:X}");
                    return false;
                }
                // 官方Demo标准做法：打开后先设为连续采集 + 关闭触发
                // 否则相机可能停在触发模式，一直等信号采不到图
                dev.Parameters.SetEnumValueByString("AcquisitionMode", "Continuous");
                dev.Parameters.SetEnumValueByString("TriggerMode", "Off");
                lock (_lock)
                {
                    while (_devices.Count <= cameraId) _devices.Add(null);
                    if (_devices[cameraId] == null)
                    {
                        // 回调在打开时注册一次即可（放Start里会重复注册，一帧触发多次）
                        dev.StreamGrabber.FrameGrabedEvent += (s, e) => OnFrameGrabed(cameraId, e);
                    }
                    _devices[cameraId] = dev;
                }
                return true;
            }
            catch
            {
                dev?.Dispose();
                throw;
            }
        }
        // 关闭相机
        protected override void DoDisconnect(int cameraId)
        {
            lock (_lock)
            {
                var dev = _devices[cameraId];
                if (dev == null) return;
                try
                {
                    dev.StreamGrabber?.StopGrabbing();
                    dev.Close();
                    dev.Dispose();
                }
                finally
                {
                    _devices[cameraId] = null;
                }
            }
        }
        // 取设备：未打开返回null（防止没开相机就操作导致空引用崩溃）
        private IDevice GetDev(int cameraId)
        {
            lock (_lock)
            {
                var dev = cameraId >= 0 && cameraId < _devices.Count ? _devices[cameraId] : null;
                if (dev == null) LogError($"相机{cameraId}未打开，先点击【打开相机】");
                return dev;
            }
        }
        // 连续采集
        protected override void DoSetContinuousMode(int cameraId)
        {
            var dev = GetDev(cameraId); if (dev == null) return;
            dev.Parameters.SetEnumValueByString("AcquisitionMode", "Continuous");
            dev.Parameters.SetEnumValueByString("TriggerMode", "Off");
        }
        // 单次采集
        protected override void DoSetSingleMode(int cameraId)
        {
            var dev = GetDev(cameraId); if (dev == null) return;
            dev.Parameters.SetEnumValueByString("AcquisitionMode", "Single");
        }
        // 取图回调：SDK来一帧自动执行一次（在SDK线程，非UI线程！）
        private void OnFrameGrabed(int cameraId, FrameGrabbedEventArgs e)
        {
            try
            {
                // ToBitmap会把非托管内存拷到托管Bitmap，
                // 转换后SDK缓存自动复用，事件帧不用调FreeImageBuffer（官方示例同款）
                var bmp = e.FrameOut.Image.ToBitmap();
                RaiseFrameReady(cameraId, bmp);
            }
            catch (Exception ex)
            {
                LogError($"帧转换失败: {ex.Message}");
            }
        }
        // 抓取图像：开始取流（回调已在连接时注册过）
        protected override void DoStartGrabbing(int cameraId)
        {
            var dev = GetDev(cameraId); if (dev == null) return;
            dev.StreamGrabber.StartGrabbing();
        }
        // 停止抓图
        protected override void DoStopGrabbing(int cameraId)
        {
            var dev = GetDev(cameraId); if (dev == null) return;
            dev.StreamGrabber.StopGrabbing();
        }
        // 抓一帧图像并转成Bitmap（调用方负责Dispose；失败返回null）
        protected override Bitmap DoGrabFrame(int cameraId)
        {
            var dev = GetDev(cameraId); if (dev == null) return null;
            int nRet = dev.StreamGrabber.GetImageBuffer(1000, out IFrameOut frameOut);
            if (nRet != MvError.MV_OK)
            {
                LogError($"取图失败，错误码: 0x{nRet:X}");
                return null;
            }
            try
            {
                return frameOut.Image.ToBitmap(); // 官方BasicDemo同款转换
            }
            finally
            {
                dev.StreamGrabber.FreeImageBuffer(frameOut); // 必须释放缓存，否则内存持续增长
            }
        }
        // 获取图像参数
        protected override CameraParams DoGetImageParam(int cameraId)
        {
            var dev = GetDev(cameraId);
            if (dev == null) return null;
            var param = dev.Parameters;
            // 注意：Get*Value 的返回值是错误码，真实值在 out 的 IValue 对象里
            int nRetW = param.GetIntValue("Width", out IIntValue w);
            int nRetH = param.GetIntValue("Height", out IIntValue h);
            int nRetE = param.GetFloatValue("ExposureTime", out IFloatValue e);
            int nRetG = param.GetFloatValue("Gain", out IFloatValue g);
            if (nRetW != MvError.MV_OK || nRetH != MvError.MV_OK)
                LogError($"读宽高失败: W=0x{nRetW:X} H=0x{nRetH:X}");
            return new CameraParams
            {
                CameraId = cameraId,
                Width = nRetW == MvError.MV_OK ? (int)w.CurValue : 0,
                Height = nRetH == MvError.MV_OK ? (int)h.CurValue : 0,
                Exposure = nRetE == MvError.MV_OK ? e.CurValue : 0f,
                // IFloatValue自带Min/Max/Inc，直接从相机读范围（每款相机不同）
                ExposureMin = nRetE == MvError.MV_OK ? e.Min : 0f,
                ExposureMax = nRetE == MvError.MV_OK ? e.Max : 0f,
                ExposureInc = 1f, // 本版本IFloatValue无Inc属性，步进固定1
                GainMin = nRetG == MvError.MV_OK ? g.Min : 0f,
                GainMax = nRetG == MvError.MV_OK ? g.Max : 0f,
                GainInc = 1f,
                Gain = nRetG == MvError.MV_OK ? g.CurValue : 0f,
            };
        }
        // 设置图像参数
        protected override void DoApplyImageParam(int cameraId, CameraParams p)
        {
            var dev = GetDev(cameraId); if (dev == null) return;
            var param = dev.Parameters;
            int nRet = param.SetFloatValue("ExposureTime", p.Exposure);
            if (nRet != MvError.MV_OK) LogError($"设置曝光失败，错误码: 0x{nRet:X}");
            nRet = param.SetFloatValue("Gain", p.Gain);
            if (nRet != MvError.MV_OK) LogError($"设置增益失败，错误码: 0x{nRet:X}");
        }
    }
}