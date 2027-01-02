using System.Text;

namespace VoiceWake;

// A prefix is committed only on the input generation that produced it. The tail
// is free to change on every partial. No audio or draft is written to disk.
internal readonly record struct UtteranceSegments(string Prefix, bool HasOverlap)
{
    internal const int WindowSeconds = 16;
    internal readonly record struct Snapshot(UtteranceSegments Stable, int Consumed, string Text, bool Missing = false);

    internal Snapshot Decode(float[] samples, int rate, Func<float[], int, string> transcribe)
    {
        int cursor = 0;
        var stable = this;
        while (samples.Length - cursor > WindowSeconds * rate)
        {
            var (cut, overlap) = Boundary(samples.AsSpan(cursor), rate);
            string part = transcribe(samples[cursor..(cursor + cut)], rate);
            // Never drop a failed chunk and execute what could be only the
            // last half of a request. The caller can retry on the next snapshot.
            if (!part.Any(char.IsLetterOrDigit)) return new(this, 0, Prefix ?? "", true);
            stable = new(stable.Join(part), overlap > 0);
            cursor += cut - overlap;
        }
        var tail = transcribe(cursor == 0 ? samples : samples[cursor..], rate);
        bool missing = !string.IsNullOrEmpty(stable.Prefix) && !tail.Any(char.IsLetterOrDigit);
        return new(stable, cursor, missing ? stable.Prefix : stable.Join(tail), missing);
    }

    // Search for a real breath between 8 and 14 seconds. Leave at least two
    // seconds on the right so that the last syllables have decoding context.
    private static (int Cut, int Overlap) Boundary(ReadOnlySpan<float> audio, int rate)
    {
        int frame = rate / 50, start = rate * 8, stop = rate * 14;
        int run = 0, longest = 0, center = 0, quietest = start;
        double lowest = double.MaxValue;
        for (int i = start; i + frame <= stop; i += frame)
        {
            double energy = 0;
            foreach (float sample in audio.Slice(i, frame)) energy += sample * sample;
            if (energy <= lowest) { lowest = energy; quietest = i + frame / 2; }
            run = energy < .005 * .005 * frame ? run + 1 : 0;
            if (run >= 7 && run >= longest)
            {
                longest = run;
                center = i + frame - run * frame / 2;
            }
        }
        // Short or absent pauses may bisect a word. Supply 640 ms of shared
        // context to both decodes. Never deduplicate across real pauses.
        return longest != 0 ? (center, 0) : (quietest + 16 * frame, 32 * frame);
    }

    internal string Join(string next)
    {
        if (string.IsNullOrWhiteSpace(Prefix)) return next.Trim();
        next = next.Trim();
        if (next.Length == 0) return Prefix;
        var previous = Prefix;
        if (HasOverlap)
        {
            // Match only suffix/prefix text in the short shared region. Keep
            // repeated single words, negations and intentional repetitions.
            string tail = Key(previous[^Math.Min(40, previous.Length)..]);
            string head = Key(next[..Math.Min(40, next.Length)]);
            for (int n = Math.Min(10, Math.Min(tail.Length, head.Length)); n >= 2; n--)
            {
                if (!tail.AsSpan(tail.Length - n).Equals(head.AsSpan(0, n), StringComparison.OrdinalIgnoreCase)) continue;
                int i = 0, letters = 0;
                while (letters < n) if (char.IsLetterOrDigit(next[i++])) letters++;
                next = next[i..].TrimStart();
                if (next.Length == 0) return previous;
                previous = previous.TrimEnd('。', '，', '、', '！', '？', '.', ',', '!', '?');
                break;
            }
        }
        if (previous.Length == 0) return next;
        bool space = char.IsAsciiLetterOrDigit(previous[^1]) && char.IsAsciiLetterOrDigit(next[0]);
        return previous + (space ? " " : "") + next;
    }

    private static string Key(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (char c in text) if (char.IsLetterOrDigit(c)) result.Append(c);
        return result.ToString();
    }
}
