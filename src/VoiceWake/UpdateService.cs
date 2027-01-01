using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VoiceWake;

internal sealed record UpdateFile(string Path, string Sha256, long Size, string Asset, long AssetSize, string AssetSha256);
internal sealed record UpdateEntry(UpdateFile File, string? OldSha256)
{
    internal bool Changed => !string.Equals(File.Sha256, OldSha256, StringComparison.OrdinalIgnoreCase);
    internal bool Stage => Changed || File.Path.StartsWith("dist/VoiceWake/", StringComparison.Ordinal);
}

internal sealed class UpdatePlan
{
    public string Version { get; }
    public long DownloadBytes { get; }
    public int ChangedFiles { get; }
    public bool BridgeChanged { get; }
    internal string Root { get; }
    internal IReadOnlyList<UpdateEntry> Entries { get; }

    internal UpdatePlan(string root, string version, List<UpdateEntry> entries)
    {
        Root = root;
        Version = version;
        Entries = entries.AsReadOnly();
        var changed = entries.Where(e => e.Changed).ToArray();
        ChangedFiles = changed.Length;
        BridgeChanged = changed.Any(e => e.File.Path.StartsWith("dsh-voice-bridge/", StringComparison.Ordinal));
        DownloadBytes = changed.DistinctBy(e => e.File.Asset).Sum(e => e.File.AssetSize);
    }
}

