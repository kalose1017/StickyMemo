using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace StickyMemo;

/// <summary>작업과 일정에 쓰는 한 문단짜리 서식 입력 칸. 길면 줄이 바뀌며 높이가 늘어난다.</summary>
public class RichField : RichTextBox
{
    public static readonly DependencyProperty IsEmptyProperty =
        DependencyProperty.Register(nameof(IsEmpty), typeof(bool), typeof(RichField), new PropertyMetadata(true));

    public bool IsEmpty { get => (bool)GetValue(IsEmptyProperty); private set => SetValue(IsEmptyProperty, value); }

    public RichField(List<Span> spans)
    {
        AcceptsReturn = false; // Enter는 다음 작업 추가에 쓴다.
        AcceptsTab = false;
        var tight = new Style(typeof(Paragraph));
        tight.Setters.Add(new Setter(Block.MarginProperty, new Thickness(0)));
        Resources[typeof(Paragraph)] = tight;
        SetSpans(spans);
        IsUndoEnabled = false; // 불러오기는 실행 취소 대상이 아니다.
        IsUndoEnabled = true;
        TextChanged += (_, _) => UpdateEmpty();
        DataObject.AddPastingHandler(this, (_, e) =>
        {
            // 외부 서식과 이미지는 받지 않고, 여러 줄은 한 줄로 잇는다.
            if (e.SourceDataObject.GetData(DataFormats.UnicodeText, true) is not string text) { e.CancelCommand(); return; }
            e.DataObject = new DataObject(DataFormats.UnicodeText, OneLine(text));
            e.FormatToApply = DataFormats.UnicodeText;
        });
    }

    static string OneLine(string text) => string.Join(" ", text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));

    void UpdateEmpty() => IsEmpty = Text == "";

    public List<Span> GetSpans() => RichText.Read(Document).SelectMany(p => p.Spans).ToList();

    void SetSpans(List<Span> spans)
    {
        RichText.Write(Document, new List<Para> { new() { Spans = spans } });
        UpdateEmpty();
    }

    /// <summary>서식을 뺀 글. 값을 넣으면 서식 없는 글로 바꾼다.</summary>
    public string Text
    {
        get => string.Concat(GetSpans().Select(s => s.Text));
        set
        {
            BeginChange();
            try { SetSpans(new List<Span> { new() { Text = OneLine(value) } }); }
            finally { EndChange(); }
        }
    }
}
