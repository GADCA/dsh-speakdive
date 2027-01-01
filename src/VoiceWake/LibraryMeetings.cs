using static VoiceWake.SettingsUi;

namespace VoiceWake;

internal sealed partial class LibraryForm
{
    private const string Prepare = "会前准备", Results = "关联待办";
    private string? _focusSource;
    private readonly LibraryAction _review = new("整理笔记", "\uE8FD", ActionStyle.Plain);

    internal void RequestMeeting()
    {
        if (Busy || !Enabled) return;
        string? title = _tab == Prepare ? _clips.FirstOrDefault(c => c.Id == _focusSource)?.Title : null;
        MeetingRequested?.Invoke(title == null ? "" : title + " · 会议笔记");
    }

    private Clip[] MeetingRows(Clip[] matches)
    {
        if (_focusSource == null) return [];
        if (_tab == Results)
            return matches.Where(c => c.Id == _focusSource || c.Link?.SourceId == _focusSource)
                .OrderByDescending(c => c.Id == _focusSource).ThenBy(c => c.Done).ThenBy(c => c.Due ?? DateTimeOffset.MaxValue).ToArray();
        var source = _clips.First(c => c.Id == _focusSource);
        var visible = matches.Select(c => c.Id).ToHashSet();
        var next = ClipSchedule.OnOrAfter(source, DateTimeOffset.Now);
        return MeetingPlan.Related(next, _clips).Where(c => visible.Contains(c.Id)).ToArray();
    }

    internal void PrepareMeeting(string? meetingId = null)
    {
        if (Busy || !Enabled) return;
        RefreshLibrary();
        var next = meetingId == null ? MeetingPlan.Next(_clips, DateTimeOffset.Now) :
            _clips.FirstOrDefault(c => c.Id == meetingId && MeetingPlan.IsMeeting(c));
        if (next == null) { Status("没有找到即将开始的会议"); return; }
        _focusSource = next.Id;
        _tab = Prepare;
        _search.Clear();
        ApplyFilter(next.Id);
        int pending = _filtered.Count(c => c.Link != null);
        Status(_filtered.Length == 1 ? "暂无关联记录，点「会议」开始记笔记" :
            $"{_filtered.Length - 1 - pending} 条相关笔记  ·  {pending} 项待办");
    }

    private void SetReviewButton(Clip clip, int y)
    {
        bool linked = clip.Link != null;
        bool meeting = MeetingPlan.IsMeeting(clip);
        _review.Text = linked ? "查看出处" : meeting ? _tab == Prepare ? "会议笔记" : Prepare : "整理笔记";
        _review.Glyph = linked ? "\uE8A7" : meeting ? "\uE787" : "\uE8FD";
        _review.AccessibleName = _review.Text;
        Tip(_review, linked ? "回到原文查看证据" : meeting ? _review.Text : "在本机提取结论和行动项");
        _review.SetBounds(_single.Left - D(112), y, D(106), D(36));
        _review.Invalidate();
    }

    private void ReviewSelection(Clip item)
    {
        if (Busy) return;
        if (item.Link is { } link)
        {
            try
            {
                var source = _library.ReadFresh().FirstOrDefault(c => c.Id == link.SourceId);
                if (source == null) { Status("原笔记已删除或无法读取"); return; }
                string excerpt = link.Excerpt(source);
                using var reader = new LibraryReader(source, excerpt);
                reader.ShowDialog(this);
                if (excerpt == "" && link.Length > 0) Status("原笔记有改动，未定位到原句");
            }
            catch (InvalidOperationException ex) { Warn(ex.Message); }
            return;
        }
        if (!MeetingPlan.IsMeeting(item)) ReviewNote(Original(item));
        else if (_tab == Prepare) RequestMeeting();
        else PrepareMeeting(item.Id);
    }

    internal void ShowSavedMeeting(Clip source, bool review)
    {
        _tab = All;
        _search.Clear();
        Reload(source.Id);
        if (review) ReviewNote(source);
        else Status("会议笔记已保存");
    }

    private void ReviewNote(Clip source)
    {
        if (Busy || !Enabled) return;
        try
        {
            if (!_library.IsCurrent(source)) { Warn("笔记已经更改，请刷新后再试。"); return; }
            var previous = _library.ReadFresh().Where(c => c.Link?.SourceId == source.Id).Select(c => c.Link!.Key).ToHashSet();
            Clip[] saved = [];
            using var review = new MeetingReviewForm(source, p => previous.Contains(MeetingLink.KeyFor(p)), points =>
            {
                try { saved = _library.AddActions(source, points); return null; }
                catch (InvalidOperationException ex)
                {
                    try { previous.UnionWith(_library.ReadFresh().Where(c => c.Link?.SourceId == source.Id).Select(c => c.Link!.Key)); }
                    catch (InvalidOperationException) { }
                    return ex.Message;
                }
            });
            if (review.ShowDialog(this) != DialogResult.OK || saved.Length == 0) return;
            _focusSource = source.Id;
            _tab = Results;
            _search.Clear();
            Reload(saved[0].Id);
            Status($"已添加 {saved.Length} 项待办");
        }
        catch (InvalidOperationException ex) { Warn(ex.Message); }
    }
}