/// <summary>
/// Download a release inventory, then stage a complete client next to the live
/// one. No running files are modified here. HTTPS authenticates the repository;
/// the hashes verify consistency with its release, not a separate publisher key.
/// </summary>
internal sealed class UpdateService(string root)
{
    private const string Releases = "https://github.com/GADCA/dsh-speakdive/releases/";
    private const string ManifestUrl = Releases + "latest/download/speakdive-update.json";
    private const string Client = "dist/VoiceWake/";
    private const int ManifestLimit = 2 * 1024 * 1024;
    private const long MaxFile = 384L * 1024 * 1024;
    private const long MaxVariant = 1024L * 1024 * 1024;
    private const string Number = "(?:0|[1-9][0-9]{0,8})";
    private static readonly Regex Stable = new(@"\A" + Number + @"\." + Number + @"\." + Number + @"\z");
    private static readonly Regex Digest = new(@"\A[0-9a-fA-F]{64}\z");
    private static readonly Regex AssetName = new(@"\A[A-Za-z0-9][A-Za-z0-9_-]{0,119}\.zip\z");
    private static readonly Regex Component = new(@"\A[A-Za-z0-9_][A-Za-z0-9_.-]{0,149}\z");
    private static readonly Regex Library = new(@"\A(?:[A-Za-z]{2,3}(?:-[a-zA-Z0-9]+)*/)?[a-zA-Z0-9_.-]+\.[dD][lL][lL]\z");
    private static readonly Regex Device = new(@"\A(?:CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(?:\.|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly HttpClient Production = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(15),
        PooledConnectionLifetime = TimeSpan.FromMinutes(10)
    }) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly HttpClient _http = Production;
    private readonly string _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

    public string CurrentVersion { get; } = typeof(UpdateService).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    // Test seam: the offline fixture supplies a synthetic HTTP handler and assembly version.
    internal UpdateService(string root, HttpClient http, string version) : this(root)
    {
        _http = http;
        CurrentVersion = version;
    }

    internal static bool IsNewerVersion(string candidate, string current)
    {
        var local = current.Split('-', 2);
        if (!Stable.IsMatch(candidate) || !Stable.IsMatch(local[0]) ||
            (local.Length == 2 && !Regex.IsMatch(local[1], @"\A[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*\z")))
            throw new InvalidDataException("更新版本号格式无效。");
        int order = Version.Parse(candidate).CompareTo(Version.Parse(local[0]));
        return order > 0 || (order == 0 && local.Length == 2);
    }

    private static bool RelativePath(string path) => !string.IsNullOrEmpty(path) && path.Length <= 240
        && path.Split('/').All(s => Component.IsMatch(s) && !s.EndsWith('.') && !Device.IsMatch(s));

    internal static bool IsAllowedPath(string path)
    {
        if (!RelativePath(path)) return false;
        if (path is "dsh-voice-bridge/index.js" or "dsh-voice-bridge/package.json"
            or "dsh-voice-bridge/icon.svg" or "scripts/edge_tts_helper.py") return true;
        if (path.StartsWith("dsh-voice-bridge/locale/", StringComparison.Ordinal))
            return path.Count(c => c == '/') == 2 && path.EndsWith(".json", StringComparison.Ordinal);
        if (!path.StartsWith(Client, StringComparison.Ordinal)) return false;
        var file = path[Client.Length..];
        return file is "VoiceWake.exe" or "createdump.exe" or "voicewake.protocol.json"
            || Library.IsMatch(file)
            || (!file.Contains('/') && (file.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase)
                || file.EndsWith(".runtimeconfig.json", StringComparison.OrdinalIgnoreCase)));
    }

    // Validate ancestors too. File.Exists follows a link and can hide dangling
    // reparse points, so inspect attributes before opening or creating anything.
    internal static string SafePath(string baseDir, string relative)
    {
        if (!RelativePath(relative)) throw new InvalidDataException("更新路径格式不安全。");
        string rootDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseDir));
        if (rootDir.StartsWith(@"\\", StringComparison.Ordinal))
            throw new InvalidDataException("仅支持本机磁盘上的更新目录。");
        string full = Path.GetFullPath(relative, rootDir);
        if (!string.Equals(Path.GetRelativePath(rootDir, full).Replace('\\', '/'), relative, StringComparison.Ordinal))
            throw new InvalidDataException("更新路径超出目标目录。");
        // Check from the volume down, before even reading attributes below a link.
        var parents = new Stack<string>();
        for (string? path = full; path != null; path = Path.GetDirectoryName(path)) parents.Push(path);
        foreach (var path in parents)
        {
            try
            {
                var attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("更新目录包含链接或重解析点。");
                if (path != full && (attrs & FileAttributes.Directory) == 0)
                    throw new InvalidDataException("更新路径与文件冲突。");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        return full;
    }

    private sealed record Manifest(string Version, UpdateFile[] Fd, UpdateFile[] Sc);

    private static void ObjectFields(JsonElement node, params string[] fields)
    {
        if (node.ValueKind != JsonValueKind.Object) throw new InvalidDataException("更新清单需要 JSON 对象。");
        var expected = new HashSet<string>(fields, StringComparer.Ordinal);
        foreach (var property in node.EnumerateObject())
            if (!expected.Remove(property.Name)) throw new InvalidDataException("更新清单包含未知或重复字段。");
        if (expected.Count != 0) throw new InvalidDataException("更新清单缺少必要字段。");
    }

    private static UpdateFile[] ReadVariant(JsonElement list, bool selfContained)
    {
        if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() is < 1 or > 2048)
            throw new InvalidDataException("更新清单的文件数量异常。");
        var files = new List<UpdateFile>();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var item in list.EnumerateArray())
        {
            ObjectFields(item, "path", "sha256", "size", "asset", "assetSize", "assetSha256");
            string Str(string name) => item.GetProperty(name).GetString() ?? "";
            var file = new UpdateFile(Str("path"), Str("sha256").ToLowerInvariant(), item.GetProperty("size").GetInt64(),
                Str("asset"), item.GetProperty("assetSize").GetInt64(), Str("assetSha256").ToLowerInvariant());
            if (!IsAllowedPath(file.Path) || !paths.Add(file.Path) || !Digest.IsMatch(file.Sha256)
                || !Digest.IsMatch(file.AssetSha256) || !AssetName.IsMatch(file.Asset)
                || file.Size is <= 0 or > MaxFile || file.AssetSize is <= 0 or > MaxFile || (total += file.Size) > MaxVariant)
                throw new InvalidDataException("更新清单包含不合法或重复的文件。");
            files.Add(file);
        }
        string[] required = ["VoiceWake.exe", "VoiceWake.dll", "VoiceWake.deps.json",
            "VoiceWake.runtimeconfig.json", "voicewake.protocol.json"];
        if (required.Any(name => !files.Any(f => f.Path == Client + name))
            || selfContained != paths.Contains(Client + "coreclr.dll"))
            throw new InvalidDataException("更新清单缺少客户端组件或与运行时类型不符。");
        if (files.DistinctBy(f => f.Asset).Sum(f => f.AssetSize) > MaxVariant)
            throw new InvalidDataException("更新资源过大。");
        foreach (var group in files.GroupBy(f => f.Asset, StringComparer.OrdinalIgnoreCase))
        {
            var asset = group.First();
            if (group.Any(f => f.Asset != asset.Asset || f.AssetSha256 != asset.AssetSha256 || f.AssetSize != asset.AssetSize))
                throw new InvalidDataException("同一更新包的大小或校验值不一致。");
        }
        return files.ToArray();
    }

    private static Manifest Parse(byte[] utf8)
    {
        if (utf8.Length > ManifestLimit) throw new InvalidDataException("更新清单过大。");
        try
        {
            using var doc = JsonDocument.Parse(utf8, new JsonDocumentOptions { MaxDepth = 8 });
            var json = doc.RootElement;
            ObjectFields(json, "schema", "version", "protocol", "variants");
            var version = json.GetProperty("version").GetString() ?? "";
            if (!Stable.IsMatch(version) || json.GetProperty("schema").GetInt32() != 1 || json.GetProperty("protocol").GetInt32() != 2)
                throw new InvalidDataException("更新清单版本或语音协议不兼容。");
            var variants = json.GetProperty("variants");
            ObjectFields(variants, "fd", "sc");
            var fd = ReadVariant(variants.GetProperty("fd"), false);
            var sc = ReadVariant(variants.GetProperty("sc"), true);
            var other = sc.ToLookup(f => f.Asset, StringComparer.OrdinalIgnoreCase);
            foreach (var package in fd.GroupBy(f => f.Asset))
                if (other.Contains(package.Key) && !package.OrderBy(f => f.Path, StringComparer.Ordinal)
                    .SequenceEqual(other[package.Key].OrderBy(f => f.Path, StringComparer.Ordinal)))
                    throw new InvalidDataException("两种运行时引用的同名更新包不一致。");
            return new Manifest(version, fd, sc);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException)
        {
            throw new InvalidDataException("更新清单无法解析。", e);
        }
    }

    internal static string ValidateManifest(byte[] utf8) => Parse(utf8).Version;

    internal static async Task<string> CheckManifestAsync(CancellationToken ct)
        => (await GetManifestAsync(Production, ct).ConfigureAwait(false)).Version;

    private static async Task<Manifest> GetManifestAsync(HttpClient http, CancellationToken ct)
    {
        using var data = new MemoryStream();
        await FetchAsync(http, new Uri(ManifestUrl), data, ManifestLimit, null, ct).ConfigureAwait(false);
        return Parse(data.ToArray());
    }

    public async Task<UpdatePlan?> CheckAsync(CancellationToken ct)
    {
        var manifest = await GetManifestAsync(_http, ct).ConfigureAwait(false);
        if (!IsNewerVersion(manifest.Version, CurrentVersion)) return null;
        var selected = File.Exists(SafePath(_root, Client + "coreclr.dll")) ? manifest.Sc : manifest.Fd;
        var entries = new List<UpdateEntry>();
        foreach (var file in selected)
        {
            ct.ThrowIfCancellationRequested();
            string path = SafePath(_root, file.Path);
            entries.Add(new UpdateEntry(file, await LocalHashAsync(path, ct).ConfigureAwait(false)));
        }
        var plan = new UpdatePlan(_root, manifest.Version, entries);
        return plan.ChangedFiles == 0 ? null : plan;
    }

    private static async Task<string?> LocalHashAsync(string path, CancellationToken ct)
    {
        if (Directory.Exists(path)) throw new InvalidDataException("文件位置已被同名目录占用。");
        if (!File.Exists(path)) return null;
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(file, ct).ConfigureAwait(false)).ToLowerInvariant();
    }

    // Only fixed repository URLs can start a request, and no credentials or cookies
    // are carried over to GitHub's signed release-asset redirects.
    private static bool AllowedRedirect(Uri uri)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort
            || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0) return false;
        return uri.IdnHost switch
        {
            "github.com" => uri.AbsolutePath.StartsWith("/GADCA/dsh-speakdive/releases/download/", StringComparison.OrdinalIgnoreCase),
            "release-assets.githubusercontent.com" or "objects.githubusercontent.com" or "github-releases.githubusercontent.com" => true,
            _ => false
        };
    }

    private static async Task FetchAsync(HttpClient http, Uri url, Stream target, long limit, string? hash,
        CancellationToken ct, Action<int>? received = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(hash == null ? TimeSpan.FromSeconds(30) : TimeSpan.FromMinutes(10));
        for (int redirects = 0; redirects <= 4; redirects++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("dsh-speakdive-updater/1");
            // The latest release URL changes its redirect target at each publication.
            if (hash == null) request.Headers.CacheControl = new() { NoCache = true };
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found
                or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                var location = response.Headers.Location ?? throw new InvalidDataException("下载重定向缺少地址。");
                url = new Uri(url, location);
                if (!AllowedRedirect(url)) throw new InvalidDataException("更新下载重定向到未获允许的地址。");
                continue;
            }
            if (response.StatusCode == HttpStatusCode.NotFound)
                throw new InvalidDataException(hash == null ? "GitHub 最新稳定版还没有增量更新清单。" : "GitHub 缺少此更新包。");
            if (response.StatusCode != HttpStatusCode.OK)
                throw new HttpRequestException($"无法下载更新，GitHub 返回 HTTP {(int)response.StatusCode}。");
            if (response.Content.Headers.ContentLength is long size && (size > limit || hash != null && size != limit))
                throw new InvalidDataException("更新资源长度不符。");
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            await CopyAsync(stream, target, limit, hash, timeout.Token, received).ConfigureAwait(false);
            return;
        }
        throw new InvalidDataException("下载重定向次数过多。");
    }

    private static async Task CopyAsync(Stream input, Stream output, long limit, string? expected,
        CancellationToken ct, Action<int>? received = null)
    {
        using var hash = expected == null ? null : IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[65536];
        long total = 0;
        int count;
        while ((count = await input.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false)) != 0)
        {
            if ((total += count) > limit) throw new InvalidDataException("更新数据超过清单声明的大小。");
            hash?.AppendData(buffer, 0, count);
            await output.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
            received?.Invoke(count);
        }
        if (hash != null && (total != limit || !Convert.ToHexString(hash.GetHashAndReset()).Equals(expected, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("更新文件大小或 SHA-256 校验失败。");
    }

    private static async Task StageFileAsync(string stage, UpdateFile file, Stream source, CancellationToken ct)
    {
        string path = SafePath(stage, file.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var output = new FileStream(SafePath(stage, file.Path), FileMode.CreateNew, FileAccess.Write, FileShare.None,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await CopyAsync(source, output, file.Size, file.Sha256, ct).ConfigureAwait(false);
    }

    private static async Task ExtractAsync(string stage, Stream zip, UpdateEntry[] members, CancellationToken ct)
    {
        zip.Position = 0;
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
        var expected = members.ToDictionary(e => e.File.Path, StringComparer.Ordinal);
        if (archive.Entries.Count != members.Length) throw new InvalidDataException("更新包条目数量与清单不符。");
        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            // Never derive an output path from a ZIP entry. Only materialise a
            // previously validated manifest path, once, as a new regular file.
            int unixType = (entry.ExternalAttributes >> 16) & 0xF000;
            if (!expected.Remove(entry.FullName, out var member) || entry.Length != member.File.Size
                || (entry.ExternalAttributes & (int)(FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0
                || unixType is not (0 or 0x8000))
                throw new InvalidDataException("更新包包含未授权、重复或异常的条目。");
            if (!member.Changed) continue;
            using var source = entry.Open();
            await StageFileAsync(stage, member.File, source, ct).ConfigureAwait(false);
        }
    }

    public async Task<string> StageAsync(UpdatePlan plan, IProgress<string> progress, CancellationToken ct,
        IProgress<long>? downloaded = null)
    {
        ct.ThrowIfCancellationRequested();
        if (!_root.Equals(plan.Root, StringComparison.OrdinalIgnoreCase) || !IsNewerVersion(plan.Version, CurrentVersion))
            throw new InvalidOperationException("更新计划与当前安装不符，请重新检查。");
        var stageName = "dist/update-" + Guid.NewGuid().ToString("N");
        string stage = SafePath(_root, stageName);
        if (Directory.Exists(stage) || File.Exists(stage)) throw new IOException("更新暂存目录已存在。");
        Directory.CreateDirectory(stage);
        try
        {
            progress.Report("正在核对并复用本地文件…");
            var files = plan.Entries.Where(e => e.Stage).ToArray();
            foreach (var entry in files)
            {
                ct.ThrowIfCancellationRequested();
                string local = SafePath(_root, entry.File.Path);
                if (entry.Changed)
                {
                    if (await LocalHashAsync(local, ct).ConfigureAwait(false) != entry.OldSha256)
                        throw new InvalidDataException("检查后本地文件发生变化，请重新检查更新。");
                    continue;
                }
                await using var source = new FileStream(local, FileMode.Open, FileAccess.Read, FileShare.Read,
                    65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
                await StageFileAsync(stage, entry.File, source, ct).ConfigureAwait(false);
            }

            var packages = plan.Entries.GroupBy(e => e.File.Asset)
                .Where(g => g.Any(e => e.Changed)).ToArray();
            // Count wire bytes once per package, excluding local copies and decompression.
            long bytes = 0, lastReport = 0;
            void Received(int count)
            {
                bytes += count;
                long now = Environment.TickCount64;
                if (bytes < plan.DownloadBytes && (bytes == count || now - lastReport >= 100))
                {
                    downloaded?.Report(bytes);
                    lastReport = now;
                }
            }
            int index = 0;
            foreach (var package in packages)
            {
                ct.ThrowIfCancellationRequested();
                progress.Report($"正在下载并核验更新包 {++index}/{packages.Length}");
                var file = package.First().File;
                var uri = new Uri(Releases + "download/v" + plan.Version + "/" + file.Asset);
                string zipPath = SafePath(stage, "part-" + Guid.NewGuid().ToString("N") + ".zip");
                await using var zip = new FileStream(zipPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
                    65536, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
                await FetchAsync(_http, uri, zip, file.AssetSize, file.AssetSha256, ct, Received).ConfigureAwait(false);
                await ExtractAsync(stage, zip, package.ToArray(), ct).ConfigureAwait(false);
            }

            ct.ThrowIfCancellationRequested();
            downloaded?.Report(bytes);
            var marker = SafePath(stage, Client + "voicewake.protocol.json");
            if (new FileInfo(marker).Length > 4096) throw new InvalidDataException("语音协议标记异常。");
            using var protocol = JsonDocument.Parse(await File.ReadAllBytesAsync(marker, ct).ConfigureAwait(false));
            if (!protocol.RootElement.TryGetProperty("protocol", out var value) || !value.TryGetInt32(out int number) || number != 2)
                throw new InvalidDataException("客户端语音协议不匹配。");
            var receipt = new
            {
                version = plan.Version,
                files = files.Select(e => new { path = e.File.Path, sha256 = e.File.Sha256, oldSha256 = e.OldSha256 })
            };
            await using (var output = new FileStream(SafePath(stage, "plan.json"), FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 4096, FileOptions.Asynchronous))
                await JsonSerializer.SerializeAsync(output, receipt, cancellationToken: ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            return stage;
        }
        catch
        {
            // Only remove our own freshly created, checked staging directory.
            try
            {
                if (SafePath(_root, stageName) == stage) Directory.Delete(stage, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { }
            throw;
        }
    }
}
