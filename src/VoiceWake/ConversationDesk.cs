using System.Globalization;
using System.Text.RegularExpressions;

namespace VoiceWake;

internal enum VoiceIntent { Begin, End, Quiet, Resume, Replay, Status, Count, StopWork, ClearQueue, Result, Ask, Suggest, Revise, Confirm, Decline, Local }
internal readonly record struct VoiceRoute(VoiceIntent Intent, string Text = "", bool ReplyToTask = false);

/// <summary>Only a local, exact confirmation promotes a conversational request to desktop work.
/// Queue entries are short-lived, belong to one conversation and are never persisted or replayed.</summary>
internal sealed class ConversationDesk
{
    internal string Id { get; private set; } = Guid.NewGuid().ToString("N");
    internal bool Active { get; private set; }
    internal string? Proposal { get; private set; }
    internal long ProposalId { get; private set; }
    internal string? TaskTitle { get; private set; }
    internal string Progress { get; private set; } = "";
    internal int Waiting => _waiting.Count;
    internal string LastResult { get; private set; } = "";
    internal BridgeClient.Event? LastAnswer { get; private set; }
    internal bool HasResults => _summaries.Count > 0;
    internal string Question { get; set; } = "";
    internal bool Busy => TaskTitle != null;
    internal IEnumerable<(string Title, string Result)> Recent => _summaries.Reverse();
    internal IEnumerable<string> WaitingTitles => _waiting.Select(t => t.Text);
    internal IEnumerable<string> Lookups => LookupTitles;
    internal readonly List<string> LookupTitles = new();
    internal bool Searching => LookupTitles.Count != 0;
    internal string TaskBadge => Proposal != null ? (Busy || Waiting > 0
            ? "待确认" + (Busy ? " · 处理中" : "") + (Waiting > 0 ? $" · {Waiting} 项排队" : "")
            : "待确认 · 点击核对")
        : Searching ? (LookupTitles.Count == 1 ? "正在查" + LookupTitles[0] : "正在查 " + LookupTitles.Count + " 项") + (Busy ? " · 另有操作进行中" : "")
        : Busy ? Progress + (Waiting > 0 ? $"  +{Waiting}" : "")
        : Waiting > 0 ? $"等待执行 · {Waiting} 项" : "回答已就绪";
    private readonly Queue<(string Text, long Until)> _waiting = new();
    private readonly Queue<(string Title, string Result)> _summaries = new();
    private readonly Queue<BridgeClient.Event> _results = new();
    private long _confirmBy;
    internal const int MaxQueue = 3;
    internal const long ConfirmMs = 20000, QueueMs = 120000;
    internal BridgeClient.Event? Answer { get; set; }
    internal BridgeClient.Event? Completion => _results.TryPeek(out var result) ? result : null;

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
        ProposalId++;
        Proposal = original.Trim();
        _confirmBy = now + ConfirmMs;
        string label = Proposal.Length > 32 ? Proposal[..(char.IsHighSurrogate(Proposal[31]) ? 31 : 32)] + "…" : Proposal;
        return $"要{(Busy || Waiting > 0 ? "接着" : "")}执行「{label}」吗？";
    }

    internal string CountTasks(long now)
    {
        Expire(now);
        var counts = new List<string>();
        if (Busy) counts.Add("1 项正在执行");
        if (Searching) counts.Add($"{LookupTitles.Count} 项正在查询");
        if (Waiting > 0) counts.Add($"{Waiting} 项排队");
        if (Proposal != null) counts.Add("1 项等你确认");
        return counts.Count == 0 ? "现在没有进行中的事。" : string.Join("，", counts) + "。";
    }

    // Retire the old proposal even on a malformed correction. Only OfferTask
    // can bind a fresh target, prompt and deadline; no queued work is edited.
    internal VoiceRoute Revise(string replacement, long now)
    {
        Expire(now);
        if (Proposal == null)
            return new(VoiceIntent.Local, Busy ? "这件事仍在执行。请先取消或等它完成，再说新任务。" :
                Waiting > 0 ? "排队的任务没有改变。请先清空队列或等任务完成，再说新任务。" :
                "没有待确认的任务，请重新说完整的任务。");
        Decline();
        string key = FollowUp.NormalizeStopText(replacement);
        if (key.Length < 2 || !key.Any(char.IsLetterOrDigit) || replacement.Contains("[[") ||
            replacement.Contains("【【") || MemoryConversation.IsSensitive(replacement) ||
            Regex.IsMatch(key, @"确认(?:执行|提交|排队|修改|删除|收藏|提醒|完成|记住)|提醒我|^(?:确认|(?:先)?(?:不要|不用|别|取消|不执行|算了)|清空队列|停止后台任务)") ||
            Regex.IsMatch(key, MemoryConversation.Prefix + @"(?:记住|记一?下|记个事|忘记|忘掉|设提醒|收藏|随手记|(?:添加|新建)待办|(?:修改|删除|清空|更新|保存到|把|将)(?:长期)?记忆)"))
            return new(VoiceIntent.Local, "已撤下原来的草稿，请重新说完整的任务。");
        return new(VoiceIntent.Suggest, replacement);
    }

    internal VoiceRoute Confirm(long now)
    {
        Expire(now);
        if (Proposal is not { } command) return new(VoiceIntent.Local, "没有待确认的任务，请重新说一遍。");
        Proposal = null;
        if (!Busy && Waiting == 0) return new(VoiceIntent.Confirm, command);
        if (!Active) return new(VoiceIntent.Local, "我还在处理上一件事。");
        if (Waiting >= MaxQueue) return new(VoiceIntent.Local, "已有三项任务排队，请等一下再添加。");
        _waiting.Enqueue((command, now + QueueMs));
        return new(VoiceIntent.Local, $"已排在第 {Waiting} 位，两分钟内未开始会自动取消。");
    }

    internal void Started(string title) { TaskTitle = title; Progress = "正在处理"; }

    internal void Report(BridgeClient.Event ev)
    {
        string detail = string.IsNullOrWhiteSpace(ev.action) ? ev.stage ?? "正在执行" : ev.action;
        Progress = detail.Trim();
    }

    internal void Remember(string title, string result, BridgeClient.Event? answer = null)
    {
        LastResult = result;
        LastAnswer = answer;
        if (_summaries.Count >= 6) _summaries.Dequeue();
        _summaries.Enqueue((title, result + (answer?.SourceNote is { } note ? "\n\n" + note : "")));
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
        Remember(title, result, ev);
        _results.Enqueue(ev);
    }

    // Independent, read-only queries must never finish a desktop operation, reset
    // its queue or overwrite a reply that is waiting for the user to finish talking.
    internal void AnswerLookup(string title, BridgeClient.Event answer)
    {
        Remember(title, answer.text!, answer);
        _results.Enqueue(answer);
    }

    internal bool PendingLookup => _results.Any(x => x.IsLookup);
    internal int DismissLookups(bool weatherOnly = false, string? city = null) =>
        RemoveResults(ev => ev.IsLookup && (!weatherOnly || ev.ForecastCity != null) &&
            (city == null || ev.ForecastCity?.TrimEnd('市') == city));

    private int RemoveResults(Func<BridgeClient.Event, bool> match)
    {
        int length = _results.Count;
        for (int i = 0; i < length; i++)
        {
            var ev = _results.Dequeue();
            if (!match(ev)) _results.Enqueue(ev);
        }
        return length - _results.Count;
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
        else if (ReferenceEquals(reply, Completion)) _results.Dequeue();
        else RemoveResults(ev => ReferenceEquals(ev, reply)); // Manual playback of the latest result.
    }

    internal string Description()
    {
        var entries = new List<string>();
        if (Proposal != null) entries.Add("等待确认\n" + Proposal);
        if (Searching) entries.Add("正在查询\n" + string.Join("\n", Lookups));
        if (Busy) entries.Add($"正在执行\n{TaskTitle}\n{Progress}");
        if (Waiting > 0) entries.Add("等待执行\n" + string.Join("\n", _waiting.Select((t, i) => $"{i + 1}. {t.Text}")));
        if (HasResults) entries.Add("最近的任务\n" + string.Join("\n\n", Recent.Select(e => e.Title + "\n" + e.Result)));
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

    private static readonly Regex TaskCount = new(
        @"^(?:现在|目前)?(?:后台)?(?:一共)?(?:还?有|还剩)(?:几|多少)(?:个|项|条)?(?:后台)?任务(?:在排队|没做完|没完成)?[呢啊呀]?$");
    private static readonly Regex PreviousResult = new(
        @"^(?:上一?[个项条]|上次的?|刚才(?:的|那个|那项)?|最近的?)(?:后台)?(?:任务的?)?结果(?:是什么|怎么样|出来了吗|呢)?[啊呀]?$");
    private static readonly Regex Correction = new(
        @"^(?:(?:不对|我说错了|说错了)[\s，,。]*)?(?:请你?|麻烦你?)?(?:帮我)?" +
        @"(?<task>(?:把|将)?(?:我?刚才|刚刚|待确认|上一?[个项条]|这个|那个|这条|那条|(?<running>正在执行|运行中|正在处理|排队中|排队))?(?:的|那个|那条|那项)?(?:后台)?任务[\s，,:：。]*)?" +
        @"(?:改成|改为|换成|改一下(?=[\s，,:：。]|$|请|帮我|打开|关闭|启动|整理|搜索|查询))[\s，,:：。]*(?<body>.*)$");

    internal static VoiceRoute Route(string raw, bool pending, DateTime now, bool busy = false)
    {
        string text = raw.Trim();
        var key = FollowUp.NormalizeStopText(text);
        if (key is "边聊边办" or "开启边聊边办" or "打开边聊边办" or "开始边聊边办" or "开启全双工" or "打开全双工模式")
            return new(VoiceIntent.Begin);
        if (key is "取消后台任务" or "停止后台任务" or "取消当前任务" or "结束后台任务" or "停止当前任务" or "取消任务" or "别做了" or "任务取消")
            return new(VoiceIntent.StopWork);
        if (key is "清空队列" or "取消排队" or "取消排队任务") return new(VoiceIntent.ClearQueue);
        if (TaskCount.IsMatch(key) || key is "任务排了几个" or "排队的任务有几个" or "还有几项在排队")
            return new(VoiceIntent.Count);
        if (key is "后台进度" or "任务进度" or "后台任务进度" or "现在什么进度" or "后台在做什么" ||
            Regex.IsMatch(key, @"^(?:刚才|刚刚)?(?:那个|这个)?(?:后台的?)?(?:任务)?(?:现在)?(?:进度怎么样了?|做到哪儿?了|到哪一步了|做到哪一步了|完成了吗|做完了吗|办好了吗|怎么样了|还要多久)(?:啊|呢|呀)?$"))
            return new(VoiceIntent.Status);
        if (key is "读一下结果" or "读一下任务结果" or "说一下结果" or "告诉我结果" or "有什么结果" or "结果呢" or "后台结果" or "任务结果" || PreviousResult.IsMatch(key))
            return new(VoiceIntent.Result);
        if (key is "确认执行" or "确认排队" or "确认提交")
            return Regex.IsMatch(text, @"^确\s*认\s*(?:执\s*行|排\s*队|提\s*交)\s*[。.!！]?$")
                ? new(VoiceIntent.Confirm) : new(VoiceIntent.Local, "没有执行。请重新说一遍任务。");
        if (pending && key is "取消" or "算了" or "不用了" or "不要执行" or "取消确认" or "不执行") return new(VoiceIntent.Decline);
        if (key is "再说一遍" or "重复一下" or "重播" or "重新播报" or "刚才说什么" or "刚才你说什么" or "再念一遍" or "你再说一遍" or "再说一次" or "没听清" or "刚才你说了什么")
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
        // "改成英文" is a normal follow-up without a task. A named task,
        // however, must never turn into an unrelated desktop command if stale.
        var revision = Correction.Match(text);
        if (revision.Success && (pending || busy || revision.Groups["task"].Success))
        {
            if (!revision.Groups["task"].Success && Regex.IsMatch(key, @"(?:怎么说|怎么读|怎么写|什么意思|有什么区别)[呢啊呀]?$"))
                return new(VoiceIntent.Ask, text);
            if (revision.Groups["running"].Success)
                return new(VoiceIntent.Local, "不能直接修改执行中或排队的任务。请先取消或等任务完成，再说新任务。");
            return new(VoiceIntent.Revise, revision.Groups["body"].Value.Trim());
        }
        var explicitTask = Regex.Match(text, @"^(?:请)?(?:新任务|新增任务|后台任务|交给后台|让后台|后台帮我|在后台|回复后台|补充任务)[\s，,:：。]*(.*)$");
        if (explicitTask.Success)
        {
            string command = explicitTask.Groups[1].Value.Trim();
            return command.Any(char.IsLetterOrDigit) ? new(VoiceIntent.Suggest, command,
                Regex.IsMatch(text, @"^请?(?:回复后台|补充任务)"))
                : new(VoiceIntent.Local, "请把任务和要求一起说出来。");
        }
        if (Regex.IsMatch(text, @"^(?:麻烦|请|能不能|可以|再|你|给我|帮我|帮忙|替我|一下|[\s，,])*(?:打开|启动|关闭|搜索|联网|搜一下|查询|查一下|查一查|整理|创建|新建|保存|下载|发送|点击|截屏|截图|删除|运行|安装|把.+(?:放到|移动到|发给|写到|保存到))"))
            return new(VoiceIntent.Suggest, text);
        return new(VoiceIntent.Ask, text);
    }
}
