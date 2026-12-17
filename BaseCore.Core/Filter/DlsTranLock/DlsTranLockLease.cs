using BaseCore.Redis;
using Furion.FriendlyException;
using Microsoft.AspNetCore.Http;
using Yitter.IdGenerator;

namespace BaseCore
{
    /// <summary>
    /// Redis 分布式锁的获取与释放。
    /// <para>
    /// 一次调用对应一个 <see cref="DlsTranLockLease"/> 实例，锁的 Key/Value 只存在这个实例里，
    /// 绝不放到 <see cref="DlsTranLockAttribute"/> 的字段上——特性是单例复用的，
    /// 放字段会让并发请求互相覆盖 Key、互相当成自己的锁释放掉。
    /// </para>
    /// </summary>
    internal sealed class DlsTranLockLease
    {
        private readonly DistributedLockService? _service;
        private readonly string? _key;
        private readonly long _value;

        private DlsTranLockLease(DistributedLockService? service, string? key, long value)
        {
            _service = service;
            _key = key;
            _value = value;
        }

        /// <summary>
        /// 没有真正持锁（未启用锁，或获取失败时已经抛异常）时的空租约
        /// </summary>
        private static DlsTranLockLease Empty => new(null, null, 0);

        /// <summary>
        /// 建立锁（异步），返回本次调用独占的租约；未启用锁时返回空租约
        /// </summary>
        internal static async Task<DlsTranLockLease> AcquireAsync(DlsTranLockAttribute attribute, string lockKey)
        {
            if (!attribute.Lock)
            {
                return Empty;
            }

            // 2026-11：锁 Key 统一带应用前缀（AppKeyScope）。特性模板里的 Key 只有业务语义
            // （如 NumberDls:{code}:{TenantId}），同机两个应用共库时会把对方的取号请求锁住。
            lockKey = AppKeyScope.Scope(lockKey);

            var lockService = ServiceResolver.Get<DistributedLockService>()
                ?? throw new InvalidOperationException("DistributedLockService 未注册（需调用 AddRedis()）");
            var database = lockService.RedisDb;
            var lockValue = YitIdHelper.NextId();
            var expiry = attribute.ResolveExpiry();

            var lockAcquired = await database.LockTakeAsync(lockKey, lockValue, expiry);

            if (!lockAcquired && attribute.Retry)
            {
                for (var i = 0; i < attribute.RetryCount && !lockAcquired; i++)
                {
                    await Task.Delay(attribute.WaitMilliseconds);
                    lockAcquired = await database.LockTakeAsync(lockKey, lockValue, expiry);
                }
            }

            if (!lockAcquired && attribute.Wait)
            {
                for (var i = 0; i < DlsTranLockAttribute.MaxWaitTimes && !lockAcquired; i++)
                {
                    await Task.Delay(attribute.WaitMilliseconds);
                    lockAcquired = await database.LockTakeAsync(lockKey, lockValue, expiry);
                }
            }

            if (!lockAcquired)
            {
                throw Oops.Err(StatusCodes.Status409Conflict, attribute.ErrorMessage);
            }

            return new DlsTranLockLease(lockService, lockKey, lockValue);
        }

        /// <summary>
        /// 释放锁（只用本次调用自己的 Key/Value 释放，避免误放他人的锁）
        /// </summary>
        internal async Task ReleaseAsync()
        {
            if (_service == null)
            {
                return;
            }

            await _service.RedisDb.LockReleaseAsync(_key!, _value);
        }
    }
}
