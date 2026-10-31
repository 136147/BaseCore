using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// SysConfig服务
    /// </summary>
    public class SysConfigService : BaseServiceT<SysConfig, SysConfigSaveDto, SysConfigOutDto, SysConfigSearchDto>, ISysConfigService
    {
		public SysConfigService()
		{

		}

        /// <summary>
        /// 获取列表
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public override async Task<List<SysConfigOutDto>> GetListAsync(SysConfigSearchDto data, bool withTenant = true)
        {
            var result = new List<SysConfigOutDto>();



            await Task.Delay(1);
            return result;
        }

	}

    public interface ISysConfigService : IBaseServiceT<SysConfig, SysConfigSaveDto, SysConfigOutDto, SysConfigSearchDto>
    {
    }


}
