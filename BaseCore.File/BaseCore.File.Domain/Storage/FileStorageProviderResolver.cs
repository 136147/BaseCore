using BaseCore.Files.Model;
using Furion.DependencyInjection;
using Furion.FriendlyException;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Files.Domain
{
    /// <summary>
    /// 存储提供方解析器：按配置/记录里的 Provider 选具体实现
    /// 新增厂商实现后，只需在 _types 里登记一行
    /// </summary>
    public interface IFileStorageProviderResolver
    {
        /// <summary>
        /// 配置里的默认提供方
        /// </summary>
        FileStorageProviderEnum DefaultProvider { get; }

        /// <summary>
        /// 获取提供方（传 Unspecified 或 null 时用默认提供方）
        /// </summary>
        IFileStorageProvider Get(FileStorageProviderEnum? provider = null);
    }

    /// <inheritdoc />
    public class FileStorageProviderResolver(IServiceProvider ServiceProvider) : IFileStorageProviderResolver, ISingleton
    {
        /// <summary>
        /// 枚举 → 实现类型
        /// </summary>
        private static readonly Dictionary<FileStorageProviderEnum, Type> _types = new()
        {
            [FileStorageProviderEnum.Local] = typeof(LocalFileStorageProvider),
            [FileStorageProviderEnum.Minio] = typeof(MinioFileStorageProvider),
        };

        /// <inheritdoc />
        public FileStorageProviderEnum DefaultProvider => FileStorageSetting.Current.Provider;

        /// <inheritdoc />
        public IFileStorageProvider Get(FileStorageProviderEnum? provider = null)
        {
            var target = provider.GetValueOrDefault();

            if (target == FileStorageProviderEnum.Unspecified)
            {
                target = DefaultProvider;
            }

            if (target == FileStorageProviderEnum.Unspecified)
            {
                target = FileStorageProviderEnum.Local;
            }

            if (!_types.TryGetValue(target, out var type))
            {
                throw Oops.Oh($"文件存储提供方【{target}】尚未实现，请先实现 IFileStorageProvider 并登记");
            }

            var instance = ServiceProvider.GetService(type) as IFileStorageProvider;
            if (instance is null)
            {
                throw Oops.Oh($"文件存储提供方【{target}】未注册");
            }

            return instance;
        }
    }
}
