# HubVision — 基于 YOLO11 的工业视觉目标检测平台

通用机器视觉检测平台（.NET 8 / WinForms / SunnyUI）。

集成工业相机采集、YOLO11 ONNX 目标检测与多种工业通信（串口 / TCP 客户端 / TCP 服务端），
支持单次检测与连续检测，适用于视觉定位、计数、缺陷检测等通用视觉场景。

![软件界面](界面预览.png)

## 功能特性

- **YOLO 目标检测**：基于 ONNX Runtime 加载 YOLO11 ONNX 模型，Letterbox 预处理 → 张量推理 → NMS → 坐标反算，
  支持置信度 / IoU 阈值实时调节，内置 COCO80 类别名
- **相机采集**：海康工业相机（MvCameraControl.Net），支持枚举、打开/关闭、开始/停止采集、曝光等参数设置；
  通过 `ICamera` + `CameraFactory` 抽象，便于扩展其他品牌相机
- **多通信方式**：串口、TCP 客户端、TCP 服务端三种，通过 `IComm` 接口统一，支持运行时创建/连接/收发与字符触发检测
- **单次 / 连续检测**：`DetectionController` 用生产者-消费者队列（容量 2，满则丢最旧帧）解耦采集与推理，
  画面标注结果并输出检测日志
- **界面**：SunnyUI 控件库，分相机区、通信区、检测区与双日志（通信日志 / 检测日志）

## 技术栈

| 项 | 说明 |
|---|---|
| 框架 | .NET 8（net8.0-windows）、WinForms |
| UI | SunnyUI 3.9.8 |
| 推理 | Microsoft.ML.OnnxRuntime 1.30.0（CPU） |
| 串口 | System.IO.Ports 10.0.12 |
| 相机 | 海康 MvCameraControl.Net.dll（`HubVision/Libs/`） |
| 模型 | `ModelFiles/yolo11s.onnx`（YOLO11s，COCO80） |

## 运行依赖

1. .NET 8 运行时 / SDK
2. 海康 MVS 相机驱动与 SDK；将 `MvCameraControl.Net.dll` 放入 `HubVision/Libs/`
3. YOLO ONNX 模型：
   - 仓库不含大模型文件，请自行准备 `yolo11s.onnx` 放到与 `HubVision.sln` 同级的 `ModelFiles/`（或界面「加载模型」时手动选择任意 ONNX）
   - 项目已在 csproj 中配置：生成/发布时自动把 `ModelFiles/*.onnx` 复制到输出目录
4. NuGet 包（`SunnyUI`、`Microsoft.ML.OnnxRuntime`、`System.IO.Ports`）由 VS 自动还原

## 快速开始

1. 用 Visual Studio 2022 打开 `HubVision.sln`
2. 编译（首次会还原 NuGet 包）
3. 运行程序：
   - 相机区「刷新」→「打开相机」→「开始采集」
   - 检测区「加载模型」选择 `.onnx`
   - 点「单次运行」或「连续检测」，或由通信收到的触发字符触发一次检测
   - 通信区可创建串口 / TCP 客户端 / TCP 服务端并连接收发

## 目录结构

```
HubVision/
├── HubVision.sln
├── ModelFiles/                 # YOLO ONNX 模型（需自行放置）
└── HubVision/
    ├── Program.cs / Form1.cs   # 入口与主界面
    ├── Controllers/
    │   └── DetectionController.cs  # 检测状态机、生产者-消费者队列、线程调度
    ├── Detectors/
    │   └── YoloOnnxDetector.cs     # ONNX 推理（Letterbox / NMS / 坐标反算）
    ├── Cameras/                # ICamera、CameraBase、HiKVisionCamera
    ├── Comms/                  # IComm、SerialComm、TcpClientComm、TcpServerComm
    ├── Managers/               # CameraFactory / CameraManager / CommManager
    ├── Models/                 # CameraParams、DetectionResult
    ├── Interface/              # ICamera、IComm
    ├── Helpers/                # UiLogger
    └── Libs/                   # MvCameraControl.Net.dll（需自行放置）
```

## 线程模型说明

`DetectionController` 约定：相机 SDK 回调线程只向检测队列投递帧；推理在后台 Task 执行；
回 UI 一律 `BeginInvoke`；单次检测完成后的停采集在 UI 线程执行，避免在 SDK 回调里调用 Stop 导致死锁。
