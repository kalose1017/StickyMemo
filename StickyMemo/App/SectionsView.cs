using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace StickyMemo;

/// <summary>메모 안의 업무표, 일정표, 기념일을 만든다. 놓이는 순서는 BlockFlow가 정한다.</summary>
class SectionsView
{
    readonly NoteWindow _w;
    readonly Note _note;
    StackPanel? _taskRows;
    Grid? _dragRow;
    Button _doneButton = null!;
    Border _donePanel = null!;
    bool _doneOpen;
    StackPanel? _anniversaryRows;
    readonly Dictionary<ScheduleYear, StackPanel> _carried = new(); // 연도 칸마다 이전 연도에서 이어지는 일정이 놓이는 자리

    /// <summary>내용이 바뀌어 필요한 높이가 달라졌을 수 있다.</summary>
    public event Action? ContentChanged;

    System.Windows.Threading.Dispatcher Dispatcher => _w.Dispatcher;

    public SectionsView(NoteWindow window)
    {
        _w = window;
        _note = window.Note;
        Build();
    }

    void Changed()
    {
        _note.Modified = DateTime.Now;
        Core.NotifyChanged();
        ShowCarried();
        ContentChanged?.Invoke();
    }

    double Scale => _w.Scale;
    /// <summary>글자가 커지면 첫 줄의 가운데가 내려간다. 단추를 그 옆에 맞출 때 쓴다.</summary>
    double Drop => Math.Max(0, (Scale - 1) * 8.7);
    /// <summary>글자가 작아지면 반대로 글을 내려 단추의 가운데에 맞춘다.</summary>
    double Lower => Math.Max(0, (1 - Scale) * 8.7);

