using System;
using System.Windows.Forms;
namespace HubVision.Helpers
{
    /// <summary>
    /// 通用界面日志器：向指定的DataGridView按"时间/级别/内容"写日志。
    /// 超过上限自动删除最旧行，并滚动到最新一条。
    /// 必须在UI线程调用Log（内部直接操作控件）。
    /// </summary>
    public class UiLogger
    {
        private readonly DataGridView _dgv;
        private readonly int _maxRows;
        public UiLogger(DataGridView dgv, int maxRows = 200)
        {
            _dgv = dgv;
            _maxRows = maxRows;
        }
        /// <summary>写一条日志（时间/级别/内容）</summary>
        public void Log(string level, string msg)
        {
            _dgv.Rows.Add(DateTime.Now.ToString("HH:mm:ss.fff"), level, msg);
            if (_dgv.Rows.Count > _maxRows) _dgv.Rows.RemoveAt(0);
            _dgv.FirstDisplayedScrollingRowIndex = _dgv.Rows.Count - 1;
        }
    }
}