using BaseCore.DBCore.Model;
using SqlSugar;

namespace BaseCore.Biz.Domain
{
    /// <summary>
    /// 数据库连接服务（平台 / 基础数据 / 租户三处共用同一份实现）
    /// </summary>
    /// <remarks>
    /// 与 <see cref="SysConfigService"/> 同构：继承 <see cref="BaseServiceT{TDb, TSave, TOut, TSearch}"/> 拿到
    /// 增删改查 + 分页 + 租户隔离（租户由 <c>HttpContextHelper.DataTenantId</c> 决定：
    /// 租户页 = 租户编码、平台页 = <c>PLATFORM</c>、基础数据页 = <c>BASEDATA</c>）。
    /// 与普通业务表不同的只有三点：
    /// 1. 连接字符串<b>只在写入时</b>从明文 <c>ConnectionStringInput</c> 加密后落库，读回永不携带密文；
    /// 2. 编辑时连接串留空 = 保持原值（靠基类 <c>IgnoreColumns(ignoreAllNullColumns: true, ...)</c>）；
    /// 3. 同一租户下「默认连接」只保留一条。
    /// </remarks>
    public class SysDbConnectionService : BaseServiceT<SysDbConnection, SysDbConnectionSaveDto, SysDbConnectionOutDto, SysDbConnectionSearchDto>, ISysDbConnectionService
    {
        /// <summary>支持的数据库类型（界面下拉与此保持一致）</summary>
        private static readonly string[] DbTypes = ["PostgreSQL", "MySql", "SqlServer", "Oracle", "SQLite"];

        /// <summary>
        /// 主数据不做组织数据范围过滤：租户里只有超管能进配置页，按组织范围过滤会让列表莫名变空
        /// </summary>
        protected override bool IgnoreDataScope => true;

        /// <summary>
        /// 新增前处理：规范化、校验、加密，并处理「软删行仍占唯一索引」的老坑
        /// </summary>
        protected override async Task<(bool, string)> AddCheckBefore(SysDbConnectionSaveDto data)
        {
            var error = Normalize(data, requireConnectionString: true);
            if (error.Length > 0)
            {
                return (false, error);
            }

            var code = data.Code!;
            var alive = await Db.Queryable<SysDbConnection>()
                .NotDel()
                .Where(x => x.Code == code)
                .AnyAsync();
            if (alive)
            {
                return (false, $"连接编码 {code} 已存在！");
            }

            var removed = await Db.Queryable<SysDbConnection>()
                .Where(x => x.Code == code && x.IsDeleted)
                .OrderBy(x => x.Id, OrderByType.Desc)
                .FirstAsync();
            if (removed is not null)
            {
                removed.IsDeleted = false;
                removed.Name = data.Name!;
                removed.DbType = data.DbType;
                removed.ConnectionString = data.ConnectionString;
                removed.Host = data.Host;
                removed.DatabaseName = data.DatabaseName;
                removed.Remark = data.Remark;
                removed.IsDefault = data.IsDefault;
                removed.IsEnabled = data.IsEnabled;
                if (string.IsNullOrWhiteSpace(removed.TenantId))
                {
                    removed.TenantId = HttpContextHelper.TenantId;
                }

                await DbNow.Updateable(removed).ExecuteCommandAsync();

                return (false, $"连接编码 {code} 曾被删除（仍占用唯一索引），已自动恢复该记录，请刷新列表后编辑。");
            }

            return (true, string.Empty);
        }

        /// <summary>
        /// 新增后处理：勾了「默认连接」就把同作用域其它行的默认标记清掉
        /// </summary>
        protected override async Task<(bool, string)> AddCheckAfter(SysDbConnectionSaveDto data)
        {
            if (data.IsDefault)
            {
                await ResetOtherDefaultsAsync(data.Code);
            }

            return (true, string.Empty);
        }

        /// <summary>
        /// 修改前处理：编码查重（排除自身）+ 给了明文连接串才重新加密
        /// </summary>
        protected override async Task<(bool, string)> UpdCheckBeforeAsync(SysDbConnectionSaveDto data)
        {
            var error = Normalize(data, requireConnectionString: false);
            if (error.Length > 0)
            {
                return (false, error);
            }

            if (string.IsNullOrWhiteSpace(data.Code))
            {
                return (true, string.Empty);
            }

            var code = data.Code!;
            var selfId = data.Id;

            // 自己那一行原编码：编码没改就不用再查重（避免同码多行的历史数据把编辑堵死）
            var currentCode = await Db.Queryable<SysDbConnection>()
                .NotDel()
                .Where(x => x.Id == selfId)
                .Select(x => x.Code)
                .FirstAsync();
            if (string.Equals(currentCode, code, StringComparison.OrdinalIgnoreCase))
            {
                return (true, string.Empty);
            }

            var duplicated = await Db.Queryable<SysDbConnection>()
                .NotDel()
                .Where(x => x.Code == code)
                .AnyAsync();

            return duplicated ? (false, $"连接编码 {code} 已存在！") : (true, string.Empty);
        }

