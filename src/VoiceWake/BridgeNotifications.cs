namespace VoiceWake;

/// <summary>
/// Only wake the existing UI poller. Notifications can be duplicated, out of order
/// or lost. The mailbox readers still validate the current request and payload.
/// </summary>
internal sealed class BridgeNotifications : IDisposable
{
    private readonly string _folder;
    private readonly Action<Action> _post;
    private readonly Action _poll;
    private FileSystemWatcher? _tasks, _dialogue;
    private int _queued, _restart;
    private long _nextCheck;
    private volatile bool _disposed;

    internal BridgeNotifications(string folder, Action<Action> post, Action poll)
    {
        _folder = folder;
        _post = post;
        _poll = poll;
        Maintain(Environment.TickCount64);
    }

    // Called on timer ticks, never from the worker callbacks. VoiceWake can
    // start before DSH creates the directories. Keep polling while detached.
    internal void Maintain(long now)
    {
        if (_disposed || now < _nextCheck) return;
        _nextCheck = now + 5000;
        if (Interlocked.Exchange(ref _restart, 0) != 0)
        {
            _tasks?.Dispose();
            _dialogue?.Dispose();
            _tasks = _dialogue = null;
        }
        _tasks ??= Watch(_folder, "reply.json", "progress.json", "last-delivery.json");
        _dialogue ??= Watch(Path.Combine(_folder, "dialogue", "out"), "cmd-*.json");
    }

    private FileSystemWatcher? Watch(string folder, params string[] names)
    {
        if (!Directory.Exists(folder)) return null;
        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new FileSystemWatcher(folder)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite
            };
            foreach (string name in names) watcher.Filters.Add(name);
            watcher.Created += Wake;
            watcher.Renamed += Wake;
            watcher.Changed += Wake;
            watcher.Error += (_, _) => Interlocked.Exchange(ref _restart, 1);
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                                  or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            watcher?.Dispose();
            return null;
        }
    }

    private void Wake(object sender, FileSystemEventArgs args)
    {
        if (_disposed || Interlocked.Exchange(ref _queued, 1) != 0) return;
        _post(() =>
        {
            // Reset before reading so publication during a read can queue a follow-up.
            Interlocked.Exchange(ref _queued, 0);
            if (!_disposed) _poll();
        });
    }

    public void Dispose()
    {
        _disposed = true;
        _tasks?.Dispose();
        _dialogue?.Dispose();
    }
}
