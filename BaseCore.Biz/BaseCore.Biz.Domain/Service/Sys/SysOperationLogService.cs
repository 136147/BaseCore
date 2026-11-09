using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Biz.Domain
{
    /// <summary>
    /// 操作日志服务（平台 / 租户两端共用同一张 SYS_OPERATION_LOG，靠 IsPlatform 列区分）
    /// </summary>
    public class SysOperationLogService : BaseServiceT<SysOperationLog, SysOperationLogSaveDto, SysOperationLogOutDto, SysOperationLogSearchDto>, ISysOperationLogService
    {
        public SysOperationLogService()
        {

        }
    }

    public interface ISysOperationLogService : IBaseServiceT<SysOperationLog, SysOperationLogSaveDto, SysOperationLogOutDto, SysOperationLogSearchDto>
    {
    }
}
