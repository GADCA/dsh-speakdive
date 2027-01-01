using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VoiceWake;

/// <summary>Offline release fixtures. Never use the installed app, network or settings.</summary>
internal static class UpdateSelfTest
{
    private const string Client = "dist/VoiceWake/";
    private const string Bridge = "dsh-voice-bridge/index.js";
    private const string Script = "scripts/edge_tts_helper.py";
    private const string Runtime = Client + "coreclr.dll";
    private const string Version = "1.3.0";
    private const string Base = "https://github.com/GADCA/dsh-speakdive/releases/";
    private const string Latest = Base + "latest/download/speakdive-update.json";
    private const string Download = Base + "download/v" + Version + "/";
    private sealed class Transport : HttpMessageHandler
    {
        internal readonly Dictionary<string, byte[]> Responses = new();
        internal readonly List<string> Requests = new();
        internal readonly List<string> Uncached = new();
        internal string? Redirect;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            string url = request.RequestUri!.AbsoluteUri;
            Requests.Add(url);
            if (request.Headers.CacheControl?.NoCache == true) Uncached.Add(url);
            if (url == Latest && Redirect != null)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri(Redirect) } });
            if (!Responses.TryGetValue(url, out var body)) throw new InvalidOperationException("Unexpected URL " + url);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
        }
    }

    private sealed class ProgressSink : IProgress<string> { public void Report(string value) { } }
    private sealed class DownloadSink : List<long>, IProgress<long> { public void Report(long value) => Add(value); }
    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    private static byte[] Zip(IEnumerable<KeyValuePair<string, byte[]>> members)
    {
        using var data = new MemoryStream();
        using (var archive = new ZipArchive(data, ZipArchiveMode.Create, leaveOpen: true))
            foreach ((string name, byte[] content) in members)
            {
                using var file = archive.CreateEntry(name).Open();
                file.Write(content);
            }
        return data.ToArray();
    }

    internal static int Run()
    {
        var temp = Directory.CreateTempSubdirectory("VoiceWake-Update-");
        try
        {
            var count = Task.Run(() => TestAsync(temp.FullName)).GetAwaiter().GetResult();
            Console.WriteLine($"Updater: {count} checks passed.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { temp.Delete(true); }
    }

    private static async Task<int> TestAsync(string root)
    {
        int count = 0;
        void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException("Failed: " + name);
            count++;
        }
        async Task Reject(Func<Task> action, string name)
        {
            try { await action(); }
            catch (InvalidDataException) { count++; return; }
            throw new InvalidOperationException("Should reject: " + name);
        }

        var mock = new Transport();
        using var http = new HttpClient(mock);
        var service = new UpdateService(root, http, "1.3.0-preview.1");
        var progress = new ProgressSink();
        var values = new Dictionary<string, byte[]>
        {
            [Client + "VoiceWake.exe"] = "client"u8.ToArray(),
            [Client + "VoiceWake.dll"] = "code"u8.ToArray(),
            [Client + "VoiceWake.deps.json"] = "{}"u8.ToArray(),
            [Client + "VoiceWake.runtimeconfig.json"] = "{}"u8.ToArray(),
            [Client + "voicewake.protocol.json"] = "{\"protocol\":2}"u8.ToArray(),
            [Client + "zh-Hans/VoiceWake.resources.dll"] = "language"u8.ToArray(),
            [Bridge] = "new bridge"u8.ToArray(),
            [Script] = "python"u8.ToArray(),
            [Runtime] = "runtime"u8.ToArray(),
        };
        void Put(string name, byte[] data)
        {
            var file = Path.Combine(root, name);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, data);
        }
        void Inventory(string? malformedEntry = null, bool wrongFileHash = false)
        {
            var shared = new List<object>();
            var sc = new List<object>();
            foreach (var group in values.GroupBy(kv => kv.Key switch
            {
                Runtime => "part-sc.zip",
                Bridge => "part-bridge.zip",
                Script => "part-script.zip",
                _ => "part-client.zip"
            }))
            {
                var zip = Zip(group.Select(kv => malformedEntry != null && kv.Key == Bridge
                    ? KeyValuePair.Create(malformedEntry, kv.Value) : kv));
                mock.Responses[Download + group.Key] = zip;
                foreach (var (path, data) in group)
                {
                    var entry = new { path, sha256 = wrongFileHash && path == Bridge ? new string('0', 64) : Hash(data), size = data.Length,
                        asset = group.Key, assetSize = zip.Length, assetSha256 = Hash(zip) };
                    if (path != Runtime) shared.Add(entry);
                    sc.Add(entry);
                }
            }
            mock.Responses[Latest] = JsonSerializer.SerializeToUtf8Bytes(new
                { schema = 1, version = Version, protocol = 2, variants = new { fd = shared, sc } });
        }

        Inventory();
        var original = mock.Responses[Latest];
        Check(UpdateService.ValidateManifest(original) == Version, "inventory version");
        Check(UpdateService.IsNewerVersion("1.10.0", "1.9.9"), "numeric comparison");
        Check(UpdateService.IsNewerVersion(Version, service.CurrentVersion), "preview to stable");
        Check(await new UpdateService(root, http, Version).CheckAsync(default) == null, "equal release");
        Check(await new UpdateService(root, http, "2.0.0").CheckAsync(default) == null, "no downgrade");
        foreach (var path in new[] { "../data/memory.dll", Client + "../test.dll", Client + "link\\file.dll", Client + "NUL.dll",
            Client + "x.dll:alt", "C:/app.dll", "dsh-voice-bridge/cordis.patch.yml", "config/settings.json", "README.md" })
            Check(!UpdateService.IsAllowedPath(path), "protected: " + path);
        foreach (var invalid in new[] { "v1.3.0", "1.03.0", "1.3", "1.3.1-rc.1", "1.3.1+build" })
        {
            var json = JsonNode.Parse(original)!;
            json["version"] = invalid;
            mock.Responses[Latest] = JsonSerializer.SerializeToUtf8Bytes(json);
            await Reject(() => service.CheckAsync(default), "version " + invalid);
        }
        foreach (var (field, value) in new[] { ("asset", "https://other.invalid/test.zip"),
            ("path", Client + "../../data/a.dll"), ("sha256", "bad") })
        {
            var json = JsonNode.Parse(original)!;
            json["variants"]!["fd"]![0]![field] = value;
            mock.Responses[Latest] = JsonSerializer.SerializeToUtf8Bytes(json);
            await Reject(() => service.CheckAsync(default), "invalid " + field);
        }
        var repeated = JsonNode.Parse(original)!;
        var list = repeated["variants"]!["fd"]!.AsArray();
        list.Add(list[0]!.DeepClone());
        mock.Responses[Latest] = JsonSerializer.SerializeToUtf8Bytes(repeated);
        await Reject(() => service.CheckAsync(default), "duplicate file");

        mock.Redirect = "https://release-assets.githubusercontent.com.example.org/file";
        await Reject(() => service.CheckAsync(default), "redirect host");
        mock.Redirect = "https://release-assets.githubusercontent.com/fake/manifest";
        mock.Responses[mock.Redirect] = original;
        mock.Uncached.Clear();
        Check((await service.CheckAsync(default))!.ChangedFiles == values.Count - 1, "missing files and trusted CDN");
        Check(mock.Uncached.SequenceEqual([Latest, mock.Redirect]), "revalidate manifest across redirects");
        mock.Redirect = null;
        mock.Responses[Latest] = original;
        foreach (var (path, data) in values.Where(it => it.Key != Runtime)) Put(path, data);
        Check(await service.CheckAsync(default) == null, "identical files");
        Put(Client + "VoiceWake.exe", "previous"u8.ToArray());
        Put(Client + "VoiceWake.dll", "earlier"u8.ToArray());
        File.Delete(Path.Combine(root, Bridge));
        var plan = (await service.CheckAsync(default))!;
        Check(plan is { ChangedFiles: 3, BridgeChanged: true }, "changed file count");
        Check(plan.DownloadBytes == mock.Responses[Download + "part-client.zip"].Length
            + mock.Responses[Download + "part-bridge.zip"].Length, "shared ZIP counted once");
        mock.Requests.Clear();
        var bytes = new DownloadSink();
        var stage = await service.StageAsync(plan, progress, default, bytes);
        Check(bytes.SequenceEqual([mock.Responses[Download + "part-client.zip"].LongLength, plan.DownloadBytes]),
            "cumulative compressed bytes exclude reused files and extraction");
        Check(mock.Requests.Count == 2 && mock.Requests.Distinct().Count() == 2, "download only changed packages");
        Check(!File.Exists(Path.Combine(stage, Script)) && !File.Exists(Path.Combine(stage, Runtime)), "unchanged helper omitted and fd selected");
        Check(File.ReadAllText(Path.Combine(root, Client + "VoiceWake.exe")) == "previous", "live client untouched");
        Check(values.Where(v => v.Key != Runtime && v.Key != Script)
            .All(v => File.ReadAllBytes(Path.Combine(stage, v.Key)).SequenceEqual(v.Value)), "new and reused bytes");
        var receipt = JsonNode.Parse(File.ReadAllBytes(Path.Combine(stage, "plan.json")))!;
        var staged = receipt["files"]!.AsArray();
        Check(receipt["version"]!.ToString() == Version && staged.Count == values.Count - 2, "stage inventory");
        Check(staged.Single(x => x!["path"]!.ToString() == Bridge)!["oldSha256"] == null, "missing previous file");
        Check(staged.Single(x => x!["path"]!.ToString() == Client + "VoiceWake.exe")!["oldSha256"]!.ToString()
            == Hash("previous"u8.ToArray()), "previous digest");

        Put(Script, "unrelated local edit"u8.ToArray());
        Put(Client + "VoiceWake.deps.json", "tampered"u8.ToArray());
        await Reject(() => service.StageAsync(plan, progress, default), "local reuse changed since check");
        Put(Client + "VoiceWake.deps.json", values[Client + "VoiceWake.deps.json"]);
        mock.Responses[Download + "part-bridge.zip"][0] ^= 1;
        bytes.Clear();
        await Reject(() => service.StageAsync(plan, progress, default, bytes), "download hash");
        Check(bytes.All(n => n < plan.DownloadBytes), "no completed download on bad hash");
        Inventory(wrongFileHash: true);
        var badFile = (await service.CheckAsync(default))!;
        await Reject(() => service.StageAsync(badFile, progress, default), "wrong file hash in a valid ZIP");
        Inventory("../escape.js");
        var badZip = (await service.CheckAsync(default))!;
        await Reject(() => service.StageAsync(badZip, progress, default), "unsafe ZIP entry");
        Check(!File.Exists(Path.Combine(root, "dist", "escape.js")), "no escape");
        Check(Directory.GetDirectories(Path.Combine(root, "dist"), "update-*").Length == 1, "failed stages removed");
        Inventory();
        Put(Runtime, "old runtime"u8.ToArray());
        var scPlan = (await service.CheckAsync(default))!;
        Check(scPlan.ChangedFiles == 5, "sc variant and changed helper");
        var scStage = await service.StageAsync(scPlan, progress, default);
        Check(File.ReadAllBytes(Path.Combine(scStage, Runtime)).SequenceEqual(values[Runtime])
            && File.Exists(Path.Combine(scStage, Script)), "stage runtime and script");
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        try { await service.StageAsync(scPlan, progress, cancel.Token); throw new InvalidOperationException("ignored cancellation"); }
        catch (OperationCanceledException) { count++; }
        return count;
    }
}
