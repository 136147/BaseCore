// MessageChannelConfigService.cs：渠道配置：微信/钉钉/飞书/邮件/短信等渠道的启停与参数（敏感项走加密存储）。
// 自 MessageCenterServices.cs 拆出（原 2,598 行单文件）：一个文件只放一类职责，改模板逻辑时不必在两千多行里翻。

using BaseCore;
using BaseCore.DBCore.ViewModel;
using Mapster;
using System.Text.Json;

namespace BaseCore.Messaging.Domain;

/// <summary>渠道配置服务（平台配置一张卡、租户配置一张卡）。</summary>
public interface IMessageChannelConfigService
{
    /// <summary>读取某个作用域（platform / 租户编码 / 空=当前租户）下的 6 个渠道行。</summary>
    Task<List<SysMessageChannelOutDto>> LoadAsync(string? scope);

    /// <summary>保存渠道配置。</summary>
    Task SaveAsync(SysMessageChannelSaveDto input);
}

/// <summary>渠道配置服务实现。</summary>
public sealed class MessageChannelConfigService(ISqlSugarClient db) : IMessageChannelConfigService
{
    private readonly ISqlSugarClient _db = db;

    /// <inheritdoc />
    public async Task<List<SysMessageChannelOutDto>> LoadAsync(string? scope)
    {
        var tenantId = ResolveTenant(scope);
        var rows = await DbScope.IgnoreAllFilters(_db.Queryable<SysMessageChannel>())
            .Where(x => !x.IsDeleted && x.TenantId == tenantId)
            .ToListAsync();

        var map = rows.ToDictionary(x => x.ChannelType);
        var result = new List<SysMessageChannelOutDto>();
        foreach (var channel in Enum.GetValues<MessageChannelType>())
        {
            if (map.TryGetValue((int)channel, out var row))
            {
                result.Add(row.Adapt<SysMessageChannelOutDto>());
            }
            else
            {
                result.Add(new SysMessageChannelOutDto
                {
                    Id = 0,
                    Code = MessageChannelConfigResolver.CodeOf(channel),
                    Name = MessageChannelNames.Of((int)channel),
                    ChannelType = (int)channel,
                    IsEnabled = false,
                    ConfigJson = MessageChannelConfigResolver.Serialize(new MessageChannelConfig())
                });
            }
        }

        return result;
    }

    /// <inheritdoc />
    public async Task SaveAsync(SysMessageChannelSaveDto input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!Enum.IsDefined(typeof(MessageChannelType), input.ChannelType))
        {
            throw new InvalidOperationException("渠道类型无效。");
        }

        var channel = (MessageChannelType)input.ChannelType;
        var tenantId = ResolveTenant(input.Scope);
        var code = MessageChannelConfigResolver.CodeOf(channel);

        // (Code, TenantId) 有唯一索引，软删行也会占位，所以查的时候包含软删。
        var entity = await DbScope.IgnoreAllFilters(_db.Queryable<SysMessageChannel>())
            .Where(x => x.Code == code && x.TenantId == tenantId)
            .FirstAsync();

        var configJson = NormalizeConfig(input.ConfigJson);
        if (entity is null)
        {
            entity = new SysMessageChannel
            {
                Id = YitIdHelper.NextId(),
                Code = code,
                Name = MessageChannelNames.Of(input.ChannelType),
                ChannelType = input.ChannelType,
                ConfigJson = configJson,
                Description = input.Description,
                IsEnabled = input.IsEnabled,
                TenantId = tenantId,
                IsDeleted = false,
                CreatedId = HttpContextHelper.UserId,
                CreatedTime = DateTime.Now
            };
            await _db.Insertable(entity).ExecuteCommandAsync();
            return;
        }

        entity.Name = MessageChannelNames.Of(input.ChannelType);
        entity.ChannelType = input.ChannelType;
        entity.ConfigJson = configJson;
        entity.Description = input.Description;
        entity.IsEnabled = input.IsEnabled;
        entity.IsDeleted = false;
        entity.UpdatedId = HttpContextHelper.UserId;
        entity.UpdatedTime = DateTime.Now;
        await _db.Updateable(entity).ExecuteCommandAsync();
    }

    private static string ResolveTenant(string? scope)
    {
        if (string.Equals(scope, "platform", StringComparison.OrdinalIgnoreCase)
            || string.Equals(scope, MessageChannelConfigResolver.PlatformTenant, StringComparison.OrdinalIgnoreCase))
        {
            return MessageChannelConfigResolver.PlatformTenant;
        }

        return string.IsNullOrWhiteSpace(scope) ? HttpContextHelper.TenantId : scope;
    }

    private static string NormalizeConfig(string? configJson)
    {
        if (string.IsNullOrWhiteSpace(configJson))
        {
            return MessageChannelConfigResolver.Serialize(new MessageChannelConfig());
        }

        // 校验能反序列化，避免把坏 JSON 存进库。
        var config = MessageChannelConfigResolver.Deserialize(configJson);
        return MessageChannelConfigResolver.Serialize(config);
    }
}

