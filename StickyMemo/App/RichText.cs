using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace StickyMemo;

/// <summary>편집기 문서(FlowDocument)와 저장 모델(Para/Span) 사이의 변환, 서식 토글.</summary>
static class RichText
{
    public static List<Para> Read(FlowDocument doc)
    {
        var result = new List<Para>();
        ReadBlocks(doc.Blocks, 0, result);
        return result;
    }

    static void ReadBlocks(BlockCollection blocks, int level, List<Para> result)
    {
        foreach (var block in blocks)
        {
            if (block is Paragraph p)
            {
                var para = new Para { Level = level };
                ReadInlines(p.Inlines, false, false, para);
                result.Add(para);
            }
            else if (block is List list)
                foreach (var item in list.ListItems) ReadBlocks(item.Blocks, level + 1, result);
            else if (block is Section s) ReadBlocks(s.Blocks, level, result);
        }
    }

    static void ReadInlines(InlineCollection inlines, bool underline, bool strike, Para para)
    {
        foreach (var inline in inlines)
        {
            // TextDecorations는 상속되지 않으므로 바깥 요소의 값을 직접 누적한다.
            bool u = underline || Has(inline.TextDecorations, TextDecorationLocation.Underline);
            bool s = strike || Has(inline.TextDecorations, TextDecorationLocation.Strikethrough);
            if (inline is System.Windows.Documents.Span span) { ReadInlines(span.Inlines, u, s, para); continue; }
            if (inline is InlineUIContainer { Tag: SecureText box }) { para.Spans.Add(new Span { Secure = new() { Cipher = box.Cipher } }); continue; }
            var text = inline is Run run ? run.Text : inline is LineBreak ? "\n" : "";
            if (text == "") continue;
            bool b = inline.FontWeight.ToOpenTypeWeight() >= 600, i = inline.FontStyle != FontStyles.Normal;
            if (para.Spans.LastOrDefault() is { Secure: null } last && last.Bold == b && last.Italic == i && last.Underline == u && last.Strike == s)
                last.Text += text;
            else
                para.Spans.Add(new Span { Text = text, Bold = b, Italic = i, Underline = u, Strike = s });
        }
    }

    public static void Write(FlowDocument doc, List<Para> body)
    {
        doc.Blocks.Clear();
        var lists = new List<List>(); // 현재 열려 있는 중첩 목록
        foreach (var para in body)
        {
            var p = new Paragraph();
            foreach (var s in para.Spans)
            {
                if (s.Secure != null)
                {
                    if (s.Secure.Label != "") p.Inlines.Add(new Run(s.Secure.Label + " "));
                    p.Inlines.Add(SecureBox.Container(new() { Cipher = s.Secure.Cipher }));
                    continue;
                }
                var parts = s.Text.Split('\n');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (i > 0) p.Inlines.Add(new LineBreak());
                    if (parts[i] == "") continue;
                    var run = new Run(parts[i]);
                    if (s.Bold) run.FontWeight = FontWeights.Bold;
                    if (s.Italic) run.FontStyle = FontStyles.Italic;
                    var d = new TextDecorationCollection();
                    if (s.Underline) d.Add(TextDecorations.Underline);
                    if (s.Strike) d.Add(TextDecorations.Strikethrough);
                    if (d.Count > 0) run.TextDecorations = d;
                    p.Inlines.Add(run);
                }
            }
            if (para.Level <= 0) { lists.Clear(); doc.Blocks.Add(p); continue; }
            if (lists.Count > para.Level) lists.RemoveRange(para.Level, lists.Count - para.Level);
            while (lists.Count < para.Level)
            {
                var list = new List { MarkerStyle = TextMarkerStyle.Disc };
                if (lists.Count == 0) doc.Blocks.Add(list);
                else
                {
                    var parent = lists[^1];
                    if (parent.ListItems.LastListItem == null) parent.ListItems.Add(new ListItem());
                    parent.ListItems.LastListItem!.Blocks.Add(list);
                }
                lists.Add(list);
            }
            lists[^1].ListItems.Add(new ListItem(p));
        }
        if (doc.Blocks.Count == 0) doc.Blocks.Add(new Paragraph());
    }

    static bool Has(TextDecorationCollection? d, TextDecorationLocation location) =>
        d != null && d.Any(x => x.Location == location);

    // ---- 밑줄 / 취소선 ----
    // 두 장식이 서로를 지우지 않도록 글자 조각마다 따로 더하고 뺀다.

    public static bool HasDecoration(TextSelection sel, TextDecorationLocation location)
    {
        if (sel.IsEmpty) return Has(sel.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection, location);
        var parts = Segments(sel);
        return parts.Count > 0 && parts.All(r => Has(r.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection, location));
    }

    public static void ToggleDecoration(RichTextBox box, TextDecorationLocation location)
    {
        var sel = box.Selection;
        bool add = !HasDecoration(sel, location);
        box.BeginChange();
        try
        {
            if (sel.IsEmpty) Set(sel, location, add);
            else foreach (var part in Segments(sel)) Set(part, location, add);
        }
        finally { box.EndChange(); }
    }

    static void Set(TextRange range, TextDecorationLocation location, bool add)
    {
        var next = new TextDecorationCollection();
        if (range.GetPropertyValue(Inline.TextDecorationsProperty) is TextDecorationCollection old)
            foreach (var d in old.Where(d => d.Location != location)) next.Add(d);
        if (add) next.Add(location == TextDecorationLocation.Underline ? TextDecorations.Underline : TextDecorations.Strikethrough);
        range.ApplyPropertyValue(Inline.TextDecorationsProperty, next);
    }

    static List<TextRange> Segments(TextSelection sel)
    {
        var result = new List<TextRange>();
        var p = sel.Start;
        while (p != null && p.CompareTo(sel.End) < 0)
        {
            var next = p.GetNextContextPosition(LogicalDirection.Forward);
            if (next == null) break;
            if (p.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text)
                result.Add(new TextRange(p, next.CompareTo(sel.End) > 0 ? sel.End : next));
            p = next;
        }
        return result;
    }
}

