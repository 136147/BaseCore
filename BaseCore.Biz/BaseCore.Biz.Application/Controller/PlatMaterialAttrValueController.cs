namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 平台公共数据 · 物料属性取值（物料扩展字段的填写值）
    /// </summary>
    /// <remarks>
    /// 刻意不提供通用的 Add/Upd/Del：属性取值必须整张表单一起提交，
    /// 才能保证「必填校验」和「按数据类型解析」是服务端同一份口径。
    /// 权限码由控制器名推导：<c>plat_material_attr_value:load</c> / <c>plat_material_attr_value:save</c>，
    /// 按钮挂在「物料信息」页签下（页面上是行内的「属性」入口，见 <c>Material.razor</c>）。
    /// </remarks>
    [ApiDescriptionSettings("平台服务", Tag = "公共数据·物料属性取值", Description = "物料扩展字段（属性）的取值维护")]
    public class PlatMaterialAttrValueController(IPlatMaterialAttrValueService PlatMaterialAttrValueService)
        : IDynamicApiController
    {
        /// <summary>取某物料的适用属性定义与当前取值（弹窗打开时调用）</summary>
        [HttpPost]
        public async Task<PlatMaterialAttrValueLoadDto> Load(IdRequest request)
        {
            return await PlatMaterialAttrValueService.LoadAsync(request.Id);
        }

        /// <summary>保存某物料的属性取值（未提交的属性保持原值）</summary>
        [HttpPost]
        public async Task<bool> Save(PlatMaterialAttrValueSaveRequest request)
        {
            return await PlatMaterialAttrValueService.SaveAsync(request);
        }
    }
}
