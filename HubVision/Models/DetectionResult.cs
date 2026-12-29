using System;
using System.Drawing;
namespace HubVision.Models
{
    /// <summary>单个目标的检测结果</summary>
    public class DetectionResult
    {
        /// <summary>类别名</summary>
        public string ClassName { get; set; }
        /// <summary>置信度 0~1</summary>
        public float Score { get; set; }
        /// <summary>目标框（原图坐标）</summary>
        public Rectangle Box { get; set; }
        public DetectionResult() { }
        public DetectionResult(string className, float score, Rectangle box)
        {
            ClassName = className;
            Score = score;
            Box = box;
        }
    }
    /// <summary>一帧图像的完整检测结果</summary>
    public class DetectOutcome
    {
        public bool Ok { get; set; }                 // 判定：有目标=OK，无目标=NG
        public int Count { get; set; }               // 检出目标数
        public double ElapsedMs { get; set; }        // 耗时
        public Bitmap AnnotatedImage { get; set; }   // 画好框的图（使用方负责Dispose）
        public string Error { get; set; }            // 异常信息，null=正常
        public static DetectOutcome Fail(string error)
            => new DetectOutcome { Ok = false, Error = error };
    }
}