record Link(string Target, List<TextPointer> Chars);

/// <summary>문서 내용은 건드리지 않고 링크 아래에 밑줄만 그려 준다.</summary>
sealed partial class LinkAdorner : Adorner
{
    readonly RichTextBox _box;
    public List<Link> Links { get; private set; } = new();

    public LinkAdorner(RichTextBox box) : base(box)
    {
        _box = box;
        IsHitTestVisible = false;
        IsClipEnabled = true;
    }

    public void Rescan()
    {
        Links = new();
        var text = new StringBuilder();
        var chars = new List<TextPointer>();
        for (var p = _box.Document.ContentStart; p != null; p = p.GetNextContextPosition(LogicalDirection.Forward))
        {
            var context = p.GetPointerContext(LogicalDirection.Forward);
            if (context == TextPointerContext.Text)
            {
                var run = p.GetTextInRun(LogicalDirection.Forward);
                for (int i = 0; i < run.Length; i++) chars.Add(p.GetPositionAtOffset(i)!);
                text.Append(run);
            }
            else if (context == TextPointerContext.ElementEnd && p.Parent is Paragraph or LineBreak)
            {
                text.Append('\n');
                chars.Add(p);
            }
        }
        foreach (var (start, length, target) in FindLinks(text.ToString()))
            Links.Add(new Link(target, chars.GetRange(start, length)));
        InvalidateVisual();
    }

    internal static IEnumerable<(int Start, int Length, string Target)> FindLinks(string text)
    {
        foreach (Match m in LinkPattern().Matches(text))
        {
            var v = m.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '}', '\'', '"');
            if (v == "") continue;
            var target = m.Groups["mail"].Success ? "mailto:" + v
                : m.Groups["tel"].Success ? "tel:" + v
                : v.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + v : v;
            yield return (m.Index, v.Length, target);
        }
    }

    [GeneratedRegex(@"(?<url>(https?://|www\.)[^\s<>""]+)|(?<mail>[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+)|(?<tel>(?<![\d-])0\d{1,2}-\d{3,4}-\d{4}(?![\d-]))", RegexOptions.IgnoreCase)]
    private static partial Regex LinkPattern();

    public Link? HitTest(Point point)
    {
        foreach (var link in Links)
            foreach (var r in Lines(link))
                if (r.Contains(point)) return link;
        return null;
    }

    static IEnumerable<Rect> Lines(Link link)
    {
        Rect line = Rect.Empty;
        foreach (var c in link.Chars)
        {
            var a = c.GetCharacterRect(LogicalDirection.Forward);
            var next = c.GetPositionAtOffset(1);
            var b = next?.GetCharacterRect(LogicalDirection.Backward) ?? a;
            if (a.IsEmpty || b.IsEmpty) continue;
            var r = Math.Abs(a.Top - b.Top) < 1 ? Rect.Union(a, b) : a;
            if (line.IsEmpty) line = r;
            else if (Math.Abs(line.Top - r.Top) < 1) line.Union(r);
            else { yield return line; line = r; }
        }
        if (!line.IsEmpty) yield return line;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Links.Count == 0 || _box.TryFindResource("NoteLink") is not Brush brush) return;
        var pen = new Pen(brush, 1.2);
        dc.PushClip(new RectangleGeometry(new Rect(_box.RenderSize)));
        foreach (var link in Links)
            foreach (var r in Lines(link)) dc.DrawLine(pen, new Point(r.Left, r.Bottom), new Point(r.Right, r.Bottom));
        dc.Pop();
    }
}
