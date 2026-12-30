using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace StickyMemo;

// ---- 내보낼 내용. 형식에 상관없이 같은 차례로 담는다 ----

abstract record Part;
/// <summary>본문 한 문단.</summary>
record TextPart(int Level, List<Span> Spans) : Part;
/// <summary>업무표, 일정표, 기념일, 완료한 업무. 일정표는 연도마다 하나씩이다.</summary>
record TablePart(string Title, string Sub, bool Numbered, List<Row> Rows) : Part
{
    public string Heading => $"{Title} {Sub}".Trim();
}
/// <summary>Head는 표의 첫 칸(번호나 날짜), Short는 글로만 적을 때의 짧은 날짜, Tail은 내용 뒤에 붙는 설명.</summary>
record Row(string Head, string Short, List<Span> Spans, string Tail)
{
    public List<Span> Content => Tail == "" ? Spans : Spans.Append(new Span { Text = " " + Tail }).ToList();
    public string Text => string.Concat(Content.Select(s => s.Text));
}
/// <summary>Width와 Height는 메모에서 보이는 크기(px).</summary>
record PicturePart(byte[] Bytes, string Ext, double Width, double Height, int PixelWidth, int PixelHeight, string Description) : Part;

record ExportOptions(bool Images = true, bool Done = false, bool Secure = false);

class ExportDoc
{
    public const string SecureMark = "[보안 상자]"; // 내보낸 파일은 암호화되지 않으므로, 사용자가 켰을 때만 내용을 넣는다.

    public string Title { get; private init; } = "";
    public List<Part> Parts { get; } = new();

    public static ExportDoc From(Note note, ExportOptions options)
    {
        var doc = new ExportDoc { Title = note.Title.Trim() };
        var order = note.Blocks();
        for (int i = 0; i <= order.Count; i++)
        {
            if (options.Images) doc.AddImages(note, BlockFlow.GapZones[i]);
            if (i == order.Count) break;
            switch (order[i])
            {
                case BlockFlow.Text: doc.AddBody(note.Body, options.Secure); break;
                case BlockFlow.Tasks:
                    doc.AddTable("업무표", "", true, (note.Tasks ?? new()).Where(HasText).Select((t, k) => new Row($"{k + 1}", $"{k + 1}.", t.GetSpans(), "")));
                    if (options.Done)
                        doc.AddTable("완료한 업무", "", false, note.Done.Where(HasText).Select(d => new Row(d.Done.ToString("yyyy년 M월 d일"), $"{d.Done.Year}/{d.Done.Month}/{d.Done.Day}", d.GetSpans(), "")));
                    break;
                case BlockFlow.Schedule:
                    foreach (var y in (note.Schedule ?? new()).OrderBy(y => y.Year))
                        doc.AddTable("일정표", $"{y.Year}년", false, y.Items.Where(s => HasText(s) || s.Month > 0).Select(s =>
                            new Row(s.DateText(y.Year), ShortDate(s, y.Year), s.GetSpans(), s.Days(y.Year) > 0 ? $"({s.Days(y.Year)}일간)" : "")));
                    break;
                case BlockFlow.Anniversaries:
                    doc.AddTable("기념일", "", false, (note.Anniversaries ?? new()).Where(a => HasText(a) || a.Month > 0).Select(a =>
                    {
                        bool dated = a.Month > 0 && a.Day > 0;
                        return new Row(dated ? $"{a.Month}월 {a.Day}일" : "", dated ? $"{a.Month}/{a.Day}" : "", a.GetSpans(), a.StartYear > 0 ? $"({a.StartYear}년부터)" : "");
                    }));
                    break;
            }
        }
        if (options.Images) doc.AddImages(note, 3); // 자유롭게 띄운 이미지는 글 뒤에 차례로 놓는다.
        return doc;
    }

    static bool HasText(RichLine line) => !string.IsNullOrWhiteSpace(line.Text);

    static string ShortDate(ScheduleItem s, int year)
    {
        if (s.Start(year) == null) return s.DateText(year);
        return $"{s.Month}/{s.Day}" + (s.End is { } e ? $" ~ {(e.Year != year ? $"{e.Year}/" : "")}{e.Month}/{e.Day}" : "");
    }

