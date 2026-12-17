using BaseCore.DBCore.ViewModel;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 个人设置：主题、密度、默认首页、分页、提醒与自动锁屏
    /// </summary>
    /// <remarks>
    /// <para>
    /// 整类接口只操作**当前登录用户自己**那一行（服务内部按令牌里的 UserId + 租户定位），
    /// 所以和 <c>UiProfile</c> 一样登记进 <c>JwtHandler.SelfServiceControllers</c> 免权限码：
    /// 每个能登录的人都应该能调自己的界面偏好，没有对应的管理菜单可授权。
    /// </para>
    /// <para>
    /// 动作名刻意取 <c>Load / Save / Reset / Options</c>：都落不到 Get/List/Add/Upd/Del 前缀，
    /// 不会被动挂上 <c>sys_user_setting:*</c> 这类权限码（这类码没人授权，挂上就等于人人 403）。
    /// </para>
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "个人设置", Description = "当前登录用户的界面与提醒偏好")]
    public class SysUserSettingController(ISysUserSettingService SysUserSettingService) : IDynamicApiController
    {
        /// <summary>
        /// 读取个人设置（没有保存过时返回默认值）
        /// </summary>
        [HttpPost]
        public async Task<SysUserSettingOutDto> Load()
        {
            return await SysUserSettingService.GetMineAsync();
        }

        /// <summary>
        /// 保存个人设置
        /// </summary>
        [HttpPost]
        public async Task<SysUserSettingOutDto> Save(SysUserSettingSaveDto data)
        {
            return await SysUserSettingService.SaveMineAsync(data);
        }

        /// <summary>
        /// 恢复默认（删除自己保存过的偏好）
        /// </summary>
        [HttpPost]
        public async Task<SysUserSettingOutDto> Reset()
        {
            return await SysUserSettingService.ResetMineAsync();
        }

        /// <summary>
        /// 可选项：主题色 / 明暗 / 密度 / 分页档位 / 语言 / 日期格式 / 默认首页候选
        /// </summary>
        [HttpPost]
        public async Task<SysUserSettingOptionsDto> Options()
        {
            return await SysUserSettingService.GetOptionsAsync();
        }
    }
}
