using System;
using System.Collections.Generic;
using System.Drawing;
using HubVision.Models;
namespace HubVision.Interface
{
    /// <summary>
    /// 相机接口
    /// </summary>
    public interface ICamera
    {
        // 帧到达事件：参数(相机编号, 图像)。回调模式下在SDK线程触发，订阅方需自行封送到UI线程
        event Action<int, Bitmap> FrameReady;
        string Brand { get; }        // 品牌名（只读）
        int CameraCount { get; }     // 相机数量
        List<string> Enumerate();    // 遍历相机，返回相机列表
        bool IsConnected(int cameraId); // 判断相机是否已打开
        bool Connect(int cameraId);   // 打开相机，按索引
        void Disconnect(int cameraId); // 关闭相机，按索引
        void DisconnectAll(); // 关闭所有相机
        void SetContinuousMode(int cameraId); //设置连续采集模式
        void SetSingleMode(int cameraId); // 设置单次采集模式
        void StartGrabbing(int cameraId); // 开始采集
        void StopGrabbing(int cameraId); // 停止采集
        Bitmap GrabFrame(int cameraId); // 抓取一帧图像（调用方负责 Dispose）
        CameraParams GetImageParam(int cameraId); // 获取图像参数
        void ApplyImageParam(int cameraId, CameraParams param); // 应用图像参数
    }
}