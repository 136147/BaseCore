using BaseCore.DBCore.Model.Base;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 导入配置保存 DTO
    /// </summary>
    public class SysImportConfigSaveDto : SysImportConfig
    {
    }

    /// <summary>
    /// 导入配置输出 DTO（自检规则要求 *OutDto 必须继承同名实体）
    /// </summary>
    public class SysImportConfigOutDto : SysImportConfig
    {
    }

    /// <summary>
    /// 导入配置列表保存 DTO
    /// </summary>
    public class SysImportConfigListSaveDto<T> : BaseMstListSaveDto<T>
        where T : SysImportConfigSaveDto
    {
    }

    /// <summary>
    /// 导入配置查询 DTO
    /// </summary>
    public class SysImportConfigSearchDto : BaseSearch
    {
    }

    /// <summary>
    /// 导入字段映射保存 DTO
    /// </summary>
    public class SysImportConfigFieldSaveDto : SysImportConfigField
    {
    }

    /// <summary>
    /// 导入字段映射输出 DTO
    /// </summary>
    public class SysImportConfigFieldOutDto : SysImportConfigField
    {
    }

    /// <summary>
    /// 导入字段映射列表保存 DTO
    /// </summary>
    public class SysImportConfigFieldListSaveDto<T> : BaseMstListSaveDto<T>
        where T : SysImportConfigFieldSaveDto
    {
    }

    /// <summary>
    /// 导入字段映射查询 DTO
    /// </summary>
    public class SysImportConfigFieldSearchDto : BaseSearch
    {
    }
}
