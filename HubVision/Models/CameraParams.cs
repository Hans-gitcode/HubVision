using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
namespace HubVision.Models
{
    /// <summary>
    /// 相机参数类
    /// </summary>
    public class CameraParams
    {
        public int CameraId { get; set; }   // 相机ID
        public int Width { get; set; }      // 图像宽度
        public int Height { get; set; }     // 图像高度
        public float Exposure { get; set; } // 曝光时间（μs，当前值）
        public float Gain { get; set; }     // 增益（dB，当前值）
        // 参数范围：每款相机不同，从相机里读出来动态适配界面控件
        public float ExposureMin { get; set; }   // 曝光下限
        public float ExposureMax { get; set; }   // 曝光上限
        public float ExposureInc { get; set; }   // 曝光步进
        public float GainMin { get; set; }       // 增益下限
        public float GainMax { get; set; }       // 增益上限
        public float GainInc { get; set; }       // 增益步进
    }
}