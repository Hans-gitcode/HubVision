using HubVision.Interface;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
namespace HubVision.Managers
{
    /// <summary>
    /// 相机工厂：根据品牌名，创建对应的相机实例
    /// </summary>
    public static class CameraFactory
    {
        public static ICamera Create(string brand)
        {
            return brand switch
            {
                "Hik" => new HiKVisionCamera(),
                _ => throw new Exception($"未知品牌：{brand}")
            };
        }
    }
}