namespace BaseCore.Biz.Domain
{
    /// <summary>
    /// 导入配置服务（一条配置 = 一个实体的一张工作表）
    /// </summary>
    public class SysImportConfigService : BaseMstServiceT<SysImportConfig, SysImportConfigListSaveDto<SysImportConfigSaveDto>, SysImportConfigSaveDto, SysImportConfigOutDto, SysImportConfigSearchDto>, ISysImportConfigService
    {
    }

    /// <summary>
    /// 导入配置服务接口
    /// </summary>
    public interface ISysImportConfigService : IBaseMstServiceT<SysImportConfig, SysImportConfigListSaveDto<SysImportConfigSaveDto>, SysImportConfigSaveDto, SysImportConfigOutDto, SysImportConfigSearchDto>, IBaseServiceT<SysImportConfig, SysImportConfigSaveDto, SysImportConfigOutDto, SysImportConfigSearchDto>
    {
    }

    /// <summary>
    /// 导入字段映射服务
    /// </summary>
    public class SysImportConfigFieldService : BaseMstServiceT<SysImportConfigField, SysImportConfigFieldListSaveDto<SysImportConfigFieldSaveDto>, SysImportConfigFieldSaveDto, SysImportConfigFieldOutDto, SysImportConfigFieldSearchDto>, ISysImportConfigFieldService
    {
    }

    /// <summary>
    /// 导入字段映射服务接口
    /// </summary>
    public interface ISysImportConfigFieldService : IBaseMstServiceT<SysImportConfigField, SysImportConfigFieldListSaveDto<SysImportConfigFieldSaveDto>, SysImportConfigFieldSaveDto, SysImportConfigFieldOutDto, SysImportConfigFieldSearchDto>, IBaseServiceT<SysImportConfigField, SysImportConfigFieldSaveDto, SysImportConfigFieldOutDto, SysImportConfigFieldSearchDto>
    {
    }
}
