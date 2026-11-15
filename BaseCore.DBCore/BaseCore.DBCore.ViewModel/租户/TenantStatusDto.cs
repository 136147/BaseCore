using BaseCore.DBCore.Model;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 租户状态流转入参（审核通过 / 禁用 / 重新启用 / 续期）
    /// </summary>
    /// <remarks>
    /// 为什么不用 <see cref="SysTenantSaveDto"/>：框架的 Upd 是“补丁语义”，
    /// 枚举列没传就是 <c>default</c>，而 <c>default</c> 恰好等于 0（待审核），
    /// 服务层为了不把状态误打回待审核，会把 0 当成“没传”而用库里的旧值覆盖。
    /// 于是“已禁用 → 待审核”这种明确传 0 的需求永远改不动，
    /// 所以状态流转单独走这个 DTO + 独立接口，语义上就是“我要把它改成 X 状态”。
    /// </remarks>
    public class TenantStatusDto
    {
        /// <summary>租户主键</summary>
        public decimal Id { get; set; }

        /// <summary>目标状态：0-待审核 1-启用 2-试用中 3-已过期 4-已禁用 5-已注销</summary>
        public SysTenantEnum Status { get; set; }

        /// <summary>有效期（启用/续期时必填，为空表示沿用库里的值）</summary>
        public DateTime? ExpireTime { get; set; }

        /// <summary>试用结束时间（目标状态为“试用中”时必填）</summary>
        public DateTime? TrialEndTime { get; set; }

        /// <summary>状态变更原因（禁用/过期/注销必填，其他状态可空）</summary>
        public string? StatusReason { get; set; }

        /// <summary>
        /// 是否永久有效（无限有效期）
        /// </summary>
        /// <remarks>
        /// 用可空 bool 区分“没传”和“传了 false”：传 true ＝ 改成永久有效（不再要求有效期），
        /// 传 false ＝ 明确取消永久有效（此时没给有效期仍按一年补齐），不传 ＝ 沿用库里的值。
        /// </remarks>
        public bool? IsPermanent { get; set; }

        /// <summary>
        /// 动作名（可选：audit / reject / disable / enable / expire）。
        /// </summary>
        /// <remarks>
        /// 五个按钮共用同一接口，服务端也能按「目标状态 + 原状态」反推动作；
        /// 这里显式带上是为了消息中心能精确区分「审核通过」和「重新启用」这类目标状态相同、
        /// 语义不同的动作，审批流扩展新动作时也不必再改服务端推导逻辑。
        /// </remarks>
        public string? Action { get; set; }
    }
}
