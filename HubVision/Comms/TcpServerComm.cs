using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
namespace HubVision.Comms
{
    /// <summary>
    /// TCP服务端：监听端口等对方来连（支持多个客户端，广播发送）
    /// </summary>
    public class TcpServerComm : HubVision.Interface.IComm
    {
        public string Name { get; }
        public string Type => "TCP服务端";
        public bool IsOpen => _listener != null;
        private TcpListener _listener;
        private readonly List<TcpClient> _clients = new();
        private readonly int _port;
        public event Action<string, byte[]> DataReceived;
        public event Action<string, string> StatusChanged;
        public TcpServerComm(string name, int port) { Name = name; _port = port; }
        public bool Open()
        {
            try
            {
                Close();
                _listener = new TcpListener(IPAddress.Any, _port);
                _listener.Start();
                _listener.BeginAcceptTcpClient(OnAccept, null); // 开始等客户端接入
                StatusChanged?.Invoke(Name, $"监听端口{_port}，等待接入");
                return true;
            }
            catch (Exception ex)
            {
                Close();
                StatusChanged?.Invoke(Name, "监听失败:" + ex.Message);
                return false;
            }
        }
        // 有客户端连进来：记下它，收它的数据，继续等下一个
        private void OnAccept(IAsyncResult ar)
        {
            if (_listener == null) return;
            try
            {
                var client = _listener.EndAcceptTcpClient(ar);
                lock (_clients) _clients.Add(client);
                StatusChanged?.Invoke(Name, $"客户端接入:{client.Client.RemoteEndPoint}");
                var buf = new byte[4096];
                client.GetStream().BeginRead(buf, 0, buf.Length, ar2 =>
                {
                    OnRead(client, buf, ar2);
                }, null);
                _listener.BeginAcceptTcpClient(OnAccept, null);
            }
            catch { }
        }
        private void OnRead(TcpClient client, byte[] buf, IAsyncResult ar)
        {
            try
            {
                int n = client.GetStream().EndRead(ar);
                if (n <= 0) { RemoveClient(client); return; }
                var data = new byte[n];
                Array.Copy(buf, data, n);
                DataReceived?.Invoke(Name, data);
                client.GetStream().BeginRead(buf, 0, buf.Length, ar2 => OnRead(client, buf, ar2), null);
            }
            catch { RemoveClient(client); }
        }
        private void RemoveClient(TcpClient client)
        {
            lock (_clients) _clients.Remove(client);
            try { client.Close(); } catch { }
            StatusChanged?.Invoke(Name, "客户端断开");
        }
        public bool Send(byte[] data)
        {
            bool ok = false;
            lock (_clients)
            {
                foreach (var c in _clients.ToArray()) // 广播给所有客户端
                {
                    try { c.GetStream().Write(data, 0, data.Length); ok = true; }
                    catch { RemoveClient(c); }
                }
            }
            return ok;
        }
        public void Close()
        {
            try
            {
                _listener?.Stop(); _listener = null;
                lock (_clients) { foreach (var c in _clients) try { c.Close(); } catch { } _clients.Clear(); }
            }
            catch { }
        }
    }
}