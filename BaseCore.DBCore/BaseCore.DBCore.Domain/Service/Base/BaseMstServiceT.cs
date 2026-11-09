

using BaseCore.DBCore.Model.Base;
using Furion.FriendlyException;
using Mapster;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore
{
    /// <summary>
    /// 带MstId服务
    /// </summary>
    /// <typeparam name="TDb"></typeparam>
    /// <typeparam name="TSave"></typeparam>
    /// <typeparam name="TObjSave"></typeparam>
    /// <typeparam name="TOut"></typeparam>
    /// <typeparam name="TSearch"></typeparam>
    public class BaseMstServiceT<TDb, TSave, TObjSave, TOut, TSearch> : BaseServiceT<TDb, TObjSave, TOut, TSearch>, IBaseMstServiceT<TDb, TSave, TObjSave, TOut, TSearch>
        where TDb : BaseMst, new()
        where TSave : BaseMstListSaveDto<TObjSave>, new()
        where TObjSave : BaseMst, new()
        where TOut : BaseMst, new()
        where TSearch : BaseSearch, new()
    {
        /// <summary>
        /// 删除mstId的数据列表
        /// </summary>
        /// <param name="mstId"></param>
        /// <returns></returns>
        public virtual async Task<bool> DelByMstId(decimal mstId)
        {
            var res = await Db.Updateable<TDb>().SetColumns(x => x.IsDeleted == true).Where(x => x.MstId == mstId).ExecuteCommandAsync();
            if (res < 0)
            {
                throw Oops.Oh($"删除失败！");
            }

            return true;
        }

        /// <summary>
        /// 获取mstId的数据列表
        /// </summary>
        /// <param name="mstId"></param>
        /// <returns></returns>
        public virtual async Task<List<TOut>> GetByMstId(decimal mstId)
        {
            var result = new List<TOut>();

            var datas = await Db.Queryable<TDb>().WithMstId(mstId).ToListAsync();
            result = datas.Adapt<List<TOut>>();

            return result;
        }

        /// <summary>
        /// 获取mstId列表的数据列表
        /// </summary>
        /// <param name="mstIds"></param>
        /// <returns></returns>
        public virtual async Task<List<TOut>> GetByMstIds(List<decimal> mstIds)
        {
            var result = new List<TOut>();

            var batchs = GetBatch(mstIds);
            foreach (var item in batchs)
            {
                var datas = await ApplyTenantScope(Db.Queryable<TDb>().NotDel(), true).Where(x=> item.Contains(x.MstId)).ToListAsync();
                if (datas.Any())
                {
                    result.AddRange(datas.Adapt<List<TOut>>());
                }
            }

            return result;
        }

        /// <summary>
        /// 新增列表
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        /// <exception cref="NotImplementedException"></exception>
        public virtual async Task<bool> AddMst(TSave data)
        {
            if (data == null || data.Datas == null || !data.Datas.Any() || data.MstId < 0)
            {
                return false;
            }

            foreach (var item in data.Datas)
            {
                item.MstId = data.MstId;
            }

            return await Adds(data.Datas);
        }

        /// <summary>
        /// 保存列表，包括新增删除修改
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public virtual async Task<bool> SaveMst(TSave data)
        {
            if (data.Datas == null || data.Datas.Count <= 0)
            {
                return false;
            }

            if (data.MstId <= 0)
            {
                return false;
            }

            foreach (var item in data.Datas)
            {
                item.MstId = data.MstId;
            }

            // 新增
            var adds = data.Datas.Where(x => x.Id <= 0).ToList();
            if (adds.Any())
            {
                var isOk = await Adds(adds);
                if (!isOk)
                { 
                    throw Oops.Oh($"新增失败！");
                }
            }

            // 修改
            var upds = data.Datas.Where(x => x.Id > 0).ToList();
            var updsIds = upds.Select(x => x.Id).ToList();
            if (upds.Any())
            {
                var isOk = await UpdsAsync(upds);
                if (!isOk)
                {
                    throw Oops.Oh($"修改失败！");
                }
            }

            // 删除
            // 获取数据库原有数据未删除的数据列表
            var dbDatas = await Db.Queryable<TDb>().WithMstId(data.MstId).ToListAsync();
            var oldDataIds = dbDatas.Select(x => x.Id).ToList();
            // 获取需要删除的数据列表
            if (dbDatas.Any() && upds.Any())
            {
                // 取差集
                var delIds = oldDataIds.Except(updsIds);
                var isOk = await DelByIdsAsync(delIds.ToList());
                if (!isOk)
                {
                    throw Oops.Oh($"删除失败！");
                }
            }

            return true;
        }
    }
}