    /// <summary>글자 크기가 바뀌었을 때 다시 그린다. 입력하던 칸과 커서 자리는 그대로 둔다.</summary>
    internal void Rescale()
    {
        List<RichField> Fields() => new[] { _w.TaskScroll, _w.ScheduleScroll, _w.AnniversaryScroll }.SelectMany(h => FieldsIn(h.Content as DependencyObject)).ToList();
        var focused = Keyboard.FocusedElement as RichField;
        int index = focused == null ? -1 : Fields().IndexOf(focused);
        int caret = index < 0 ? 0 : focused!.Document.ContentStart.GetOffsetToPosition(focused.CaretPosition);
        Build();
        if (index < 0 || Fields().ElementAtOrDefault(index) is not { } field) return;
        field.CaretPosition = field.Document.ContentStart.GetPositionAtOffset(caret) ?? field.Document.ContentEnd;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => field.Focus());
    }

    static IEnumerable<RichField> FieldsIn(DependencyObject? parent) => parent == null ? [] :
        LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>().SelectMany(c => c is RichField f ? [f] : FieldsIn(c));

    void Build()
    {
        _taskRows = null;
        Show(_w.TaskScroll, _note.Tasks == null ? null : BuildTasks(_note.Tasks));
        Show(_w.ScheduleScroll, _note.Schedule == null ? null : BuildSchedule(_note.Schedule));
        _anniversaryRows = null;
        Show(_w.AnniversaryScroll, _note.Anniversaries == null ? null : BuildAnniversaries(_note.Anniversaries));
    }

    static void Show(ScrollViewer host, UIElement? content)
    {
        host.Content = content;
        host.Visibility = content == null ? Visibility.Collapsed : Visibility.Visible;
    }

    // ---- 넣기 / 빼기 ----

    public void InsertTasks()
    {
        if (_note.Tasks == null)
        {
            _note.Tasks = new();
            Build();
            _w.Flow.PlaceLast(BlockFlow.Tasks); // 이미 있는 것과 겹치지 않게 맨 아래에 놓는다.
        }
        if (_note.Tasks.Count == 0) AddTask();
    }

    public void InsertSchedule()
    {
        if (_note.Schedule == null)
        {
            _note.Schedule = new();
            Build();
            _w.Flow.PlaceLast(BlockFlow.Schedule);
        }
        if (_note.Schedule.Count == 0) AddYear();
    }

    public void InsertAnniversaries()
    {
        if (_note.Anniversaries == null)
        {
            _note.Anniversaries = new();
            Build();
            _w.Flow.PlaceLast(BlockFlow.Anniversaries);
        }
        if (_note.Anniversaries.Count == 0) AddAnniversary();
    }

    bool Confirm(string question)
    {
        if (!Core.Settings.ConfirmDelete) return true;
        return new ConfirmWindow(question, "안에 적은 내용도 함께 삭제됩니다.", false) { Owner = _w }.ShowDialog() == true;
    }

    void RemoveTasks()
    {
        if ((_note.Done.Count > 0 || _note.Tasks!.Any(t => t.Text.Trim() != "")) && !Confirm("업무표를 삭제할까요?")) return;
        _w.Collapse(() =>
        {
            _note.Tasks = null;
            _note.Done.Clear();
            _doneOpen = false;
            Build();
        });
        Changed();
    }

    void RemoveSchedule()
    {
        if (_note.Schedule!.Any(y => y.Items.Count > 0) && !Confirm("일정표를 삭제할까요?")) return;
        _note.Schedule = null;
        Build();
        Changed();
    }

    void RemoveAnniversaries()
    {
        if (_note.Anniversaries!.Count > 0 && !Confirm("기념일을 모두 삭제할까요?")) return;
        _note.Anniversaries = null;
        Build();
        Changed();
    }

    // ---- 업무표 ----

    UIElement BuildTasks(List<TaskItem> tasks)
    {
        _taskRows = new StackPanel { Background = Brushes.Transparent };
        foreach (var t in tasks) _taskRows.Children.Add(TaskRow(t));
        Renumber();
        _taskRows.MouseMove += (_, e) => { if (_dragRow != null) DragTo(e.GetPosition(_taskRows).Y); };
        _taskRows.MouseLeftButtonUp += (_, _) => _taskRows.ReleaseMouseCapture();
        _taskRows.LostMouseCapture += (_, _) => EndDrag();

        return Section(BlockFlow.Tasks, "업무표", new[] { Icon("\uE710", "업무 추가", AddTask), Icon("\uE74D", "업무표 전체 삭제", RemoveTasks, 12) }, new StackPanel { Children = { BuildDone(), _taskRows } }, _doneButton);
    }

    Grid TaskRow(TaskItem task)
    {
        var row = Row(26, 22 * Math.Max(1, Scale));
        row.Tag = task;
        var number = new TextBlock { FontSize = 13 * Scale, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8 + Lower, 0, 0) }; // 여러 줄이면 첫 줄에 맞춘다.
        number.SetResourceReference(TextBlock.ForegroundProperty, "NoteAccent");
        var badge = new Border { Background = Brushes.Transparent, Child = number, Cursor = Cursors.SizeNS, ToolTip = "끌어서 순서 변경 (Alt+↑/↓)" };
        var grip = new TextBlock { Text = "\uE784", FontFamily = (FontFamily)Application.Current.FindResource("Icons"), FontSize = 13, Margin = new Thickness(0, 10 + Drop, 0, 0) };
        grip.SetResourceReference(TextBlock.ForegroundProperty, "NoteAccent");
        var gripArea = new Border { Background = Brushes.Transparent, Child = grip, Padding = new Thickness(2, 0, 8, 0), Cursor = Cursors.SizeNS, ToolTip = badge.ToolTip };
        void StartDrag(object s, MouseButtonEventArgs e)
        {
            _dragRow = row;
            row.Opacity = 0.6;
            _taskRows!.CaptureMouse();
            e.Handled = true;
        }
        badge.MouseLeftButtonDown += StartDrag;
        gripArea.MouseLeftButtonDown += StartDrag;
        Put(row, badge, 1);

        var text = Field(task, "업무 내용", AddTask);
        text.PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Alt || e.SystemKey is not (Key.Up or Key.Down)) return;
            int i = _note.Tasks!.IndexOf(task);
            MoveTask(i, i + (e.SystemKey == Key.Up ? -1 : 1));
            text.Focus();
            e.Handled = true;
        };
        FirstLine(text);
        Put(row, text, 2);
        Put(row, FirstLine(Icon("\uE711", "업무 삭제", () =>
        {
            _note.Tasks!.Remove(task);
            _taskRows!.Children.Remove(row);
            Renumber();
            Changed();
        }, 10)), 3);
        Put(row, gripArea, 4);
        Button complete = null!;
        complete = Icon("\uEA3A", "업무 완료", () => Complete(task, row, complete, text), 15);
        complete.HorizontalAlignment = HorizontalAlignment.Right;
        complete.Width = 22;
        Put(row, FirstLine(complete), 0);
        Back(row, filled: true);
        return row;
    }

    // ---- 완료한 업무 ----

    static readonly TimeSpan CompleteDelay = TimeSpan.FromMilliseconds(500);

    /// <summary>체크 표시와 취소선을 잠깐 보여 준 뒤 완료 목록으로 옮긴다. 그 전에 다시 누르면 취소된다.</summary>
    void Complete(TaskItem task, Grid row, Button check, RichField text)
    {
        if (task.Text.Trim() == "") { text.Focus(); return; } // 내용이 없으면 완료할 것이 없다.
        if (check.Tag is DispatcherTimer pending)
        {
            pending.Stop();
            check.Tag = null;
            check.Content = "\uEA3A";
            text.Opacity = 1;
            row.Children.Remove(row.Children.OfType<Canvas>().Single());
            return;
        }
        check.Content = "\uE930";
        text.Opacity = 0.55;
        // 저장되는 서식을 건드리지 않도록 선만 덧그린다.
        var strike = new Canvas { IsHitTestVisible = false };
        Grid.SetColumnSpan(strike, row.ColumnDefinitions.Count);
        foreach (var r in LineRects(text))
        {
            var from = text.TranslatePoint(r.TopLeft, row);
            var line = new Line { X1 = from.X, X2 = from.X + r.Width, Y1 = from.Y + r.Height / 2, Y2 = from.Y + r.Height / 2, StrokeThickness = 1.2 };
            line.SetResourceReference(Shape.StrokeProperty, "NoteAccent");
            strike.Children.Add(line);
        }
        row.Children.Add(strike);
        var timer = new DispatcherTimer { Interval = CompleteDelay };
        check.Tag = timer;
        timer.Tick += (_, _) => { timer.Stop(); Finish(task); };
        timer.Start();
    }

    /// <summary>화면에 보이는 줄마다 글이 차지한 자리.</summary>
    static IEnumerable<Rect> LineRects(RichTextBox box)
    {
        var last = box.Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
        for (var p = box.Document.ContentStart.GetInsertionPosition(LogicalDirection.Forward); p != null;)
        {
            var next = p.GetLineStartPosition(1, out int moved);
            var end = moved == 0 || next == null ? last : next.GetNextInsertionPosition(LogicalDirection.Backward) ?? last;
            Rect a = p.GetCharacterRect(LogicalDirection.Forward), b = end.GetCharacterRect(LogicalDirection.Backward);
            if (b.Right > a.Left && Math.Abs(a.Top - b.Top) < a.Height / 2) yield return new Rect(a.Left, a.Top, b.Right - a.Left, a.Height);
            if (moved == 0) yield break;
            p = next;
        }
    }

    void Finish(TaskItem task)
    {
        if (_note.Tasks == null || !_note.Tasks.Remove(task)) return;
        _note.Done.Insert(0, new DoneTask { Text = task.Text, Spans = task.Spans, Done = DateTime.Now });
        if (_taskRows!.Children.Cast<Grid>().FirstOrDefault(r => r.Tag == task) is { } row) _taskRows.Children.Remove(row);
        Renumber(); // 뒤의 업무들이 한 단계씩 올라온다.
        ShowDone();
        Changed();
    }

    /// <summary>완료한 업무를 할 일 목록의 맨 아래로 되돌린다.</summary>
    void Restore(DoneTask done)
    {
        if (!_note.Done.Remove(done)) return;
        var task = new TaskItem { Text = done.Text, Spans = done.Spans };
        _note.Tasks!.Add(task);
        _taskRows!.Children.Add(TaskRow(task));
        Renumber();
        AfterDoneRemoved();
    }

    void AfterDoneRemoved()
    {
        if (_note.Done.Count == 0 && _doneOpen) ToggleDone();
        else ShowDone();
        Changed();
    }

    /// <summary>완료 목록을 펼치면 아래 내용이 밀려나고, 닫으면 다시 올라온다.</summary>
    internal void ToggleDone()
    {
        _doneOpen = !_doneOpen;
        if (_doneOpen) _w.Expand(ShowDone);
        else _w.Collapse(ShowDone);
    }

    /// <summary>제목 옆의 '완료 N' 단추와, 제목 아래에 펼쳐지는 목록 자리를 만든다.</summary>
    UIElement BuildDone()
    {
        _doneButton = new Button
        {
            Style = (Style)Application.Current.FindResource("IconButton"), FontFamily = (FontFamily)Application.Current.FindResource("TextFont"), FontSize = 12,
            Width = double.NaN, Height = 22, Padding = new Thickness(8, 0, 8, 1), Margin = new Thickness(8, 1, 0, 0), BorderThickness = new Thickness(1), Cursor = Cursors.Arrow,
        };
        _doneButton.SetResourceReference(Control.BorderBrushProperty, "NoteLine");
        _doneButton.Click += (_, _) => ToggleDone();
        _donePanel = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(10, 4, 4, 6), Margin = new Thickness(0, 0, 0, 8) };
        _donePanel.SetResourceReference(Border.BorderBrushProperty, "NoteAccent");
        ShowDone();
        return _donePanel;
    }

    void ShowDone()
    {
        int count = _note.Done.Count;
        _doneButton.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _doneButton.Content = $"완료 {count}";
        _doneButton.ToolTip = _doneOpen ? "완료한 업무 닫기" : "완료한 업무 보기";
        _doneButton.SetResourceReference(Control.BackgroundProperty, _doneOpen ? "NotePill" : "NoteBg");
        _doneButton.SetResourceReference(Control.ForegroundProperty, _doneOpen ? "NotePillFg" : "NoteAccent");
        _donePanel.Visibility = _doneOpen && count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_donePanel.Visibility != Visibility.Visible) { _donePanel.Child = null; return; }

        double offset = (_donePanel.Child as DockPanel)?.Children.OfType<ScrollViewer>().First().VerticalOffset ?? 0;
        var title = Label("완료한 업무", 13, "NoteAccent");
        title.FontWeight = FontWeights.SemiBold;
        var top = new DockPanel { LastChildFill = false, Children = { title, Right(Icon("\uE711", "완료한 업무 닫기", ToggleDone, 10)), Right(Icon("\uE74D", "완료한 업무 모두 지우기", ClearDone, 12)) } };
        DockPanel.SetDock(top, Dock.Top);
        var list = new StackPanel();
        foreach (var day in _note.Done.GroupBy(d => d.Done.Date))
        {
            var date = Label(DayName(day.Key), 11, "NoteSub");
            date.Margin = new Thickness(0, 5, 0, 1);
            list.Children.Add(date);
            foreach (var done in day) list.Children.Add(DoneRow(done));
        }
        var scroll = new ScrollViewer { Content = list, MaxHeight = 190, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        scroll.PreviewMouseWheel += (_, e) =>
        {
            // 더 굴릴 곳이 없으면 바깥 목록이 이어서 스크롤되게 한다.
            if (e.Delta > 0 ? scroll.VerticalOffset > 0 : scroll.VerticalOffset < scroll.ScrollableHeight) return;
            e.Handled = true;
            _w.TaskScroll.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
        };
        _donePanel.Child = new DockPanel { Children = { top, scroll } };
        scroll.ScrollToVerticalOffset(offset);
    }

    static string DayName(DateTime day) =>
        day == DateTime.Today ? "오늘" : day == DateTime.Today.AddDays(-1) ? "어제" : day.Year == DateTime.Today.Year ? $"{day:M월 d일}" : $"{day:yyyy년 M월 d일}";

    UIElement DoneRow(DoneTask done)
    {
        var row = new Grid { Tag = done, MinHeight = 28 };
        foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto }) row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var check = Label("\uE930", 14, "NoteAccent");
        check.FontFamily = (FontFamily)Application.Current.FindResource("Icons");
        row.Children.Add(check);
        var text = RichText(done, "NoteSub");
        text.Margin = new Thickness(8, 4, 4, 4);
        Put(row, text, 1);
        Put(row, Icon("\uE7A7", "할 일로 되돌리기", () => Restore(done), 12), 2);
        Put(row, Icon("\uE711", "기록 지우기", () => { _note.Done.Remove(done); AfterDoneRemoved(); }, 10), 3);
        return row;
    }

    void ClearDone()
    {
        if (!Confirm("완료한 업무를 모두 지울까요?")) return;
        _note.Done.Clear();
        AfterDoneRemoved();
    }

    internal void AddTask()
    {
        var task = new TaskItem();
        _note.Tasks!.Add(task);
        var row = TaskRow(task);
        _taskRows!.Children.Add(row);
        Renumber();
        Changed();
        FocusField(row);
    }

    internal void MoveTask(int from, int to)
    {
        var tasks = _note.Tasks!;
        if (from == to || to < 0 || to >= tasks.Count) return;
        var task = tasks[from];
        tasks.RemoveAt(from);
        tasks.Insert(to, task);
        var row = _taskRows!.Children[from];
        _taskRows.Children.RemoveAt(from);
        _taskRows.Children.Insert(to, row);
        Renumber();
        Changed();
    }

    internal void BeginDrag(int index) => _dragRow = (Grid)_taskRows!.Children[index];

    /// <summary>끌고 있는 줄을 세로 위치에 맞는 순서로 옮긴다.</summary>
    internal void DragTo(double y)
    {
        var rows = _taskRows!.Children.Cast<FrameworkElement>().ToList();
        int from = rows.IndexOf(_dragRow!);
        // 다른 줄의 가운데를 넘었을 때만 바꿔서 높이가 다른 줄 사이에서 떨리지 않게 한다.
        int to = rows.Where(r => r != _dragRow).Count(r => r.TranslatePoint(new Point(0, r.ActualHeight / 2), _taskRows).Y < y);
        if (to == from) return;
        MoveTask(from, to);
        _taskRows.UpdateLayout();
        _dragRow!.BringIntoView();
    }

    internal void EndDrag()
    {
        if (_dragRow != null) _dragRow.Opacity = 1;
        _dragRow = null;
    }

    void Renumber()
    {
        int n = 1;
        foreach (Grid row in _taskRows!.Children) ((TextBlock)((Border)row.Children[0]).Child).Text = $"{n++}";
    }

    // ---- 일정표 ----

    UIElement BuildSchedule(List<ScheduleYear> years)
    {
        var cards = new StackPanel();
        _carried.Clear();
        foreach (var y in years.OrderBy(y => y.Year)) cards.Children.Add(YearCard(y));
        ShowCarried();
        return Section(BlockFlow.Schedule, "일정표", new[] { Icon("\uE710", "연도 추가", AddYear), Icon("\uE74D", "일정표 전체 삭제", RemoveSchedule, 12) }, cards);
    }

    internal void AddYear()
    {
        var years = _note.Schedule!;
        int year = years.Count == 0 ? DateTime.Today.Year : years.Max(y => y.Year) + 1;
        years.Add(new ScheduleYear { Year = year });
        Build();
        Changed();
    }

    UIElement YearCard(ScheduleYear year)
    {
        var rows = new StackPanel();
        void Sort(UIElement? focus)
        {
            year.Sort();
            var ordered = rows.Children.Cast<Grid>().OrderBy(r => year.Items.IndexOf((ScheduleItem)r.Tag)).ToList();
            if (ordered.SequenceEqual(rows.Children.Cast<Grid>())) return;
            rows.Children.Clear();
            foreach (var r in ordered) rows.Children.Add(r);
            focus?.Focus();
        }
        void Add()
        {
            var item = new ScheduleItem();
            year.Items.Add(item);
            var row = ScheduleRow(year, item, rows, Sort);
            rows.Children.Add(row);
            Changed();
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { row.BringIntoView(); row.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); });
        }

        foreach (var item in year.Items) rows.Children.Add(ScheduleRow(year, item, rows, Sort));

        var used = _note.Schedule!.Where(y => y != year).Select(y => y.Year).ToHashSet();
        int first = Math.Min(year.Year, DateTime.Today.Year) - 5, last = Math.Max(year.Year, DateTime.Today.Year) + 10;
        var pick = Combo("연도", Enumerable.Range(first, last - first + 1).Where(y => !used.Contains(y)), "{0}년", year.Year);
        pick.Width = 82 * Math.Max(1, Scale);
        pick.Margin = new Thickness(-7, 0, 0, 0);
        OnPicked(pick, () =>
        {
            int old = year.Year;
            year.Year = (int)((ComboBoxItem)pick.SelectedItem).Tag;
            foreach (var i in year.Items)
            {
                int days = i.Days(old);
                if (i.IsRange) i.EndYear += year.Year - old; // 연속 일정은 종료일도 같은 만큼 옮긴다.
                if (i.Month > 0) i.Day = Math.Min(i.Day, DateTime.DaysInMonth(year.Year, i.Month));
                i.FixEnd(year.Year, days);
            }
            year.Sort();
            Build(); // 연도 순서와 2월의 날짜 수가 달라질 수 있다.
            Changed();
        });

        var top = new DockPanel { LastChildFill = false };
        top.Children.Add(pick);
        top.Children.Add(Right(Icon("\uE711", "연도 삭제", () =>
        {
            if (year.Items.Count > 0 && !Confirm($"{year.Year}년 일정을 삭제할까요?")) return;
            _note.Schedule!.Remove(year);
            Build();
            Changed();
        }, 10)));
        top.Children.Add(Right(Icon("\uE710", "일정 추가", Add)));
        var carried = _carried[year] = new StackPanel();
        return new StackPanel { Margin = new Thickness(0, 0, 0, 4), Children = { top, carried, rows } };
    }

    /// <summary>해를 넘기는 일정을 다음 연도 칸에도 보여 준다. 저장된 일정은 시작 연도에 하나뿐이다.</summary>
    void ShowCarried()
    {
        if (_note.Schedule == null) return;
        foreach (var (year, panel) in _carried)
        {
            panel.Children.Clear();
            var items = from y in _note.Schedule
                        where y.Year < year.Year
                        from i in y.Items
                        where i.Start(y.Year) != null && i.End?.Year >= year.Year
                        orderby i.End, i.Start(y.Year)
                        select (y.Year, i);
            foreach (var (from, item) in items) panel.Children.Add(CarriedRow(from, year.Year, item));
        }
    }

    UIElement CarriedRow(int from, int year, ScheduleItem item)
    {
        var end = item.End!.Value;
        var until = Label($"↳ {(end.Year > year ? $"{end.Year}년 " : "")}{end.Month}월 {end.Day}일까지", 13, "NoteAccent");
        until.FontWeight = FontWeights.SemiBold;
        var origin = Label($"{from}년부터", 11, "NoteSub");
        origin.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(origin, 2);
        var text = RichText(item, item.Text == "" ? "NoteSub" : "NoteFg");
        if (item.Text == "") text.Text = "일정 내용";
        text.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(text, 1);
        var back = new Rectangle { RadiusX = 10, RadiusY = 10, StrokeThickness = 1, StrokeDashArray = { 4, 3 } };
        back.SetResourceReference(Shape.FillProperty, "NoteItem");
        back.SetResourceReference(Shape.StrokeProperty, "NoteAccent");
        var line = new Grid { Margin = new Thickness(9, 7, 9, 8), Children = { until, text, origin } };
        foreach (var width in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) line.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var row = new Grid
        {
            Margin = new Thickness(0, 0, 0, 5), Cursor = Cursors.Hand, ToolTip = $"{from}년 일정에서 이어집니다. 누르면 원래 일정으로 갑니다.",
            Children = { back, line },
        };
        AutomationProperties.SetName(row, $"{until.Text} {item.Text}");
        row.MouseLeftButtonUp += (_, e) => { GoTo(item); e.Handled = true; };
        return row;
    }

    /// <summary>일정의 원래 줄을 보이게 하고 내용에 커서를 둔다.</summary>
    internal void GoTo(ScheduleItem item)
    {
        var row = _carried.Values.Select(p => (StackPanel)((StackPanel)p.Parent).Children[2]).SelectMany(p => p.Children.Cast<Grid>()).FirstOrDefault(g => g.Tag == item);
        if (row != null) FocusField(row);
    }

    const int NextYear = 13; // 종료 월 목록의 '다음 해로'

    /// <summary>
    /// 일정 한 줄. 하루짜리는 날짜와 내용이 한 줄에 놓이고,
    /// 연속 일정은 첫 줄에 시작일부터 종료일까지, 둘째 줄에 내용이 놓인다.
    /// </summary>
    Grid ScheduleRow(ScheduleYear year, ScheduleItem item, StackPanel rows, Action<UIElement?> sort)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 5), Tag = item };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 80 * Scale });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { MinHeight = 34 });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        ComboBox month = DateCombo("월", "월"), day = DateCombo("일", "일");
        ComboBox endYear = DateCombo("종료 연도", "연도"), endMonth = DateCombo("종료 월", "월"), endDay = DateCombo("종료 일", "일");
        var text = Field(item, "일정 내용", null);

        var days = new TextBlock { FontSize = 11 * Scale, VerticalAlignment = VerticalAlignment.Center };
        days.SetResourceReference(TextBlock.ForegroundProperty, "NoteAccent");
        var badge = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = days };
        badge.SetResourceReference(Border.BackgroundProperty, "NoteItem");

        var tilde = new TextBlock { Text = "~", FontSize = 13 * Scale, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };
        tilde.SetResourceReference(TextBlock.ForegroundProperty, "NoteAccent");
        var from = new StackPanel { Orientation = Orientation.Horizontal, Children = { month, day, tilde } };
        var to = new StackPanel { Orientation = Orientation.Horizontal, Children = { endYear, endMonth, endDay } };
        // 메모가 아주 좁으면 종료일이 다음 줄로 넘어간다.
        var dates = new WrapPanel { Margin = new Thickness(5, 3, 0, 3), VerticalAlignment = VerticalAlignment.Top, Children = { from, to, badge } };

        const double buttons = 24;
        // 며칠간 표시는 날짜 옆에 자리가 있을 때만 보인다. 그 때문에 줄이 늘어나지 않게 한다.
        void FitBadge()
        {
            badge.Visibility = Visibility.Collapsed;
            if (item.Days(year.Year) == 0) return;
            badge.Visibility = Visibility.Visible;
            if (row.ActualWidth == 0) return;
            foreach (var e in new UIElement[] { from, to, badge }) e.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double room = row.ActualWidth - buttons * 2 - dates.Margin.Left;
            double both = from.DesiredSize.Width + to.DesiredSize.Width;
            if (both <= room && both + badge.DesiredSize.Width > room) badge.Visibility = Visibility.Collapsed;
        }
        // 글자를 키워 한 줄에 내용 자리가 모자라면, 연속 일정처럼 내용을 둘째 줄에 놓는다.
        void Place()
        {
            bool range = item.IsRange, two = range || (row.ActualWidth > 0 && row.ActualWidth < buttons * 2 + 170 * Scale);
            Grid.SetColumnSpan(dates, two ? 2 : 1);
            Grid.SetRow(text, two ? 1 : 0);
            Grid.SetColumn(text, two ? 0 : 1);
            Grid.SetColumnSpan(text, two ? 4 : 1);
            text.Margin = two ? new Thickness(4, -4, 8, 4) : new Thickness(0, 5 + Lower, 0, 5);
        }
        row.SizeChanged += (_, e) => { if (e.WidthChanged) { Place(); FitBadge(); } };

        bool filling = false;
        // 고를 수 있는 날짜와 배치를 지금 값에 맞춘다.
        void Refresh()
        {
            filling = true;
            bool range = item.IsRange;
            Fill(month, Enumerable.Range(1, 12), "{0}월", item.Month);
            Fill(day, Enumerable.Range(1, DaysIn(year, item)), "{0}일", item.Day);
            if (range)
            {
                // 종료일은 시작일 다음 날부터 고를 수 있다.
                var min = item.Start(year.Year)?.AddDays(1) ?? new DateTime(year.Year, 1, 1);
                Fill(endYear, Enumerable.Range(min.Year, Math.Max(item.EndYear, year.Year + 10) - min.Year + 1), "{0}년", item.EndYear);
                int m = item.EndYear == min.Year ? min.Month : 1;
                Fill(endMonth, Enumerable.Range(m, 13 - m), "{0}월", item.EndMonth);
                if (item.EndYear == year.Year) endMonth.Items.Add(new ComboBoxItem { Content = "다음 해로", Tag = NextYear });
                int last = item.EndMonth == 0 ? 31 : DateTime.DaysInMonth(item.EndYear, item.EndMonth);
                int d = item.EndYear == min.Year && item.EndMonth == min.Month ? min.Day : 1;
                Fill(endDay, Enumerable.Range(d, last - d + 1), "{0}일", item.EndDay);
            }
            days.Text = $"{item.Days(year.Year)}일간";
            tilde.Visibility = to.Visibility = range ? Visibility.Visible : Visibility.Collapsed;
            endYear.Visibility = item.EndYear != year.Year ? Visibility.Visible : Visibility.Collapsed; // 연도는 해를 넘길 때만 보인다.
            Place();
            FitBadge();
            filling = false;
        }
        void Pick(ComboBox c, Action<int> set) => OnPicked(c, () =>
        {
            if (filling) return;
            // 시작일을 옮길 때만 기간을 유지한다. 종료일은 고른 대로 두고, 너무 이르면 시작 다음 날로 한다.
            int before = c == month || c == day ? item.Days(year.Year) : 0;
            set((int)((ComboBoxItem)c.SelectedItem).Tag);
            item.FixEnd(year.Year, before);
            Refresh();
            sort(c);
            Changed();
        });
        // 예: 31일에서 2월로 바꾸면 28일이나 29일
        Pick(month, v => { item.Month = v; item.Day = Math.Min(item.Day, DaysIn(year, item)); });
        Pick(day, v => item.Day = v);
        Pick(endYear, v =>
        {
            // 다음 해로 넘기면 보통 연초에 끝나므로 1월 1일부터 고르게 한다.
            if (item.EndYear == year.Year && v > year.Year) (item.EndMonth, item.EndDay) = (1, 1);
            item.EndYear = v;
        });
        Pick(endMonth, v =>
        {
            if (v == NextYear) { (item.EndYear, item.EndMonth, item.EndDay) = (item.EndYear + 1, 1, 1); return; }
            item.EndMonth = v; 
            item.EndDay = Math.Min(item.EndDay, DateTime.DaysInMonth(item.EndYear, v));
        });
        Pick(endDay, v => item.EndDay = v);

        row.Children.Add(dates);
        FirstLine(text);
        Put(row, text, 1);
        Button toggle = null!;
        void ShowToggle()
        {
            toggle.ToolTip = item.IsRange ? "하루 일정으로 바꾸기" : "연속 일정으로 바꾸기";
            if (item.IsRange) toggle.SetResourceReference(Control.BackgroundProperty, "NoteItem");
            else toggle.ClearValue(Control.BackgroundProperty);
        }
        toggle = Icon("⇥", "", () =>
        {
            item.SetRange(year.Year, !item.IsRange);
            ShowToggle();
            Refresh();
            sort(toggle);
            Changed();
        }, 15);
        toggle.FontFamily = new FontFamily("Segoe UI Symbol"); // 아이콘 글꼴에는 없는 글자
        toggle.Width = buttons;
        ShowToggle();
        Put(row, FirstLine(toggle), 2);
        var delete = Icon("\uE711", "일정 삭제", () =>
        {
            year.Items.Remove(item);
            rows.Children.Remove(row);
            Changed();
        }, 10);
        delete.Width = buttons;
        Put(row, FirstLine(delete), 3);
        Back(row, filled: false);
        Refresh();
        return row;
    }

    static int DaysIn(ScheduleYear year, ScheduleItem item) => item.Month == 0 ? 31 : DateTime.DaysInMonth(year.Year, item.Month);

    // ---- 기념일 ----

    UIElement BuildAnniversaries(List<Anniversary> items)
    {
        _anniversaryRows = new StackPanel();
        foreach (var a in items) _anniversaryRows.Children.Add(AnniversaryRow(a));
        SortAnniversaries();
        return Section(BlockFlow.Anniversaries, "기념일", new[] { Icon("\uE710", "기념일 추가", AddAnniversary), Icon("\uE74D", "기념일 전체 삭제", RemoveAnniversaries, 12) }, _anniversaryRows);
    }

    internal void AddAnniversary()
    {
        var item = new Anniversary();
        _note.Anniversaries!.Add(item);
        var row = AnniversaryRow(item);
        _anniversaryRows!.Children.Add(row);
        Changed();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { row.BringIntoView(); row.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); });
    }

    /// <summary>가까운 날이 위로 오게 한다. 날짜를 다 고르지 않은 것은 맨 아래에 둔다.</summary>
    void SortAnniversaries()
    {
        var sorted = _note.Anniversaries!.OrderBy(a => a.Next(Core.Today()) ?? DateTime.MaxValue).ToList();
        _note.Anniversaries = sorted;
        var rows = _anniversaryRows!.Children.Cast<Grid>().ToList();
        var ordered = rows.OrderBy(r => sorted.IndexOf((Anniversary)r.Tag)).ToList();
        if (ordered.SequenceEqual(rows)) return;
        var focus = _w.IsActive ? Keyboard.FocusedElement as UIElement : null;
        _anniversaryRows.Children.Clear();
        foreach (var r in ordered) _anniversaryRows.Children.Add(r);
        if (focus != null && ordered.Any(r => r.IsAncestorOf(focus))) focus.Focus();
    }

    /// <summary>날짜가 바뀌었을 때 남은 날과 '오늘', '어제' 표시를 고친다.</summary>
    internal void NewDay()
    {
        if (_note.Tasks != null) ShowDone();
        if (_anniversaryRows == null) return;
        SortAnniversaries();
        foreach (Grid row in _anniversaryRows.Children) ((Action)row.Resources["Refresh"])();
    }

    /// <summary>기념일 한 줄. 메모가 좁으면 이름이 둘째 줄로 내려간다.</summary>
    Grid AnniversaryRow(Anniversary item)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 5), Tag = item };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 80 * Scale });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < 3; i++) row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { MinHeight = 34 });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        ComboBox month = DateCombo("기념일 월", "월"), day = DateCombo("기념일 일", "일");
        var dates = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(5, 3, 0, 3), VerticalAlignment = VerticalAlignment.Top, Children = { month, day } };
        var text = Field(item, "기념일 이름", null);
        FirstLine(text);

        // 시작 연도는 꼭 넣지 않아도 되므로, 비어 있으면 그 줄을 쓰는 동안에만 '+주년'을 보여 준다.
        var year = DateCombo("시작 연도", "");
        (year.Opacity, year.IsTabStop, year.IsHitTestVisible) = (0, false, false);
        Button since = null!;
        since = Icon("", "시작 연도를 넣어 몇 주년인지 표시", () =>
        {
            FillYears();
            year.IsDropDownOpen = true;
        }, 11.5 * Scale);
        since.FontFamily = (FontFamily)Application.Current.FindResource("TextFont");
        (since.Width, since.Height, since.Padding) = (double.NaN, 26 + Drop * 2, new Thickness(3, 0, 3, 0));
        since.SetResourceReference(Control.ForegroundProperty, "NoteSub");
        var sinceArea = new Grid { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 2, 0), Children = { year, since } };

        var left = new TextBlock { FontSize = 12 * Scale, FontWeight = FontWeights.SemiBold };
        var pill = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 1, 7, 2), Margin = new Thickness(0, 7, 0, 3), VerticalAlignment = VerticalAlignment.Top, Child = left };

        bool filling = false;
        void FillYears()
        {
            filling = true;
            int now = Core.Today().Year;
            Fill(year, new[] { 0 }.Concat(Enumerable.Range(0, 122).Select(i => now + 1 - i)), "{0}년", item.StartYear);
            ((ComboBoxItem)year.Items[0]).Content = "연도 없음";
            filling = false;
        }
        void ShowSince() => sinceArea.Visibility =
            item.StartYear > 0 || row.IsMouseOver || row.IsKeyboardFocusWithin || year.IsDropDownOpen ? Visibility.Visible : Visibility.Hidden;
        void Refresh()
        {
            filling = true;
            Fill(month, Enumerable.Range(1, 12), "{0}월", item.Month);
            Fill(day, Enumerable.Range(1, item.Month == 0 ? 31 : DateTime.DaysInMonth(2024, item.Month)), "{0}일", item.Day); // 2월은 29일까지
            filling = false;
            var next = item.Next(Core.Today());
            int years = next == null ? 0 : next.Value.Year - item.StartYear;
            since.Content = item.StartYear == 0 ? "+주년" : years > 0 ? $"{years}주년" : $"{item.StartYear}년";
            since.ToolTip = item.StartYear == 0 ? "시작 연도를 넣어 몇 주년인지 표시" : $"{item.StartYear}년부터 (눌러서 바꾸기)";
            pill.Visibility = next == null ? Visibility.Collapsed : Visibility.Visible;
            int days = next == null ? 0 : (next.Value - Core.Today()).Days;
            left.Text = days == 0 ? "오늘" : $"D-{days}";
            pill.ToolTip = next == null ? null : $"{next:yyyy년 M월 d일}";
            pill.SetResourceReference(Border.BackgroundProperty, days == 0 ? "NotePill" : "NoteItem");
            left.SetResourceReference(TextBlock.ForegroundProperty, days == 0 ? "NotePillFg" : "NoteAccent");
            ShowSince();
        }
        void Pick(ComboBox c, Action<int> set) => OnPicked(c, () =>
        {
            if (filling) return;
            set((int)((ComboBoxItem)c.SelectedItem).Tag);
            Refresh();
            SortAnniversaries();
            Changed();
        });
        Pick(month, v => { item.Month = v; item.Day = Math.Min(item.Day, DateTime.DaysInMonth(2024, v)); });
        Pick(day, v => item.Day = v);
        Pick(year, v => item.StartYear = v);
        year.DropDownClosed += (_, _) => ShowSince();
        row.MouseEnter += (_, _) => ShowSince();
        row.MouseLeave += (_, _) => ShowSince();
        row.IsKeyboardFocusWithinChanged += (_, _) => ShowSince();
        row.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged) return;
            bool narrow = row.ActualWidth < 270 * Scale;
            Grid.SetRow(text, narrow ? 1 : 0);
            Grid.SetColumn(text, narrow ? 0 : 1);
            // 글자를 아주 크게 하면 주년과 D-day가 날짜 옆에 함께 들어가지 않아 주년을 둘째 줄로 내린다.
            bool tight = row.ActualWidth < 175 * Scale;
            Grid.SetRow(sinceArea, tight ? 1 : 0);
            Grid.SetColumnSpan(sinceArea, tight ? 3 : 1);
            sinceArea.HorizontalAlignment = HorizontalAlignment.Right;
            sinceArea.Margin = tight ? new Thickness(0, -4, 8, 0) : new Thickness(0, 4, 2, 0);
            Grid.SetColumnSpan(text, tight ? 2 : narrow ? 5 : 1);
            text.Margin = narrow ? new Thickness(4, -4, 8, 4) : new Thickness(0, 5 + Lower, 0, 5);
        };

        row.Children.Add(dates);
        Put(row, text, 1);
        Put(row, sinceArea, 2);
        Put(row, pill, 3);
        var delete = FirstLine(Icon("\uE711", "기념일 삭제", () =>
        {
            _note.Anniversaries!.Remove(item);
            _anniversaryRows!.Children.Remove(row);
            Changed();
        }, 10));
        delete.Width = 24;
        Put(row, delete, 4);
        Back(row, filled: false);
        row.Resources["Refresh"] = (Action)Refresh;
        Refresh();
        return row;
    }

    // ---- 공통 부품 ----

    /// <summary>글이 여러 줄이어도 첫 줄 옆에 놓이게 한다.</summary>
    T FirstLine<T>(T element) where T : FrameworkElement
    {
        element.VerticalAlignment = VerticalAlignment.Top;
        element.Margin = element is RichField ? new Thickness(0, 5 + Lower, 0, 5) : new Thickness(0, 4 + Drop, 0, 0);
        return element;
    }

    TextBlock Label(string text, double size, string color)
    {
        var t = new TextBlock { Text = text, FontSize = size * Scale, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, color);
        return t;
    }

    /// <summary>서식을 살려 보여 주기만 하는 글.</summary>
    TextBlock RichText(RichLine line, string color)
    {
        var text = Label("", 13, color);
        text.TextWrapping = TextWrapping.Wrap;
        foreach (var s in line.GetSpans())
        {
            var run = new Run(s.Text) { FontWeight = s.Bold ? FontWeights.Bold : FontWeights.Normal, FontStyle = s.Italic ? FontStyles.Italic : FontStyles.Normal };
            if (s.Underline) run.TextDecorations.Add(TextDecorations.Underline);
            if (s.Strike) run.TextDecorations.Add(TextDecorations.Strikethrough);
            text.Inlines.Add(run);
        }
        return text;
    }

    UIElement Section(string block, string title, IEnumerable<Button> buttons, UIElement content, UIElement? beside = null)
    {
        var name = new TextBlock { Text = title, FontSize = 13.5 * Scale, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        name.SetResourceReference(TextBlock.ForegroundProperty, "NoteAccent");
        var grip = new TextBlock { Text = "\uE76F", FontFamily = (FontFamily)Application.Current.FindResource("Icons"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 6, 0) };
        grip.SetResourceReference(TextBlock.ForegroundProperty, "NoteAccent");
        var left = new StackPanel { Orientation = Orientation.Horizontal, Children = { grip, name } };
        if (beside != null) left.Children.Add(beside);
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var b in buttons) right.Children.Add(b);
        var header = new Grid
        {
            Height = Math.Max(32, 22 * Scale), Margin = new Thickness(1, 0, 0, 0), Background = Brushes.Transparent, Cursor = Cursors.SizeAll,
            ToolTip = "끌어서 전체 이동", Children = { left, right },
        };
        right.Cursor = Cursors.Arrow;
        _w.Flow.MakeDraggable(header, block);
        return new StackPanel { Margin = new Thickness(15, 2, 13, 6), Children = { header, content } };
    }

    /// <summary>한 줄의 둥근 바탕. 업무는 옅은 색으로 채우고 일정은 테두리만 그린다.</summary>
    static void Back(Grid row, bool filled)
    {
        var back = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(filled ? 0 : 1), IsHitTestVisible = false };
        back.SetResourceReference(filled ? Border.BackgroundProperty : Border.BorderBrushProperty, filled ? "NoteItem" : "NoteLine");
        Grid.SetColumnSpan(back, row.ColumnDefinitions.Count);
        Grid.SetRowSpan(back, Math.Max(1, row.RowDefinitions.Count));
        Panel.SetZIndex(back, -1);
        row.Children.Add(back);
    }

    /// <summary>고정 폭 칸들, 내용 칸, 삭제 버튼 칸으로 된 한 줄.</summary>
    static Grid Row(params double[] widths)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 5), MinHeight = 34 };
        foreach (var w in widths) row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        return row;
    }

    static void Put(Grid row, UIElement element, int column) { Grid.SetColumn(element, column); row.Children.Add(element); }

    static Button Right(Button b) { DockPanel.SetDock(b, Dock.Right); return b; }

    static Button Icon(string glyph, string tip, Action click, double size = 14)
    {
        var b = new Button { Style = (Style)Application.Current.FindResource("IconButton"), Content = glyph, ToolTip = tip, FontSize = size, Width = 26, Height = 26 };
        b.SetResourceReference(Control.ForegroundProperty, "NoteAccent");
        b.Click += (_, _) => click();
        return b;
    }

    RichField Field(RichLine line, string name, Action? enter)
    {
        var t = new RichField(line.GetSpans()) { Style = (Style)Application.Current.FindResource("NoteRichField"), Tag = name, FontSize = 13 * Scale };
        AutomationProperties.SetName(t, name);
        t.TextChanged += (_, _) => { line.SetSpans(t.GetSpans()); Changed(); };
        if (enter != null) t.KeyDown += (_, e) => { if (e.Key == Key.Enter) { enter(); e.Handled = true; } };
        return t;
    }

    void FocusField(Grid row) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        row.BringIntoView();
        row.Children.OfType<RichField>().First().Focus();
    });

    ComboBox Combo(string name, IEnumerable<int> values, string format, int selected)
    {
        var c = new ComboBox { Style = (Style)Application.Current.FindResource("NoteCombo"), Tag = name, FontSize = 13 * Scale };
        AutomationProperties.SetName(c, name);
        Fill(c, values, format, selected);
        return c;
    }

    ComboBox DateCombo(string name, string hint)
    {
        var c = new ComboBox { Style = (Style)Application.Current.FindResource("DateCombo"), Tag = hint, FontSize = 13 * Scale, MinHeight = 28 + Drop * 2 };
        AutomationProperties.SetName(c, name);
        return c;
    }

    static void Fill(ComboBox c, IEnumerable<int> values, string format, int selected)
    {
        c.Items.Clear();
        foreach (var v in values)
        {
            var item = new ComboBoxItem { Content = string.Format(format, v), Tag = v };
            c.Items.Add(item);
            if (v == selected) c.SelectedItem = item;
        }
    }

    /// <summary>사용자가 고르기를 마쳤을 때 한 번 실행한다. 목록이 열려 있는 동안에는 줄을 옮기지 않는다.</summary>
    static void OnPicked(ComboBox c, Action action)
    {
        object? last = (c.SelectedItem as ComboBoxItem)?.Tag;
        void Check()
        {
            var now = (c.SelectedItem as ComboBoxItem)?.Tag;
            if (now == null || Equals(now, last)) return;
            last = now;
            action();
        }
        c.SelectionChanged += (_, _) => { if (!c.IsDropDownOpen) Check(); };
        c.DropDownClosed += (_, _) => Check();
    }
}
