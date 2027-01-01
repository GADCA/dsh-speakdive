using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VoiceWake;

/// <summary>After the tray exits a private copy of this release performs the directory swap.
/// No elevated helper, network access, arbitrary target directories or shell commands.</summary>
internal static class UpdateInstaller
{
    private sealed record Entry(string path, string sha256, string? oldSha256);
    private sealed record Plan(string version, Entry[] files);
    private const string Client = "dist/VoiceWake";
    private static string Hash(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static bool ClientFile(string path) => path.StartsWith(Client + "/", StringComparison.Ordinal);
    private static string Safe(string root, string p) => UpdateService.SafePath(root, p);
    private static bool StageName(string name) => Regex.IsMatch(name, @"^update-[a-f0-9]{32}$");

    // Each randomly named stage has its own pair of session-local events.
    // The helper runs the current client code. Only the new tray can confirm startup.
    private static string EventName(string stage, string phase) => $@"Local\VoiceWake_{stage}_{phase}";

    private static bool Signal(string stage, string phase)
    {
        if (!EventWaitHandle.TryOpenExisting(EventName(stage, phase), out var signal)) return false;
        using (signal) return signal.Set();
    }

    internal static void ConfirmStartup(string stage)
    {
        // Older helpers have no event. Their original startup check still applies.
        if (StageName(stage)) Signal(stage, "tray");
    }

    private static bool AwaitReady(Process child, WaitHandle ready, int milliseconds)
    {
        var elapsed = Stopwatch.StartNew();
        while (!ready.WaitOne(50))
            if (child.HasExited || elapsed.ElapsedMilliseconds >= milliseconds) return false;
        return true;
    }

    internal static void Discard(string root, string stage)
    {
        try
        {
            var folder = new DirectoryInfo(stage);
            if (!StageName(folder.Name) || !Same(folder.FullName, Safe(root, "dist/" + folder.Name))) return;
            if (!File.Exists(Safe(stage, "plan.json"))) return;
            foreach (var _ in Files(stage)) { } // reject unexpected reparse points
            folder.Delete(true);
        }
        catch (Exception ex) { Log.Warn("update cleanup: " + ex.GetType().Name); }
    }

    private static Plan Verify(string root, string stage, string digest)
    {
        var source = new DirectoryInfo(stage);
        if (!StageName(source.Name) || !Same(source.FullName, Safe(root, "dist/" + source.Name)))
            throw new InvalidDataException("更新目录无效");
        var data = File.ReadAllBytes(Safe(stage, "plan.json"));
        if (!Same(Convert.ToHexString(SHA256.HashData(data)), digest)) throw new InvalidDataException("更新清单已改变");
        var plan = JsonSerializer.Deserialize<Plan>(data) ?? throw new InvalidDataException();
        if (!UpdateService.IsNewerVersion(plan.version, new UpdateService(root).CurrentVersion))
            throw new InvalidDataException("版本已失效，请重新检查更新。");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in plan.files)
        {
            if (!UpdateService.IsAllowedPath(file.path) || !seen.Add(file.path))
                throw new InvalidDataException("清单含未知或重复文件");
            string original = Safe(root, file.path);
            if (!Same(file.oldSha256, File.Exists(original) ? Hash(original) : null))
                throw new IOException("本地文件已改变，请重新检查更新。");
            if (!Same(Hash(Safe(stage, file.path)), file.sha256))
                throw new InvalidDataException("更新文件校验失败");
        }
        foreach (var name in new[] { "VoiceWake.exe", "VoiceWake.dll", "VoiceWake.runtimeconfig.json",
                                     "VoiceWake.deps.json", "voicewake.protocol.json" })
            if (!seen.Contains(Client + "/" + name)) throw new InvalidDataException("客户端文件不完整");
        foreach (string name in Files(Safe(stage, Client)))
        {
            if (!seen.Contains(Client + "/" + name)) throw new InvalidDataException("更新目录出现额外文件");
        }
        return plan;
    }

