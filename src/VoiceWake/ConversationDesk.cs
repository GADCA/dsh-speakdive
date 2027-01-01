using System.Globalization;
using System.Text.RegularExpressions;

namespace VoiceWake;

internal enum VoiceIntent { Begin, End, Quiet, Resume, Replay, Status, StopWork, ClearQueue, Result, Ask, Suggest, Confirm, Decline, Local }
internal readonly record struct VoiceRoute(VoiceIntent Intent, string Text = "");

/// <summary>Only a local, exact confirmation promotes a conversational request to desktop work.
/// Queue entries are short-lived, belong to one conversation and are never persisted or replayed.</summary>
internal sealed class ConversationDesk
{
    internal string Id { get; private set; } = Guid.NewGuid().ToString("N");
    internal bool Active { get; private set; }
    internal string? Proposal { get; private set; }
    internal string? TaskTitle { get; private set; }
    internal string Progress { get; private set; } = "";
    internal int Waiting => _waiting.Count;
    internal string LastResult { get; private set; } = "";
    internal bool HasResults => _summaries.Count > 0;
    internal string Question { get; set; } = "";
    internal bool Busy => TaskTitle != null;
    internal string TaskBadge => Proposal != null ? "待确认 · 查看任务"
        : Busy ? $"后台 · {Progress}" + (Waiting > 0 ? $"  +{Waiting}" : "")
        : Waiting > 0 ? $"等待执行 · {Waiting} 项" : "后台已有结果 · 点此查看";
    private readonly Queue<(string Text, long Until)> _waiting = new();
    private readonly Queue<string> _summaries = new();
    private long _confirmBy;
    internal const int MaxQueue = 3;
    internal const long ConfirmMs = 20000, QueueMs = 120000;
    internal BridgeClient.Event? Answer { get; set; }
    internal BridgeClient.Event? Completion { get; private set; }

    internal void Open()
    {
        if (Active) return;
        Active = true;
        Id = Guid.NewGuid().ToString("N");
    }

    internal void Close()
    {
        Active = false;
        DropQuestion();
        ClearQueue();
        Id = Guid.NewGuid().ToString("N");
    }

    internal void DropQuestion() { Question = ""; Answer = null; }
    internal void Decline() => Proposal = null;
    internal void ClearWaiting() => _waiting.Clear();
    internal void ClearQueue() { ClearWaiting(); Proposal = null; }

    internal bool Expire(long now)
    {
        bool cleared = Proposal != null && now >= _confirmBy;
        if (cleared) Proposal = null;
        while (_waiting.TryPeek(out var entry) && now >= entry.Until)
        {
            cleared = true;
            _waiting.Dequeue();
        }
        return cleared;
    }

    internal string Suggest(string original, long now)
    {
        Proposal = original.Trim();
        _confirmBy = now + ConfirmMs;
        string label = Proposal.Length > 32 ? Proposal[..(char.IsHighSurrogate(Proposal[31]) ? 31 : 32)] + "…" : Proposal;
        return $"要{(Busy || Waiting > 0 ? "排队" : "交给后台")}处理「{label}」吗？请说确认执行或取消。";
    }

    internal VoiceRoute Confirm(long now)
    {
        Expire(now);
        if (Proposal is not { } command) return new(VoiceIntent.Local, "没有待确认的任务，请重新说一遍。");
        Proposal = null;
        if (!Busy && Waiting == 0) return new(VoiceIntent.Confirm, command);
        if (!Active) return new(VoiceIntent.Local, "后台正忙。开启边聊边办后可以排队。");
        if (Waiting >= MaxQueue) return new(VoiceIntent.Local, "已有三项任务排队，请等一下再添加。");
        _waiting.Enqueue((command, now + QueueMs));
        return new(VoiceIntent.Local, $"已排在第 {Waiting} 位，两分钟内未开始会自动取消。");
    }

    internal void Started(string title) { TaskTitle = title; Progress = "正在接收任务"; }

    internal void Report(BridgeClient.Event ev)
    {
        string detail = string.IsNullOrWhiteSpace(ev.action) ? ev.stage ?? "正在执行" : ev.action;
        Progress = (ev.step > 0 ? $"第 {ev.step} 步 · " : "") + detail.Trim();
    }

    internal void Remember(string title, string result)
    {
        LastResult = result;
        if (_summaries.Count >= 6) _summaries.Dequeue();
        _summaries.Enqueue(title + Environment.NewLine + result);
    }

    internal void Cancelled(string message)
    {
        if (TaskTitle != null) Remember(TaskTitle, message);
        TaskTitle = null;
        ClearQueue();
    }

    internal void Completed(BridgeClient.Event ev, long now)
    {
        var title = TaskTitle ?? "语音任务";
        TaskTitle = null;
        string result = ev.error ?? ev.text ?? "没有可显示的回复";
        if (ev.resultUnconfirmed) result = "结果待核实。" + result;
        Expire(now);
        if (ev.state == "error" || ev.followUp || ev.resultUnconfirmed || ev.endConversation)
        {
            if (Waiting > 0) result += "\n未启动的排队任务已清除。";
            _waiting.Clear();
        }
        Remember(title, result);
        // Only announce the newest completion after a long conversation. Every full result
        // remains readable in the task window, including replies that arrive while recording.
        Completion = ev;
    }

    internal string? TakeNext(long now, bool inputBusy)
    {
        Expire(now);
        return Active && !Busy && !inputBusy && _waiting.TryDequeue(out var next) ? next.Text : null;
    }

    internal BridgeClient.Event? Ready(bool foregroundBusy)
    {
        if (foregroundBusy) return null;
        if (Answer != null) return Answer;
        return Proposal == null ? Completion : null;
    }

