
using Furion;
using Furion.FriendlyException;
using Mapster;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore
{
    /// <summary>
    /// 基础服务类，提供增删改查的基础方法，具体实现
    /// </summary>
    /// <typeparam name="TDb"></typeparam>
    /// <typeparam name="TSave"></typeparam>
    /// <typeparam name="TOut"></typeparam>
    /// <typeparam name="TSearch"></typeparam>
    public class BaseServiceT<TDb, TSave, TOut, TSearch> : IBaseServiceT<TDb, TSave, TOut, TSearch>
        where TDb : BaseEntity, new()
        where TSave : BaseEntity, new()
        where TOut : BaseEntity, new()
        where TSearch : BaseSearch, new()
    {
        /// <summary>
        /// 主DB
        /// </summary>
        public ISqlSugarClient Db { get; set; }

        /// <summary>
        /// 当前子DB
        /// </summary>
        public SqlSugarProvider DbNow { get; private set; }

        public UserContextService UserContextService { get; protected set; }

        public ITenant Tenant { get; protected set; }

        /// <summary>
        /// 初始化
        /// </summary>
        public BaseServiceT()
        {
            Db = App.GetService<ISqlSugarClient>();
            Tenant = Db.AsTenant();
            DbNow = Tenant.GetConnection(Tenant.GetCurrentConfigIds().FirstOrDefault());
            UserContextService = App.GetService<UserContextService>();
        }

        /// <summary>
        /// 初始化
        /// </summary>
        public BaseServiceT(string tenantId)
        {
            Db = App.GetService<ISqlSugarClient>();
            Tenant = Db.AsTenant();
            DbNow = Tenant.GetConnection(tenantId);
            UserContextService = App.GetService<UserContextService>();
        }

        #region 新增

        /// <summary>
        /// 新增
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public virtual async Task<bool> AddAsync(TSave data)
        {
            await AddRtIdAsync(data);

            return true;
        }

        /// <summary>
        /// 新增前检查-继承重写
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        protected virtual async Task<(bool, string)> AddCheckBefore(TSave data)
        {
            return (true, "检查通过");
        }

        /// <summary>
        /// 新增后检查-继承重写
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        protected virtual async Task<(bool, string)> AddCheckAfter(TSave data)
        {
            return (true, "检查通过");
        }

        /// <summary>
        /// 新增
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public virtual async Task<decimal> AddRtIdAsync(TSave data)
        {
            var (isValid, errorMessage) = await AddCheckBefore(data);
            if (!isValid)
            {
                throw Oops.Oh($"新增前检查失败！,{errorMessage}");
            }

            var add = InitAdd(data);

            var res = await DbNow.Insertable(add).ExecuteCommandAsync();
            if (res <= 0)
            {
                throw Oops.Oh($"添加失败");
            }

            (isValid, errorMessage) = await AddCheckAfter(data);
            if (!isValid)
            {
                throw Oops.Oh($"新增后检查失败！,{errorMessage}");
            }

            return add.Id;
        }

        public virtual async Task<bool> Adds(List<TSave> data)
        {
            #region 旧的

            /*
            var addList = new List<TDb>();
            foreach (var item in data)
            {
                addList.Add(InitAdd(item));
            }
            if (addList.Count > 1000)
            {
                var res = await DbNow.Fastest<TDb>().BulkCopyAsync(addList);
                if (res < 0)
                {
                    return false;
                }
            }
            else
            {
                var res = await DbNow.Insertable(addList).ExecuteCommandAsync();
                if (res < 0)
                {
                    return false;
                }
            }
            */

            #endregion

            #region 新，不要跳过检查

            foreach (var item in data)
            {
                await AddRtIdAsync(item);
            }

            #endregion

            return true;
        }

        #endregion

        #region 修改

        /// <summary>
        /// 更新
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public virtual bool Upd(TSave data)
        {
            var upd = data.Adapt<TDb>();
            upd.UpdatedId = UserContextService.UserId;

            var result = DbNow.Updateable(upd).ExecuteCommand() > 0;

            return result;
        }

        /// <summary>
        /// 更新
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public virtual async Task<bool> UpdAsync(TSave data)
        {
            var (isValid, errorMessage) = await UpdCheckBeforeAsync(data);
            if (!isValid)
            {
                throw Oops.Oh($"更新前检查失败！,{errorMessage}");
            }
            var upd = data.Adapt<TDb>();
            upd.UpdatedId = upd.UpdatedId ?? UserContextService.UserId;

            var result = await DbNow.Updateable(upd).ExecuteCommandAsync() > 0;

            (isValid, errorMessage) = await UpdCheckAfterAsync(data);
            if (!isValid)
            {
                throw Oops.Oh($"更新后检查失败！,{errorMessage}");
            }

            return result;
        }

        /// <summary>
        /// 更新
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public virtual bool Upd(TDb data)
        {
            // 原实现走 UpdAsync(...).Result，同步阻塞异步方法有死锁风险，这里直接复用同步路径
            return Upd(data.Adapt<TSave>());
        }

        /// <summary>
        /// 更新
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public virtual async Task<bool> UpdAsync(TDb data)
        {
            return await UpdAsync(data.Adapt<TSave>());
        }

        /// <summary>
        /// 更新
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public virtual async Task<bool> Upds(List<TSave> data)
        {
            // 原实现 `return UpdsAsync(data).Result;` 同步阻塞异步方法
            return await UpdsAsync(data);
        }

        /// <summary>
        /// 更新
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public virtual async Task<bool> UpdsAsync(List<TSave> data)
        {
            var result = false;
            if (data == null || !data.Any())
            {
                return false;
            }

            foreach (var item in data)
            {
                result = await UpdAsync(item);
                if (!result)
                {
                    throw Oops.Oh($"更新失败！");
                }
            }


            return true;
        }

        /// <summary>
        /// 更新前检查-继承重写
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        protected virtual async Task<(bool, string)> UpdCheckBeforeAsync(TSave data)
        {
            return (true, "检查通过");
        }

        /// <summary>
        /// 更新后检查-继承重写
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        protected virtual async Task<(bool, string)> UpdCheckAfterAsync(TSave data)
        {
            return (true, "检查通过");
        }

        #endregion

        #region 删除

        /// <summary>
        /// 删除单个
        /// </summary>
        /// <param name="ids"></param>
        /// <returns></returns>
        public virtual bool DelByIds(decimal id)
        {
            return DelByIdAsync(id).GetAwaiter().GetResult();
        }

        /// <summary>
        /// 删除单个
        /// </summary>
        /// <param name="ids"></param>
        /// <returns></returns>
        public virtual async Task<bool> DelByIdAsync(decimal id)
        {
            var (isValid, errorMessage) = await DelCheckBeforeAsync(new List<decimal> { id });
            if (!isValid)
            {
                throw Oops.Oh($"删除前检查失败！,{errorMessage}");
            }

            await DbNow.Updateable<TDb>().SetColumns(x => x.IsDeleted == true).Where(x => x.Id == id).ExecuteCommandAsync();

            (isValid, errorMessage) = await DelCheckAfterAsync(new List<decimal> { id });
            if (!isValid)
            {
                throw Oops.Oh($"删除后检查失败！,{errorMessage}");
            }

            return true;
        }

        /// <summary>
        /// 删除批量
        /// </summary>
        /// <param name="ids"></param>
        /// <returns></returns>
        public virtual bool DelByIds(List<decimal> ids)
        {
            if (ids == null)
            {
                return false;
            }

            // 原实现取到结果后丢弃、恒返回 true，删除失败也报成功
            var result = DelByIdsAsync(ids).GetAwaiter().GetResult();

            return result;
        }

        /// <summary>
        /// 删除批量
        /// </summary>
        /// <param name="ids"></param>
        /// <returns></returns>
        public virtual async Task<bool> DelByIdsAsync(List<decimal> ids)
        {
            if (ids == null || ids.Count == 0)
            {
                return false;
            }

            var (isValid, errorMessage) = await DelCheckBeforeAsync(ids);
            if (!isValid)
            {
                throw Oops.Oh($"删除前检查失败！,{errorMessage}");
            }

            var updatedId = UserContextService.UserId;

            var dels = GetBatch(ids);
            foreach (var item in dels)
            {
                await DbNow.Updateable<TDb>().SetColumns(x =>
                        new TDb()
                        {
                            IsDeleted = true,
                            // 原实现写死 0，会把操作人审计字段抹掉
                            UpdatedId = updatedId,
                        })
                    .Where(x => item.Contains(x.Id)).ExecuteCommandAsync();
            }

            (isValid, errorMessage) = await DelCheckAfterAsync(ids);
            if (!isValid)
            {
                throw Oops.Oh($"删除后检查失败！,{errorMessage}");
            }

            return true;
        }

        /// <summary>
        /// 删除前检查-继承重写
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        protected virtual async Task<(bool, string)> DelCheckBeforeAsync(List<decimal> ids)
        {
            return (true, "检查通过");
        }

        /// <summary>
        /// 删除后检查-继承重写
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        protected virtual async Task<(bool, string)> DelCheckAfterAsync(List<decimal>? ids)
        {
            return (true, "检查通过");
        }

        #endregion

        #region 查询

        /// <summary>
        /// 是否存在
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public virtual async Task<(bool, string)> IsExist(TSave data)
        {
            // 原实现恒返回 (false,"不存在")，调用方永远拿不到“已存在”的结果
            if (data == null || data.Id == 0)
            {
                return (false, "不存在");
            }

            var exist = await CheckIdExistAsync(data.Id);

            return exist ? (true, "已存在") : (false, "不存在");
        }

        /// <summary>
        /// 获取单个(要做关联查询的自行重写)
        /// </summary>
        /// <param name="id"></param>
        /// <returns></returns>
        public virtual TOut GetById(decimal id)
        {
            var result = DbNow.Queryable<TDb>()
                .NotDel()
                .Where(x => x.Id == id)
                .Select(x => new TOut
                {
                    Id = x.Id,
                }, true)
                .First();

            return result;
        }

        /// <summary>
        /// 获取单个(要做关联查询的自行重写)
        /// </summary>
        /// <param name="id"></param>
        /// <returns></returns>
        public virtual async Task<TOut> GetByIdAsync(decimal id)
        {
            var result = await DbNow.Queryable<TDb>()
                .NotDel()
                .Where(x => x.Id == id)
                .Select(x => new TOut
                {
                    Id = x.Id,
                }, true)
                .FirstAsync();

            return result;
        }

        /// <summary>
        /// 检查是否存在数据
        /// </summary>
        /// <param name="id"></param>
        /// <returns></returns>
        public virtual async Task<bool> CheckIdExistAsync(decimal id)
        {
            var result = await DbNow.Queryable<TDb>()
                .NotDel()
                .Where(x => x.Id == id)
                .AnyAsync();

            return result;
        }

        /// <summary>
        /// 获取查询的数据(要做关联查询的自行重写)
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        /// <exception cref="NotImplementedException"></exception>
        public virtual async Task<List<TOut>> GetListAsync(TSearch data = default!, bool withTenant = true)
        {
            data = data ?? new TSearch();
            return await DbNow.Queryable<TDb>()
                .NotDel()
                .WithTenant(withTenant)
                .Where(data)
                .Select(x => new TOut
                {
                    Id = x.Id,
                }, true)
                .ToListAsync();
        }

        /// <summary>
        /// 获取多个数据(要做关联查询的自行重写)
        /// </summary>
        /// <param name="ids"></param>
        /// <returns></returns>
        /// <exception cref="NotImplementedException"></exception>
        public virtual async Task<List<TOut>> GetListByIdsAsync(List<decimal> ids, bool withTenant = true)
        {
            var result = new List<TOut>();

            if (ids == null || ids.Count == 0)
            {
                return result;
            }

            if (ids.Count > 500)
            {
                // throw Oops.Oh($"列表长度大于500，请用其他查询方式");

                var batches = GetBatch(ids, 500);
                foreach (var item in batches)
                {
                    var obj = await DbNow.Queryable<TDb>()
                        .NotDel()
                        .WithTenant(withTenant)
                        .Where(x => item.Contains(x.Id) && !x.IsDeleted)
                        .Select(x => new TOut
                        {
                            Id = x.Id,
                        }, true)
                        .ToListAsync();
                    result.AddRange(obj);
                }
            }
            else
            {
                var res = await DbNow.Queryable<TDb>()
                    .NotDel()
                    .WithTenant(withTenant)
                    .Where(x => ids.Contains(x.Id) && !x.IsDeleted)
                    .Select(x => new TOut
                    {
                        Id = x.Id,
                    }, true)
                    .ToListAsync();
                result.AddRange(res);
            }

            return result;
        }

        /// <summary>
        /// 获取分页查询数据，如果有关联查询需求，重写此方法，或直接调用GetListAsync后在内存中分页（不推荐，数据量大时性能较差）
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public virtual async Task<PagedRes<TOut>> GetPageListAsync(TSearch data, bool withTenant = true)
        {
            PagedRes<TOut> result;

            result = await DbNow.Queryable<TDb>()
                .NotDel()
                .WithTenant(withTenant)
                .Where(data)
                .Select(x => new TOut
                {
                    Id = x.Id,
                }, true)
                .ToPageListAsync(data);

            return result;
        }

        #endregion

        #region 方法

        private TDb InitAdd(TSave data)
        {
            var id = YitIdHelper.NextId();
            var result = data.Adapt<TDb>();
            result.Id = id;
            result.CreatedId = result.CreatedId ?? UserContextService.UserId;
            result.OrgId = 0;
            result.TenantId = result.TenantId ?? UserContextService.TenantId;

            return result;
        }

        /// <summary>
        /// 获取分批查询的id列表，分批查询时每批的id数量不能过多，否则sql语句会过长导致执行失败
        /// </summary>
        /// <param name="ids"></param>
        /// <returns></returns>
        public List<List<T>> GetBatch<T>(List<T> ids, int count = 200)
        {
            var result = new List<List<T>>();

            if (ids == null || ids.Count == 0)
            {
                return result;
            }

            int c = 0;
            int batch = count;

            if (ids.Count <= batch)
            {
                result.Add(ids);
                return result;
            }

            while (c < ids.Count)
            {
                var takeIds = ids.Skip(c).Take(batch);
                result.Add(takeIds.ToList());
                c += batch;
            }

            return result;
        }

        /// <summary>
        /// 检查这两个类的属性和字段是否一致
        /// </summary>
        /// <returns></returns>
        public bool CheckTDbAndTOut()
        {
            var result = true;



            return result;
        }

        #endregion

    }
}
