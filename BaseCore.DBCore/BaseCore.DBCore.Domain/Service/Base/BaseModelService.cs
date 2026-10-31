
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore
{
    /// <summary>
    /// 基础服务-例子
    /// </summary>
    public class BaseModelService : BaseServiceT<BaseModel, BaseModelSaveDto, BaseModelOutDto, BaseModelSearchDto>, IBaseModelService
    {
        public BaseModelService()
        {

        }

    }

    public interface IBaseModelService : IBaseServiceT<BaseModel, BaseModelSaveDto, BaseModelOutDto, BaseModelSearchDto>
    {

    }
}
