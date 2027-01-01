using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace VoiceWake;

internal enum WindowVerb { Activate, Minimize, Maximize, Restore, Inspect }
internal enum WindowOutcome { Changed, Already, Unavailable, Unconfirmed }

internal readonly record struct WindowTarget(nint Handle, int ProcessId, string ProcessName,
    bool Foreground, bool Minimized, bool Maximized)
{
    // Private to this request. The caller must pass the actual snapshot back,
    // not reconstruct a handle from a process name, title or stored shortcut.
    internal WindowStamp Stamp { get; init; }
    internal nint Focus { get; init; }
    internal bool CanMinimize { get; init; }
    internal bool CanMaximize { get; init; }
}

internal readonly record struct WindowStamp(uint Thread, long Created, string ClassName);

/// <summary>Read only top-level window metadata, on demand. Never acquire
/// keyboard focus by simulating input or attaching another thread's queue.</summary>
internal static class DesktopWindows
{
    private const uint Child = 0x40000000, Caption = 0x00c00000, ThickFrame = 0x00040000,
        MinBox = 0x00020000, MaxBox = 0x00010000;
    private const uint NoActivate = 0x08000000, ToolWindow = 0x80, ModalFrame = 1, AppWindow = 0x40000;
    private const int Style = -16, ExStyle = -20, Cloaked = 14;
    private const uint Owner = 4, QueryLimited = 0x1000;

    internal static nint Foreground => GetForegroundWindow();

    internal static WindowTarget[] Snapshot()
    {
        nint focus = GetForegroundWindow();
        if (focus == 0) return [];
        var windows = new List<WindowTarget>();
        bool success = EnumWindows((handle, _) =>
        {
            if (Read(handle, focus) is { } window) windows.Add(window);
            return true;
        }, 0);
        return success && GetForegroundWindow() == focus ? windows.ToArray() : [];
    }

    private static WindowTarget? Read(nint handle, nint focus)
    {
        if (handle == 0 || !IsWindowVisible(handle) || !IsWindowEnabled(handle) ||
            GetWindow(handle, Owner) != 0 || handle == GetShellWindow()) return null;
        uint thread = GetWindowThreadProcessId(handle, out int pid);
        if (thread == 0 || pid <= 0 || pid == Environment.ProcessId) return null;
        uint style = GetWindowLongW(handle, Style), extended = GetWindowLongW(handle, ExStyle);
        // Chromium and custom-drawn frames can lack WS_CAPTION.
        if ((style & Child) != 0 || (extended & (NoActivate | ToolWindow | ModalFrame)) != 0 ||
            ((style & Caption) != Caption && (style & (ThickFrame | MinBox | MaxBox)) == 0 && (extended & AppWindow) == 0) ||
            !GetWindowRect(handle, out var rect) || rect.Right <= rect.Left || rect.Bottom <= rect.Top ||
            DwmGetWindowAttribute(handle, Cloaked, out int hidden, sizeof(int)) != 0 || hidden != 0) return null;
        var buffer = new char[512];
        int length = GetClassNameW(handle, buffer, buffer.Length);
        if (length <= 0 || length == buffer.Length - 1) return null;
        string kind = new(buffer, 0, length);
        if (kind is "#32768" or "#32770" or "Progman" or "WorkerW" or "Shell_TrayWnd"
            or "Shell_SecondaryTrayWnd" or "MultitaskingViewFrame" or "Windows.UI.Core.CoreWindow") return null;
        using var process = OpenProcess(QueryLimited, false, pid);
        uint size = (uint)buffer.Length;
        if (process.IsInvalid || !GetProcessTimes(process, out long created, out _, out _, out _) ||
            !QueryFullProcessImageNameW(process, 0, buffer, ref size)) return null;
        string name = Path.GetFileNameWithoutExtension(buffer.AsSpan(0, (int)size)).ToString();
        if (name.ToLowerInvariant() is "" or "voicewake" or "speakdive" or "shellexperiencehost"
            or "startmenuexperiencehost" or "searchhost" or "lockapp" or "logonui" or "consent"
            or "credentialuibroker" || name.Equals("explorer", StringComparison.OrdinalIgnoreCase) &&
                kind is not ("CabinetWClass" or "ExploreWClass")) return null;
        if (GetWindowThreadProcessId(handle, out int owner) != thread || owner != pid) return null;
        return new WindowTarget(handle, pid, name, handle == focus, IsIconic(handle), IsZoomed(handle))
        {
            Stamp = new(thread, created, kind), Focus = focus,
            CanMinimize = (style & MinBox) != 0, CanMaximize = (style & MaxBox) != 0
        };
    }