        /// <summary>
        /// 修改后处理：把某一行的默认标记打开时，清掉同作用域其它行
        /// </summary>
        protected override async Task<(bool, string)> UpdCheckAfterAsync(SysDbConnectionSaveDto data)
        {
            if (data.IsDefault)
            {
                await ResetOtherDefaultsAsync(data.Code);
            }

            return (true, string.Empty);
        }

        /// <summary>
        /// 规范化输入：编码/名称补全、类型校验、连接串加密、服务器与库名解析
        /// </summary>
        /// <remarks>
        /// 加密结果写回 <c>data.ConnectionString</c>，基类随后 <c>Adapt</c> 成实体落库；
        /// 编辑时若 <c>ConnectionStringInput</c> 为空则保持 <c>null</c>，基类会忽略空列，库里的密文不被覆盖。
        /// </remarks>
        private static string Normalize(SysDbConnectionSaveDto data, bool requireConnectionString)
        {
            data.Code = data.Code?.Trim();
            if (string.IsNullOrWhiteSpace(data.Code))
            {
                return "连接编码不能为空！";
            }

            if (string.IsNullOrWhiteSpace(data.Name))
            {
                data.Name = data.Code;
            }

            data.Name = data.Name.Trim();
            data.DbType = string.IsNullOrWhiteSpace(data.DbType) ? "PostgreSQL" : data.DbType.Trim();
            if (!DbTypes.Any(x => string.Equals(x, data.DbType, StringComparison.OrdinalIgnoreCase)))
            {
                return $"数据库类型 {data.DbType} 不支持，可选：{string.Join(" / ", DbTypes)}。";
            }

            data.DbType = DbTypes.First(x => string.Equals(x, data.DbType, StringComparison.OrdinalIgnoreCase));

            var input = data.ConnectionStringInput?.Trim();
            if (string.IsNullOrWhiteSpace(input))
            {
                if (requireConnectionString)
                {
                    return "连接字符串不能为空！";
                }

                // 编辑时留空 = 保持原密文不变
                data.ConnectionString = null;
                data.Host = data.Host?.Trim();
                data.DatabaseName = data.DatabaseName?.Trim();
                return string.Empty;
            }

            data.ConnectionString = DbConnectionCipher.Encrypt(input);
            var (host, database) = DbConnectionParser.Describe(input);
            data.Host = string.IsNullOrWhiteSpace(host) ? data.Host?.Trim() : host;
            data.DatabaseName = string.IsNullOrWhiteSpace(database) ? data.DatabaseName?.Trim() : database;
            data.Remark = data.Remark?.Trim();
            return string.Empty;
        }

        /// <summary>
        /// 清掉同作用域内其它行的「默认连接」标记
        /// </summary>
        private async Task ResetOtherDefaultsAsync(string? exceptCode)
        {
            var rows = await Db.Queryable<SysDbConnection>()
                .NotDel()
                .Where(x => x.IsDefault)
                .Select(x => new SysDbConnection { Id = x.Id, Code = x.Code })
                .ToListAsync();

            var ids = rows
                .Where(x => !string.Equals(x.Code, exceptCode, StringComparison.OrdinalIgnoreCase))
                .Select(x => x.Id)
                .ToList();
            if (ids.Count == 0)
            {
                return;
            }

            await Db.Updateable<SysDbConnection>()
                .SetColumns(x => x.IsDefault == false)
                .Where(x => ids.Contains(x.Id))
                .ExecuteCommandAsync();
        }

