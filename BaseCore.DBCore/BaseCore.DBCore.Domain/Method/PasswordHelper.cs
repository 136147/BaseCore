using Microsoft.AspNetCore.Cryptography.KeyDerivation;
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace BaseCore.DBCore.Domain.Method
{
    /// <summary>
    /// 密码生成类
    /// </summary>
    public class PasswordHelper
    {
        // 生成随机盐
        public static byte[] GenerateSalt(int length = 16)
        {
            byte[] salt = new byte[length];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(salt);
            }
            return salt;
        }

        // 哈希密码（注册时使用）
        public static string HashPassword(string password)
        {
            var salt = GenerateSalt();

            string hashed = Convert.ToBase64String(
                KeyDerivation.Pbkdf2(
                    password: password,
                    salt: salt,
                    prf: KeyDerivationPrf.HMACSHA256,
                    iterationCount: 100000,
                    numBytesRequested: 32
                )
            );

            // 存储格式：salt（Base64）:hash（Base64）
            return $"{Convert.ToBase64String(salt)}:{hashed}";
        }

        // 验证密码（登录时使用）
        public static bool VerifyPassword(string password, string? storedHashWithSalt)
        {
            if (storedHashWithSalt == null)
            {
                return false;
            }

            string[] parts = storedHashWithSalt.Split(':');
            if (parts.Length != 2) return false;

            byte[] salt = Convert.FromBase64String(parts[0]);
            string storedHash = parts[1];

            string computedHash = Convert.ToBase64String(
                KeyDerivation.Pbkdf2(
                    password: password,
                    salt: salt,
                    prf: KeyDerivationPrf.HMACSHA256,
                    iterationCount: 100000,
                    numBytesRequested: 32
                )
            );

            // 常量时间比较：避免通过响应时间差逐字节推断哈希（防时序侧信道攻击）
            return CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(storedHash),
                Encoding.UTF8.GetBytes(computedHash));
        }

        /// <summary>
        /// 防账号枚举：账号不存在时也执行一次等价的哈希计算，抹平与“账号存在但密码错误”之间的响应时间差异
        /// </summary>
        public static void MockVerify(string? password)
        {
            var salt = GenerateSalt();
            _ = KeyDerivation.Pbkdf2(
                password: password ?? string.Empty,
                salt: salt,
                prf: KeyDerivationPrf.HMACSHA256,
                iterationCount: 100000,
                numBytesRequested: 32
            );
        }
    }

}
