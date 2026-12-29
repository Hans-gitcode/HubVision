using System;
using System.Net.Sockets;
using System.Text;
namespace HubVision.Comms
{
    /// <summary>
    /// TCP客户端：主动连接服务器
    /// </summary>
    public class TcpClientComm : HubVision.Interface.IComm
    {
        public string Name { get; }
        public string Type => "TCP客户端";
        public bool IsOpen => _client?.Connected == true;
        private TcpClient _client;
        private NetworkStream _stream;
        private readonly string _ip;
        private readonly int _port;
        private byte[] _buffer = new byte[4096];
        public event Action<string, byte[]> DataReceived;
        public event Action<string, string> StatusChanged;
        public TcpClientComm(string name, string ip, int port)
        {
            Name = name; _ip = ip; _port = port;
        }
        public bool Open()
        {
            try
            {
                Close();
                _client = new TcpClient();
                var ar = _client.BeginConnect(_ip, _port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(3000)) // 3秒连不上算失败
                {
                    _client.Close(); _client = null;
                    StatusChanged?.Invoke(Name, $"连接{_ip}:{_port}超时");
                    return false;
                }
                _client.EndConnect(ar);
                _stream = _client.GetStream();
                _stream.BeginRead(_buffer, 0, _buffer.Length, OnRead, null); // 开始异步收数据
                StatusChanged?.Invoke(Name, $"已连接{_ip}:{_port}");
                return true;
            }
            catch (Exception ex)
            {
                Close();
                StatusChanged?.Invoke(Name, "连接失败:" + ex.Message);
                return false;
            }
        }
        // 异步读回调：收到数据就抛事件，然后继续挂起下一次读
        private void OnRead(IAsyncResult ar)
        {
            var stream = _stream;       // 快照：回调只用自己的引用，不碰可能被Close清空的字段
            if (stream == null) return; // Close已执行，直接退出
            try
            {
                int n = stream.EndRead(ar);
                if (n <= 0) { StatusChanged?.Invoke(Name, "连接已断开"); Close(); return; }
                var data = new byte[n];
                Array.Copy(_buffer, data, n);
                DataReceived?.Invoke(Name, data);
                stream.BeginRead(_buffer, 0, _buffer.Length, OnRead, null);
            }
            catch { StatusChanged?.Invoke(Name, "接收异常，连接关闭"); Close(); }
        }
        public bool Send(byte[] data)
        {
            try { _stream?.Write(data, 0, data.Length); return true; }
            catch { return false; }
        }
        public void Close()
        {
            try { _stream?.Close(); _client?.Close(); }
            catch { }
            _stream = null; _client = null;
        }
    }
}