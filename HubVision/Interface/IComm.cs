using System;
namespace HubVision.Interface
{
    /// <summary>
    /// 通信接口：TCP客户端/服务端、UDP、串口的统一抽象
    /// </summary>
    public interface IComm
    {
        string Name { get; }          // 通信名称（界面上用户起的）
        string Type { get; }          // 类型描述（如"TCP客户端"）
        bool IsOpen { get; }          // 是否已连接
        bool Open();                  // 建立（连接/监听/打开串口）
        void Close();                 // 关闭
        bool Send(byte[] data);       // 发送数据
        // 收到数据事件：在接收线程触发，订阅方需自行封送UI线程
        event Action<string, byte[]> DataReceived; // 参数(通信名称, 数据)
        event Action<string, string> StatusChanged; // 参数(通信名称, 状态描述)
    }
}