        /// <summary>
        /// 测试某个连接的连通性：解密连接串 → 真开一条数据库连接 → 立刻关闭
        /// </summary>
        /// <remarks>
        /// 只回答「连得上吗」：不建表、不查业务表，避免测试动作在对方库里留下任何痕迹。
        /// 取行走 <c>Db.Queryable</c>（全局租户过滤器生效），租户身份拿不到别家租户的行，也就测不了别人的库。
        /// </remarks>
        public async Task<SysDbConnectionTestOutDto> TestAsync(decimal id)
        {
            var result = new SysDbConnectionTestOutDto();

            var row = await Db.Queryable<SysDbConnection>()
                .Where(x => x.Id == id)
                .FirstAsync();
            if (row is null)
            {
                result.Message = "连接不存在，或者不属于当前租户。";
                return result;
            }

            var plain = DbConnectionCipher.TryDecrypt(row.ConnectionString);
            if (string.IsNullOrWhiteSpace(plain))
            {
                result.Message = "连接字符串为空或无法解密（密钥可能已变更），请重新填写后保存再测试。";
                return result;
            }

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                // IsAutoCloseConnection=true：用完即关，不会把空闲连接挂在测试请求上
                using var client = new SqlSugarClient(new ConnectionConfig
                {
                    ConnectionString = plain,
                    DbType = ToSugarDbType(row.DbType),
                    IsAutoCloseConnection = true,
                    InitKeyType = InitKeyType.Attribute
                });

                client.Ado.Open();
                client.Ado.Close();

                result.Ok = true;
                result.Message = $"{row.Name}（{row.DbType}）连接成功。";
            }
            catch (Exception ex)
            {
                result.Ok = false;
                result.Message = Describe(ex);
            }

            stopwatch.Stop();
            result.ElapsedMs = stopwatch.ElapsedMilliseconds;
            return result;
        }

        /// <summary>
        /// 把异常链整理成一句人话
        /// </summary>
        /// <remarks>
        /// SqlSugar 会把驱动异常包成「中文提示 : ... 错误信息：xxx。English Message : ...」这种两段式字符串，
        /// 直接甩给界面又长又难懂。这里沿异常链把所有 Message 收集起来，去掉包装、每段只保留真正的原因，
        /// 最后取最短的一段——最短的那句通常就是最内层、最贴近根因的（比如「由于目标计算机积极拒绝…」）。
        /// </remarks>
        private static string Describe(Exception ex)
        {
            var messages = new List<string>();
            for (Exception? current = ex; current is not null; current = current.InnerException)
            {
                if (string.IsNullOrWhiteSpace(current.Message))
                {
                    continue;
                }

                var text = current.Message;

                // 掐掉 SqlSugar 的中文前缀，只留「错误信息：」后面的原因
                var marker = text.IndexOf("错误信息：", StringComparison.Ordinal);
                if (marker >= 0)
                {
                    text = text[(marker + "错误信息：".Length)..];
                }

                // 再掐掉后面的英文重复段落
                var english = text.IndexOf("English Message", StringComparison.Ordinal);
                if (english > 0)
                {
                    text = text[..english];
                }

                text = text.Replace("\r", " ").Replace("\n", " ").Trim().TrimEnd('.', '。', ' ');
                if (text.Length > 0)
                {
                    messages.Add(text);
                }
            }

            if (messages.Count == 0)
            {
                return "连接失败，数据库未返回错误信息。";
            }

            var shortest = messages.OrderBy(x => x.Length).First();

            // 驱动最内层常常还是「Exception while connecting」这种没信息量的英文，
            // 换成一句能指导用户排查的中文；能读到真正原因（密码错、库不存在等）时保持原样。
            if (shortest.Contains("Exception while connecting", StringComparison.OrdinalIgnoreCase))
            {
                shortest = "无法建立连接：服务器拒绝、端口不通，或库名/账号密码不正确。";
            }
            else if (shortest.Contains("timeout", StringComparison.OrdinalIgnoreCase)
                     || shortest.Contains("超时", StringComparison.Ordinal))
            {
                shortest = "连接超时：服务器无响应，请检查网络、地址端口与防火墙设置。";
            }

            return shortest.Length > 300 ? shortest[..300] : shortest;
        }

        /// <summary>
        /// 界面上的数据库类型 → SqlSugar 的 <see cref="DbType"/>
        /// </summary>
        /// <remarks>
        /// SQLite 在 <c>DBConnType.GetDbType</c> 里没有登记（那个类只服务 appsettings 的 DBConfig），这里单独兜一下。
        /// </remarks>
        private static DbType ToSugarDbType(string? dbType)
        {
            return dbType switch
            {
                "SqlServer" => DbType.SqlServer,
                "MySql" => DbType.MySql,
                "Oracle" => DbType.Oracle,
                "SQLite" => DbType.Sqlite,
                _ => DbType.PostgreSQL
            };
        }
    }

    /// <summary>
    /// 数据库连接服务接口
    /// </summary>
    public interface ISysDbConnectionService : IBaseServiceT<SysDbConnection, SysDbConnectionSaveDto, SysDbConnectionOutDto, SysDbConnectionSearchDto>
    {
        /// <summary>
        /// 测试某个连接是否可用（解密连接串后真连一次）
        /// </summary>
        /// <param name="id">连接主键</param>
        Task<SysDbConnectionTestOutDto> TestAsync(decimal id);
    }
}