    // Never descend through a link while auditing a package or copying the local runner.
    private static IEnumerable<string> Files(string dir, string prefix = "")
    {
        foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos())
        {
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException("更新目录含链接");
            if (entry is DirectoryInfo sub)
            {
                foreach (var child in Files(sub.FullName, prefix + sub.Name + "/")) yield return child;
            }
            else yield return prefix + entry.Name;
        }
    }

    private static Process Start(string exe, string workingDirectory, params string[] args)
    {
        var psi = new ProcessStartInfo(exe) { WorkingDirectory = workingDirectory, UseShellExecute = false };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        return Process.Start(psi) ?? throw new IOException("启动进程失败");
    }

    internal static string Prepare(string stage)
    {
        var root = AppPaths.Root;
        var live = Safe(root, Client);
        if (!Same(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), live))
            throw new InvalidOperationException("请从安装目录 dist\\VoiceWake 启动助手后再更新。");
        string digest = Hash(Safe(stage, "plan.json"));
        Verify(root, stage, digest);
        // Detect a bad runtime or package while the current assistant is still intact.
        using var test = Start(Safe(stage, Client + "/VoiceWake.exe"), stage, "--selftest-client");
        if (!test.WaitForExit(30000) || test.ExitCode != 0)
            throw new IOException("新版启动自检失败，已保留当前版本。");
        var runner = Directory.CreateDirectory(Safe(stage, "runner")).FullName;
        foreach (var name in Files(live))
        {
            if (!UpdateService.IsAllowedPath(Client + "/" + name)) continue;
            var target = Safe(runner, name);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(Safe(live, name), target);
        }
        return digest;
    }

    internal static void Handoff(string stage, string digest, bool paused)
    {
        string name = new DirectoryInfo(stage).Name;
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, EventName(name, "runner"));
        using var helper = Start(Safe(stage, "runner/VoiceWake.exe"), stage, "--apply-update",
            Environment.ProcessId.ToString(), digest, paused ? "paused" : "running");
        if (!AwaitReady(helper, ready, 4000) || helper.HasExited)
            throw new InvalidOperationException("更新程序未能接管安装，当前版本仍在运行。请稍后重试。");
    }

    // Production and offline rollback tests use exactly the same transaction.
    private static void Swap(string root, string stage, Plan plan, Action start)
    {
        string live = Safe(root, Client);
        string source = Safe(stage, Client);
        string backup = Safe(root, "dist/VoiceWake-previous-" + new DirectoryInfo(stage).Name[7..]);
        Directory.CreateDirectory(backup);
        string prior = Path.Combine(backup, "VoiceWake");
        var replaced = new Stack<(string target, string? old)>();
        bool installed = false;
        Directory.Move(live, prior);
        try
        {
            Directory.Move(source, live);
            installed = true;
            // Keep the linked plugin folder and Cordis/user configuration intact.
            foreach (var file in plan.files.Where(f => !ClientFile(f.path)).OrderBy(f => f.path.EndsWith("/index.js")))
            {
                string dest = Safe(root, file.path);
                string staged = Safe(stage, file.path);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                if (file.oldSha256 == null)
                {
                    File.Move(staged, dest);
                    replaced.Push((dest, null));
                }
                else
                {
                    var original = Safe(backup, file.path);
                    Directory.CreateDirectory(Path.GetDirectoryName(original)!);
                    File.Replace(staged, dest, original);
                    replaced.Push((dest, original));
                }
            }
            start();
        }
        catch
        {
            // Always attempt to restore the client, even if the host locked a plugin file.
            try
            {
                while (replaced.TryPop(out var item))
                {
                    if (item.old == null) File.Delete(item.target);
                    else File.Move(item.old, item.target, true);
                }
            }
            finally
            {
                if (installed) Directory.Move(live, source);
                Directory.Move(prior, live);
            }
            throw;
        }
    }

    internal static int Apply(string[] args)
    {
        var runner = new DirectoryInfo(AppContext.BaseDirectory);
        var source = runner.Parent;
        var dist = source?.Parent;
        if (args.Length != 4 || !int.TryParse(args[1], out int parentId) || runner.Name != "runner"
            || source == null || !StageName(source.Name) || dist?.Name != "dist" || dist.Parent == null) return 2;
        string root = dist.Parent.FullName;
        string stage = source.FullName;
        string exe = Safe(root, Client + "/VoiceWake.exe");
        string pause = args[3] == "paused" ? "--paused" : "--resume";
        var log = Path.Combine(root, "logs", "updates.log");
        void Record(string result)
        {
            try { File.AppendAllText(log, $"{DateTimeOffset.Now:O} {result}\n"); } catch { }
        }
        string phase = "handoff";
        bool parentExited = false;
        try
        {
            using var gate = new Mutex(true, @"Local\VoiceWake_Install", out var first);
            if (!first) { Record("Another installation is running"); return 3; }
            using var old = Process.GetProcessById(parentId);
            if (!Signal(source.Name, "runner")) { Record("Handoff cancelled"); return 3; }
            if (!old.WaitForExit(30000)) { Record("Parent exit timed out"); return 3; }
            parentExited = true;
            phase = "verify";
            Plan plan = Verify(root, stage, args[2]);
            bool plugin = plan.files.Any(f => f.path.StartsWith("dsh-voice-bridge/", StringComparison.Ordinal));
            phase = "replace";
            bool confirmed = false;
            Swap(root, stage, plan, () =>
            {
                phase = "startup";
                using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, EventName(source.Name, "tray"));
                using var process = Start(exe, root, "--updated", pause, plugin ? "--bridge-changed" : "--client-only", source.Name);
                confirmed = AwaitReady(process, ready, 30000);
                if (process.WaitForExit(confirmed ? 3000 : 0))
                    throw new IOException("Client closed during startup");
            });
            // Never try to move a live client or terminate it after a slow startup.
            if (!confirmed) { Record("Tray startup unconfirmed for " + plan.version + ", backup retained"); return 4; }
            Record("Updated to " + plan.version);
            return 0;
        }
        catch (Exception ex)
        {
            Record($"Update failed during {phase}: {ex.GetType().Name} (0x{ex.HResult:X8})");
            if (!parentExited) return 3;
            try { using var process = Start(exe, root, "--update-failed", pause); } catch { }
            return 1;
        }
    }

    internal static int Test()
    {
        var temp = Directory.CreateTempSubdirectory("VoiceWake-Swap-");
        try
        {
            string root = temp.FullName;
            string stage = Directory.CreateDirectory(Path.Combine(root, "dist", "update-" + Guid.NewGuid().ToString("N"))).FullName;
            string nameOfStage = Path.GetFileName(stage);
            ConfirmStartup(nameOfStage); // Launch by a pre-handshake client must still work.
            using (var helper = new EventWaitHandle(false, EventResetMode.ManualReset, EventName(nameOfStage, "runner")))
            using (var tray = new EventWaitHandle(false, EventResetMode.ManualReset, EventName(nameOfStage, "tray")))
            {
                ConfirmStartup("update-" + Guid.NewGuid().ToString("N"));
                if (!Signal(nameOfStage, "runner") || !helper.WaitOne(0) || tray.WaitOne(0)) return 1;
                ConfirmStartup(nameOfStage);
                if (!tray.WaitOne(0)) return 1;
            }
            string[] files = { "dist/VoiceWake/VoiceWake.exe", "dist/VoiceWake/VoiceWake.dll", "dist/VoiceWake/VoiceWake.deps.json",
                "dist/VoiceWake/VoiceWake.runtimeconfig.json", "dist/VoiceWake/voicewake.protocol.json",
                "dsh-voice-bridge/index.js", "scripts/edge_tts_helper.py" };
            void Put(string folder, string name, string value)
            {
                var file = Path.Combine(folder, name);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, value);
            }
            Put(root, "data/settings.local.json", "keep");
            foreach (var name in files) { Put(root, name, "before"); Put(stage, name, "after"); }
            var plan = new Plan("99.0.0", files.Select(p => new Entry(p, Hash(Safe(stage, p)), Hash(Safe(root, p)))).ToArray());
            Put(stage, "plan.json", JsonSerializer.Serialize(plan));
            string digest = Hash(Safe(stage, "plan.json"));
            Verify(root, stage, digest);
            Put(stage, files[1], "tampered");
            try { Verify(root, stage, digest); return 1; } catch (InvalidDataException) { }
            Put(stage, files[1], "after");
            try { Swap(root, stage, plan, () => throw new InvalidOperationException("test")); return 1; }
            catch (InvalidOperationException) { }
            if (files.Any(p => File.ReadAllText(Safe(root, p)) != "before")) return 1;
            foreach (var name in files) Put(stage, name, "after");
            Swap(root, stage, plan, () => { });
            if (files.Any(p => File.ReadAllText(Safe(root, p)) != "after") ||
                File.ReadAllText(Path.Combine(root, "data/settings.local.json")) != "keep") return 1;
            Console.WriteLine("Installer: startup signals, verification, tamper rejection, rollback, replacement and user data preservation passed.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { temp.Delete(true); }
    }
}
