
using BaseCore.DBCore.Domain;
using Furion;
using Furion.FriendlyException;
using LogHelper;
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
        /// <remarks>
        /// 这里的 ConfigId 就是 appsettings 中 <c>DBConfig</c> 数组里每个条目的 <c>Tenant</c> 名称（连接别名），
        /// 与“多租户”的 <c>TenantId</c> 不是一回事：当前版本只取<b>第一个</b>连接，
        /// 所有租户共用同一个物理库，靠实体上的 TenantId 列 + 全局过滤器做逻辑隔离。
        /// </remarks>
        public SqlSugarProvider DbNow { get; private set; }

        public UserContextService UserContextService { get; protected set; }

        public ITenant Tenant { get; protected set; }

        /// <summary>
        /// 初始化
        /// </summary>
        /// <remarks>
        /// 本类型是<b>开放泛型</b>，派生服务都是无参构造，所以基类只提供无参构造（与带连接别名的重载）。
        /// 依赖统一从 <see cref="ServiceResolver"/> 取<b>当前作用域</b>的实例：<c>ISqlSugarClient</c> 与
        /// <c>UserContextService</c> 都在 <c>ConnInit.DBAopInit</c> / 依赖注入里登记为 Scoped，
        /// 与控制器里走构造注入拿到的是同一个对象，不存在“静态单例串请求”的问题。
        /// </remarks>
        public BaseServiceT()
            : this(null)
        {
        }

        /// <summary>
        /// 初始化（指定连接别名）
        /// </summary>
        /// <param name="tenantId">
        /// 连接别名（<c>DBConfig</c> 里的 <c>Code</c>，为空时回退 <c>Tenant</c>）；为空则取
        /// <c>DefaultCode</c> 指向的连接，仍找不到才退到第一个连接（由 <see cref="ITenantConnectionResolver"/> 决定）
        /// </param>
        public BaseServiceT(string? tenantId)
            : this(
                ServiceResolver.Get<ISqlSugarClient>()
                    ?? throw new InvalidOperationException("SqlSugar 未注册：请调用 AddBaseCoreData()（内部 DBAopInit）或自行 services.AddSqlSugar(...)。"),
                ServiceResolver.Get<ITenantConnectionResolver>(),
                ServiceResolver.Get<UserContextService>()
                    ?? throw new InvalidOperationException("UserContextService 未注册：请确认宿主已调用 AddBaseCoreCore()。"),
                tenantId)
        {
        }

        /// <summary>
        /// 初始化（依赖显式注入）
        /// </summary>
        /// <remarks>
        /// 给单元测试用：可以传假的 <see cref="ISqlSugarClient"/> / <see cref="UserContextService"/>，
        /// 不必初始化 Furion 静态 <c>App</c>。生产路径由上面的无参/连接别名构造转调到这里。
        /// </remarks>
        public BaseServiceT(ISqlSugarClient db, ITenantConnectionResolver? resolver, UserContextService userContext, string? tenantId = null)
        {
            Db = db;
            Tenant = Db.AsTenant();

            // 连接解析统一走 ITenantConnectionResolver：精确匹配别名/租户 → DefaultCode → 第一个（带日志）。
            // 旧写法是 FirstOrDefault()，配了多连接也永远只认第一个。
            var configId = resolver is not null
                ? resolver.Resolve(tenantId)
                : (string.IsNullOrWhiteSpace(tenantId) ? Tenant.GetCurrentConfigIds().FirstOrDefault() : tenantId);

            DbNow = Tenant.GetConnection(configId);
            UserContextService = userContext;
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
            // 写校验：目标行必须落在当前数据范围内（“查不到的就改不了”），越权直接抛「无权操作该数据！」
            // 同步版本（Upd 是同步 API）：走同步查库，不要再 .GetAwaiter().GetResult() 阻塞线程
            EnsureInDataScope(data.Id);

            var upd = InitUpd(data);

            // 归属/审计系统列不允许由请求体改写：
            // - 软删除标记、创建人、创建时间、组织恒不允许改（否则可用 Upd 复活已删除行、篡改审计）；
            // - TenantId 默认也不允许改（见 AllowTenantColumnUpdate），只有租户信息接口例外。
            //
            // 另外这是"补丁语义"：请求体没带的列（null / 类型默认值）不写库。
            // 因为 SaveDto 继承实体后，客户端只传要改的字段是常态；若按整行更新，
            // 未传的 Password/UserCode 等非空列会被写成 NULL 直接触发数据库 23502 报错。
            var updateable = DbNow.Updateable(upd)
                .IgnoreColumns(ignoreAllNullColumns: true, ignoreAllDefaultValue: true)
                .IgnoreColumns(x => new
                {
                    x.IsDeleted,
                    x.CreatedId,
                    x.CreatedTime,
                });

            // 组织归属默认不允许由请求体改写（否则可以用「改数据」把一行搬到别的组织下）；
            // 只有需要“行归属组织”的服务（PreserveOrgColumn=true，例如用户管理）才写这一列。
            if (!PreserveOrgColumn)
            {
                updateable = updateable.IgnoreColumns(x => x.OrgId);
            }

            if (!AllowTenantColumnUpdate)
            {
                updateable = updateable.IgnoreColumns(x => x.TenantId);
            }

            var result = updateable.ExecuteCommand() > 0;

            return result;
        }

        /// <summary>
        /// 更新
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public virtual async Task<bool> UpdAsync(TSave data)
        {
            // 写校验：目标行必须落在当前数据范围内（“查不到的就改不了”）
            await EnsureInDataScopeAsync(data.Id);

            var (isValid, errorMessage) = await UpdCheckBeforeAsync(data);
            if (!isValid)
            {
                throw Oops.Oh($"更新前检查失败！,{errorMessage}");
            }
            var upd = InitUpd(data);

            // 见 Upd(TSave)：补丁语义（null / 默认值列不写库）+ 忽略请求体带来的归属/软删/审计系统列
            var updateable = DbNow.Updateable(upd)
                .IgnoreColumns(ignoreAllNullColumns: true, ignoreAllDefaultValue: true)
                .IgnoreColumns(x => new
                {
                    x.IsDeleted,
                    x.CreatedId,
                    x.CreatedTime,
                });

            // 组织归属默认不允许由请求体改写（否则可以用「改数据」把一行搬到别的组织下）；
            // 只有需要“行归属组织”的服务（PreserveOrgColumn=true，例如用户管理）才写这一列。
            if (!PreserveOrgColumn)
            {
                updateable = updateable.IgnoreColumns(x => x.OrgId);
            }

            if (!AllowTenantColumnUpdate)
            {
                updateable = updateable.IgnoreColumns(x => x.TenantId);
            }

            var result = await updateable.ExecuteCommandAsync() > 0;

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
        /// 删除单个（同步包装，保留给存量同步调用方）
        /// </summary>
        /// <remarks>
        /// 内部阻塞等待 <see cref="DelByIdAsync"/>，是 S3-3 清理后**仅存**的同步阻塞点之一
        /// （另一处是 <see cref="DelByIds(List{decimal})"/>、以及 <c>DBInit</c> 启动期）。
        /// 新代码请直接 <c>await DelByIdAsync(...)</c>；改签名需要动 <c>IBaseServiceT</c> 的公开面，暂不在此阶段做。
        /// </remarks>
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
            // 写校验：看不见的行也删不动
            await EnsureInDataScopeAsync(id);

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
        /// 删除批量（同步包装，保留给存量同步调用方）
        /// </summary>
        /// <remarks>
        /// 与 <see cref="DelByIds(decimal)"/> 同属 S3-3 清理后仅存的同步阻塞点；新代码请 <c>await DelByIdsAsync(...)</c>。
        /// </remarks>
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

            // 写校验：批量删除时逐个 id 都要落在数据范围内（有一个越权就整体拒绝）
            await EnsureInDataScopeAsync(ids.ToArray());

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
            // TSave 不保证是实体（扁平 SaveDto 没有 Id），只有实体型 SaveDto 才谈得上“按主键检查存在性”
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
            var result = ApplyDataScope(ApplyTenantScope(DbNow.Queryable<TDb>().NotDel(), true))
                .Where(x => x.Id == id)
.Select(x => new TOut { Id = x.Id }, true)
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
            var result = await ApplyDataScope(ApplyTenantScope(DbNow.Queryable<TDb>().NotDel(), true))
                .Where(x => x.Id == id)
.Select(x => new TOut { Id = x.Id }, true)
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
            var result = await ApplyDataScope(ApplyTenantScope(DbNow.Queryable<TDb>().NotDel(), true))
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
            return await ApplyDataScope(ApplyTenantScope(DbNow.Queryable<TDb>().NotDel(), withTenant))
                .Where(data)
.Select(x => new TOut { Id = x.Id }, true)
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
                    var obj = await ApplyDataScope(ApplyTenantScope(DbNow.Queryable<TDb>().NotDel(), withTenant))
                        .Where(x => item.Contains(x.Id) && !x.IsDeleted)
.Select(x => new TOut { Id = x.Id }, true)
                        .ToListAsync();
                    result.AddRange(obj);
                }
            }
            else
            {
                var res = await ApplyDataScope(ApplyTenantScope(DbNow.Queryable<TDb>().NotDel(), withTenant))
                    .Where(x => ids.Contains(x.Id) && !x.IsDeleted)
.Select(x => new TOut { Id = x.Id }, true)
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

            result = await ApplyDataScope(ApplyTenantScope(DbNow.Queryable<TDb>().NotDel(), withTenant))
                .Where(data)
.Select(x => new TOut { Id = x.Id }, true)
                .ToPageListAsync(data);

            // 列表出参直接带回“创建人/修改人昵称”：界面的详情弹窗要显示人名而不是主键。
            // 基类查询用的是泛型 TDb，编译期拿不到 CreatedUser/UpdatedUser 导航属性（Includes 用不了），
            // 所以分页之后按 CreatedId/UpdatedId 批量查一次昵称再回填，出参不是 BaseModel 派生的自动跳过。
            await FillAuditNamesAsync(result.Datas);

            return result;
        }

        /// <summary>
        /// 按 <c>CreatedId</c>/<c>UpdatedId</c> 批量回填创建人/修改人昵称
        /// </summary>
        /// <remarks>
        /// 三档保护（S1-3 的落地点）：
        /// 1) <c>BaseCore:Modules:AuditNames=false</c> 直接不查——只引用底座基类、库里没有 <c>SYS_USER</c> 的消费方用它关掉；
        /// 2) 查询可被 <see cref="IAuditNameResolver"/> 替换（用户中心拆成独立服务后走 HTTP）；
        /// 3) 默认实现查库失败<b>只降级</b>（昵称留空 + 记日志），不把「补充显示名」的失败升级成整个列表 500。
        /// 用 <c>ClearFilter()</c> 查用户表：审计人要如实显示（平台管理员创建的行，租户侧也要看到名字），
        /// 这里只按主键精确取昵称，不返回别的字段、也不做列表查询，不存在越权枚举的问题。
        /// ID 为 0 / 查不到 / 昵称为空 时一律回填空串，界面就显示空白。
        /// </remarks>
        protected async Task FillAuditNamesAsync(List<TOut>? rows)
        {
            if (rows is null || rows.Count == 0 || !BaseCoreRuntime.AuditNamesEnabled)
            {
                return;
            }

            var ids = rows
                .SelectMany(x => new[] { x.CreatedId ?? 0, x.UpdatedId ?? 0 })
                .Where(x => x > 0)
                .Distinct()
                .ToList();

            var names = new Dictionary<decimal, string>();
            if (ids.Count > 0)
            {
                try
                {
                    var resolver = ServiceResolver.Get<IAuditNameResolver>();
                    names = resolver is not null
                        ? await resolver.ResolveAsync(DbNow, ids)
                        : await LoadAuditNamesAsync(DbNow, ids);
                }
                catch (Exception ex)
                {
                    // 降级：列表照常返回，昵称留空
                    LogSaveHelper.LogSaveError(ex, "[降级] 回填创建人/修改人昵称失败，本次列表的人名列将为空（不影响数据）");
                }
            }

            foreach (var row in rows)
            {
                if (row is not IAuditUserName target)
                {
                    // 出参没有实现回填接口（不是 BaseModel 派生）：整批都不用处理
                    return;
                }

                var createdId = row.CreatedId ?? 0;
                var updatedId = row.UpdatedId ?? 0;
                var createdBy = createdId > 0 && names.TryGetValue(createdId, out var createdName) ? createdName : string.Empty;
                var updatedBy = updatedId > 0 && names.TryGetValue(updatedId, out var updatedName) ? updatedName : string.Empty;
                target.SetAuditNames(createdBy, updatedBy);
            }
        }

        /// <summary>
        /// 默认的昵称查询：按主键直接查 <c>SYS_USER</c>
        /// </summary>
        /// <remarks>
        /// 派生服务可覆写（例如审计人不在本地库、要查外部用户中心）；
        /// 也可以注册 <see cref="IAuditNameResolver"/> 做全局替换（优先于覆写）。
        /// </remarks>
        protected virtual async Task<Dictionary<decimal, string>> LoadAuditNamesAsync(
            ISqlSugarClient db, List<decimal> ids)
        {
            var names = new Dictionary<decimal, string>();

            var users = await db.Queryable<SysUser>().ForPlatform()
                .Where(x => ids.Contains(x.Id))
                .Select(x => new SysUser { Id = x.Id, NickName = x.NickName, UserCode = x.UserCode, UserName = x.UserName })
                .ToListAsync();

            foreach (var user in users)
            {
                var name = !string.IsNullOrWhiteSpace(user.NickName)
                    ? user.NickName!
                    : (!string.IsNullOrWhiteSpace(user.UserName) ? user.UserName! : user.UserCode ?? string.Empty);
                names[user.Id] = name;
            }

            return names;
        }

        #endregion

        #region 租户范围

        /// <summary>
        /// 查询时是否同时包含"全局数据"（TenantId 为 NULL 或空串的行）
        /// </summary>
        /// <remarks>
        /// 默认 false —— 严格等值，只返回当前租户自己的数据。
        /// 只有那些"系统内置行对所有租户可见"的实体才应覆写为 true，目前只有 <c>SysRole</c>
        /// （DBInit 种下的内置角色 TenantId=""）。<b>用户类实体绝对不要打开</b>：
        /// <c>SysUser</c> 中 TenantId 为空串的是平台管理员账号，打开即越权泄漏。
        /// <para>
        /// 租户过滤只有这一套语义，分两层：
        /// 1) 数据库层（<c>ConnInit.DBAopInit</c> 的全局过滤器）是<b>兜底</b>，它放行全局行，
        ///    这样"内置角色可见"这类需求才有实现空间；
        /// 2) 服务层是本区域的 <see cref="ApplyTenantScope"/>，它是<b>实际生效</b>的过滤：
        ///    <c>GetById</c>/<c>GetByIdAsync</c>/<c>CheckIdExistAsync</c>/<c>GetListAsync</c>/
        ///    <c>GetListByIdsAsync</c>/<c>GetPageListAsync</c> 全部经过它，没有任何一个查询方法
        ///    绕过租户范围。历史上 <c>GetById</c> 系列没有套这一层，只能靠数据库过滤器兜底，
        ///    结果同一个实体在不同方法里返回的行集不一致（按 Id 直读会拿到别的租户或全局行）。
        /// 3) 没有租户上下文时（平台管理员、后台任务、登录前的查询）<c>HttpContextHelper.TenantId</c>
        ///    为空，<c>WithTenant</c> 的 <c>WhereIF</c> 不会拼条件，因此这些链路行为不变。
        /// </para>
        /// </remarks>
        protected virtual bool IncludeGlobalRows => false;

        /// <summary>
        /// 给查询套上租户范围（按 <see cref="IncludeGlobalRows"/> 决定是否包含全局行）
        /// </summary>
        protected ISugarQueryable<TDb> ApplyTenantScope(ISugarQueryable<TDb> query, bool withTenant)
        {
            return IncludeGlobalRows
                ? query.WithTenantOrGlobal(withTenant)
                : query.WithTenant(withTenant);
        }

        /// <summary>
        /// 查询时是否忽略「数据范围」（角色级：全部 / 本组织及下级 / 仅本人）
        /// </summary>
        /// <remarks>
        /// 默认 <c>false</c> —— 业务数据受数据范围约束。
        /// 系统与主数据表（用户、角色、菜单、组织、字典、配置、租户、日志…）应由各自 Service 覆写为 <c>true</c>：
        /// 否则一个「组织」范围的管理员会连自己的角色/菜单/字典都看不全，界面直接坏掉。
        /// <para>
        /// 与租户范围的差别：租户范围是<b>硬隔离</b>（任何身份都必须生效），
        /// 数据范围是<b>业务约束</b>（超管、平台身份、未登录链路一律跳过，由 <see cref="DataScopeContext"/> 判定）。
        /// </para>
        /// </remarks>
        protected virtual bool IgnoreDataScope => false;

        /// <summary>
        /// 新增/修改时是否允许写请求体里的 <c>OrgId</c>（“行归属组织”）
        /// </summary>
        /// <remarks>
        /// 默认 <c>false</c>：业务行不按组织归属，新增时强制 0、修改时忽略该列，
        /// 免得有人通过「改数据」把一行搬到别的组织下（配合数据范围会造成越权）。
        /// 用户管理这类“人属于哪个组织”的服务覆写为 <c>true</c>。
        /// </remarks>
        protected virtual bool PreserveOrgColumn => false;

        /// <summary>
        /// 给查询套上数据范围（组织 / 本人）
        /// </summary>
        /// <remarks>
        /// 语义：
        /// <list type="bullet">
        /// <item>未登录 / 平台身份 / 超管 / 范围=全部 → 原样返回，行为与升级前一致；</item>
        /// <item>仅本人 → <c>CreatedId == 当前用户</c>；</item>
        /// <item>本组织及下级 → <c>OrgId IN (本组织及所有下级)</c>，另外 <c>OrgId = 0</c> 视为「租户公共数据」始终可见，
        /// 因为升级前的存量行绝大多数 OrgId=0，直接过滤会让所有老数据凭空消失；</item>
        /// <item>挂了「组织」范围但用户没挂组织 → 只保留公共数据（OrgId=0），不会静默放开全部。</item>
        /// </list>
        /// <para>
        /// 调用位置必须在 <c>Where(data)</c> 与 <c>Select(...)</c> 之前，否则会污染出参映射
        /// （分页方法里是先 Where 再 Select，范围条件要挂在最前面）。
        /// </para>
        /// </remarks>
        protected ISugarQueryable<TDb> ApplyDataScope(ISugarQueryable<TDb> query)
        {
            if (IgnoreDataScope || DataScopeContext.IsSystemEntity(typeof(TDb)))
            {
                return query;
            }

            var snapshot = DataScopeContext.Resolve(DbNow);
            if (!snapshot.Apply)
            {
                return query;
            }

            // 用户级与角色级并行：两个来源的范围取并集（OR），不是“谁更宽谁生效”
            var exp = Expressionable.Create<TDb>();
            var hasCondition = false;

            if (snapshot.Org)
            {
                var ids = snapshot.OrgIds.ToList();
                if (ids.Count == 0)
                {
                    // 范围=组织但没挂组织（或组织已被删）：只留公共数据，避免静默放开
                    exp.Or(x => x.OrgId == 0);
                }
                else
                {
                    exp.Or(x => x.OrgId == 0 || ids.Contains(x.OrgId));
                }

                hasCondition = true;
            }

            if (snapshot.Self)
            {
                var userId = snapshot.UserId;
                exp.Or(x => x.CreatedId == userId);
                hasCondition = true;
            }

            return hasCondition ? query.Where(exp.ToExpression()) : query;
        }

        /// <summary>
        /// 修改/删除时是否校验目标行落在当前数据范围内
        /// </summary>
        /// <remarks>
        /// 只做查询过滤等于「看不见但能改」：拿别人的 id 直接调 <c>Upd</c>/<c>Del</c> 照样能改到。
        /// 默认 <c>true</c>：<c>Upd</c>/<c>UpdAsync</c>/<c>DelByIdAsync</c>/<c>DelByIdsAsync</c> 会先按数据范围
        /// 回查一次目标行，不在范围内直接抛「无权操作该数据！」。
        /// <para>
        /// 系统表、超管、平台身份、范围=全部、未登录链路都会在 <see cref="DataScopeContext"/> 里被跳过，
        /// 此时判定为「不校验」，不会产生额外查询，也不会改变既有行为。
        /// </para>
        /// </remarks>
        protected virtual bool CheckDataScopeOnWrite => true;

        /// <summary>
        /// 写操作前的数据范围校验：目标 id 必须全部落在当前数据范围内
        /// </summary>
        /// <remarks>
        /// 统计口径与查询侧完全一致（同样走 <see cref="ApplyDataScope"/>），所以「查得到 = 改得动、查不到 = 改不动」。
        /// 目标行不存在 / 已软删 / 不在范围内，都会得到同一句提示，避免用错误信息试探别人的数据是否存在。
        /// </remarks>
        protected async Task EnsureInDataScopeAsync(params decimal[] ids)
        {
            if (!CheckDataScopeOnWrite)
            {
                return;
            }

            var idList = (ids ?? Array.Empty<decimal>()).Where(x => x != 0).Distinct().ToList();
            if (idList.Count == 0)
            {
                return;
            }

            // 系统表 / 未登录 / 平台身份 / 超管 / 范围=全部：与查询侧一致地跳过，不额外查库
            if (IgnoreDataScope || DataScopeContext.IsSystemEntity(typeof(TDb)))
            {
                return;
            }

            var snapshot = DataScopeContext.Resolve(DbNow);
            if (!snapshot.Apply)
            {
                return;
            }

            var visible = await ApplyDataScope(ApplyTenantScope(DbNow.Queryable<TDb>().NotDel(), true))
                .Where(x => idList.Contains(x.Id))
                .CountAsync();

            if (visible < idList.Count)
            {
                throw Oops.Oh("无权操作该数据！");
            }
        }

        /// <summary>
        /// <see cref="EnsureInDataScopeAsync"/> 的同步版本（只给同步 API <c>Upd</c>/<c>DelByIds</c> 用）。
        /// </summary>
        /// <remarks>
        /// 统计口径与异步版完全一致：同样走 <see cref="ApplyDataScope"/>，同样跳过系统表/平台身份/超管/范围=全部。
        /// 存在的唯一理由是同步入口不能 await —— 新增代码请一律用异步版。
        /// </remarks>
        protected void EnsureInDataScope(params decimal[] ids)
        {
            if (!CheckDataScopeOnWrite)
            {
                return;
            }

            var idList = (ids ?? Array.Empty<decimal>()).Where(x => x != 0).Distinct().ToList();
            if (idList.Count == 0)
            {
                return;
            }

            if (IgnoreDataScope || DataScopeContext.IsSystemEntity(typeof(TDb)))
            {
                return;
            }

            var snapshot = DataScopeContext.Resolve(DbNow);
            if (!snapshot.Apply)
            {
                return;
            }

            var visible = ApplyDataScope(ApplyTenantScope(DbNow.Queryable<TDb>().NotDel(), true))
                .Where(x => idList.Contains(x.Id))
                .Count();

            if (visible < idList.Count)
            {
                throw Oops.Oh("无权操作该数据！");
            }
        }

        /// <summary>
        /// 修改接口是否允许改写 <c>TenantId</c>（归属租户列）
        /// </summary>
        /// <remarks>
        /// 默认 <c>false</c>：所有 <c>Upd</c>/<c>UpdAsync</c> 都会忽略 <c>TenantId</c>，
        /// 请求体里传 tenantId 也改不动——否则任何人都能把一行数据"搬"到别的租户下。
        /// <para>只有租户自身信息接口（<c>SysTenantService</c>）才覆写为 <c>true</c>。</para>
        /// </remarks>
        protected virtual bool AllowTenantColumnUpdate => false;

        /// <summary>
        /// 新增时是否允许服务层自行指定归属租户
        /// </summary>
        /// <remarks>
        /// 默认 <c>false</c>：<c>Add</c>/<c>AddAsync</c> 一律用当前登录租户上下文覆盖 <c>TenantId</c>，
        /// 避免请求体传 tenantId 造成跨租户写入。
        /// <para>只有租户自身信息接口（<c>SysTenantService</c>）覆写为 <c>true</c>：租户表的 TenantId 列
        /// 就是租户编码本身（<c>NormalizeAsync</c> 里 <c>data.TenantId = data.Code</c>），
        /// 平台管理员建租户时不能被其 PLATFORM 上下文覆盖，否则建出来的租户按归属列永远找不到。</para>
        /// </remarks>
        protected virtual bool AllowTenantColumnOnAdd => false;

        #endregion

        #region 方法

        private TDb InitAdd(TSave data)
        {
            var id = YitIdHelper.NextId();
            var result = data.Adapt<TDb>();
            result.Id = id;

            // 归属与审计字段以服务端上下文为准（请求体里的值不可信）：
            // 1) 已登录（有租户上下文）时强制使用当前租户，避免请求体传 tenantId 造成跨租户写入；
            // 2) 创建人取当前登录用户（无上下文时保留内部调用的设定值）；
            // 3) 软删除标记恒为 false，组织恒为 0。
            // 基础数据页会带 X-Act-Tenant 以模板租户身份写入，所以归属优先取“数据租户”（DataTenantId），
            // 它没有指定时就是令牌里的租户，与 UserContextService 一致。
            // 例外：AllowTenantColumnOnAdd 的服务（SysTenantService）以服务层算好的归属为准，不被上下文覆盖。
            var ctxTenantId = string.IsNullOrWhiteSpace(HttpContextHelper.DataTenantId)
                ? UserContextService.TenantId
                : HttpContextHelper.DataTenantId;
            if (AllowTenantColumnOnAdd)
            {
                if (string.IsNullOrWhiteSpace(result.TenantId) && !string.IsNullOrWhiteSpace(ctxTenantId))
                {
                    result.TenantId = ctxTenantId;
                }
            }
            else if (!string.IsNullOrWhiteSpace(ctxTenantId))
            {
                result.TenantId = ctxTenantId;
            }

            var ctxUserId = UserContextService.UserId;
            result.CreatedId = ctxUserId > 0 ? ctxUserId : result.CreatedId ?? 0;
            result.UpdatedId = 0;
            result.IsDeleted = false;

            // 组织归属（SYS_* .ORGID = 这行数据属于哪个组织）：
            // - PreserveOrgColumn=true（用户管理）且界面给了组织 → 用界面的；
            // - 其余一律落到“创建人所属组织”，创建人没组织时落到本租户顶层组织；
            // 0 只留给历史存量行与无组织的内部写入（语义是“租户公共数据”，所有组织范围都能看到）。
            // 之前这里恒写 0，导致组织范围用户新建的数据一建出来就是全租户公共的。
            result.OrgId = PreserveOrgColumn && result.OrgId > 0
                ? result.OrgId
                : DataScopeContext.ResolveDefaultOrgId(DbNow);

            return result;
        }

        /// <summary>
        /// 更新前的实体准备：归属/审计字段一律由服务端决定
        /// </summary>
        private TDb InitUpd(TSave data)
        {
            var upd = data.Adapt<TDb>();
            var ctxUserId = UserContextService.UserId;
            upd.UpdatedId = ctxUserId > 0 ? ctxUserId : upd.UpdatedId;

            return upd;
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
