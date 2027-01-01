using System.Text.Json;

namespace VoiceWake;

// The heartbeat can attest to the directory. It can never redirect file writes.
internal static class MemoryLocation
{
    private static string LocalFlag => Path.Combine(AppPaths.DataDir, "voice-bridge", "memory-local-only.flag");
    private static string SuggestionsFlag => Path.Combine(AppPaths.DataDir, "voice-bridge", "memory-suggestions.off");

    internal static bool AllowSuggestions
    {
        get
        {
            try { File.GetAttributes(SuggestionsFlag); return false; }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return true; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }
        set
        {
            if (AllowSuggestions == value) return;
            if (value) File.Delete(SuggestionsFlag);
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SuggestionsFlag)!);
                using var flag = File.Open(SuggestionsFlag, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }
        }
    }

    internal static bool AllowReferences
    {
        get
        {
            try { File.GetAttributes(LocalFlag); return false; }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return true; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }
        set
        {
            if (AllowReferences == value) return;
            if (value) File.Delete(LocalFlag);
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LocalFlag)!);
                using var file = File.Open(LocalFlag, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }
        }
    }

    internal static string DirectoryFor(AppSettings settings)
    {
        string bridge = Path.GetFullPath(Path.Combine(AppPaths.DataDir, "voice-bridge"));
        string directory = string.IsNullOrWhiteSpace(settings.MemoryDir)
            ? Path.Combine(bridge, "memory") : settings.MemoryDir;
        if (!Path.IsPathFullyQualified(directory) || directory.StartsWith(@"\\") || directory.StartsWith("//"))
            throw new InvalidOperationException("请将 memoryDir 设为本机绝对路径。");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
    }

    internal static MemoryBook Open(AppSettings settings)
    {
        try
        {
            var directory = DirectoryFor(settings);
            string file = Path.Combine(AppPaths.DataDir, "voice-bridge", "heartbeat.json");
            if (File.Exists(file))
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (stream.Length > 16384) throw new JsonException();
                using var beat = JsonDocument.Parse(stream);
                var root = beat.RootElement;
                if (root.ValueKind != JsonValueKind.Object) throw new JsonException();
                if (root.TryGetProperty("memory", out var version) && version.ValueKind == JsonValueKind.Number &&
                    version.TryGetInt32(out int v) && v >= 1 &&
                    (!root.TryGetProperty("memoryDir", out var path) || path.ValueKind != JsonValueKind.String || !DialogueClient.MatchesDirectory(directory, path.GetString())))
                    throw new InvalidOperationException("记忆库目录与语音桥不一致。请核对两端的 memoryDir。");
            }
            return new MemoryBook(directory);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or JsonException)
        {
            throw new InvalidOperationException("暂时无法核对记忆库目录，请检查配置并重试。");
        }
    }
}
