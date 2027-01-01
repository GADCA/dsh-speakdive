using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VoiceWake;

// Keep the source coordinates, never a second copy of a private transcript.
// An edit to the source may invalidate the highlight, but never the task.
internal sealed record MeetingLink(string SourceId, int Start, int Length, string Key)
{
    private static string Digest(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    internal static string KeyFor(MeetingPoint p) => Digest(p.Quote.Length == 0 ? "manual:" + p.Title.Trim() : "text:" + p.Quote);

    internal static MeetingLink Create(Clip source, MeetingPoint point)
    {
        int index = source.Text.IndexOf(point.Quote, StringComparison.Ordinal);
        if (index < 0) throw new InvalidOperationException("未找到对应原句，请重新整理。");
        return new(source.Id, index, point.Quote.Length, KeyFor(point));
    }

    internal string Excerpt(Clip source)
    {
        if (source.Id != SourceId || Length == 0 || Start > source.Text.Length - Length) return "";
        var text = source.Text.Substring(Start, Length);
        return Digest("text:" + text) == Key ? text : "";
    }
}

internal sealed partial class ClipLibrary
{
    internal static bool TopicTag(string tag) => Topics.Any(topic => topic.Tag == tag);

    internal bool EarlyMeetings
    {
        get
        {
            try
            {
                NoLink(directory);
                return File.Exists(Path.Combine(directory, "meeting-heads-up.flag"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { return false; }
        }
        set => Safely(() =>
        {
            using var guard = Writer();
            string flag = Path.Combine(directory, "meeting-heads-up.flag");
            if (!value) File.Delete(flag);
            else if (!File.Exists(flag)) File.Open(flag, FileMode.CreateNew, FileAccess.Write).Dispose();
            return true;
        });
    }

    internal Clip[] AddActions(Clip source, MeetingPoint[] selected) => Safely(() =>
    {
        if (selected.Length is 0 or > 40 || source.Link != null)
            throw new InvalidOperationException("请从原始笔记选择 1 到 40 项待办。");
        using var guard = Writer();
        var current = Current(source);
        if (current.Text != source.Text || current.Title != source.Title) throw new InvalidOperationException(Changed);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<(string, DateTimeOffset?)>();
        foreach (var item in Scan())
        {
            if (item.Link is { } link && link.SourceId == source.Id) keys.Add(link.Key);
            seen.Add((DuplicateKey(item.Text), item.Due));
        }
        var now = DateTimeOffset.Now;
        var tasks = selected.Select(point =>
        {
            var link = MeetingLink.Create(current, point);
            var title = point.Title.Trim();
            string owner = point.Owner.Trim();
            if (owner.Length > 48 || !SingleLine(owner)) throw new InvalidOperationException("请核对负责人。");
            string text = owner.Length == 0 ? title : $"{title}\n负责人　{owner}";
            if (point.Due <= now) throw new InvalidOperationException("有提醒时间已经过去，请修改时间或将它移除。");
            if (!keys.Add(link.Key) || !seen.Add((DuplicateKey(text), point.Due)))
                throw new InvalidOperationException("有待办已经存在或被重复选择，请核对后再添加。");
            return Validate(new Clip(Guid.NewGuid().ToString("N"), title, text, "待办", "速记", "笔记整理",
                now, now, ["行动项"], Due: point.Due, Link: link));
        }).ToArray();

        // Validate and stage the whole selection before exposing any task.
        var staged = new List<string>();
        var published = new List<string>();
        try
        {
            foreach (var task in tasks)
            {
                string file = Path.Combine(directory, ".batch-" + Guid.NewGuid().ToString("N") + ".tmp");
                using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                staged.Add(file);
                JsonSerializer.Serialize(stream, task);
                stream.Flush(true);
            }
            Current(current);
            for (int i = 0; i < tasks.Length; i++)
            {
                string path = PathFor(tasks[i].Id);
                File.Move(staged[i], path);
                published.Add(path);
            }
            return tasks;
        }
        catch
        {
            bool clean = true;
            foreach (var path in published) clean &= TryRemove(path);
            if (!clean) throw new InvalidOperationException("部分待办未能撤回，请刷新随手记后核对。");
            throw;
        }
        finally { foreach (var path in staged) TryRemove(path); }
    });

    private static bool TryRemove(string file)
    {
        try { File.Delete(file); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}

// Previews never invoke a model. Prefer exact meeting titles or a shared
// project tag. A generic word like “会议” alone cannot join unrelated notes.
internal static class MeetingPlan
{
    private static readonly Regex Event = new(@"组会|例会|晨会|周会|会议|开会|评审会|讨论会|研讨会|分享会|会谈|汇报会|复盘会|standup|\bmeeting\b", RegexOptions.IgnoreCase);
    internal static bool IsMeeting(Clip c) => !c.Done && c.Due != null && c.Link == null && Event.IsMatch(c.Title)
        && !Regex.IsMatch(c.Title, "取消|不用开|不参加|不再|纪要|记录|整理|准备|会议室|结束后|会后");
    internal static Clip? Next(IEnumerable<Clip> clips, DateTimeOffset now) =>
        ClipAgenda.Upcoming(clips.Where(IsMeeting), now).FirstOrDefault();

    internal static Clip[] Related(Clip meeting, IEnumerable<Clip> all)
    {
        static string Name(string title) => Regex.Replace(title.ToLowerInvariant(),
            @"\d{4}[-./年]\d{1,2}[-./月]\d{1,2}日?|(?:今天|明天|后天|每周[一二三四五六日天]|(?:上|下|本)?周[一二三四五六日天])|(?:上午|下午|晚上)?\d{1,2}[:：]\d{2}|会议纪要|会议记录|会议笔记|纪要|记录|笔记|参加|^开(?=.+会)|[\s·，,：:【】\[\]_-]", "");
        var name = Name(meeting.Title);
        var tags = meeting.Tags.Where(t => !ClipLibrary.TopicTag(t) && !ClipLibrary.Groups.Contains(t)
            && t is not ("组会" or "记录" or "行动项" or "会议笔记" or "笔记" or "纪要")).ToArray();
        var set = all.ToArray();
        var notes = set.Where(c => c.Id != meeting.Id && c.Due == null && c.Link == null && c.Group != "待办" &&
            (name.Length >= 2 && name is not ("会议" or "开会") && Name(c.Title) == name ||
            tags.Length > 0 && c.Tags.Intersect(tags, StringComparer.OrdinalIgnoreCase).Any()))
            .OrderByDescending(c => c.Created).Take(5).ToArray();
        var ids = notes.Select(c => c.Id).Append(meeting.Id).ToHashSet();
        var open = set.Where(c => !c.Done && c.Link != null && ids.Contains(c.Link.SourceId))
            .OrderBy(c => c.Due ?? DateTimeOffset.MaxValue).ThenBy(c => c.Title);
        return [meeting, .. open, .. notes];
    }
}
