using System.Drawing.Imaging;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace VoiceWake;

/// <summary>Turn an explicitly selected item into an editable draft. No network, Office automation or persistence.</summary>
internal static class ClipImport
{
    internal const string Filter = "支持的文件|*.txt;*.md;*.docx;*.pptx;*.pdf;*.png;*.jpg;*.jpeg;*.bmp|" +
        "文档|*.txt;*.md;*.docx;*.pptx;*.pdf|图片|*.png;*.jpg;*.jpeg;*.bmp";
    private const int MaxText = 64000, MaxBytes = 24 * 1024 * 1024;
    private const string TooLong = "每条收藏最多 64000 个字符，请分段导入。";
    private const string BadDocument = "无法读取文档，请确认文件格式正确、未加密且没有损坏。";
    private const string LocalOnly = "请选择本机上的普通文件，暂不支持快捷方式或网络路径。";
    private const string BadImage = "无法读取图片，请重新复制或另存为 PNG 后重试。";

    private static string CheckedText(string text)
    {
        text = text.Trim();
        if (text.Length == 0) throw new InvalidOperationException("没有可收藏的文字。图片或扫描件请尝试导入清晰截图。");
        if (text.Length > MaxText) throw new InvalidOperationException(TooLong);
        if (text.Any(c => char.IsControl(c) && c is not ('\t' or '\r' or '\n')))
            throw new InvalidOperationException("内容含有无法识别的字符，请复制纯文本或另存为 UTF-8 后重试。");
        try { new UTF8Encoding(false, true).GetByteCount(text); }
        catch (EncoderFallbackException) { throw new InvalidOperationException("文字中存在不完整的字符，请重新复制。"); }
        return text;
    }

    internal static Clip FromText(string text, string source = "剪贴板")
    {
        text = CheckedText(text);
        if (!text.Any(char.IsWhiteSpace) && Uri.TryCreate(text, UriKind.Absolute, out var url) &&
            url.Scheme is "https" or "http" && url.Host.Length != 0 && !text.Contains('\\'))
        {
            if (url.UserInfo.Length > 0) throw new InvalidOperationException("请移除网址中的用户名和密码后再收藏。");
            // Keep the user's exact query, escaping and fragment in the body, even for a very long URL.
            return ClipLibrary.Draft(text, "链接", text.Length <= 2048 ? text : url.Host, url.Host);
        }
        if (source == "链接") throw new InvalidOperationException("请输入完整的 http 或 https 网页链接。");
        return ClipLibrary.Draft(text, source);
    }

