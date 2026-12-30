using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace StickyMemo;

/// <summary>
/// 글과 같은 줄에 넣는 작은 상자. 내용은 눈 단추로 가리거나 본다.
/// 값은 SecureText에 두고, 그 객체를 문서의 InlineUIContainer.Tag에 붙여 둔다. WPF는 지웠다가 실행 취소한
/// 화면 요소를 빈 Grid로만 되살리지만 Tag는 그대로 돌려주므로, Restore가 그 자리에 상자를 다시 만든다.
/// </summary>
public class SecureBox : FrameworkElement
{
    public const string Mask = "********"; // 길이를 짐작할 수 없게 늘 여덟 개

    /// <summary>내용을 고쳤다.</summary>
    public static readonly RoutedEvent EditedEvent =
        EventManager.RegisterRoutedEvent("Edited", RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(SecureBox));

    readonly SecureText _data;
    internal string Cipher { get => _data.Cipher; private set => _data.Cipher = value; } // 암호화된 내용

    readonly Border _frame;
    readonly RichField _content;
    readonly TextBlock _mask;
    readonly Button _eye;
    RichTextBox? _host;
    bool _open, _filling;

    /// <summary>내용이 보이는지. 저장하지 않으므로 메모를 다시 열면 가려져 있다.</summary>
    internal bool IsOpen => _open || Cipher == "";

    public SecureBox() : this(new()) { }

