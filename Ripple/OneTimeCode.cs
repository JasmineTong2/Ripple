using System.Text.RegularExpressions;

namespace Ripple;

internal static partial class OneTimeCode
{
    /// <summary>Finds a verification code in a message, or returns null. Numbers alone are not enough: the text must say it is a code.</summary>
    public static string? Find(string text)
    {
        var words = Keyword().Matches(text);
        if (words.Count == 0) return null;
        return Candidate().Matches(text)
            .Where(m => !words.Any(w => m.Index < w.Index + w.Length && w.Index < m.Index + m.Length))
            // Years are common in such messages, so any other number wins; then the one nearest to the keyword.
            .OrderBy(m => Year().IsMatch(m.Value))
            .ThenBy(m => words.Min(w => m.Index >= w.Index ? m.Index - w.Index - w.Length : w.Index - m.Index - m.Length))
            .Select(m => m.Groups["code"].Value.Replace(" ", "").Replace("-", ""))
            .FirstOrDefault();
    }

    [GeneratedRegex(@"验证码|驗證碼|校验码|动态码|动态密码|確認碼|确认码|安全码|认证码|passcode|\bOTP\b|one[- ]time (code|password|pin)|(verification|security|login|sign[- ]?in|access|confirmation|authentication|auth) code|your( \w+){0,2} code|code is|is your( \w+){0,3} code", RegexOptions.IgnoreCase)]
    private static partial Regex Keyword();

    // 4 to 8 digits, or 123 456, or G-123456. Not part of a longer number, amount, date, time or link.
    [GeneratedRegex(@"(?<![A-Za-z0-9.,:/¥$€#*-])(?:[A-Z]-)?(?<code>\d{3}[ -]\d{3}|\d{4,8})(?![A-Za-z0-9*]|[.,:/-]\d|元)")]
    private static partial Regex Candidate();

    [GeneratedRegex(@"^(19|20)\d\d$")]
    private static partial Regex Year();
}