    internal void Presented(BridgeClient.Event reply)
    {
        if (ReferenceEquals(reply, Answer)) DropQuestion();
        if (ReferenceEquals(reply, Completion)) Completion = null;
    }

    internal string Description()
    {
        var entries = new List<string>();
        if (Proposal != null) entries.Add("等待确认\n" + Proposal);
        if (Busy) entries.Add($"正在执行\n{TaskTitle}\n{Progress}");
        if (Waiting > 0) entries.Add("等待执行\n" + string.Join("\n", _waiting.Select((t, i) => $"{i + 1}. {t.Text}")));
        if (HasResults) entries.Add("最近的任务\n" + string.Join("\n\n", _summaries.Reverse()));
        return entries.Count == 0 ? "暂无任务。说「新任务」并描述要做的事。" : string.Join("\n\n", entries);
    }

    // Only applied to wake-free input. Keep this list deliberately narrow. A
    // sentence like “我在想，为什么会下雨” may well be a real question.
    internal static bool IsAside(string raw, bool noiseGuard)
    {
        string words = FollowUp.NormalizeStopText(raw);
        if (Regex.IsMatch(words, @"^(?:刚才|我刚才|我|刚刚|这句|那句|刚才那句)?(?:不是跟你说的|没在跟你说话|没跟你说话|没问你|在自言自语|自言自语呢|只是自言自语)[啊呀呢哦]*$"))
            return true;
        return noiseGuard && !raw.Contains('？') && !raw.Contains('?') &&
            Regex.IsMatch(words, @"^(?:[嗯唔呃额啊噢哦唉哎哈]{1,6}|那个那个|就是那个)$");
    }

    internal static VoiceRoute Route(string raw, bool pending, DateTime now)
    {
        string text = raw.Trim();
        var key = FollowUp.NormalizeStopText(text);
        if (key is "边聊边办" or "开启边聊边办" or "打开边聊边办" or "开始边聊边办" or "开启全双工" or "打开全双工模式")
            return new(VoiceIntent.Begin);
        if (key is "取消后台任务" or "停止后台任务" or "取消当前任务" or "结束后台任务" or "停止当前任务" or "取消任务" or "别做了" or "任务取消")
            return new(VoiceIntent.StopWork);
        if (key is "清空队列" or "取消排队" or "取消排队任务") return new(VoiceIntent.ClearQueue);
        if (key is "后台进度" or "任务进度" or "后台任务进度" or "现在什么进度" or "后台在做什么" ||
            Regex.IsMatch(key, @"^(?:刚才|刚刚)?(?:那个|这个)?(?:后台的?)?(?:任务)?(?:现在)?(?:进度怎么样了?|做到哪儿?了|到哪一步了|做到哪一步了|完成了吗|做完了吗|办好了吗|怎么样了|还要多久)(?:啊|呢|呀)?$"))
            return new(VoiceIntent.Status);
        if (key is "读一下结果" or "读一下任务结果" or "后台结果" or "任务结果" or "上个任务的结果" or "刚才的任务结果")
            return new(VoiceIntent.Result);
        if (key is "确认执行" or "确认排队" or "确认提交") return new(VoiceIntent.Confirm);
        if (pending && key is "取消" or "算了" or "不用了" or "不要执行" or "取消确认" or "不执行") return new(VoiceIntent.Decline);
        if (key is "再说一遍" or "重复一下" or "重播" or "重新播报" or "刚才说什么" or "刚才你说什么" or "再念一遍")
            return new(VoiceIntent.Replay);
        if (key is "继续播报" or "接着播报" or "继续朗读" or "接着念" or "继续念") return new(VoiceIntent.Resume);
        if (key is "别说了" or "停止播报" or "停一下" or "先停一下" or "暂停播报" or "先别说话" or "打住" or "等一下" or "让我说" or "别念了")
            return new(VoiceIntent.Quiet);
        if (key is "结束聊天" or "退出" or "结束对话" or "退出边聊边办" or "关闭边聊边办" or "结束边聊边办" or "关闭全双工" or "停止对话" or "退出连续对话" || FollowUp.LooksLikeStopWord(text))
            return new(VoiceIntent.End);
        if (key is "几点了" or "现在几点" or "现在几点了" or "现在是什么时间" or "现在的时间" or "几点")
            return new(VoiceIntent.Local, $"现在是{now:H点mm分}。");
        if (key is "今天星期几" or "今天是星期几" or "今天几号" or "今天是几号" or "今天几月几日" or "今天周几")
            return new(VoiceIntent.Local, "今天是" + now.ToString("M月d日，dddd", CultureInfo.GetCultureInfo("zh-CN")) + "。");
        if (InstantAnswers.TryAnswer(text) is { } instant) return new(VoiceIntent.Local, instant);
        var explicitTask = Regex.Match(text, @"^(?:请)?(?:新任务|新增任务|后台任务|交给后台|让后台|后台帮我|在后台|回复后台)[\s，,:：。]*(.*)$");
        if (explicitTask.Success)
        {
            string command = explicitTask.Groups[1].Value.Trim();
            return command.Any(char.IsLetterOrDigit) ? new(VoiceIntent.Suggest, command)
                : new(VoiceIntent.Local, "请把任务和要求一起说出来。");
        }
        if (Regex.IsMatch(text, @"^(?:麻烦|请|能不能|可以|再|你|给我|帮我|帮忙|替我|一下|[\s，,])*(?:打开|启动|关闭|搜索|联网|搜一下|查询|查一下|查一查|整理|创建|新建|保存|下载|发送|点击|截屏|截图|删除|运行|安装|把.+(?:放到|移动到|发给|写到|保存到))"))
            return new(VoiceIntent.Suggest, text);
        return new(VoiceIntent.Ask, text);
    }
}