    internal static async Task<Clip> FromImageAsync(Bitmap image, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            if (image.Width > 10000 || image.Height > 10000 || (long)image.Width * image.Height > 20000000)
                throw new InvalidOperationException("请将图片缩小至 2000 万像素以内，单边不超过 10000 像素。");
            // Take ownership of a copy before yielding. The caller may release its clipboard bitmap immediately.
            using var copy = (Bitmap)image.Clone();
            var bytes = await Task.Run(() =>
            {
                using var buffer = new MemoryStream();
                copy.Save(buffer, ImageFormat.Png);
                if (buffer.Length > MaxBytes) throw new InvalidOperationException("图片超过 24 MB，请裁剪后重试。");
                return buffer.ToArray();
            }, ct).ConfigureAwait(false);
            string text = await ClipOcr.ReadAsync(bytes, false, ct).ConfigureAwait(false);
            return ClipLibrary.Draft(CheckedText(text), "图片", "剪贴板");
        }
        catch (Exception ex) when (ex is ArgumentException or System.Runtime.InteropServices.ExternalException or IOException)
        { throw new InvalidOperationException(BadImage); }
    }

    internal static Task<Clip> FromFileAsync(string path, CancellationToken ct) => Task.Run(async () =>
    {
        try
        {
            path = Path.GetFullPath(path);
            string ext = Path.GetExtension(path).ToLowerInvariant();
            bool image = ext is ".png" or ".jpg" or ".jpeg" or ".bmp";
            if (!image && ext is not (".txt" or ".md" or ".docx" or ".pptx" or ".pdf"))
                throw new InvalidOperationException("支持 TXT、MD、DOCX、PPTX、PDF 和 PNG、JPG、BMP 图片。");
            if (path.StartsWith('\\') || path.AsSpan(2).Contains(':') ||
                new DriveInfo(path[..3]).DriveType == DriveType.Network ||
                (File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                throw new InvalidOperationException(LocalOnly);
            byte[] bytes;
            await using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, true))
            {
                if (input.Length == 0) throw new InvalidOperationException("文件是空的，请选择其他文件。");
                if (input.Length > MaxBytes) throw new InvalidOperationException("单个文件不能超过 24 MB，请拆分或压缩后重试。");
                if (ext is ".txt" or ".md" && input.Length > 512 * 1024) throw new InvalidOperationException(TooLong);
                bytes = new byte[input.Length];
                await input.ReadExactlyAsync(bytes, ct).ConfigureAwait(false);
            }
            ct.ThrowIfCancellationRequested();
            string text = ext switch
            {
                ".txt" or ".md" => DecodeText(bytes),
                ".docx" or ".pptx" => OfficeText(bytes, ext == ".pptx", ct),
                ".pdf" when !bytes.AsSpan().StartsWith("%PDF-"u8) => throw new InvalidOperationException(BadDocument),
                _ when image && !IsImage(bytes) => throw new InvalidOperationException(BadImage),
                _ => await ClipOcr.ReadAsync(bytes, !image, ct).ConfigureAwait(false)
            };
            ct.ThrowIfCancellationRequested();
            return ClipLibrary.Draft(CheckedText(text), image ? "图片" : "文件", Path.GetFileName(path),
                image ? "" : Path.GetFileNameWithoutExtension(path));
        }
        catch (Exception ex) when (ex is InvalidDataException or XmlException or NotSupportedException)
        { throw new InvalidOperationException(BadDocument); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { throw new InvalidOperationException("文件无法读取，请检查文件是否存在、被占用或缺少访问权限。"); }
    }, ct);

    private static bool IsImage(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith("BM"u8) || bytes is [0xff, 0xd8, 0xff, ..] or
        [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, ..];

    private static string DecodeText(ReadOnlySpan<byte> bytes)
    {
        try
        {
            if (bytes.StartsWith(Encoding.Unicode.Preamble)) return new UnicodeEncoding(false, false, true).GetString(bytes[2..]);
            if (bytes.StartsWith(Encoding.BigEndianUnicode.Preamble)) return new UnicodeEncoding(true, false, true).GetString(bytes[2..]);
            var utf8 = new UTF8Encoding(false, true);
            if (bytes.StartsWith(Encoding.UTF8.Preamble)) return utf8.GetString(bytes[3..]);
            try { return utf8.GetString(bytes); }
            catch (DecoderFallbackException)
            {
                // Older Chinese Windows editors use GBK. Do not change global code-page registration.
                var gb = CodePagesEncodingProvider.Instance.GetEncoding(54936, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
                if (gb == null) throw;
                return gb.GetString(bytes);
            }
        }
        catch (DecoderFallbackException) { throw new InvalidOperationException("无法识别文字编码，请另存为 UTF-8 后重试。"); }
    }

    private static int SlideNumber(ZipArchiveEntry entry)
    {
        const string prefix = "ppt/slides/slide";
        var name = entry.FullName;
        return name.StartsWith(prefix, StringComparison.Ordinal) && name.EndsWith(".xml", StringComparison.Ordinal) &&
            int.TryParse(name.AsSpan(prefix.Length, name.Length - prefix.Length - 4), out int n) ? n : 0;
    }

    private static ZipArchiveEntry[] SlideOrder(ZipArchive zip, Func<ZipArchiveEntry, XmlReader> open)
    {
        var slides = zip.Entries.Where(e => SlideNumber(e) > 0).ToArray();
        var presentation = zip.GetEntry("ppt/presentation.xml");
        var relationships = zip.GetEntry("ppt/_rels/presentation.xml.rels");
        if (presentation == null || relationships == null) return slides.OrderBy(SlideNumber).ToArray();

        // A reordered slide keeps its old filename. Resolve only references to existing, local slide parts.
        var parts = slides.ToDictionary(e => e.FullName, StringComparer.Ordinal);
        var references = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        using (var links = open(relationships))
            while (links.Read())
            {
                if (links.NodeType != XmlNodeType.Element || links.LocalName != "Relationship" ||
                    links.GetAttribute("TargetMode") == "External" || links.GetAttribute("Id") is not string id ||
                    links.GetAttribute("Target") is not string target) continue;
                var name = target.StartsWith('/') ? target[1..] : "ppt/" + target;
                if (parts.TryGetValue(name, out var part)) references.Add(id, part);
            }
        var ordered = new List<ZipArchiveEntry>();
        using var list = open(presentation);
        while (list.Read())
        {
            if (list.NodeType != XmlNodeType.Element || list.LocalName != "sldId" ||
                list.NamespaceURI is not ("http://schemas.openxmlformats.org/presentationml/2006/main" or
                    "http://purl.oclc.org/ooxml/presentationml/main")) continue;
            var id = list.GetAttribute("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships")
                ?? list.GetAttribute("id", "http://purl.oclc.org/ooxml/officeDocument/relationships");
            if (id == null || !references.Remove(id, out var part)) throw new InvalidDataException();
            ordered.Add(part);
        }
        return ordered.ToArray();
    }

    private static string OfficeText(byte[] bytes, bool slides, CancellationToken ct)
    {
        // Open only text-bearing XML parts. No extraction, embedded objects, macros or external relationships.
        using var zip = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read);
        const string tooLarge = "文档结构过大，请拆分或另存为纯文本后重试。";
        if (zip.Entries.Count > 2500) throw new InvalidOperationException(tooLarge);
        long remaining = 16 * 1024 * 1024;
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
            MaxCharactersInDocument = remaining, CloseInput = true };
        XmlReader Open(ZipArchiveEntry part)
        {
            ct.ThrowIfCancellationRequested();
            if (part.Length > remaining || part.Length < 0) throw new InvalidOperationException(tooLarge);
            remaining -= part.Length;
            using var stream = part.Open();
            var xml = new byte[part.Length];
            stream.ReadExactly(xml);
            if (stream.ReadByte() != -1) throw new InvalidDataException();
            return XmlReader.Create(new MemoryStream(xml, false), settings);
        }
        var parts = slides ? SlideOrder(zip, Open) : zip.Entries.Where(e => e.FullName == "word/document.xml").ToArray();
        if (parts.Length == 0 || (!slides && parts.Length != 1)) throw new InvalidDataException();
        var output = new StringBuilder();
        foreach (var part in parts)
        {
            using var reader = Open(part);
            bool reading = false;
            while (reader.Read())
            {
                ct.ThrowIfCancellationRequested();
                if (reading && reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace)
                    output.Append(reader.Value);
                else if (reader.NodeType is XmlNodeType.Element or XmlNodeType.EndElement)
                {
                    if (reader.NamespaceURI is not ("http://schemas.openxmlformats.org/wordprocessingml/2006/main" or
                        "http://purl.oclc.org/ooxml/wordprocessingml/main" or "http://schemas.openxmlformats.org/drawingml/2006/main"
                        or "http://purl.oclc.org/ooxml/drawingml/main")) continue;
                    bool opening = reader.NodeType == XmlNodeType.Element;
                    switch (reader.LocalName)
                    {
                        case "t": reading = opening && !reader.IsEmptyElement; break;
                        case "tab" when opening: output.Append('\t'); break;
                        case "p" when !opening:
                        case "br" or "cr" when opening: output.AppendLine(); break;
                    }
                }
                if (output.Length > MaxText + 2) throw new InvalidOperationException(TooLong);
            }
            if (slides) output.AppendLine();
        }
        return output.ToString();
    }
}
