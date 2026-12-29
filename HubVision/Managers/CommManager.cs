using HubVision.Comms;
using HubVision.Interface;
using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Linq;
namespace HubVision
{
    /// <summary>
    /// 通信管理：界面唯一入口，管理所有通信通道（TCP/UDP/串口）
    /// </summary>
    public class CommManager : IDisposable
    {
        // 已创建的通信通道列表（含未连接的）
        private readonly List<IComm> _channels = new();
        public IReadOnlyList<IComm> Channels => _channels;
        // 转发所有通道的数据与状态事件，界面订阅一次即可
        public event Action<string, byte[]> DataReceived;
        public event Action<string, string> StatusChanged;
        public CommManager()
        {
        }
        /// <summary>
        /// 创建通道（不连接，只登记）。kind: "TCP客户端"/"TCP服务端"/"UDP"/"串口"
        /// </summary>
        public IComm Create(string kind, string name, string ip, int port,
                            string serialPort = "COM1", int baud = 9600,
                            int dataBits = 8, StopBits stopBits = StopBits.One, Parity parity = Parity.None)
        {
            // 重名检查
            if (_channels.Any(c => c.Name == name))
                throw new InvalidOperationException($"通信名称\"{name}\"已存在");
            IComm comm = kind switch
            {
                "TCP客户端" => new TcpClientComm(name, ip, port),
                "TCP服务端" => new TcpServerComm(name, port),
                "串口" => new SerialComm(name, serialPort, baud, dataBits, stopBits, parity),
                _ => throw new ArgumentException("未知或不支持的通信类型:" + kind)
            };
            comm.DataReceived += (n, d) => DataReceived?.Invoke(n, d);
            comm.StatusChanged += (n, s) => StatusChanged?.Invoke(n, s);
            _channels.Add(comm);
            return comm;
        }
        public bool Connect(string name) => _channels.FirstOrDefault(c => c.Name == name)?.Open() == true;
        public void Disconnect(string name) => _channels.FirstOrDefault(c => c.Name == name)?.Close();
        public IComm Find(string name) => _channels.FirstOrDefault(c => c.Name == name);
        // 移除通道：先断开再从列表删除（界面上点“删除”列时调）
        public bool Remove(string name)
        {
            var comm = _channels.FirstOrDefault(c => c.Name == name);
            if (comm == null) return false;
            comm.Close();
            _channels.Remove(comm);
            return true;
        }
        // 程序退出时关闭全部通道
        public void Dispose()
        {
            foreach (var c in _channels) c.Close();
            _channels.Clear();
        }
    }
}