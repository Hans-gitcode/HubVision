using System;
using System.IO.Ports;
using System.Text;
namespace HubVision.Comms
{
    /// <summary>
    /// 串口通信
    /// </summary>
    public class SerialComm : HubVision.Interface.IComm
    {
        public string Name { get; }
        public string Type => "串口";
        public bool IsOpen => _port?.IsOpen == true;
        private SerialPort _port;
        private readonly string _portName;
        private readonly int _baud;
        private readonly int _dataBits;
        private readonly StopBits _stopBits;
        private readonly Parity _parity;
        public event Action<string, byte[]> DataReceived;
        public event Action<string, string> StatusChanged;
        public SerialComm(string name, string portName, int baud, int dataBits, StopBits stopBits, Parity parity)
        {
            Name = name;
            _portName = portName; _baud = baud; _dataBits = dataBits; _stopBits = stopBits; _parity = parity;
        }
        public bool Open()
        {
            try
            {
                Close();
                _port = new SerialPort(_portName, _baud, _parity, _dataBits, _stopBits);
                _port.ReadTimeout = 500;
                _port.Open();
                // 串口收数据事件：SDK内部线程触发，同样不许碰UI
                _port.DataReceived += (s, e) =>
                {
                    try
                    {
                        int n = _port.BytesToRead;
                        if (n <= 0) return;
                        var buf = new byte[n];
                        _port.Read(buf, 0, n);
                        DataReceived?.Invoke(Name, buf);
                    }
                    catch { }
                };
                StatusChanged?.Invoke(Name, $"串口{_portName}已打开({_baud})");
                return true;
            }
            catch (Exception ex)
            {
                Close();
                StatusChanged?.Invoke(Name, $"串口打开失败:{ex.Message}");
                return false;
            }
        }
        public bool Send(byte[] data)
        {
            try { _port.Write(data, 0, data.Length); return true; }
            catch { return false; }
        }
        public void Close()
        {
            try { if (_port != null && _port.IsOpen) _port.Close(); _port?.Dispose(); }
            catch { }
            _port = null;
        }
    }
}