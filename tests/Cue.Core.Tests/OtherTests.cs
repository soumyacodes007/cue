using System.IO.Compression;
using System.Text;
using Cue.Core.Import;
using Cue.Core.Pacing;
using Cue.Core.Settings;

namespace Cue.Core.Tests;

public class PaceTests
{
    [Fact]
    public void Measures_words_per_minute()
    {
        var now = TimeSpan.Zero;
        var pace = new PaceMeter(() => now);
        pace.Record(0);
        Assert.Null(pace.WordsPerMinute);
        now = TimeSpan.FromSeconds(10);
        pace.Record(25);
        Assert.Equal(150, pace.WordsPerMinute!.Value, 3);
        Assert.Equal(TimeSpan.FromMinutes(1), pace.TimeLeft(150));
    }

    [Fact]
    public void Uses_default_pace_until_measured()
    {
        var pace = new PaceMeter(() => TimeSpan.Zero);
        Assert.Equal(TimeSpan.FromMinutes(1), pace.TimeLeft(140));
        Assert.Equal("2:05", PaceMeter.Format(TimeSpan.FromSeconds(125)));
        Assert.Equal("1:00:05", PaceMeter.Format(TimeSpan.FromSeconds(3605)));
    }
}

public class ImportTests
{
    [Fact]
    public void Markdown_reads_as_spoken_text()
    {
        var md = "---\ntitle: x\n---\n# Welcome\n\nThis is **bold** and *soft* with a [link](http://x.y).\n\n- first point\n- second\n\n```\ncode\n```\n<!-- note -->\n> quoted line";
        Assert.Equal("Welcome\n\nThis is bold and soft with a link.\n\nfirst point\nsecond\n\nquoted line", ScriptImporter.FromMarkdown(md));
    }

    [Fact]
    public void Docx_paragraphs_become_lines()
    {
        const string body =
            "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>" +
            "<w:p><w:r><w:t>Hello</w:t></w:r><w:r><w:t xml:space=\"preserve\"> there</w:t></w:r></w:p>" +
            "<w:p/>" +
            "<w:p><w:r><w:t>Second</w:t><w:tab/><w:t>part</w:t></w:r><w:del><w:r><w:delText>gone</w:delText></w:r></w:del></w:p>" +
            "</w:body></w:document>";
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var w = new StreamWriter(zip.CreateEntry("word/document.xml").Open(), Encoding.UTF8);
            w.Write(body);
        }
        ms.Position = 0;
        Assert.Equal("Hello there\n\nSecond part", ScriptImporter.FromDocx(ms));
    }
}

public class SettingsTests
{
    [Fact]
    public void Round_trips_and_repairs()
    {
        var dir = Directory.CreateTempSubdirectory();
        var store = new SettingsStore(Path.Combine(dir.FullName, "settings.json"));
        var s = store.Load();
        Assert.Equal("Ctrl+Alt+P", s.Hotkeys[HotkeyActions.StartPause]);
        s.Script = "hello";
        s.Mode = CueMode.Checklist;
        s.Lines = 99;
        s.Hotkeys.Remove(HotkeyActions.Restart);
        store.Save(s);

        var back = store.Load();
        Assert.Equal("hello", back.Script);
        Assert.Equal(CueMode.Checklist, back.Mode);
        Assert.Equal(6, back.Lines);
        Assert.Equal("Ctrl+Alt+R", back.Hotkeys[HotkeyActions.Restart]);

        File.WriteAllText(store.Path, "{ broken");
        Assert.Equal("", store.Load().Script);
        Assert.True(File.Exists(store.Path + ".broken"));
        dir.Delete(true);
    }
}
