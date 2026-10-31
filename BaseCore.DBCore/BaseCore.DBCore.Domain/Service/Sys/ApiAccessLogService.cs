using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Domain
{

    /// <summary>
    /// ApiAccessLog服务
    /// </summary>
    public class ApiAccessLogService : BaseServiceT<ApiAccessLog, ApiAccessLogSaveDto, ApiAccessLogOutDto, ApiAccessLogSearchDto>, IApiAccessLogService
	{
		public ApiAccessLogService()
		{

		}
	}

	public interface IApiAccessLogService : IBaseServiceT<ApiAccessLog, ApiAccessLogSaveDto, ApiAccessLogOutDto, ApiAccessLogSearchDto>
	{
    }

}
