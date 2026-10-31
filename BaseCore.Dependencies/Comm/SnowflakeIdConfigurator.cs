using Furion;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using Yitter.IdGenerator;
namespace BaseCore
{
    /// <summary>
    /// 雪花ID生成器配置类
    /// </summary>
    public static class SnowflakeIdConfigurator
    {
        /// <summary>
        /// 初始化雪花ID生成器，获取WorkerId
        /// </summary>
        public static void Init()
        {
            var workerId = GetWorkerId();
            var options = new IdGeneratorOptions(workerId);
            YitIdHelper.SetIdGenerator(options);
        }

        /// <summary>
        /// 获取WorkerId，可以从配置文件获取
        /// </summary>
        /// <returns></returns>
        public static ushort GetWorkerId()
        {
            ushort res = 1;
            try
            {
                res = AppSettingsConfigHelper.WorkerId;
            }
            catch (Exception)
            {
                res = GetWorkerIdFromMac();
            }


            return res;
        }

        /// <summary>
        /// 从本机MAC地址生成WorkerId
        /// </summary>
        private static ushort GetWorkerIdFromMac()
        {
            // 1. 获取本机MAC地址
            string mac = GetActiveMacAddress();

            if (string.IsNullOrEmpty(mac))
            {
                throw new Exception("无法获取有效的网卡MAC地址");
            }

            // 2. 将MAC地址转换为哈希值，再映射到 WorkerId 范围
            using var md5 = MD5.Create();
            byte[] hash = md5.ComputeHash(Encoding.UTF8.GetBytes(mac));

            // Yitter 默认 WorkerId 范围是 0-63 (2^6 - 1)
            // 如果需要更多节点，可以在 IdGeneratorOptions 中设置 WorkerIdBitLength
            ushort workerId = (ushort)(BitConverter.ToUInt32(hash, 0) % 64);

            return workerId;
        }

        /// <summary>
        /// 获取当前活跃网卡的MAC地址
        /// </summary>
        private static string GetActiveMacAddress()
        {
            try
            {
                var networkInterfaces = NetworkInterface.GetAllNetworkInterfaces();

                foreach (var nic in networkInterfaces)
                {
                    // 筛选条件：
                    // 1. 网卡处于运行状态
                    // 2. 不是回环接口
                    // 3. 是以太网或无线网络类型
                    // 4. 有有效的MAC地址（非全0）
                    if (nic.OperationalStatus == OperationalStatus.Up &&
                        nic.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                        (nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet ||
                         nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) &&
                        nic.GetPhysicalAddress() != null)
                    {
                        var mac = nic.GetPhysicalAddress().ToString();
                        if (!string.IsNullOrEmpty(mac) && mac != "000000000000")
                        {
                            return mac;
                        }
                    }
                }

                return string.Empty;
            }
            catch (Exception ex)
            {
                throw new Exception("获取MAC地址失败", ex);
            }
        }
    }
}
