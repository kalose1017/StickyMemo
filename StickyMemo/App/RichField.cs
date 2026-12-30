using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace StickyMemo;

/// <summary>업무, 일정, 기념일에 쓰는 서식 입력 칸. 길거나 Alt+Enter로 줄을 나누면 높이가 늘어난다.</summary>
public class RichField : RichTextBox
{
    public static readonly DependencyProperty IsEmptyProperty =
        DependencyProperty.Register(nameof(IsEmpty), typeof(bool), typeof(RichField), new PropertyMetadata(true));

    public bool IsEmpty { get => (bool)GetValue(IsEmptyProperty); private set => SetValue(IsEmptyProperty, value); }

    /// <summary>줄을 나누지 않는다. 보안 상자에 쓴다.</summary>
    internal bool SingleLine { get; init; }

    public RichField(List<Span> spans)
    {
        AcceptsReturn = false; // Enter는 다음 업무 추가에 쓴다.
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
            // 외부 서식과 이미지는 받지 않고 글만 넣는다. 나뉜 줄은 그대로 둔다.
            var text = e.SourceDataObject.GetData(DataFormats.UnicodeText, true) as string;
            if (text != null && e.IsDragDrop) // 끌어 놓을 때는 놓일 자리를 여기서 알 수 없어 한 줄로 잇는다.
            {
                e.DataObject = new DataObject(DataFormats.UnicodeText, Lines(text).Replace('\n', ' '));
                e.FormatToApply = DataFormats.UnicodeText;
                return;
            }
            e.CancelCommand();
            if (text != null) InsertText(text);
        });
    }

    static string Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Trim('\n');

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // Enter만 누르면 다음 업무가 추가되므로, 같은 칸에서 줄을 바꿀 때는 Alt나 Shift를 함께 누른다.
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (!SingleLine && key == Key.Enter && Keyboard.Modifiers is (ModifierKeys.Alt or ModifierKeys.Shift))
        {
            InsertText("\n");
            e.Handled = true;
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    /// <summary>선택한 글을 바꾸거나 커서 자리에 글을 넣는다. 줄바꿈도 그대로 넣는다.</summary>
    internal void InsertText(string text)
    {
        if (SingleLine) text = Lines(text).Replace('\n', ' ');
        var lines = (text == "\n" ? text : Lines(text)).Split('\n');
        BeginChange();
        try
        {
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) CaretPosition = CaretPosition.InsertLineBreak();
                else if (!Selection.IsEmpty) Selection.Text = "";
                if (lines[i] == "") continue;
                Selection.Text = lines[i];
                CaretPosition = Selection.End;
            }
        }
        finally { EndChange(); }
    }

    void UpdateEmpty() => IsEmpty = Text == "";

    public List<Span> GetSpans() => RichText.Read(Document).SelectMany(p => p.Spans).ToList();

    internal void SetSpans(List<Span> spans)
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
            try { SetSpans(new List<Span> { new() { Text = Lines(value) } }); }
            finally { EndChange(); }
        }
    }
}
