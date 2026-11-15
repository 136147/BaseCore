using System.Text.RegularExpressions;

namespace BaseCore.Admin.Infrastructure;

/// <summary>
/// 前端能识别出的文本校验规则（目前只有手机号 / 邮箱，都是「非空才校验」）。
/// </summary>
public enum UiTextRule
{
    /// <summary>不校验</summary>
    None = 0,

    /// <summary>邮箱</summary>
    Email = 1,

    /// <summary>手机号（11 位大陆手机号）</summary>
    Mobile = 2,

    /// <summary>联系电话（手机号或座机号）</summary>
    Phone = 3
}

/// <summary>
/// 手机号 / 邮箱的前端正则校验。
/// </summary>
/// <remarks>
/// 这些列在库里基本都是可空列（个人信息、联系人、订阅人等），所以规则统一是：
/// <b>留空不校验</b>，只有填了内容才检查格式；报错文案直接给用户看，由调用方展示（表单错误区 / Toast）。
/// 后端仍会做自己的校验，这里只是让用户在提交前就看到问题。
/// </remarks>
public static class UiFormValidation
{
    /// <summary>邮箱：本地部分 + 域名（域名至少一段，顶级域 2 位以上），挡常见笔误即可</summary>
    private static readonly Regex EmailPattern = new(
        @"^[A-Za-z0-9!#$%&'*+/=?^_`{|}~-]+(?:\.[A-Za-z0-9!#$%&'*+/=?^_`{|}~-]+)*@(?:[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z]{2,}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>手机号主体：1 开头的 11 位数字</summary>
    private static readonly Regex MobilePattern = new(
        @"^1[3-9]\d{9}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>座机：7~8 位号码，或 0 开头的区号 + 号码（合计 10~12 位）</summary>
    private static readonly Regex LandlinePattern = new(
        @"^(?:\d{7,8}|0\d{9,11})$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// 按字段名判断该套哪条规则：名字里带 email / mail 的是邮箱，带 phone / mobile / tel 的是电话列；
    /// 其中「联系电话」（contact* / *tel）允许座机，其余（手机号）只认 11 位手机号。
    /// </summary>
    public static UiTextRule RuleOf(string? fieldName)
    {
        if (string.IsNullOrWhiteSpace(fieldName))
        {
            return UiTextRule.None;
        }

        var name = fieldName.Trim().ToLowerInvariant();
        if (name.Contains("email", StringComparison.Ordinal) || name.Contains("mail", StringComparison.Ordinal))
        {
            return UiTextRule.Email;
        }

        if (name.Contains("phone", StringComparison.Ordinal)
            || name.Contains("mobile", StringComparison.Ordinal)
            || name.Contains("tel", StringComparison.Ordinal))
        {
            return name.Contains("contact", StringComparison.Ordinal) || name.Contains("tel", StringComparison.Ordinal)
                ? UiTextRule.Phone
                : UiTextRule.Mobile;
        }

        return UiTextRule.None;
    }

    /// <summary>邮箱是否合法（调用方一般已判空）</summary>
    public static bool IsEmail(string? value)
        => !string.IsNullOrWhiteSpace(value) && EmailPattern.IsMatch(value.Trim());

    /// <summary>是否 11 位大陆手机号（允许 +86 / 0086 前缀，允许空格与短横线分隔）</summary>
    public static bool IsMobile(string? value)
    {
        var digits = DigitsOf(value);
        return digits.Length == 11 && MobilePattern.IsMatch(digits);
    }

    /// <summary>是否手机号或座机号（座机允许带区号与分机）</summary>
    public static bool IsPhone(string? value)
    {
        var digits = DigitsOf(value);
        return digits.Length > 0 && (MobilePattern.IsMatch(digits) || LandlinePattern.IsMatch(digits));
    }

    /// <summary>
    /// 按字段名校验一条文本值，返回给用户看的错误文案；<c>null</c> 表示通过（留空也算通过）。
    /// </summary>
    /// <param name="fieldName">字段名（JSON 列名，如 email / contactPhone）</param>
    /// <param name="label">界面标题（用于文案，如「联系邮箱」）</param>
    /// <param name="value">待校验的值</param>
    public static string? Validate(string? fieldName, string? label, string? value)
    {
        var rule = RuleOf(fieldName);
        if (rule == UiTextRule.None || string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var title = string.IsNullOrWhiteSpace(label) ? fieldName : label;
        return rule switch
        {
            UiTextRule.Email when !IsEmail(value)
                => $"{title}格式不正确，请填写完整地址（例如 name@example.com）。",
            UiTextRule.Mobile when !IsMobile(value)
                => $"{title}格式不正确，请填写 11 位手机号（可带 +86 前缀）。",
            UiTextRule.Phone when !IsPhone(value)
                => $"{title}格式不正确，请填写手机号或带区号的座机号（例如 010-12345678）。",
            _ => null
        };
    }

    /// <summary>
    /// 把号码里的分隔符去掉并剥掉国际区号，只留可比较的数字串。
    /// </summary>
    private static string DigitsOf(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length);
        foreach (var ch in value.Trim())
        {
            if (char.IsDigit(ch))
            {
                builder.Append(ch);
            }
        }

        var digits = builder.ToString();
        if (digits.StartsWith("0086", StringComparison.Ordinal))
        {
            digits = digits[4..];
        }
        else if (digits.StartsWith("86", StringComparison.Ordinal) && digits.Length > 11)
        {
            digits = digits[2..];
        }

        return digits;
    }
}
