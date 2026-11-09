using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Biz.Domain
{

    /// <summary>
    /// 组织服务
    /// </summary>
	public class SysOrgService : BaseMstServiceT<SysOrg, SysOrgListSaveDto<SysOrgSaveDto>, SysOrgSaveDto, SysOrgOutDto, SysOrgSearchDto>, ISysOrgService
    {
		public SysOrgService()
		{

		}

        /// <summary>
        /// 新增组织前：校验编码/名称、校验父级，并按父级算出层级与路径
        /// （原实现什么都不算，OrgLevel 恒为 1、OrgPath 恒为空，树的层级展示全部失真）
        /// </summary>
        protected override async Task<(bool, string)> AddCheckBefore(SysOrgSaveDto data)
        {
            data.Code = data.Code?.Trim();
            if (string.IsNullOrWhiteSpace(data.Code))
            {
                return (false, "组织编码不能为空！");
            }

            if (string.IsNullOrWhiteSpace(data.Name))
            {
                return (false, "组织名称不能为空！");
            }

            var duplicated = await Db.Queryable<SysOrg>().NotDel().AnyAsync(x => x.Code == data.Code);
            if (duplicated)
            {
                return (false, $"组织编码 {data.Code} 已存在！");
            }

            var (level, path, error) = await ResolveParentAsync(data.MstId, data.Code);
            if (error is not null)
            {
                return (false, error);
            }

            data.OrgLevel = level;
            data.OrgPath = path;

            return (true, string.Empty);
        }

        /// <summary>
        /// 修改组织前：不允许把自己挂到自己/自己的后代下面，改编码时重算层级与路径
        /// </summary>
        protected override async Task<(bool, string)> UpdCheckBeforeAsync(SysOrgSaveDto data)
        {
            if (data.MstId == data.Id)
            {
                return (false, "不能把组织挂到自己下面！");
            }

            if (data.MstId > 0)
            {
                var descendants = await GetDescendantIdsAsync(data.Id);
                if (descendants.Contains(data.MstId))
                {
                    return (false, "不能把组织挂到自己的下级组织下面！");
                }
            }

            if (!string.IsNullOrWhiteSpace(data.Code))
            {
                var code = data.Code.Trim();
                var duplicated = await Db.Queryable<SysOrg>().NotDel().AnyAsync(x => x.Id != data.Id && x.Code == code);
                if (duplicated)
                {
                    return (false, $"组织编码 {code} 已存在！");
                }
            }

            var (level, path, error) = await ResolveParentAsync(data.MstId, data.Code?.Trim() ?? string.Empty);
            if (error is not null)
            {
                return (false, error);
            }

            data.OrgLevel = level;
            data.OrgPath = path;

            return (true, string.Empty);
        }

        /// <summary>
        /// 新增/修改/删除组织后：组织路径变了，「本组织及下级」的展开结果就变了，解析缓存必须失效
        /// </summary>
        protected override Task<(bool, string)> UpdCheckAfterAsync(SysOrgSaveDto data)
        {
            DataScopeContext.InvalidateAll();
            return Task.FromResult((true, string.Empty));
        }

        /// <summary>
        /// 删除组织前：有下级组织或还挂着用户就不允许删除
        /// </summary>
        protected override async Task<(bool, string)> DelCheckBeforeAsync(List<decimal> ids)
        {
            var hasChildren = await Db.Queryable<SysOrg>().NotDel().AnyAsync(x => ids.Contains(x.MstId));
            if (hasChildren)
            {
                return (false, "该组织下还有下级组织，不允许删除！");
            }

            var hasUsers = await Db.Queryable<SysUser>().NotDel().AnyAsync(x => ids.Contains(x.OrgId));
            return hasUsers ? (false, "该组织下还有用户，不允许删除！") : (true, string.Empty);
        }

        /// <summary>
        /// 根据父级算层级与路径：根组织 level=1、path=/编码；子组织 level=父+1、path=父路径/编码
        /// </summary>
        private async Task<(decimal Level, string Path, string? Error)> ResolveParentAsync(decimal mstId, string code)
        {
            if (mstId <= 0)
            {
                return (1, "/" + code, null);
            }

            var parent = await Db.Queryable<SysOrg>().NotDel().Where(x => x.Id == mstId).FirstAsync();
            if (parent is null)
            {
                return (1, "/" + code, "上级组织不存在！");
            }

            var parentPath = string.IsNullOrWhiteSpace(parent.OrgPath) ? "/" + parent.Code : parent.OrgPath.TrimEnd('/');
            return (parent.OrgLevel + 1, parentPath + "/" + code, null);
        }

        /// <summary>
        /// 取某组织的全部后代 Id（阻止“挂到自己下级”把树挂成环）
        /// </summary>
        private async Task<List<decimal>> GetDescendantIdsAsync(decimal id)
        {
            var all = await Db.Queryable<SysOrg>().NotDel().Select(x => new { x.Id, x.MstId }).ToListAsync();
            var result = new List<decimal>();
            var queue = new Queue<decimal>();
            queue.Enqueue(id);

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                foreach (var item in all.Where(x => x.MstId == current))
                {
                    if (result.Contains(item.Id))
                    {
                        continue;
                    }

                    result.Add(item.Id);
                    queue.Enqueue(item.Id);
                }
            }

            return result;
        }

	}

	public interface ISysOrgService : IBaseMstServiceT<SysOrg, SysOrgListSaveDto<SysOrgSaveDto>, SysOrgSaveDto, SysOrgOutDto, SysOrgSearchDto>, IBaseServiceT<SysOrg, SysOrgSaveDto, SysOrgOutDto, SysOrgSearchDto>
    {
    }

}