    internal static Task<WindowOutcome> ApplyAsync(WindowTarget target, WindowVerb verb, CancellationToken ct)
    {
        WindowTarget? Inspect()
        {
            var focus = GetForegroundWindow();
            var current = Read(target.Handle, focus);
            // During a transition Windows may report no foreground, or briefly
            // change it between reads. Disallow dispatch yet retain size state
            // so verification of an already requested minimize can finish.
            if (current is { } w && focus != GetForegroundWindow())
                return w with { Foreground = false, Focus = 0 };
            return current;
        }
        void Request(WindowVerb action)
        {
            // The return value of either API is not proof of the final state.
            // Repeat the identity/foreground check immediately before dispatch.
            if (ct.IsCancellationRequested || GetForegroundWindow() != target.Focus ||
                GetWindowThreadProcessId(target.Handle, out int owner) != target.Stamp.Thread ||
                owner != target.ProcessId) return;
            switch (action)
            {
                case WindowVerb.Activate: SetForegroundWindow(target.Handle); break;
                case WindowVerb.Minimize: ShowWindowAsync(target.Handle, 6 /* SW_MINIMIZE */); break;
                case WindowVerb.Maximize: ShowWindowAsync(target.Handle, 3 /* SW_MAXIMIZE */); break;
                case WindowVerb.Restore:
                    // Reactivation keeps any pre-minimize maximized layout.
                    // Explicit restore asks for the normal, non-maximized size.
                    ShowWindowAsync(target.Handle, verb == WindowVerb.Activate ? 9 /* SW_RESTORE */ : 1 /* SW_SHOWNORMAL */);
                    break;
            }
        }
        return ApplyCoreAsync(target, verb, ct, Inspect, Request);
    }

    internal static async Task<WindowOutcome> ApplyCoreAsync(WindowTarget target, WindowVerb verb,
        CancellationToken ct, Func<WindowTarget?> inspect, Action<WindowVerb> request, int budgetMs = 600)
    {
        bool Same(WindowTarget w) => w.Handle == target.Handle && w.ProcessId == target.ProcessId &&
            w.Stamp == target.Stamp && w.ProcessName == target.ProcessName;
        bool Satisfied(WindowTarget w) => verb switch
        {
            WindowVerb.Activate => w.Foreground && !w.Minimized,
            WindowVerb.Minimize => w.Minimized,
            WindowVerb.Maximize => w.Maximized && !w.Minimized,
            WindowVerb.Restore => !w.Minimized && !w.Maximized,
            WindowVerb.Inspect => w == target,
            _ => false
        };
        if (ct.IsCancellationRequested || target.Focus == 0 || target.Stamp.Thread == 0 ||
            !Enum.IsDefined(verb) || inspect() is not { } first || !Same(first) ||
            first.Focus != target.Focus || first.Foreground != target.Foreground) return WindowOutcome.Unavailable;
        if (Satisfied(first)) return WindowOutcome.Already;
        if (verb == WindowVerb.Inspect || verb == WindowVerb.Minimize && !first.CanMinimize ||
            verb == WindowVerb.Maximize && !first.CanMaximize || ct.IsCancellationRequested)
            return WindowOutcome.Unavailable;

        // Windows may restore a minimized window without giving it focus.
        // Request activation at most once, only while the original foreground
        // still owns focus. Never retry a timed-out operation by another route.
        bool restoring = verb == WindowVerb.Activate && first.Minimized;
        long end = Environment.TickCount64 + budgetMs;
        request(restoring ? WindowVerb.Restore : verb);
        while (!ct.IsCancellationRequested)
        {
            if (inspect() is not { } current || !Same(current)) break;
            if (Satisfied(current)) return WindowOutcome.Changed;
            int left = (int)(end - Environment.TickCount64);
            if (left <= 0) break;
            if (restoring && !current.Minimized && current.Focus != 0)
            {
                if (current.Focus != target.Focus || ct.IsCancellationRequested) break;
                restoring = false;
                request(WindowVerb.Activate);
            }
            try { await Task.Delay(Math.Min(left, 20), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
        return WindowOutcome.Unconfirmed;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect { public int Left, Top, Right, Bottom; }
    private delegate bool EnumCallback(nint handle, nint parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumCallback callback, nint parameter);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint GetShellWindow();
    [DllImport("user32.dll")] private static extern nint GetWindow(nint handle, uint command);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint handle);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint handle);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint handle, out WindowRect rect);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint handle);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint handle);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint handle, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint handle);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint handle, out int pid);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern uint GetWindowLongW(nint handle, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetClassNameW(nint handle, [Out] char[] name, int length);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint handle, int key, out int value, int size);
    [DllImport("kernel32.dll")] private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(SafeProcessHandle process, out long created,
        out long ended, out long kernel, out long user);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags, [Out] char[] path, ref uint length);
}
