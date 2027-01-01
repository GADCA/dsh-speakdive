namespace VoiceWake;

internal static class DesktopWindowsSelfTest
{
    // No real window handles or desktop interaction in the client self-test.
    internal static void Run(Action<bool, string> check)
    {
        var target = new WindowTarget(101, 52, "example", false, false, false)
        {
            Focus = 88, Stamp = new(30, 11, "exampleClass"), CanMinimize = true, CanMaximize = true
        };
        var requests = new List<WindowVerb>();
        WindowTarget? current = target;
        WindowOutcome Run(WindowVerb verb, Action<WindowVerb>? respond = null,
            CancellationToken token = default, WindowTarget? original = null, int budget = 0)
        {
            requests.Clear();
            return DesktopWindows.ApplyCoreAsync(original ?? target, verb, token, () => current, value =>
            {
                requests.Add(value);
                respond?.Invoke(value);
            }, budget).GetAwaiter().GetResult();
        }
        check(Run(WindowVerb.Inspect) == WindowOutcome.Already && requests.Count == 0, "inspect has no side effects");
        check(Run(WindowVerb.Restore) == WindowOutcome.Already && requests.Count == 0, "normal window remains untouched");
        check(Run(WindowVerb.Activate, token: new(true)) == WindowOutcome.Unavailable && requests.Count == 0, "cancel before activation");
        foreach (var stale in new WindowTarget?[]
        {
            null, target with { ProcessId = 55 }, target with { Handle = 103 },
            target with { Stamp = target.Stamp with { Created = 32 } },
            target with { Stamp = target.Stamp with { Thread = 99 } },
            target with { Stamp = target.Stamp with { ClassName = "other" } },
            target with { ProcessName = "replacement" }, target with { Focus = 100 }
        })
        {
            current = stale;
            check(Run(WindowVerb.Maximize) == WindowOutcome.Unavailable && requests.Count == 0, "stale target rejected");
        }
        current = target with { CanMaximize = false };
        check(Run(WindowVerb.Maximize) == WindowOutcome.Unavailable && requests.Count == 0, "fixed window skipped");
        current = target;
        check(Run(WindowVerb.Maximize, _ => current = target with { Maximized = true }) == WindowOutcome.Changed &&
            requests.SequenceEqual([WindowVerb.Maximize]), "maximize requires verified state");
        check(Run(WindowVerb.Maximize) == WindowOutcome.Already && requests.Count == 0, "maximize idempotent");
        check(Run(WindowVerb.Inspect) == WindowOutcome.Unavailable && requests.Count == 0, "inspection rejects stale state");
        current = target;
        check(Run(WindowVerb.Minimize, _ => current = target with { Minimized = true, Focus = 12 }) == WindowOutcome.Changed &&
            requests.Count == 1, "minimize permits a change in foreground");
        var minimized = target with { Minimized = true };
        current = minimized;
        check(Run(WindowVerb.Activate, verb => current = verb == WindowVerb.Restore ? target :
            target with { Foreground = true, Focus = target.Handle }, original: minimized, budget: 1000) == WindowOutcome.Changed &&
            requests.SequenceEqual([WindowVerb.Restore, WindowVerb.Activate]), "restore then activate if still needed");
        current = minimized;
        check(Run(WindowVerb.Activate, _ => current = target with { Focus = 103 }, original: minimized, budget: 1000)
            == WindowOutcome.Unconfirmed && requests.Count == 1, "no focus stealing after a user switch");
        current = target;
        check(Run(WindowVerb.Activate) == WindowOutcome.Unconfirmed && requests.Count == 1, "no retry on focus refusal");
        check(Run(WindowVerb.Maximize, _ => current = null) == WindowOutcome.Unconfirmed && requests.Count == 1, "closed during operation");
        current = target;
        using var stop = new CancellationTokenSource();
        check(Run(WindowVerb.Minimize, _ => stop.Cancel(), stop.Token) == WindowOutcome.Unconfirmed &&
            requests.Count == 1, "cancel after dispatch never retries");
    }
}
