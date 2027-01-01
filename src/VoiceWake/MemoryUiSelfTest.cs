namespace VoiceWake;

/// <summary>Isolated notebook, no voice bridge and no user preferences.</summary>
internal static class MemoryUiSelfTest
{
    internal static void Run()
    {
        static void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("Memory UI: " + label);
        }
        var root = Directory.CreateTempSubdirectory("SpeakDive-Notebook-");
        try
        {
            int reads = 0;
            bool available = true;
            var book = new MemoryBook(root.FullName);
            using var page = new MemoryPage(() =>
            {
                reads++;
                if (!available) throw new InvalidOperationException("请重试。");
                return book;
            });
            var list = page.Controls.OfType<SettingsGroup>().Single().Controls.OfType<ListBox>().Single();
            var add = page.Controls.OfType<SettingsButton>().Single(c => c.Text == "添加记忆");
            Check(reads == 0 && !add.Enabled, "opening settings read a private notebook");
            page.RefreshBook();
            Check(reads == 1 && list.Items.Count == 0 && add.Enabled && !root.GetFiles().Any(),
                "viewing an empty notebook wrote a file");
            var snapshot = book.Save(book.Read(), null, "人物", "家人叫我小雨");
            snapshot = book.Save(snapshot, null, "偏好与习惯", "出门喜欢坐高铁");
            page.RefreshBook();
            Check(list.Items.Count == 2, "list refresh");
            page.SearchBox.Text = "高铁";
            Check(list.Items.Count == 1 && list.Items[0].ToString()!.Contains("高铁"), "Chinese search");
            page.SearchBox.Text = "极昼";
            Check(list.Items.Count == 0, "query without matches");
            page.SearchBox.Clear();
            Check(list.Items.Count == 2 && reads == 2, "clearing search caused extra reads");
            available = false;
            page.RefreshBook();
            Check(!add.Enabled && list.Items.Count == 0, "stale records after unavailable notebook");
            available = true;
            page.RefreshBook();
            Check(add.Enabled && list.Items.Count == 2, "retry");

            int saves = 0;
            using var editor = new MemoryEditor(null, "其他", MemoryBook.Sections, (_, _) =>
            {
                saves++;
                return "记忆库已有改动，请刷新后再试。";
            }) { ShowInTaskbar = false, Opacity = 0 };
            editor.Show();
            var input = editor.Controls.OfType<SettingsGroup>().Single().Controls.OfType<TextBox>().Single();
            var save = editor.Controls.OfType<SettingsButton>().Single(c => c.Text == "保存记忆");
            Check(!save.Enabled, "blank accepted");
            input.Text = new string('字', 241);
            Check(!save.Enabled && input.TextLength == 241, "length limit or silent truncation");
            input.Text = "第一行\r\n第二行";
            Check(!save.Enabled, "multiline accepted");
            input.Text = "周末喜欢徒步";
            save.PerformClick();
            Check(saves == 1 && editor.Visible && input.Text == "周末喜欢徒步" && editor.DialogResult == DialogResult.None,
                "failed commit discarded the draft");
            editor.Close();
            Console.WriteLine("Memory UI: lazy load, search, refresh, read failure, validation and conflict draft passed.");
        }
        finally { root.Delete(true); }
    }
}