    void AddBody(List<Para> body, bool secure)
    {
        var lines = body.Select(p => new TextPart(p.Level, p.Spans.SelectMany(s => s.Secure == null ? [s] : Open(s.Secure, secure)).ToList())).ToList();
        static bool Blank(TextPart p) => p.Spans.All(s => string.IsNullOrWhiteSpace(s.Text));
        while (lines.Count > 0 && Blank(lines[^1])) lines.RemoveAt(lines.Count - 1);
        while (lines.Count > 0 && Blank(lines[0])) lines.RemoveAt(0);
        Parts.AddRange(lines);
    }

    /// <summary>비어 있거나 이 PC에서 열 수 없는 상자는 내용을 넣기로 했어도 표시만 남긴다.</summary>
    static List<Span> Open(SecureText box, bool show)
    {
        var spans = show ? SecureBox.Decrypt(box.Cipher) : null;
        if (spans == null || spans.All(s => string.IsNullOrWhiteSpace(s.Text))) spans = [new Span { Text = SecureMark }];
        return box.Label == "" ? spans : spans.Prepend(new Span { Text = box.Label + " " }).ToList();
    }

    void AddTable(string title, string sub, bool numbered, IEnumerable<Row> rows)
    {
        var list = rows.ToList();
        if (list.Count > 0) Parts.Add(new TablePart(title, sub, numbered, list));
    }

    void AddImages(Note note, int zone)
    {
        foreach (var image in note.Images.Where(i => i.Zone == zone).OrderBy(i => i.Y).ThenBy(i => i.X))
        {
            var path = Core.Store.ImagePath(image);
            if (!File.Exists(path)) continue;
            var (bytes, ext, w, h) = Encode(path);
            double width = image.Width > 0 ? image.Width : Math.Min(w, 320);
            Parts.Add(new PicturePart(bytes, ext, width, image.Height > 0 ? image.Height : width * h / w, w, h, image.Description));
        }
    }

    /// <summary>어느 프로그램에서나 열리는 png나 jpg로 맞춘다. 사진에 든 촬영 정보(위치 등)도 여기서 빠진다.</summary>
    static (byte[] Bytes, string Ext, int W, int H) Encode(string path)
    {
        var bitmap = Core.LoadBitmap(path);
        bool jpeg = Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg";
        BitmapEncoder encoder = jpeg ? new JpegBitmapEncoder { QualityLevel = 92 } : new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap, null, null, null));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return (stream.ToArray(), jpeg ? "jpg" : "png", bitmap.PixelWidth, bitmap.PixelHeight);
    }
}

record ExportFormat(string Name, string Ext, string Filter);

static partial class Exporter
{
    public static readonly ExportFormat[] Formats =
    {
        new("PDF", ".pdf", "PDF 문서"), new("Word", ".docx", "Word 문서"), new("한글", ".hwpx", "한글 문서"), new("PPT", ".pptx", "PowerPoint 프레젠테이션"),
        new("HTML", ".html", "웹 페이지"), new("MD", ".md", "Markdown"), new("TXT", ".txt", "텍스트"),
    };

    // 문서에 쓰는 색. 메모 색과 상관없이 같다.
    internal const string Deep = "042C53", Accent = "185FA5", Line = "B5D4F4", Tint = "E6F1FB", Font = "맑은 고딕";