    internal SecureBox(SecureText data)
    {
        _data = data;
        _content = Field("숨길 내용", Menu(true));
        _mask = new TextBlock { FontWeight = FontWeights.Normal, FontStyle = FontStyles.Normal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 5, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        _mask.SetResourceReference(TextBlock.ForegroundProperty, "NoteFg");
        _eye = new Button { Style = (Style)Application.Current.FindResource("IconButton"), Width = 26, Height = 22, Cursor = Cursors.Arrow };
        _eye.Click += (_, _) => Toggle();

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foreach (var (e, column) in new (UIElement, int)[] { (_content, 0), (_mask, 0), (_eye, 1) })
        {
            Grid.SetColumn(e, column);
            grid.Children.Add(e);
        }
        _frame = new Border { Height = 28, Margin = new Thickness(2, 1, 2, 1), CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), Padding = new Thickness(2, 0, 1, 0), Child = grid };
        _frame.SetResourceReference(Border.BackgroundProperty, "NoteItem");
        _frame.SetResourceReference(Border.BorderBrushProperty, "NoteAccent");
        _frame.SetResourceReference(TextElement.ForegroundProperty, "NoteAccent");
        _frame.ContextMenu = Menu(false);
        AddVisualChild(_frame);

        _content.TextChanged += (_, _) => { if (!_filling) Edit(() => { _open = true; Cipher = Protect(_content.GetSpans()); FitWidth(); }); };
        _content.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Back && Cipher == "") Delete(); // 빈 상자는 한 번에 지운다.
            else if (e.Key == Key.Enter) Leave();
            else return;
            e.Handled = true;
        };

        // 상자에서 쓰지 않은 키가 바깥 편집기로 넘어가 본문을 고치지 않게 한다.
        KeyDown += (_, e) =>
        {
            bool command = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0;
            if (command || e.Key is Key.Enter or Key.Back or Key.Delete or Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown or Key.Escape or Key.Insert or Key.Space) e.Handled = true;
        };
        TextInput += (_, e) => e.Handled = true;
        // 안쪽 칸이 처리하지 않은 편집 명령(줄 나누기, 실행 취소 등)도 바깥 편집기로 넘기지 않는다.
        AddHandler(CommandManager.CanExecuteEvent, new CanExecuteRoutedEventHandler((_, e) => { e.CanExecute = false; e.ContinueRouting = true; e.Handled = true; }));
        AddHandler(CommandManager.ExecutedEvent, new ExecutedRoutedEventHandler((_, e) => e.Handled = true));
        // 안쪽 칸의 변경은 Edited로만 알린다. 눈을 뜰 때 내용을 채우는 것은 편집이 아니다.
        AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, e) => e.Handled = true));

        Loaded += (_, _) =>
        {
            for (DependencyObject? d = this; d != null && _host == null; d = VisualTreeHelper.GetParent(d)) _host = d as RichTextBox;
            if (_host != null) { _host.SizeChanged += HostResized; FitWidth(); }
        };
        Unloaded += (_, _) => { if (_host != null) _host.SizeChanged -= HostResized; _host = null; };
        Show();
    }

    // ---- 문서와의 연결 ----

    internal static InlineUIContainer Container(SecureText data) => new(new SecureBox(data)) { BaselineAlignment = BaselineAlignment.Center, Tag = data };

    /// <summary>실행 취소로 돌아온 빈 자리에 상자를 다시 만든다. 문서 자체는 바꾸지 않아 실행 취소 기록이 유지된다.</summary>
    internal static void Restore(FlowDocument document)
    {
        for (var p = document.ContentStart; p != null; p = p.GetNextContextPosition(LogicalDirection.Forward))
            if (p.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.EmbeddedElement && p.Parent is InlineUIContainer { Tag: SecureText data, Child: Grid { Children.Count: 0 } place })
                place.Children.Add(new SecureBox(data));
    }

    /// <summary>글자 크기가 바뀌었을 때 문서 안의 상자들을 맞춘다.</summary>
    internal static void Refit(FlowDocument document)
    {
        for (var p = document.ContentStart; p != null; p = p.GetNextContextPosition(LogicalDirection.Forward))
            if (p.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.EmbeddedElement && p.Parent is InlineUIContainer c)
                ((c.Child as SecureBox) ?? (c.Child as Grid)?.Children.OfType<SecureBox>().FirstOrDefault())?.FitWidth();
    }

    InlineUIContainer? Owner => Parent as InlineUIContainer ?? (Parent as Grid)?.Parent as InlineUIContainer;

    static RichField Field(string hint, ContextMenu menu)
    {
        var t = new RichField([])
        {
            Style = (Style)Application.Current.FindResource("NoteRichField"), Tag = hint, SingleLine = true, ContextMenu = menu,
            FontWeight = FontWeights.Normal, FontStyle = FontStyles.Normal, // 바깥 글의 서식을 물려받지 않는다.
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalAlignment = HorizontalAlignment.Left,
        };
        AutomationProperties.SetName(t, hint);
        return t;
    }

    ContextMenu Menu(bool editing)
    {
        var menu = new ContextMenu();
        if (editing)
        {
            menu.Items.Add(new MenuItem { Header = "잘라내기", Command = ApplicationCommands.Cut });
            menu.Items.Add(new MenuItem { Header = "복사", Command = ApplicationCommands.Copy });
            menu.Items.Add(new MenuItem { Header = "붙여넣기", Command = ApplicationCommands.Paste });
        }
        menu.Items.Add(NoteWindow.MenuItem("보안 상자 삭제", Delete));
        return menu;
    }

    void Edit(Action change)
    {
        change();
        RaiseEvent(new RoutedEventArgs(EditedEvent, this));
    }

    // ---- 보이기 / 가리기 ----

    internal void Toggle()
    {
        bool open = IsOpen;
        if (open && Cipher == "") { _content.Focus(); return; } // 가릴 내용이 없다.
        _open = !open;
        Show();
        if (_open && Decrypt(Cipher) == null) _open = false;
    }

    void Show()
    {
        if (_filling) return;
        _filling = true;
        var spans = IsOpen ? Decrypt(Cipher) : null;
        bool open = spans != null;
        _content.SetSpans(spans ?? []);
        _content.IsUndoEnabled = false; // 가린 뒤에는 실행 취소 기록에도 남기지 않는다.
        _content.IsUndoEnabled = true;
        _content.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        _mask.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        _mask.Text = _open && !open ? "이 PC에서는 열 수 없음" : Mask;
        _eye.Content = Eye(open);
        _eye.ToolTip = open ? "내용 가리기" : "내용 보기";
        AutomationProperties.SetName(_eye, (string)_eye.ToolTip);
        _filling = false;
        FitWidth();
    }

    static UIElement Eye(bool open)
    {
        var path = new Path
        {
            Width = 17, Height = 12, StrokeThickness = 1.3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Data = Geometry.Parse(open
                ? "M1,6 C4,0.8 13,0.8 16,6 C13,11.2 4,11.2 1,6 Z M10.7,6 A2.2,2.2 0 1 1 6.3,6 A2.2,2.2 0 1 1 10.7,6 Z"
                : "M1,3.5 C4,8.7 13,8.7 16,3.5 M3.4,6 L1.9,8.3 M6.6,7.3 L5.9,10 M10.4,7.3 L11.1,10 M13.6,6 L15.1,8.3"),
        };
        path.SetResourceReference(Shape.StrokeProperty, "NoteAccent");
        return path;
    }

    // ---- 암호화: 이 PC의 지금 Windows 계정에서만 풀 수 있다 ----

    static readonly byte[] Salt = Encoding.UTF8.GetBytes("StickyMemo.SecureBox");

    internal static string Protect(string text) =>
        text == "" ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(text), Salt, DataProtectionScope.CurrentUser));

    /// <summary>풀 수 없으면 null.</summary>
    internal static string? Unprotect(string cipher)
    {
        if (cipher == "") return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(cipher), Salt, DataProtectionScope.CurrentUser)); }
        catch (Exception ex) when (ex is CryptographicException or FormatException) { return null; }
    }

    // 서식이 있으면 표시 문자 뒤에 JSON으로, 없으면 글만 암호화한다.
    const char Rich = '\u0001';

    internal static string Protect(List<Span> spans) =>
        Protect(spans.Any(s => s.Bold || s.Italic || s.Underline || s.Strike) ? Rich + JsonSerializer.Serialize(spans) : string.Concat(spans.Select(s => s.Text)));

    internal static List<Span>? Decrypt(string cipher)
    {
        if (Unprotect(cipher) is not { } text) return null;
        if (!text.StartsWith(Rich)) return [new Span { Text = text }];
        try { return JsonSerializer.Deserialize<List<Span>>(text[1..]); }
        catch (JsonException) { return null; }
    }

    // ---- 편집기 안에서의 동작 ----

    internal void FocusContent() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => _content.Focus());

    /// <summary>상자 바로 뒤로 커서를 옮겨 같은 줄에 이어 쓰게 한다.</summary>
    void Leave()
    {
        if (_host is not { } host || Owner is not { } container) return;
        host.CaretPosition = container.ElementEnd;
        host.Focus();
    }

    internal void Delete()
    {
        if (_host is not { } host || Owner is not { } container) return;
        host.BeginChange();
        try
        {
            var at = container.ElementStart;
            container.SiblingInlines.Remove(container);
            host.CaretPosition = at.GetInsertionPosition(LogicalDirection.Backward);
        }
        finally { host.EndChange(); }
        host.Focus();
    }

    void HostResized(object sender, SizeChangedEventArgs e) { if (e.WidthChanged) FitWidth(); }

    /// <summary>내용만큼 넓어지되 메모의 너비는 넘지 않게 한다. 넘치는 내용은 한 줄로 두고 옆으로 밀어 본다.</summary>
    void FitWidth()
    {
        if (_host == null) return;
        _content.FontSize = _mask.FontSize = _host.FontSize; // 본문과 같은 크기
        _frame.Height = Math.Max(26, 28 + (_host.FontSize - 14.5) * 1.4);
        double room = _host.ActualWidth - _host.Padding.Left - _host.Padding.Right - 20; // 글 양쪽 여백과 스크롤 막대
        for (DependencyObject? d = Owner; d is TextElement; d = LogicalTreeHelper.GetParent(d)) if (d is ListItem) room -= 22;
        MaxWidth = Math.Max(120, room);
        double text = Math.Ceiling(TextWidth(_content.GetSpans())) + 14; // 글 양쪽 여백과 커서
        _content.Document.PageWidth = text;
        _content.Width = Math.Min(text, MaxWidth - 35); // 테두리와 눈 단추
    }

    double TextWidth(List<Span> spans)
    {
        if (spans.Count == 0) spans = [new Span { Text = (string)_content.Tag }];
        var line = new TextBlock { FontFamily = _content.FontFamily, FontSize = _content.FontSize };
        foreach (var s in spans)
            line.Inlines.Add(new Run(s.Text) { FontWeight = s.Bold ? FontWeights.Bold : FontWeights.Normal, FontStyle = s.Italic ? FontStyles.Italic : FontStyles.Normal });
        line.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return line.DesiredSize.Width;
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _frame;
    protected override Size MeasureOverride(Size available) { _frame.Measure(available); return _frame.DesiredSize; }
    protected override Size ArrangeOverride(Size size) { _frame.Arrange(new Rect(size)); return size; }
}
