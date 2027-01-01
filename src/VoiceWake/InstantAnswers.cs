using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace VoiceWake;

// Accept entire, unambiguous turns only. Never strip signs or decimal points
// from a calculation and never grab the beginning of a longer request.
internal static class InstantAnswers
{
    private const string Number = @"(?:[0-9]{1,8}(?:\.[0-9]{1,6})?|[零〇一二两三四五六七八九]|[二两三四五六七八九]?十[一二三四五六七八九]?)";
    private static readonly Regex Calculation = new(
        @"^(?:请问|请|帮我|给我)?(?:算一下|算算|计算|算一算)?(?<a>" + Number + @")(?<op>加上?|减去?|乘以?|除以|\+|-|×|÷|\*|/)(?<b>" +
        Number + @")(?:等于多少|是多少|得多少|等于几|是几|得几|=)?[呢啊呀]?$", RegexOptions.CultureInvariant);

    internal static string? TryAnswer(string input)
    {
        if (input.Length is 0 or > 72) return null;
        var key = FollowUp.NormalizeStopText(input);
        string? phrase = key switch
        {
            "你好" or "你好呀" or "你好啊" or "嗨" or "哈喽" or "hello" or "hi" => "你好，我在听。",
            "在吗" or "你在吗" or "你还在吗" or "听得到吗" or "你听得见吗" or "能听到我说话吗" => "听得到，你说。",
            "早安" or "早上好" or "早啊" => "早上好！",
            "中午好" => "中午好！",
            "下午好" => "下午好！",
            "晚上好" => "晚上好！",
            "你是谁" or "你叫什么" or "你叫什么名字" => "我是 SpeakDive，你的桌面语音助手。",
            "你能做什么" or "你能干什么" or "你都会什么" or "你会做什么" or "你有什么功能" or "你能帮我做什么" or "你可以做什么" =>
                "我能和你聊天、回答问题，也能记笔记、设提醒、帮你操作电脑。比如你可以问我，今天有哪些安排？",
            _ => null
        };
        if (phrase != null) return phrase;
        if (!input.Any(c => "加减乘除+-×÷*/＋－／＊".Contains(c)) || input.Any(char.IsSurrogate)) return null;
        if (Regex.IsMatch(input, @"\d\s+\d")) return null;
        string expr = Regex.Replace(input.Normalize(NormalizationForm.FormC), @"\s+", "")
            .Replace('＋', '+').Replace('－', '-').Replace('／', '/').Replace('＊', '*').TrimEnd('。', '!', '?', '！', '？');
        var m = Calculation.Match(expr);
        if (!m.Success) return null;
        static decimal Value(string s)
        {
            if (decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n)) return n;
            static int Digit(char c) => c switch { '〇' => 0, '两' => 2, _ => "零一二三四五六七八九".IndexOf(c) };
            int ten = s.IndexOf('十');
            return ten < 0 ? Digit(s[0]) : (ten == 0 ? 1 : Digit(s[0])) * 10 + (s.Length == ten + 1 ? 0 : Digit(s[^1]));
        }
        decimal a = Value(m.Groups["a"].Value), b = Value(m.Groups["b"].Value);
        var op = m.Groups["op"].Value;
        if (b == 0 && op is "除以" or "/" or "÷") return "除数不能是零。";
        decimal answer = op switch
        {
            "加" or "加上" or "+" => a + b,
            "减" or "减去" or "-" => a - b,
            "乘" or "乘以" or "×" or "*" => a * b,
            _ => a / b
        };
        string result = answer.ToString("0.##############", CultureInfo.InvariantCulture);
        return (decimal.Parse(result, CultureInfo.InvariantCulture) == answer ? "等于" : "约等于") + result + "。";
    }
}
