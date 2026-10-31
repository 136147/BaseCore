using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 流水号生成返回Dto
    /// </summary>
    public class NumberSequenceOutDto
    {
        /// <summary>
        /// 流水号规则编号
        /// </summary>
        public string Code { get; set; }
        
        /// <summary>
        /// 流水号个数
        /// </summary>
        public int Count { get; set; }

        /// <summary>
        /// 起始流水号-数字部分，未拼接前缀和日期等
        /// </summary>
        public long StartSeq { get; set; }

        /// <summary>
        /// 起始流水号值
        /// </summary>
        public string StartNumber { get; set; }

        /// <summary>
        /// 结束流水号值
        /// </summary>
        public string EndNumber { get; set; }

        /// <summary>
        /// 流水号列表-看后续需不需要这个字段，不然数据过大的时候很难处理
        /// </summary>
        public List<string> Numbers { get; set; } = [];

    }

    /// <summary>
    /// 流水号-请求Dto
    /// </summary>
    public class NumberSequenceReqDto
    {
        /// <summary>
        /// 流水号规则编号
        /// </summary>
        public string Code { get; set; }

        /// <summary>
        /// 流水号申请个数
        /// </summary>
        public int Count { get; set; } = 1;

    }

}
