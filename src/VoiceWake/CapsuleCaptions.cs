using System.Globalization;
using System.Text.RegularExpressions;

namespace VoiceWake;

// Audio progress is scoped to a single clip. Keep earlier streamed sentences for
// scrolling, but map the next clip's 0..1 only onto that clip's own page range.
internal sealed class CapsuleCaptions
{
    internal readonly record struct Page(string Text, double Units)
    {
        internal int ReadMs => Math.Clamp(550 + (int)(Units * 175), 1700, 4600);
    }

    private readonly CapsuleRenderer _renderer;
    private readonly List<Page> _pages = [];
    private int _clipStart, _live;
    private double _clipUnits;
    private long _nextAt, _manualUntil;
    private bool _playing, _finished;
    private string _audioText;
    internal string FullText { get; private set; }
    internal int Sentence { get; private set; }
    internal int Position { get; private set; }
    internal int Count => _pages.Count;
    internal string Line => _pages[Position].Text;
    internal int ReadMs => (int)Math.Clamp(_pages.Sum(p => (long)p.ReadMs), 3500L, 30000L);
    internal bool Finished => _finished;

    internal CapsuleCaptions(CapsuleRenderer renderer, string text, bool spoken, long now)
    {
        _renderer = renderer;
        FullText = _audioText = text;
        _playing = spoken;
        Load(text, false, now);
    }

    private void Load(string text, bool append, long now)
    {
        if (!append) _pages.Clear();
        _clipStart = _pages.Count;
        _clipUnits = 0;
        foreach (var page in _renderer.CaptionPages(text))
        {
            _pages.Add(page);
            _clipUnits += page.Units;
        }
        _live = _clipStart;
        if (!append || now >= _manualUntil) Position = _live;
        _nextAt = now + _pages[Position].ReadMs;
    }

    internal void BeginSentence(string text, int number, long now)
    {
        bool append = Sentence > 0 && number > Sentence;
        if (append || _audioText != text)
        {
            Load(text, append, now);
            _audioText = text;
        }
        if (append) FullText += text;
        Sentence = number;
        _playing = true;
    }

    internal void Progress(string text, double fraction, long now)
    {
        if (_finished || !double.IsFinite(fraction)) return;
        if (text.Length != 0 && _audioText != text)
        {
            // A spoken summary can differ from the reply shown before audio.
            // Keep FullText intact for the read view and for the end of playback.
            Load(text, false, now);
            _audioText = text;
        }
        _playing = true;
        double target = Math.Clamp(fraction, 0, 1) * _clipUnits;
        int page = _clipStart;
        while (page + 1 < Count && target >= _pages[page].Units)
            target -= _pages[page++].Units;
        _live = Math.Max(_live, page);
        if (now >= _manualUntil) Position = _live;
    }

    internal void Finish(string? fullText, long now, bool stopped = false)
    {
        if (_finished) return;
        bool reviewing = stopped || _manualUntil > now;
        int keep = Position;
        // Do not reflow the last sentence when the final stream snapshot is
        // the same answer with only different line breaks.
        string played = Sentence > 0 ? FullText : _audioText;
        if (!string.IsNullOrWhiteSpace(fullText)) FullText = fullText;
        if (FullText != played && Regex.Replace(FullText, @"\s", "") != Regex.Replace(played, @"\s", ""))
            Load(FullText, false, now);
        _finished = true;
        Position = reviewing ? Math.Min(keep, Count - 1) : Count - 1;
    }

    internal bool Step(int direction, long now)
    {
        if (Count < 2) return false;
        Position = Math.Clamp(Position + Math.Sign(direction), 0, Count - 1);
        _manualUntil = now + 3000;
        _nextAt = _manualUntil;
        return true;
    }

    internal bool Tick(long now)
    {
        if (_finished || now < _manualUntil) return false;
        int old = Position;
        if (_playing) Position = _live;
        else if (Position + 1 < Count && now >= _nextAt)
        {
            Position++;
            _nextAt = now + _pages[Position].ReadMs;
        }
        return old != Position;
    }

    // Break by measured advance, never UTF-16 length. A single punctuation
    // cluster stays with its neighbours, as do decimal numbers and Latin words.
    internal static Page[] Wrap(string text, Func<string, bool> fits)
    {
        string clean = Regex.Replace(text, @"\s+", " ").Trim();
        if (clean.Length == 0) return [new("", 1)];
        int[] at = StringInfo.ParseCombiningCharacters(clean);
        int End(int i) => i == at.Length ? clean.Length : at[i];
        char Head(int i) => clean[at[i]];
        static bool Word(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '-';
        var pages = new List<Page>();
        int start = 0;
        while (start < at.Length)
        {
            int low = start + 1, high = Math.Min(at.Length, start + 96);
            while (low < high)
            {
                int mid = (low + high + 1) / 2;
                if (fits(clean[at[start]..End(mid)])) low = mid;
                else high = mid - 1;
            }

            int end = low;
            if (end < at.Length)
            {
                int take = end - start;
                int best = int.MinValue;
                for (int i = start + Math.Max(1, take / 3); i <= low; i++)
                {
                    char a = Head(i - 1), b = Head(i);
                    int score = a switch
                    {
                        '。' or '？' or '！' or '；' or '?' or '!' or ';' or '”' => 72,
                        '，' or '：' or ',' or ':' or '.' => 58,
                        '、' => 26,
                        ' ' => 32,
                        _ => 0
                    };
                    if ("，。？！、：；）】》”’.,:;?!)]".Contains(b) || "（【《“‘([".Contains(a)) score -= 240;
                    if (Word(a) && Word(b) || (a is '.' or ':' or ',' or '/') && i > 1 &&
                        char.IsAsciiDigit(Head(i - 2)) && char.IsAsciiDigit(b)) score -= 150;
                    score -= 64 * (low - i) / take;
                    if (at.Length - i < Math.Max(3, take / 3)) score -= 56;
                    if (score >= best) { end = i; best = score; }
                }
            }
            double units = 0;
            for (int i = start; i < end; i++)
                units += Head(i) switch
                {
                    ' ' => .15,
                    '，' or '、' or ',' => .8,
                    '。' or '！' or '？' or '；' => 1.3,
                    char c when char.IsAsciiLetter(c) => .42,
                    _ => 1
                };
            pages.Add(new(clean[at[start]..End(end)].Trim(), Math.Max(1, units)));
            start = end;
            while (start < at.Length && Head(start) == ' ') start++;
        }
        return pages.ToArray();
    }
}