    public static async Task WriteAsync(ExportDoc doc, string path)
    {
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".txt": File.WriteAllText(path, PlainText(doc), new UTF8Encoding(true)); break;
            case ".md": WriteMarkdown(doc, path); break;
            case ".html": File.WriteAllText(path, Html(doc), new UTF8Encoding(false)); break;
            case ".pdf": await WritePdfAsync(doc, path); break;
            case ".docx": Docx.Write(doc, path); break;
            case ".hwpx": Hwpx.Write(doc, path); break;
            case ".pptx": Pptx.Write(doc, path); break;
            default: throw new NotSupportedException(path);
        }
    }

    public static string FileName(Note note)
    {
        var name = note.Title.Trim();
        if (name == "") name = note.Body.Select(p => string.Concat(p.Spans.Select(s => s.Text)).Trim()).FirstOrDefault(t => t != "") ?? "메모";
        name = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? ' ' : c)).Trim().TrimEnd('.');
        if (name.Length > 40) name = name[..40].Trim();
        return name == "" ? "메모" : name;
    }

    // ---- 글 ----

    public static string PlainText(ExportDoc doc)
    {
        var sb = new StringBuilder();
        if (doc.Title != "") sb.Append(doc.Title).Append('\n');
        Part? before = null;
        foreach (var part in doc.Parts)
        {
            if (part is PicturePart) continue;
            if (part is TextPart p)
            {
                if (before is not TextPart && sb.Length > 0) sb.Append('\n');
                sb.Append(p.Level > 0 ? new string(' ', (p.Level - 1) * 2) + "• " : "").Append(Plain(p.Spans)).Append('\n');
            }
            else if (part is TablePart t)
            {
                if (!(before is TablePart last && last.Title == t.Title)) sb.Append(sb.Length > 0 ? "\n" : "").Append("■ ").Append(t.Title).Append('\n');
                if (t.Sub != "") sb.Append(t.Sub).Append('\n');
                foreach (var r in t.Rows) sb.Append($"{r.Short} {r.Text.Replace("\n", "\n   ")}".Trim()).Append('\n');
            }
            before = part;
        }
        return sb.ToString().TrimEnd('\n').Replace("\n", "\r\n") + "\r\n";
    }

    /// <summary>체크리스트에 붙여 넣기 좋게 업무를 한 줄에 하나씩 적는다.</summary>
    public static string TaskLines(Note note) =>
        string.Join("\r\n", (note.Tasks ?? new()).Select(t => t.Text.Replace("\n", " ").Trim()).Where(t => t != ""));

    static string Plain(List<Span> spans) => string.Concat(spans.Select(s => s.Text));

    // ---- Markdown ----

    static void WriteMarkdown(ExportDoc doc, string path)
    {
        var folder = Path.GetFileNameWithoutExtension(path) + "_이미지";
        var sb = new StringBuilder();
        if (doc.Title != "") sb.Append("# ").Append(Escape(doc.Title)).Append("\n\n");
        int count = 0;
        Part? before = null;
        foreach (var part in doc.Parts)
        {
            if (before != null && !(before is TextPart && part is TextPart)) sb.Append('\n');
            switch (part)
            {
                case TextPart p when p.Level > 0: sb.Append(' ', (p.Level - 1) * 2).Append("- ").Append(Inline(p.Spans, "  \n" + new string(' ', p.Level * 2))).Append('\n'); break;
                case TextPart p:
                    if (before is TextPart { Level: > 0 }) sb.Append('\n');
                    var line = LineStart().Replace(Inline(p.Spans, "  \n"), @"$1\$2");
                    sb.Append(line).Append(line == "" ? "\n" : "  \n");
                    break;
                case TablePart t:
                    sb.Append("## ").Append(t.Heading).Append("\n\n");
                    foreach (var r in t.Rows) sb.Append(t.Numbered ? r.Head + ". " : "- " + (r.Head == "" ? "" : r.Head.Replace("~", "\\~") + " ")).Append(Inline(r.Content, "  \n   ")).Append('\n');
                    break;
                case PicturePart i:
                    var name = $"{++count}.{i.Ext}";
                    var dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, folder);
                    Directory.CreateDirectory(dir);
                    File.WriteAllBytes(Path.Combine(dir, name), i.Bytes);
                    sb.Append($"![{Escape(i.Description == "" ? "이미지" : i.Description).Replace("]", "\\]")}](<{folder}/{name}>)\n");
                    break;
            }
            before = part;
        }
        File.WriteAllText(path, sb.ToString().TrimEnd() + "\n", new UTF8Encoding(false));
    }

    static string Escape(string text) => Special().Replace(text, @"\$0");

    static string Inline(List<Span> spans, string newline)
    {
        var sb = new StringBuilder();
        foreach (var s in spans)
        {
            var core = s.Text.Trim();
            if (core == "" || !(s.Bold || s.Italic || s.Strike)) { sb.Append(Escape(s.Text)); continue; }
            int at = s.Text.IndexOf(core, StringComparison.Ordinal);
            // 기호로 시작하거나 끝나면 **가 서식으로 읽히지 않을 수 있어 태그로 적는다.
            bool tags = !char.IsLetterOrDigit(core[0]) || !char.IsLetterOrDigit(core[^1]) || core.Contains('\n');
            string open = "", close = "";
            void Wrap(bool on, string mark, string tag) { if (on) { open += tags ? $"<{tag}>" : mark; close = (tags ? $"</{tag}>" : mark) + close; } }
            Wrap(s.Strike, "~~", "s"); Wrap(s.Bold, "**", "b"); Wrap(s.Italic, "*", "i");
            sb.Append(s.Text[..at]).Append(open).Append(Escape(core)).Append(close).Append(s.Text[(at + core.Length)..]);
        }
        return sb.ToString().Replace("\n", newline);
    }

    [GeneratedRegex(@"[\\`*_<>~|]")] private static partial Regex Special();
    [GeneratedRegex(@"^(\s*\d*)([#+\-.)=])(?=\s|\d*$|[-=])")] private static partial Regex LineStart();

    // ---- HTML ----

    public static string Html(ExportDoc doc)
    {
        static string E(string text) => WebUtility.HtmlEncode(text).Replace("\n", "<br>");
        static string Spans(List<Span> spans) => string.Concat(spans.Select(s =>
        {
            var t = E(s.Text);
            if (s.Bold) t = $"<b>{t}</b>";
            if (s.Italic) t = $"<i>{t}</i>";
            if (s.Underline) t = $"<u>{t}</u>";
            if (s.Strike) t = $"<s>{t}</s>";
            return t;
        }));
        var title = doc.Title == "" ? "메모" : doc.Title;
        var sb = new StringBuilder($$"""
            <!DOCTYPE html>
            <html lang="ko"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>{{E(title)}}</title>
            <style>
            @page { size: A4; margin: 20mm }
            body { font: 11pt/1.6 "Malgun Gothic", "Apple SD Gothic Neo", sans-serif; color: #{{Deep}}; background: #fff; max-width: 170mm; margin: 10mm auto; padding: 0 5mm; word-break: keep-all; overflow-wrap: anywhere; print-color-adjust: exact }
            @media print { body { margin: 0; padding: 0; max-width: none } }
            h1 { font-size: 20pt; line-height: 1.3; margin: 0 0 10pt } h2 { font-size: 13pt; color: #{{Accent}}; margin: 16pt 0 5pt; break-after: avoid }
            p { margin: 0; min-height: 1.6em; white-space: pre-wrap } .b { padding-left: 1.2em; text-indent: -.9em }
            table { width: 100%; border-collapse: collapse } td { border: 1px solid #{{Line}}; padding: 4pt 7pt; vertical-align: top; white-space: pre-wrap } td:first-child { width: 1%; min-width: 1.5em; white-space: nowrap; background: #{{Tint}} } tr { break-inside: avoid }
            img { display: block; max-width: 100%; max-height: 230mm; margin: 10pt 0; break-inside: avoid }
            </style></head><body>

            """);
        if (doc.Title != "") sb.Append($"<h1>{E(doc.Title)}</h1>\n");
        foreach (var part in doc.Parts)
            sb.Append(part switch
            {
                TextPart { Level: > 0 } p => $"<p class=\"b\" style=\"margin-left:{(p.Level - 1) * 1.4:0.#}em\">• {Spans(p.Spans)}</p>\n",
                TextPart p => $"<p>{Spans(p.Spans)}</p>\n",
                TablePart t => $"<h2>{E(t.Heading)}</h2>\n<table>{string.Concat(t.Rows.Select(r => $"<tr><td>{E(r.Head)}</td><td>{Spans(r.Content)}</td></tr>"))}</table>\n",
                PicturePart i => FormattableString.Invariant($"<img src=\"data:image/{(i.Ext == "jpg" ? "jpeg" : "png")};base64,{Convert.ToBase64String(i.Bytes)}\" style=\"width:{i.Width * 1.25:0}px;{(i.Width * 1.25 > 640 ? "" : FormattableString.Invariant($"height:{i.Height * 1.25:0}px;"))}\" alt=\"{WebUtility.HtmlEncode(i.Description)}\">\n"),
                _ => "",
            });
        return sb.Append("</body></html>\n").ToString();
    }

    // ---- PDF: Windows에 들어 있는 Edge로 위의 HTML을 인쇄한다 ----

    static string? EdgePath()
    {
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe");
            if (key?.GetValue(null) is string path && File.Exists(path)) return path;
        }
        return new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles }
            .Select(f => Path.Combine(Environment.GetFolderPath(f), @"Microsoft\Edge\Application\msedge.exe")).FirstOrDefault(File.Exists);
    }

    static async Task WritePdfAsync(ExportDoc doc, string path)
    {
        var edge = EdgePath() ?? throw new IOException("PDF를 만드는 데 필요한 Microsoft Edge를 찾지 못했습니다. HTML이나 Word로 저장해 주세요.");
        var temp = Path.Combine(Path.GetTempPath(), "StickyMemo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            string html = Path.Combine(temp, "note.html"), pdf = Path.Combine(temp, "note.pdf");
            File.WriteAllText(html, Html(doc), new UTF8Encoding(false));
            var start = new ProcessStartInfo(edge) { UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in new[] { "--headless", "--disable-gpu", "--no-first-run", "--disable-extensions", "--no-pdf-header-footer", "--user-data-dir=" + Path.Combine(temp, "edge"), "--print-to-pdf=" + pdf, new Uri(html).AbsoluteUri })
                start.ArgumentList.Add(a);
            using var process = Process.Start(start)!;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            try { await process.WaitForExitAsync(limit.Token); }
            catch (OperationCanceledException) { try { process.Kill(true); } catch (InvalidOperationException) { } }
            if (!File.Exists(pdf) || new FileInfo(pdf).Length == 0) throw new IOException("PDF를 만들지 못했습니다. HTML이나 Word로 저장해 주세요.");
            File.Copy(pdf, path, true);
        }
        finally
        {
            // 메모 내용이 든 임시 파일을 남기지 않는다. Edge가 폴더를 늦게 놓을 수 있어 몇 번 다시 해 본다.
            for (int i = 0; i < 10 && Directory.Exists(temp); i++)
            {
                try { Directory.Delete(temp, true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await Task.Delay(300); }
            }
        }
    }

    // ---- 복사 ----

    /// <summary>secret이면 Windows 클립보드 기록(Win+V)과 다른 기기 동기화에 남지 않게 한다.</summary>
    public static bool Copy(string text, bool secret = false)
    {
        var data = new DataObject(DataFormats.UnicodeText, text);
        if (secret)
            foreach (var name in new[] { "ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard" })
                data.SetData(name, new MemoryStream(new byte[4]));
        return ToClipboard(data);
    }

    public static bool CopyImage(NoteImage image)
    {
        var path = Core.Store.ImagePath(image);
        if (!File.Exists(path)) return false;
        var source = Core.LoadBitmap(path);
        // 투명한 부분이 검게 붙지 않도록 흰 바탕에 그린다.
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var all = new Rect(0, 0, source.PixelWidth, source.PixelHeight);
            dc.DrawRectangle(Brushes.White, null, all);
            dc.DrawImage(source, all);
        }
        var flat = new RenderTargetBitmap(source.PixelWidth, source.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        flat.Render(visual);
        var data = new DataObject();
        data.SetImage(flat);
        return ToClipboard(data);
    }

    static bool ToClipboard(DataObject data)
    {
        try { Clipboard.SetDataObject(data, true); return true; }
        catch (ExternalException) { Core.Alert("다른 프로그램이 클립보드를 쓰고 있어 복사하지 못했습니다. 잠시 뒤 다시 해 주세요."); return false; }
    }

    // ---- 글자 크기 재기 ----

    /// <summary>글이 차지하는 너비와 줄 수. 단위는 size와 같다.</summary>
    internal static (double Width, int Lines) Measure(List<Span> spans, double size, double maxWidth = 0)
    {
        var text = Plain(spans);
        if (text == "") return (0, 1);
        FormattedText Make(string t) => new(t, System.Globalization.CultureInfo.GetCultureInfo("ko-KR"), FlowDirection.LeftToRight, new Typeface("Malgun Gothic"), size, Brushes.Black, 1);
        var f = Make(text);
        for (int i = 0, at = 0; i < spans.Count; at += spans[i++].Text.Length)
            if (spans[i].Bold && spans[i].Text != "") f.SetFontWeight(FontWeights.Bold, at, spans[i].Text.Length);
        if (maxWidth > 0) f.MaxTextWidth = Math.Max(maxWidth, size);
        return (f.WidthIncludingTrailingWhitespace, Math.Max(1, (int)Math.Round(f.Height / Make("가").Height)));
    }

    /// <summary>표의 첫 칸 너비. 번호나 날짜가 한 줄에 들어가되 표의 45%는 넘지 않는다.</summary>
    internal static double HeadWidth(TablePart t, double size, double tableWidth, double padding) =>
        Math.Min(t.Rows.Max(r => Measure([new Span { Text = r.Head }], size).Width) * 1.08 + padding, tableWidth * 0.45);
}
