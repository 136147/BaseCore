using System.Security.Cryptography;
using System.Text;
using Furion.DataEncryption;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 数据库连接字符串加解密
    /// </summary>
    /// <remarks>
    /// 直接用 Furion 自带的 <see cref="AESEncryption"/>（CBC + 随机 IV，密文自带 IV），不引入新依赖。
    /// AES 要求的密钥长度只有 16/24/32 字节，而 appsettings 的 <c>XKey</c> 是给人看的短串，
    /// 所以先做一次 SHA-256 再取十六进制前 32 字符当 32 字节密钥：同一份配置永远得到同一把密钥，
    /// 换 XKey 会让已有密文解不开（这是预期行为，属于密钥轮换）。
    /// </remarks>
    public static class DbConnectionCipher
    {
        /// <summary>密钥：SHA-256(XKey) 的前 32 个十六进制字符</summary>
        private static string Key => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ConfigAccessor.Get<string>("XKey") ?? "BaseCore")))[..32];

        /// <summary>
        /// 加密连接字符串（空值返回 null）
        /// </summary>
        public static string? Encrypt(string? plainText)
            => string.IsNullOrWhiteSpace(plainText) ? null : AESEncryption.Encrypt(plainText.Trim(), Key);

        /// <summary>
        /// 解密连接字符串（密文损坏 / 密钥变了返回 null，不抛异常）
        /// </summary>
        public static string? TryDecrypt(string? cipherText)
        {
            if (string.IsNullOrWhiteSpace(cipherText))
            {
                return null;
            }

            try
            {
                return AESEncryption.Decrypt(cipherText, Key);
            }
            catch
            {
                return null;
            }
        }
    }
}
