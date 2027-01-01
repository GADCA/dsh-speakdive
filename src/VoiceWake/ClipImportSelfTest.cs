using System.IO.Compression;
using System.Text;

namespace VoiceWake;

/// <summary>Only synthetic local data. No clipboard access, network, Office or installed OCR engine required.</summary>
internal static class ClipImportSelfTest
{
    internal static void Run(Action<bool, string> check)
    {
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        static bool Rejected(Action action)
        {
            try { action(); return false; }
            catch (InvalidOperationException ex) { return !ex.Message.Contains("private-", StringComparison.OrdinalIgnoreCase); }
        }

        const string link = "https://example.invalid/问答?key=A%2BB#part";
        var item = ClipImport.FromText(" " + link + "\n");
        check(item.Text == link && item.Source == "链接" && item.Origin == link, "网页链接保留原文、查询参数与片段");
        check(ClipImport.FromText("参考资料\n" + link).Source == "剪贴板", "包含链接的笔记保留正文");
        check(Rejected(() => ClipImport.FromText("file:///test", "链接")) &&
            Rejected(() => ClipImport.FromText("https://user:test@example.invalid/")), "拒绝非网页链接及含凭据的网址");
        check(Rejected(() => ClipImport.FromText("\t \r\n")) && Rejected(() => ClipImport.FromText("a\0b")),
            "空白及二进制内容不创建草稿");
        check(ClipImport.FromText(new string('文', 64000)).Text.Length == 64000 &&
            Rejected(() => ClipImport.FromText(new string('文', 64001))), "导入边界不静默截断");

        var temp = Directory.CreateTempSubdirectory("SpeakDive-import-");
        string FilePath(string name) => Path.Combine(temp.FullName, "private-" + name);
        Clip Read(string name, CancellationToken ct = default) => ClipImport.FromFileAsync(FilePath(name), ct).GetAwaiter().GetResult();
        void Package(string name, params (string Part, string Xml)[] entries)
        {
            using var zip = ZipFile.Open(FilePath(name), ZipArchiveMode.Create);
            foreach (var (part, xml) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(part).Open());
                writer.Write(xml);
            }
        }
        try
        {
            File.WriteAllText(FilePath("笔记.MD"), "# 计划\n归档记录", Encoding.UTF8);
            var md = Read("笔记.MD");
            check(md.Text == "# 计划\n归档记录" && md.Source == "文件" && md.Origin == "private-笔记.MD",
                "Markdown 保留正文，来源仅保留文件名");
            File.WriteAllText(FilePath("note.txt"), "中文文本", Encoding.Unicode);
            check(Read("note.txt").Text == "中文文本", "支持带 BOM 的 Unicode 文本");
            File.WriteAllBytes(FilePath("note.txt"), [0xd6, 0xd0, 0xce, 0xc4]);
            check(Read("note.txt").Text == "中文", "支持旧版中文编码");

            const string word = "word/document.xml";
            const string w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            const string a = "http://schemas.openxmlformats.org/drawingml/2006/main";
            Package("test.docx", (word, $"<w:document xmlns:w='{w}'><w:p><w:t>甲</w:t><w:t>乙</w:t>" +
                "<w:br/><w:t>丙</w:t><w:instrText>IGNORE</w:instrText></w:p></w:document>"), ("word/comments.xml", "<ignored/>"));
            check(Read("test.docx").Text == "甲乙" + Environment.NewLine + "丙", "Word 只读取正文并保留换行");
            Package("test.pptx", ("ppt/slides/slide10.xml", $"<a:p xmlns:a='{a}'><a:t>十</a:t></a:p>"),
                ("ppt/slides/slide2.xml", $"<a:p xmlns:a='{a}'><a:t>二</a:t></a:p>"),
                ("ppt/notesSlides/notesSlide2.xml", $"<a:p xmlns:a='{a}'><a:t>备注</a:t></a:p>"));
            var slides = Read("test.pptx");
            check(slides.Text.StartsWith('二') && slides.Text.EndsWith('十') && !slides.Text.Contains("备注"),
                "演示文稿按数字排序且忽略备注");
            Package("sorted.pptx",
                ("ppt/presentation.xml", "<p:presentation xmlns:p='http://schemas.openxmlformats.org/presentationml/2006/main' " +
                    "xmlns:r='http://schemas.openxmlformats.org/officeDocument/2006/relationships'>" +
                    "<p:sldIdLst><p:sldId r:id='b'/><p:sldId r:id='a'/></p:sldIdLst></p:presentation>"),
                ("ppt/_rels/presentation.xml.rels", "<Relationships><Relationship Id='a' Target='slides/slide1.xml'/>" +
                    "<Relationship Id='b' Target='slides/slide2.xml'/></Relationships>"),
                ("ppt/slides/slide1.xml", $"<a:p xmlns:a='{a}'><a:t>甲</a:t></a:p>"),
                ("ppt/slides/slide2.xml", $"<a:p xmlns:a='{a}'><a:t>乙</a:t></a:p>"));
            var reordered = Read("sorted.pptx");
            check(reordered.Text.StartsWith('乙') && reordered.Text.EndsWith('甲'), "已调整的幻灯片按实际演示顺序读取");
            Package("bad.docx", (word, $"<!DOCTYPE x [<!ENTITY x 'invalid'>]><w:t xmlns:w='{w}'>&x;</w:t>"));
            check(Rejected(() => Read("bad.docx")), "文档禁止 XML 实体扩展");
            check(Rejected(() => Read("missing.txt")) && Rejected(() => Read("note.exe")) &&
                Rejected(() => Read("note.txt:stream.txt")), "拒绝不可用文件、可执行文件与备用数据流，错误不泄露路径");
            File.WriteAllText(FilePath("fake.png"), "MZ");
            check(Rejected(() => Read("fake.png")), "图片格式不符时拒绝启动识别");
            bool stopped = false;
            try { Read("note.txt", canceled.Token); }
            catch (OperationCanceledException) { stopped = true; }
            check(stopped, "取消导入不产生草稿");
        }
        finally { temp.Delete(true); }
    }
}
