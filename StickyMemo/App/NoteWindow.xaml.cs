using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace StickyMemo;

public partial class NoteWindow : Window
{
    public Note Note { get; }
    readonly LinkAdorner _links;
    internal readonly SectionsView Sections;
    internal readonly ImageLayer Pictures;
    internal readonly BlockFlow Flow;
    bool _ready, _textDirty;

    public NoteWindow(Note note)
    {
        Note = note;
        InitializeComponent();
        if (!note.TwoRowToolbar) { note.Height += 28; note.TwoRowToolbar = true; } // 늘어난 한 줄만큼 내용이 가려지지 않게 한다.
        Width = note.Width;
        Height = note.Height;
        if (double.IsNaN(note.Left) || double.IsNaN(note.Top)) WindowStartupLocation = WindowStartupLocation.CenterScreen;
        else { Left = note.Left; Top = note.Top; }
        Topmost = note.AlwaysOnTop;
        PinButton.IsChecked = note.AlwaysOnTop;

        Theme.BuildPalette(Palette, key => { SetColor(key); Menu.IsOpen = false; });
        TitleBox.Text = note.Title;
        ApplyColor();
        ApplyScale();
        RichText.Write(Editor.Document, note.Body);
        Editor.IsUndoEnabled = false; // 불러오기 자체는 실행 취소 대상이 아니다.
        Editor.IsUndoEnabled = true;
        _links = new LinkAdorner(Editor);
        Flow = new BlockFlow(this);
        Pictures = new ImageLayer(this);
        Sections = new SectionsView(this);
        Flow.Apply();
        Flow.Changed += () => { note.Modified = DateTime.Now; Core.NotifyChanged(); QueueGrow(); };
        Sections.ContentChanged += QueueGrow;
        Pictures.ViewRequested += ViewImage;
        Pictures.Changed += () => { note.Modified = DateTime.Now; Core.NotifyChanged(); QueueGrow(); };
        Root.SizeChanged += (_, _) => Pictures.Arrange();
        FreeBoard.SizeChanged += (_, _) => Pictures.Arrange();
        foreach (var e in new FrameworkElement[] { Body, Bar, Board0, Board1, Board2, Board4, Board5, TaskScroll, ScheduleScroll, AnniversaryScroll }) e.SizeChanged += (_, _) => LimitSections();
        ShowImages();
        UpdateHintAndTitle();

        Editor.TextChanged += (_, _) =>
        {
            SecureBox.Restore(Editor.Document);
            _textDirty = true;
            note.Modified = DateTime.Now;
            UpdateHintAndTitle();
            _links.Rescan();
            Core.MarkDirty();
        };
        Editor.AddHandler(SecureBox.EditedEvent, new RoutedEventHandler((_, _) =>
        {
            _textDirty = true;
            note.Modified = DateTime.Now;
            Core.MarkDirty();
        }));
        TitleBox.TextChanged += (_, _) =>
        {
            note.Title = TitleBox.Text;
            note.Modified = DateTime.Now;
            UpdateHintAndTitle();
            Core.NotifyChanged();
        };
        TitleBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Editor.Focus(); e.Handled = true; } };
        // 서식 단추와 단축키는 마지막으로 입력하던 칸(본문, 업무, 일정)에 적용한다.
        AddHandler(System.Windows.Controls.Primitives.TextBoxBase.SelectionChangedEvent, new RoutedEventHandler((_, _) => UpdateToolbar()));
        AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) => { if (e.NewFocus is RichTextBox box) SetActive(box); }));
        Editor.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            _links.InvalidateVisual();
            if (e.ExtentHeightChange != 0) LimitSections();
        }));
        Editor.SizeChanged += (_, _) => _links.InvalidateVisual();
        Editor.PreviewMouseLeftButtonUp += Editor_MouseUp;
        Editor.PreviewMouseMove += (_, e) => UpdateLinkCursor(e.GetPosition(Editor));
        CommandManager.AddPreviewCanExecuteHandler(Editor, (_, e) =>
        {
            if (e.Command == ApplicationCommands.Paste && ClipboardHasImage()) { e.CanExecute = true; e.Handled = true; }
        });
        CommandManager.AddPreviewExecutedHandler(Editor, (_, e) =>
        {
            if (e.Command == ApplicationCommands.Paste && PasteImage()) e.Handled = true;
        });
        DataObject.AddPastingHandler(Editor, Editor_Pasting);

        PreviewKeyDown += OnKey;
        PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            SetScale(Note.FontScale + Math.Sign(e.Delta) * 10);
            e.Handled = true;
        };
        PreviewDragOver += (_, e) => { if (DroppedImages(e).Length > 0) { e.Effects = DragDropEffects.Copy; e.Handled = true; } };
        PreviewDrop += (_, e) =>
        {
            var files = DroppedImages(e);
            if (files.Length == 0) return;
            AddImageFiles(files);
            e.Handled = true;
        };
        Activated += (_, _) => SetChromeVisible(true);
        Deactivated += (_, _) => SetChromeVisible(false);
        StateChanged += (_, _) => WhenStateChanged();
        Loaded += (_, _) =>
        {
            Native.EnsureOnScreen(this);
            AdornerLayer.GetAdornerLayer(Editor)!.Add(_links);
            _links.Rescan();
            // 활성화되면서 열리는 창은 접었다 펴는 깜박임이 없도록 상태가 정해진 뒤에 맞춘다.
            if (!ShowActivated) SetChromeVisible(false);
            else Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () => { if (IsLoaded) SetChromeVisible(IsActive); });
            Editor.CaretPosition = Editor.Document.ContentEnd;
            Editor.Focus();
            _ready = true;
            SaveBounds();
        };
        LocationChanged += (_, _) => SaveBounds();
        SizeChanged += (_, _) => SaveBounds();
        Closing += (_, _) => CommitText();
        Closed += (_, _) => Core.NoteClosed(this);
    }

    void SaveBounds()
    {
        if (!_ready || _suspended || !IsPlain) return;
        (Note.Left, Note.Top, Note.Width, Note.Height) = (Left, Top, ActualWidth, Height + _folded); // 높이는 늘 펼친 크기로 저장한다.
        Core.MarkDirty();
    }

    /// <summary>편집기의 내용을 모델로 옮긴다.</summary>
    public void CommitText()
    {
        if (!_textDirty) return;
        _textDirty = false;
        Note.Body = RichText.Read(Editor.Document);
        Core.NotifyChanged();
    }

    const double FoldedMargin = 6;      // 접었을 때 내용 아래에 남기는 여백
    static readonly double FullMinHeight = 228;
    double _folded;                     // 지금 접혀 있는 높이. 펼쳐져 있으면 0
    double _lift;                       // 화면 아래를 넘지 않으려고 펼칠 때 올린 만큼
    double _liftedTop;

    bool _suspended; // 최소화했다가 복원이 끝날 때까지 true

    bool IsPlain => WindowState == WindowState.Normal && !Native.IsIconic(new System.Windows.Interop.WindowInteropHelper(this).Handle);

    /// <summary>
    /// 최소화와 복원 도중에 읽히는 높이는 믿을 수 없다. 그동안은 크기를 저장하거나 바꾸지 않고,
    /// 복원이 끝난 뒤 저장해 둔 크기로 맞춘다.
    /// </summary>
    void WhenStateChanged()
    {
        _suspended = true;
        if (WindowState != WindowState.Normal) return;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, () =>
        {
            if (!IsLoaded || !_suspended || !IsPlain) return;
            Height = Note.Height - _folded;
            _suspended = false;
            SetChromeVisible(IsActive);
        });
    }

    /// <summary>
    /// 기능바를 보이거나 숨긴다. 숨길 때는 그 자리만큼 메모를 접고, 보일 때 다시 아래로 펼친다.
    /// 창 높이와 내용 아래 여백을 같이 바꾸므로 내용의 위치와 크기는 그대로다.
    /// </summary>
    internal void SetChromeVisible(bool active)
    {
        if (_suspended || !IsPlain) return; // 복원되면 WhenStateChanged에서 맞춘다.
        BarButtons.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        if (active == (Toolbar.Visibility == Visibility.Visible)) return;
        if (active)
        {
            double fold = _folded;
            _folded = 0;
            Toolbar.Visibility = Visibility.Visible;
            Body.Margin = new Thickness(0);
            var area = Native.WorkArea(this);
            double bottom = Top + Height - 12; // 그림자를 뺀 카드의 아래쪽
            // 접힌 메모가 화면 안에 있었을 때만 올린다. 일부러 화면 밖에 걸쳐 둔 메모는 그대로 둔다.
            if (bottom <= area.Bottom + 1 && bottom + fold > area.Bottom)
            {
                _lift = Math.Min(bottom + fold - area.Bottom, Math.Max(0, Top - area.Top));
                Top -= _lift;
                _liftedTop = Top;
            }
            Height += fold;
            MinHeight = FullMinHeight;
        }
        else
        {
            _folded = Toolbar.ActualHeight + Toolbar.Margin.Top + Toolbar.Margin.Bottom - FoldedMargin;
            Toolbar.Visibility = Visibility.Collapsed;
            Body.Margin = new Thickness(0, 0, 0, FoldedMargin);
            MinHeight = FullMinHeight - _folded;
            Height -= _folded;
            // 펼치면서 올렸던 메모는, 그사이 옮기지 않았다면 원래 자리로 내린다.
            if (_lift > 0 && Math.Abs(Top - _liftedTop) < 1) Top += _lift;
            _lift = 0;
        }
        ShowHint();
        SaveBounds();
    }

    bool _empty;

    /// <summary>안내 문구는 본문이 비어 있고 메모를 쓰는 중(기능바가 보일 때)에만 나온다. 자리는 그대로 둔다.</summary>
    void ShowHint() => Editor.Tag = _empty && Toolbar.Visibility == Visibility.Visible ? "Empty" : null;

    void UpdateHintAndTitle()
    {
        var text = new TextRange(Editor.Document.ContentStart, Editor.Document.ContentEnd).Text;
        bool list = Editor.Document.Blocks.FirstBlock is List;
        _empty = text.Trim('\r', '\n').Length == 0 && !list;
        ShowHint();
        var first = Note.Title.Trim() != "" ? Note.Title.Trim() : text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l != "") ?? "StickyMemo";
        Title = first.Length > 60 ? first[..60] : first;
    }

    // ---- 업무표 / 일정표 ----

    void Tasks_Click(object s, RoutedEventArgs e) => Sections.InsertTasks();
    void Schedule_Click(object s, RoutedEventArgs e) => Sections.InsertSchedule();
    void Anniversary_Click(object s, RoutedEventArgs e) => Sections.InsertAnniversaries();

    const double MinTextHeight = 60;

    static double Natural(ScrollViewer host) => host.Visibility == Visibility.Visible && host.Content is UIElement e ? e.DesiredSize.Height : 0;
    double SectionsHeight => Natural(TaskScroll) + Natural(ScheduleScroll) + Natural(AnniversaryScroll);

    /// <summary>본문이 다 보이는 데 필요한 높이. 비어 있으면 한 줄이다.</summary>
    double TextNeed => Math.Max(20, Editor.ExtentHeight) + Editor.Padding.Top + Editor.Padding.Bottom;

    void Blank_MouseDown(object sender, MouseButtonEventArgs e)
    {
        Editor.Focus();
        Editor.CaretPosition = Editor.Document.ContentEnd;
        e.Handled = true;
    }

    /// <summary>창이 작을 때는 이미지와 항목 영역을 같은 비율로 줄여 스크롤하고, 본문 자리를 남긴다.</summary>
    void LimitSections()
    {
        // Root는 내용이 넘치면 보이는 것보다 커지므로, 실제로 보이는 Body의 높이를 쓴다.
        double all = Math.Max(0, Body.ActualHeight - Bar.ActualHeight);
        double room = all - Math.Min(Math.Min(TextNeed, MinTextHeight), all / 2);
        double total = SectionsHeight + BlockFlow.GapZones.Sum(Pictures.ZoneHeight);
        double k = total > room ? room / total : 1;
        TextHost.MaxHeight = all - Math.Min(total, room); // 긴 본문은 남은 자리 안에서 스크롤한다.
        foreach (var host in new[] { TaskScroll, ScheduleScroll, AnniversaryScroll }) host.MaxHeight = k < 1 ? Natural(host) * k : double.PositiveInfinity;
        foreach (int zone in BlockFlow.GapZones) Pictures.Scroll(zone).MaxHeight = k < 1 ? Pictures.ZoneHeight(zone) * k : double.PositiveInfinity;
    }

    void QueueGrow() => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, GrowToFit);

    /// <summary>이미지, 업무, 일정이 잘리지 않도록 창을 늘린다. 화면 높이를 넘으면 그때부터 스크롤한다.</summary>
    void GrowToFit()
    {
        if (!_ready || WindowState != WindowState.Normal || (Note.Tasks == null && Note.Schedule == null && Note.Anniversaries == null && Note.Images.Count == 0)) return;
        double need = NeededHeight();
        if (need <= ActualHeight) return;
        var area = Native.WorkArea(this);
        double height = Math.Max(ActualHeight, Math.Min(need, area.Height));
        // 아래로 늘리되, 화면 아래를 벗어나면 그만큼 위로 올린다.
        if (Top + height > area.Bottom) Top = Math.Max(area.Top, area.Bottom - height);
        Height = height;
        if (_beforeExpand != null) _autoSize = (Top, Height);
    }

    /// <summary>내용이 잘리지 않는 창 높이.</summary>
    double NeededHeight()
    {
        UpdateLayout();
        double text = Math.Min(TextNeed, 240);
        double body = Math.Max(text + SectionsHeight + BlockFlow.GapZones.Sum(Pictures.ZoneHeight), Pictures.FreeBottom);
        return Math.Ceiling(Bar.ActualHeight + body + (ActualHeight - Body.ActualHeight)) + 1;
    }

    (double Top, double Height)? _beforeExpand; // 잠깐 펼치기 전의 창
    (double Top, double Height) _autoSize;      // 펼치면서 자동으로 맞춘 창

    /// <summary>완료 목록처럼 잠깐 펼치는 내용을 넣고 메모를 그만큼 늘린다.</summary>
    internal void Expand(Action show)
    {
        _beforeExpand = _autoSize = (Top, Height);
        show();
        GrowToFit();
    }

    /// <summary>펼친 내용을 빼고 메모를 원래 크기로 줄인다. 그사이 사용자가 크기를 바꿨으면 그 크기를 따른다.</summary>
    internal void Collapse(Action hide)
    {
        hide();
        if (_beforeExpand is { } before && WindowState == WindowState.Normal && Math.Abs(Height - _autoSize.Height) < 1)
        {
            bool moved = Math.Abs(Top - _autoSize.Top) >= 1;
            Height = Math.Min(Height, Math.Max(before.Height, NeededHeight()));
            if (!moved) Top = before.Top;
        }
        _beforeExpand = null;
    }

    // ---- 색상 ----

    public void SetColor(string key)
    {
        Note.Color = key;
        ApplyColor();
        Core.NotifyChanged();
    }

    public void ApplyColor()
    {
        Theme.ApplyNote(this, Note.Color);
        Theme.ApplyPill(Toolbar);
        Theme.MarkPalette(Palette, Note.Color);
        _links?.InvalidateVisual();
    }

    // ---- 글자 크기 ----

    /// <summary>글자 크기 배율. 단추와 기능바는 그대로 두고 글만 바꾼다.</summary>
    internal double Scale => Note.FontScale / 100.0;

    internal void SetScale(int percent)
    {
        percent = Math.Clamp(percent, 80, 200);
        if (percent == Note.FontScale) return;
        // 글자를 키워 늘어난 창은 다시 줄일 때 함께 돌아온다. 그사이 사용자가 크기를 바꿨으면 그 크기를 따른다.
        if (_beforeScale == null || Math.Abs(Height - _scaled.Height) >= 1) _beforeScale = _scaled = (Top, Height);
        Note.FontScale = percent;
        ApplyScale();
        Sections.Rescale();
        Core.MarkDirty();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            if (_beforeScale is not { } before) return;
            if (_beforeExpand == null && WindowState == WindowState.Normal && Height > before.Height)
            {
                bool moved = Math.Abs(Top - _scaled.Top) >= 1;
                Height = Math.Min(Height, Math.Max(before.Height, NeededHeight()));
                if (!moved) Top = before.Top;
            }
            GrowToFit();
            _scaled = (Top, Height);
        });
    }

    (double Top, double Height)? _beforeScale; // 글자 크기를 바꾸기 전의 창
    (double Top, double Height) _scaled;        // 글자 크기에 맞춰 늘린 창

    void ApplyScale()
    {
        Note.FontScale = Math.Clamp(Note.FontScale, 80, 200);
        Editor.FontSize = 14.5 * Scale;
        TitleBox.FontSize = 15 * Scale;
        BarRow.Height = new GridLength(46 + Math.Max(0, Scale - 1) * 18);
        ScaleText.Text = $"{Note.FontScale}%";
        SecureBox.Refit(Editor.Document);
    }

    void Smaller_Click(object s, RoutedEventArgs e) => SetScale(Note.FontScale - 10);
    void Bigger_Click(object s, RoutedEventArgs e) => SetScale(Note.FontScale + 10);
    void NormalSize_Click(object s, RoutedEventArgs e) => SetScale(100);

    // ---- 서식 ----

    RichTextBox? _active;

    /// <summary>서식을 적용할 칸. 그 칸이 삭제됐거나 가려졌으면 본문으로 돌아간다.</summary>
    RichTextBox Active => _active is { IsLoaded: true, IsVisible: true } ? _active : Editor;

    internal void SetActive(RichTextBox box) { _active = box; UpdateToolbar(); }

    void UpdateToolbar()
    {
        var sel = Active.Selection;
        BoldButton.IsChecked = sel.GetPropertyValue(TextElement.FontWeightProperty) is FontWeight w && w.ToOpenTypeWeight() >= 600;
        ItalicButton.IsChecked = sel.GetPropertyValue(TextElement.FontStyleProperty) is FontStyle s && s != FontStyles.Normal;
        UnderlineButton.IsChecked = RichText.HasDecoration(sel, TextDecorationLocation.Underline);
        StrikeButton.IsChecked = RichText.HasDecoration(sel, TextDecorationLocation.Strikethrough);
        BulletButton.IsChecked = sel.Start.Paragraph?.Parent is ListItem;
        BulletButton.IsEnabled = Active == Editor; // 업무와 일정은 한 줄이라 글머리 기호가 없다.
        BulletButton.Opacity = BulletButton.IsEnabled ? 1 : 0.4;
    }

    public void Format(string kind)
    {
        var box = Active;
        switch (kind)
        {
            case "Bold": EditingCommands.ToggleBold.Execute(null, box); break;
            case "Italic": EditingCommands.ToggleItalic.Execute(null, box); break;
            case "Underline": RichText.ToggleDecoration(box, TextDecorationLocation.Underline); break;
            case "Strike": RichText.ToggleDecoration(box, TextDecorationLocation.Strikethrough); break;
            case "Bullet" when box == Editor: EditingCommands.ToggleBullets.Execute(null, Editor); break;
        }
        UpdateToolbar();
    }

    void Bold_Click(object s, RoutedEventArgs e) => Format("Bold");
    void Italic_Click(object s, RoutedEventArgs e) => Format("Italic");
    void Underline_Click(object s, RoutedEventArgs e) => Format("Underline");
    void Strike_Click(object s, RoutedEventArgs e) => Format("Strike");
    void Bullet_Click(object s, RoutedEventArgs e) => Format("Bullet");

    void Secure_Click(object s, RoutedEventArgs e) => InsertSecureBox();

    /// <summary>커서 자리에, 글과 같은 줄로 보안 상자를 넣는다.</summary>
    internal SecureBox InsertSecureBox()
    {
        var container = SecureBox.Container(new());
        var box = (SecureBox)container.Child;
        Editor.BeginChange();
        try
        {
            var at = Editor.Selection.End;
            if (at.Paragraph == null) Editor.Document.Blocks.Add(new Paragraph(container));
            else if (at.Parent is Run run)
            {
                // 글 가운데면 뒷부분을 같은 서식의 조각으로 나눠 그 사이에 넣는다.
                var rest = new TextRange(at, run.ContentEnd).Text;
                run.SiblingInlines.InsertAfter(run, container);
                if (rest != "")
                {
                    var tail = new Run(rest) { FontWeight = run.FontWeight, FontStyle = run.FontStyle, TextDecorations = run.TextDecorations };
                    new TextRange(at, run.ContentEnd).Text = "";
                    container.SiblingInlines.InsertAfter(container, tail);
                }
            }
            else if (at.GetAdjacentElement(LogicalDirection.Backward) is Inline before && before.Parent == at.Parent) before.SiblingInlines.InsertAfter(before, container);
            else if (at.GetAdjacentElement(LogicalDirection.Forward) is Inline after && after.Parent == at.Parent) after.SiblingInlines.InsertBefore(after, container);
            else at.Paragraph.Inlines.Add(container);
        }
        finally { Editor.EndChange(); }
        box.FocusContent();
        return box;
    }

    // ---- 키보드 ----

    void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        // 제목을 입력 중일 때는 본문 서식 단축키를 적용하지 않는다.
        if (Keyboard.FocusedElement is TextBox && key is (Key.B or Key.I or Key.U or Key.T or Key.L)) return;
        if (HandleKey(key, Keyboard.Modifiers)) e.Handled = true;
    }

    internal bool HandleKey(Key key, ModifierKeys mods)
    {
        switch (mods, key)
        {
            case (ModifierKeys.Control, Key.N): Core.NewNote(this); return true;
            case (ModifierKeys.Control, Key.D): Core.DeleteNote(Note, this); return true;
            case (ModifierKeys.Control, Key.W): Close(); return true;
            case (ModifierKeys.Control, Key.H): Core.ShowList(); return true;
            case (ModifierKeys.Control, Key.F): Core.ShowList(search: true); return true;
            case (ModifierKeys.Control, Key.Tab): Core.CycleNote(this, 1); return true;
            case (ModifierKeys.Control | ModifierKeys.Shift, Key.Tab): Core.CycleNote(this, -1); return true;
            case (ModifierKeys.Control, Key.B): Format("Bold"); return true;
            case (ModifierKeys.Control, Key.I): Format("Italic"); return true;
            case (ModifierKeys.Control, Key.U): Format("Underline"); return true;
            case (ModifierKeys.Control, Key.T): Format("Strike"); return true;
            case (ModifierKeys.Control | ModifierKeys.Shift, Key.L): Format("Bullet"); return true;
            case (ModifierKeys.Control | ModifierKeys.Shift, Key.S): CaptureAsync(); return true;
            case (ModifierKeys.Control or ModifierKeys.Control | ModifierKeys.Shift, Key.OemPlus): case (ModifierKeys.Control, Key.Add): SetScale(Note.FontScale + 10); return true;
            case (ModifierKeys.Control, Key.OemMinus or Key.Subtract): SetScale(Note.FontScale - 10); return true;
            case (ModifierKeys.Control, Key.D0 or Key.NumPad0): SetScale(100); return true;
            // 저장되지 않는 RichTextBox 기본 서식(정렬, 글자 크기, 첨자 등)은 막는다.
            case (ModifierKeys.Control, Key.L or Key.E or Key.R or Key.J or Key.OemOpenBrackets or Key.OemCloseBrackets): return true;
            case (ModifierKeys.Control | ModifierKeys.Shift, Key.N or Key.OemComma or Key.OemPeriod): return true;
            default: return false;
        }
    }

    // ---- 링크 ----

    void Editor_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control || _links.HitTest(e.GetPosition(Editor)) is not { } link) return;
        Core.OpenLink(link.Target);
        e.Handled = true;
    }

    void UpdateLinkCursor(Point p)
    {
        var link = _links.Links.Count == 0 ? null : _links.HitTest(p);
        Editor.Cursor = link != null && Keyboard.Modifiers == ModifierKeys.Control ? Cursors.Hand : null;
        Editor.ToolTip = link != null ? "Ctrl+클릭하여 열기" : null;
    }

    internal LinkAdorner Links => _links;

    // ---- 붙여넣기 / 이미지 ----

    void Editor_Pasting(object sender, DataObjectPastingEventArgs e)
    {
        // 외부 글꼴, 색, 표가 섞이지 않도록 텍스트만 받는다.
        if (e.SourceDataObject.GetData(DataFormats.UnicodeText, true) is string text)
        {
            e.DataObject = new DataObject(DataFormats.UnicodeText, text);
            e.FormatToApply = DataFormats.UnicodeText;
        }
        else e.CancelCommand();
    }

    static bool ClipboardHasImage()
    {
        try
        {
            if (Clipboard.ContainsFileDropList()) return Clipboard.GetFileDropList().Cast<string>().Any(Core.IsImageFile);
            return Clipboard.ContainsImage() && !Clipboard.ContainsText();
        }
        catch (System.Runtime.InteropServices.COMException) { return false; } // 다른 앱이 클립보드를 쓰는 중
    }

    bool PasteImage()
    {
        if (!ClipboardHasImage()) return false;
        if (Clipboard.ContainsFileDropList()) AddImageFiles(Clipboard.GetFileDropList().Cast<string>().Where(Core.IsImageFile));
        else if (Clipboard.GetImage() is { } bitmap) AddImage(Core.ImportImage(bitmap));
        return true;
    }

    static string[] DroppedImages(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is string[] files ? files.Where(Core.IsImageFile).ToArray() : Array.Empty<string>();

    public void AddImageFiles(IEnumerable<string> files)
    {
        foreach (var file in files)
        {
            try { AddImage(Core.ImportImage(file)); }
            catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException or ArgumentException)
            {
                MessageBox.Show(this, $"이미지를 추가하지 못했습니다: {Path.GetFileName(file)}\n\n{ex.Message}", "StickyMemo");
            }
        }
    }

    public void AddImage(NoteImage image)
    {
        Note.Images.Add(image);
        ImagesChanged();
    }

    public void RemoveImage(NoteImage image)
    {
        Note.Images.Remove(image);
        Core.Store.DeleteImageFile(image);
        ImagesChanged();
    }

    void ImagesChanged()
    {
        Note.Modified = DateTime.Now;
        ShowImages();
        Core.NotifyChanged();
        QueueGrow();
    }

    public void ShowImages() => Pictures.Load();

    internal static MenuItem MenuItem(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    void ViewImage(NoteImage image)
    {
        if (File.Exists(Core.Store.ImagePath(image))) new ImageWindow(this, image) { Owner = this }.Show();
        else MessageBox.Show(this, "이미지 파일을 찾을 수 없습니다.", "StickyMemo");
    }

    internal static void SaveImageAs(NoteImage image, Window owner)
    {
        var ext = Path.GetExtension(image.File);
        var dialog = new SaveFileDialog { FileName = "메모 이미지" + ext, Filter = $"이미지 (*{ext})|*{ext}" };
        if (dialog.ShowDialog(owner) != true) return;
        try { File.Copy(Core.Store.ImagePath(image), dialog.FileName, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { MessageBox.Show(owner, "저장하지 못했습니다.\n\n" + ex.Message, "StickyMemo"); }
    }

    void Image_Click(object s, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Multiselect = true, Filter = "이미지|" + string.Join(";", Core.ImageExtensions.Select(x => "*" + x)) };
        if (dialog.ShowDialog(this) == true) AddImageFiles(dialog.FileNames);
    }

    void Draw_Click(object s, RoutedEventArgs e)
    {
        var dialog = new DrawWindow { Owner = this };
        if (dialog.ShowDialog() == true && dialog.Result != null) AddImage(Core.ImportImage(dialog.Result));
    }

    void Capture_Click(object s, RoutedEventArgs e) => CaptureAsync();

    async void CaptureAsync()
    {
        var hidden = Application.Current.Windows.Cast<Window>().Where(w => w.IsVisible).ToList();
        foreach (var w in hidden) w.Hide();
        CaptureWindow? capture = null;
        try
        {
            await Task.Delay(250); // 창이 화면에서 사라질 때까지 기다린다.
            capture = new CaptureWindow();
            capture.ShowDialog();
        }
        finally
        {
            foreach (var w in hidden) w.Show();
            Activate();
        }
        if (capture?.Result == null) return;
        AddImage(Core.ImportImage(capture.Result));
    }

    // ---- 제목 줄 ----

    void Bar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    void New_Click(object s, RoutedEventArgs e) => Core.NewNote(this);
    void Close_Click(object s, RoutedEventArgs e) => Close();
    void Menu_Click(object s, RoutedEventArgs e) => Menu.IsOpen = true;
    void List_Click(object s, RoutedEventArgs e) { Menu.IsOpen = false; Core.ShowList(); }
    void Delete_Click(object s, RoutedEventArgs e) { Menu.IsOpen = false; Core.DeleteNote(Note, this); }

    void Export_Click(object s, RoutedEventArgs e) { Menu.IsOpen = false; new ExportWindow(this) { Owner = this }.ShowDialog(); }

    readonly System.Windows.Threading.DispatcherTimer _toastTimer = new();
    string? _toastFile;

    /// <summary>메모 아래쪽에 알림을 잠깐 보여 준다. 파일을 넘기면 눌러서 열 수 있다.</summary>
    internal void ShowToast(string text, string? file = null)
    {
        ToastText.Text = text;
        _toastFile = file;
        Toast.Cursor = file == null ? null : Cursors.Hand;
        Toast.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(file == null ? 3 : 7);
        _toastTimer.Tick -= HideToast;
        _toastTimer.Tick += HideToast;
        _toastTimer.Start();
    }

    void HideToast(object? s, EventArgs e) { _toastTimer.Stop(); Toast.Visibility = Visibility.Collapsed; }

    void Toast_Click(object s, MouseButtonEventArgs e)
    {
        HideToast(null, EventArgs.Empty);
        if (_toastFile == null) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_toastFile) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { Core.Alert("이 파일을 열 수 있는 프로그램이 없습니다.\n\n" + _toastFile); }
    }

    void Pin_Click(object s, RoutedEventArgs e)
    {
        Note.AlwaysOnTop = Topmost = PinButton.IsChecked == true;
        Core.MarkDirty();
    }
}
