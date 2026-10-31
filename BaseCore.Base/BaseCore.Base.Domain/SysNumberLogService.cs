using BaseCore.DBCore.Model;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// SysNumberLog服务
    /// </summary>
    public class SysNumberLogService : BaseServiceT<SysNumberLog, SysNumberLogSaveDto, SysNumberLogOutDto, SysNumberLogSearchDto>, ISysNumberLogService
    {
        public SysNumberLogService()
        {

        }
    }

    public interface ISysNumberLogService : IBaseServiceT<SysNumberLog, SysNumberLogSaveDto, SysNumberLogOutDto, SysNumberLogSearchDto>
    {
    }

}
