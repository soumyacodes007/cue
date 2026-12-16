using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace Cue.Core.Import;

/// <summary>Reads a script from .txt, .md or .docx into plain text.</summary>
public static partial class ScriptImporter
{
    public static readonly string[] Extensions = [".txt", ".md", ".markdown", ".docx"];

    /// <summary>The file filter for open dialogs.</summary>
    public const string DialogFilter = "Scripts (*.txt;*.md;*.docx)|*.txt;*.md;*.markdown;*.docx|All files (*.*)|*.*";

    public static string Read(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".docx" => FromDocx(File.OpenRead(path)),
            ".md" or ".markdown" => FromMarkdown(File.ReadAllText(path)),
            _ => Clean(File.ReadAllText(path)),
        };
    }

    /// <summary>Paragraph text of a Word document; each paragraph on its own line.</summary>
    public static string FromDocx(Stream stream)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var entry = zip.GetEntry("word/document.xml") ?? throw new InvalidDataException("This file is not a Word document.");
        using var xml = XmlReader.Create(entry.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });

        const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var sb = new StringBuilder();
        var paragraph = new StringBuilder();

        void EndParagraph()
        {
            sb.Append(paragraph.ToString().TrimEnd()).Append('\n');
            paragraph.Clear();
        }

        xml.Read();
        while (!xml.EOF)
        {
            if (xml.NamespaceURI == W && xml.NodeType == XmlNodeType.Element)
            {
                // Deleted text in tracked changes is w:delText, so only w:t is read.
                if (xml.LocalName == "t" && !xml.IsEmptyElement)
                {
                    paragraph.Append(xml.ReadElementContentAsString());
                    continue;   // the reader already stands on the next node
                }
                switch (xml.LocalName)
                {
                    case "tab": paragraph.Append(' '); break;
                    case "br" or "cr": paragraph.Append('\n'); break;
                    case "p" when xml.IsEmptyElement: EndParagraph(); break;
                }
            }
            else if (xml.NamespaceURI == W && xml.NodeType == XmlNodeType.EndElement && xml.LocalName == "p")
            {
                EndParagraph();
            }
            xml.Read();
        }
        return Clean(sb.ToString());
    }

    [GeneratedRegex(@"\A---\n.*?\n---\n", RegexOptions.Singleline)]
    private static partial Regex FrontMatter();
    [GeneratedRegex(@"```.*?```", RegexOptions.Singleline)]
    private static partial Regex CodeBlock();
    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex Comment();
    [GeneratedRegex(@"!\[[^\]]*\]\([^)]*\)")]
    private static partial Regex Image();
    [GeneratedRegex(@"\[([^\]]+)\]\([^)]*\)")]
    private static partial Regex Link();
    // [ \t] rather than \s throughout: \s would also eat the line breaks between paragraphs.
    [GeneratedRegex(@"^[ \t]{0,3}(#{1,6}[ \t]+|>[ \t]?|[-*+][ \t]+(\[[ xX]\][ \t]+)?|\d+[.)][ \t]+)", RegexOptions.Multiline)]
    private static partial Regex LineMarker();
    [GeneratedRegex(@"^[ \t]*([-*_][ \t]*){3,}$", RegexOptions.Multiline)]
    private static partial Regex Rule();
    [GeneratedRegex(@"(\*\*|__|~~|`)")]
    private static partial Regex Emphasis();
    [GeneratedRegex(@"(?<![\w*])[*_](?=\S)(.+?)(?<=\S)[*_](?![\w*])")]
    private static partial Regex Italic();
    [GeneratedRegex(@"</?[a-zA-Z][^>]*>")]
    private static partial Regex Html();

    /// <summary>Markdown as it would be read aloud: no markers, links as their text, no code blocks.</summary>
    public static string FromMarkdown(string markdown)
    {
        var text = markdown.Replace("\r\n", "\n", StringComparison.Ordinal);
        text = FrontMatter().Replace(text, "");
        text = CodeBlock().Replace(text, "");
        text = Comment().Replace(text, "");
        text = Image().Replace(text, "");
        text = Link().Replace(text, "$1");
        text = Rule().Replace(text, "");
        text = LineMarker().Replace(text, "");
        text = Emphasis().Replace(text, "");
        text = Italic().Replace(text, "$1");
        text = Html().Replace(text, "");
        return Clean(text);
    }

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex ManyBreaks();
    [GeneratedRegex(@"[ \t]+\n")]
    private static partial Regex TrailingSpace();

    /// <summary>Unix line breaks, no trailing spaces, at most one blank line in a row.</summary>
    public static string Clean(string text)
    {
        text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace(" ", " ", StringComparison.Ordinal);
        text = TrailingSpace().Replace(text, "\n");
        text = ManyBreaks().Replace(text, "\n\n");
        return text.Trim();
    }
}
