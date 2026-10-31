

using BaseCore.DBCore.Model.Base;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore
{
    /// <summary>
    /// 基础服务-例子
    /// </summary>
    public class BaseMstService : BaseMstServiceT<BaseMst, BaseMstListSaveDto<BaseMstSaveDto>, BaseMstSaveDto, BaseMstOutDto, BaseMstSearchDto>, IBaseMstService
    {
        public BaseMstService()
        {

        }

    }

    public interface IBaseMstService : IBaseMstServiceT<BaseMst, BaseMstListSaveDto<BaseMstSaveDto>, BaseMstSaveDto, BaseMstOutDto, BaseMstSearchDto>
    {

    }
}
