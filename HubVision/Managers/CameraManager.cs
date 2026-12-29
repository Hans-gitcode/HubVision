using HubVision.Interface;
using HubVision.Managers;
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
    /// 相机管理：界面唯一入口，界面上所有相机操作都通过本类
    /// </summary>
    public class CameraManager : IDisposable
    {
        private readonly ICamera _camera;
        public CameraManager(string brand) => _camera = CameraFactory.Create(brand);
        // 帧到达事件转发：界面订阅这个即可收到新图（SDK线程触发，界面需Invoke）
        public event Action<int, Bitmap> FrameReady
        {
            add { if (_camera != null) _camera.FrameReady += value; }
            remove { if (_camera != null) _camera.FrameReady -= value; }
        }
        public string Brand => _camera.Brand;
        public int CameraCount => _camera.CameraCount;
        public List<string> Scan() => _camera.Enumerate(); // Scan=扫描相机
        public bool Open(int id) => _camera.Connect(id);   // Open=打开，id=相机编号
        public void Close(int id) => _camera.Disconnect(id);
        public void CloseAll() => _camera.DisconnectAll();
        public bool IsOpen(int id) => _camera.IsConnected(id); // 判断相机是否已打开
        public void Continuous(int id) => _camera.SetContinuousMode(id);
        public void Single(int id) => _camera.SetSingleMode(id);
        public void Start(int id) => _camera.StartGrabbing(id);  // 开始采集
        public void Stop(int id) => _camera.StopGrabbing(id);    // 停止采集
        public Bitmap Grab(int id) => _camera?.GrabFrame(id);     // 抓一帧图像（调用方负责Dispose）
        public CameraParams GetParams(int id) => _camera?.GetImageParam(id);
        public void SetParams(int id, CameraParams p) => _camera?.ApplyImageParam(id, p);
        // 程序退出时收尾：关闭所有相机 + 销毁品牌SDK
        public void Dispose()
        {
            _camera?.DisconnectAll();
            if (_camera is HiKVisionCamera) HiKVisionCamera.ShutdownSdk();
        }
    }
}