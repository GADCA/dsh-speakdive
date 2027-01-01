namespace VoiceWake;

// Each series occupies one row. A missed occurrence never hides today's next
// occurrence. This is a display projection, not a write to the underlying note.
internal static class ClipAgenda
{
    internal const string TodayView = "今日安排";
    internal const string TomorrowView = "明日安排";

    internal static Clip[] Today(IEnumerable<Clip> clips, DateTimeOffset now) =>
        Day(clips, now.LocalDateTime.Date, includeOverdue: true);

    internal static Clip[] Tomorrow(IEnumerable<Clip> clips, DateTimeOffset now) =>
        Day(clips, now.LocalDateTime.Date.AddDays(1), includeOverdue: false);

    private static Clip[] Day(IEnumerable<Clip> clips, DateTime date, bool includeOverdue)
    {
        var start = new DateTimeOffset(date);
        var rows = new List<Clip>();
        foreach (var clip in clips)
        {
            if (clip.Done || clip.Due == null) continue;
            var row = clip;
            if (clip.Repeat != null && clip.Due < start)
            {
                var today = ClipSchedule.OnOrAfter(clip, start);
                if (today.Due?.LocalDateTime.Date == date) row = today;
            }
            if (row.Due!.Value.LocalDateTime.Date == date || includeOverdue && row.Due < start) rows.Add(row);
        }
        return Sorted(rows);
    }

    internal static Clip[] Upcoming(IEnumerable<Clip> clips, DateTimeOffset now) => Sorted(
        clips.Where(c => !c.Done && c.Due != null)
            .Select(c => c.Repeat == null ? c : ClipSchedule.OnOrAfter(c, now))
            .Where(c => c.Due >= now));

    private static Clip[] Sorted(IEnumerable<Clip> rows) => rows.OrderBy(c => c.Due)
        .ThenByDescending(c => c.Pinned).ThenBy(c => c.Id, StringComparer.Ordinal).ToArray();
}
