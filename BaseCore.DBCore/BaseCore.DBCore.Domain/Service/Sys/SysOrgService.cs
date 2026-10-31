using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Domain
{

    /// <summary>
    /// 组织服务
    /// </summary>
	public class SysOrgService : BaseMstServiceT<SysOrg, SysOrgListSaveDto<SysOrgSaveDto>, SysOrgSaveDto, SysOrgOutDto, SysOrgSearchDto>, ISysOrgService
    {
		public SysOrgService()
		{

		}

	}

	public interface ISysOrgService : IBaseMstServiceT<SysOrg, SysOrgListSaveDto<SysOrgSaveDto>, SysOrgSaveDto, SysOrgOutDto, SysOrgSearchDto>, IBaseServiceT<SysOrg, SysOrgSaveDto, SysOrgOutDto, SysOrgSearchDto>
    {
    }

}
