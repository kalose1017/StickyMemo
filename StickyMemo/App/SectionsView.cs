using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace StickyMemo;

/// <summary>메모 안의 작업 항목과 일정표를 만든다. 놓이는 순서는 BlockFlow가 정한다.</summary>
class SectionsView
{
    readonly NoteWindow _w;
    readonly Note _note;
    StackPanel? _taskRows;
    Grid? _dragRow;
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

    void Build()
    {
        _taskRows = null;
        Show(_w.TaskScroll, _note.Tasks == null ? null : BuildTasks(_note.Tasks));
        Show(_w.ScheduleScroll, _note.Schedule == null ? null : BuildSchedule(_note.Schedule));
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

    bool Confirm(string question)
    {
        if (!Core.Settings.ConfirmDelete) return true;
        return new ConfirmWindow(question, "안에 적은 내용도 함께 삭제됩니다.", false) { Owner = _w }.ShowDialog() == true;
    }

    void RemoveTasks()
    {
        if (_note.Tasks!.Any(t => t.Text.Trim() != "") && !Confirm("작업 항목을 삭제할까요?")) return;
        _note.Tasks = null;
        Build();
        Changed();
    }

    void RemoveSchedule()
    {
        if (_note.Schedule!.Any(y => y.Items.Count > 0) && !Confirm("일정표를 삭제할까요?")) return;
        _note.Schedule = null;
        Build();
        Changed();
    }

    // ---- 작업 항목 ----

    UIElement BuildTasks(List<TaskItem> tasks)
    {
        _taskRows = new StackPanel { Background = Brushes.Transparent };
        foreach (var t in tasks) _taskRows.Children.Add(TaskRow(t));
        Renumber();
        _taskRows.MouseMove += (_, e) => { if (_dragRow != null) DragTo(e.GetPosition(_taskRows).Y); };
        _taskRows.MouseLeftButtonUp += (_, _) => _taskRows.ReleaseMouseCapture();
        _taskRows.LostMouseCapture += (_, _) => EndDrag();

        return Section(BlockFlow.Tasks, "작업 항목", new[] { Icon("\uE710", "작업 추가", AddTask), Icon("\uE74D", "작업 항목 전체 삭제", RemoveTasks, 12) }, _taskRows);
    }

    Grid TaskRow(TaskItem task)
    {
        var row = Row(28);
        row.Tag = task;
        var number = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        number.SetResourceReference(TextBlock.ForegroundProperty, "NoteAccent");
        var badge = new Border { Background = Brushes.Transparent, Child = number, Cursor = Cursors.SizeNS, ToolTip = "끌어서 순서 변경 (Alt+↑/↓)" };
        var grip = new TextBlock { Text = "\uE784", FontFamily = (FontFamily)Application.Current.FindResource("Icons"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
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
        row.Children.Add(badge);

        var text = Field(task, "작업 내용", AddTask);
        text.PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Alt || e.SystemKey is not (Key.Up or Key.Down)) return;
            int i = _note.Tasks!.IndexOf(task);
            MoveTask(i, i + (e.SystemKey == Key.Up ? -1 : 1));
            text.Focus();
            e.Handled = true;
        };
        Put(row, text, 1);
        Put(row, Icon("\uE711", "작업 삭제", () =>
        {
            _note.Tasks!.Remove(task);
            _taskRows!.Children.Remove(row);
            Renumber();
            Changed();
        }, 10), 2);
        Put(row, gripArea, 3);
        Back(row, filled: true);
        return row;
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
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { row.BringIntoView(); row.Children[0].Focus(); });
        }

        foreach (var item in year.Items) rows.Children.Add(ScheduleRow(year, item, rows, Sort));

        var used = _note.Schedule!.Where(y => y != year).Select(y => y.Year).ToHashSet();
        int first = Math.Min(year.Year, DateTime.Today.Year) - 5, last = Math.Max(year.Year, DateTime.Today.Year) + 10;
        var pick = Combo("연도", Enumerable.Range(first, last - first + 1).Where(y => !used.Contains(y)), "{0}년", year.Year);
        pick.Width = 82;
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
        TextBlock Label(string text, double size, string color)
        {
            var t = new TextBlock { Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center };
            t.SetResourceReference(TextBlock.ForegroundProperty, color);
            return t;
        }
        var end = item.End!.Value;
        var until = Label($"↳ {(end.Year > year ? $"{end.Year}년 " : "")}{end.Month}월 {end.Day}일까지", 13, "NoteAccent");
        until.FontWeight = FontWeights.SemiBold;
        var origin = Label($"{from}년부터", 11, "NoteSub");
        DockPanel.SetDock(origin, Dock.Right);
        var text = Label("", 13, item.Text == "" ? "NoteSub" : "NoteFg");
        text.TextWrapping = TextWrapping.Wrap;
        if (item.Text == "") text.Text = "일정 내용";
        else foreach (var s in item.GetSpans())
        {
            var run = new Run(s.Text) { FontWeight = s.Bold ? FontWeights.Bold : FontWeights.Normal, FontStyle = s.Italic ? FontStyles.Italic : FontStyles.Normal };
            if (s.Underline) run.TextDecorations.Add(TextDecorations.Underline);
            if (s.Strike) run.TextDecorations.Add(TextDecorations.Strikethrough);
            text.Inlines.Add(run);
        }
        var back = new Rectangle { RadiusX = 10, RadiusY = 10, StrokeThickness = 1, StrokeDashArray = { 4, 3 } };
        back.SetResourceReference(Shape.FillProperty, "NoteItem");
        back.SetResourceReference(Shape.StrokeProperty, "NoteAccent");
        var row = new Grid
        {
            Margin = new Thickness(0, 0, 0, 5), Cursor = Cursors.Hand, ToolTip = $"{from}년 일정에서 이어집니다. 누르면 원래 일정으로 갑니다.",
            Children = { back, new StackPanel { Margin = new Thickness(9, 6, 9, 7), Children = { new DockPanel { Children = { origin, until } }, text } } },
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

    /// <summary>
    /// 일정 한 줄. 하루짜리는 날짜와 내용이 한 줄에 놓이고,
    /// 연속 일정은 시작일과 기간, 종료일, 내용이 위아래로 놓인다.
    /// </summary>
    Grid ScheduleRow(ScheduleYear year, ScheduleItem item, StackPanel rows, Action<UIElement?> sort)
    {
        var row = Row(56, 54);
        row.Tag = item;
        row.RowDefinitions.Add(new RowDefinition { MinHeight = 34 });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        ComboBox month = Combo("월", Array.Empty<int>(), "", 0), day = Combo("일", Array.Empty<int>(), "", 0);
        ComboBox endYear = Combo("종료 연도", Array.Empty<int>(), "", 0), endMonth = Combo("종료 월", Array.Empty<int>(), "", 0), endDay = Combo("종료 일", Array.Empty<int>(), "", 0);
        (endYear.Width, endMonth.Width, endDay.Width) = (78, 56, 54);
        (endMonth.Tag, endDay.Tag) = ("월", "일");
        var text = Field(item, "일정 내용", null);

        var days = new TextBlock { FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        days.SetResourceReference(TextBlock.ForegroundProperty, "NoteAccent");
        var badge = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(2, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Child = days };
        badge.SetResourceReference(Border.BackgroundProperty, "NoteItem");

        var tilde = new TextBlock { Text = "~", FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        tilde.SetResourceReference(TextBlock.ForegroundProperty, "NoteAccent");
        var end = new StackPanel { Orientation = Orientation.Horizontal, Children = { tilde, endYear, endMonth, endDay } };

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
                int last = item.EndMonth == 0 ? 31 : DateTime.DaysInMonth(item.EndYear, item.EndMonth);
                int d = item.EndYear == min.Year && item.EndMonth == min.Month ? min.Day : 1;
                Fill(endDay, Enumerable.Range(d, last - d + 1), "{0}일", item.EndDay);
            }
            int count = item.Days(year.Year);
            days.Text = $"{count}일간";
            badge.Visibility = range && count > 0 ? Visibility.Visible : Visibility.Collapsed;
            end.Visibility = range ? Visibility.Visible : Visibility.Collapsed;
            Grid.SetRow(text, range ? 2 : 0);
            Grid.SetColumn(text, range ? 0 : 2);
            Grid.SetColumnSpan(text, range ? 5 : 1);
            text.Margin = range ? new Thickness(4, 0, 8, 4) : new Thickness();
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
        Pick(endMonth, v => { item.EndMonth = v; item.EndDay = Math.Min(item.EndDay, DateTime.DaysInMonth(item.EndYear, v)); });
        Pick(endDay, v => item.EndDay = v);

        row.Children.Add(month);
        Put(row, day, 1);
        Put(row, text, 2);
        Put(row, badge, 2);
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
        ShowToggle();
        Put(row, toggle, 3);
        Put(row, Icon("\uE711", "일정 삭제", () =>
        {
            year.Items.Remove(item);
            rows.Children.Remove(row);
            Changed();
        }, 10), 4);
        Grid.SetRow(end, 1);
        Grid.SetColumnSpan(end, 5);
        row.Children.Add(end);
        Back(row, filled: false);
        Refresh();
        return row;
    }

    static int DaysIn(ScheduleYear year, ScheduleItem item) => item.Month == 0 ? 31 : DateTime.DaysInMonth(year.Year, item.Month);

    // ---- 공통 부품 ----

    UIElement Section(string block, string title, IEnumerable<Button> buttons, UIElement content)
    {
        var name = new TextBlock { Text = title, FontSize = 13.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        name.SetResourceReference(TextBlock.ForegroundProperty, "NoteAccent");
        var grip = new TextBlock { Text = "\uE76F", FontFamily = (FontFamily)Application.Current.FindResource("Icons"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 6, 0) };
        grip.SetResourceReference(TextBlock.ForegroundProperty, "NoteAccent");
        var left = new StackPanel { Orientation = Orientation.Horizontal, Children = { grip, name } };
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var b in buttons) right.Children.Add(b);
        var header = new Grid
        {
            Height = 32, Margin = new Thickness(1, 0, 0, 0), Background = Brushes.Transparent, Cursor = Cursors.SizeAll,
            ToolTip = "끌어서 전체 이동", Children = { left, right },
        };
        right.Cursor = Cursors.Arrow;
        _w.Flow.MakeDraggable(header, block);
        return new StackPanel { Margin = new Thickness(15, 2, 13, 6), Children = { header, content } };
    }

    /// <summary>한 줄의 둥근 바탕. 작업은 옅은 색으로 채우고 일정은 테두리만 그린다.</summary>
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
        var t = new RichField(line.GetSpans()) { Style = (Style)Application.Current.FindResource("NoteRichField"), Tag = name };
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

    static ComboBox Combo(string name, IEnumerable<int> values, string format, int selected)
    {
        var c = new ComboBox { Style = (Style)Application.Current.FindResource("NoteCombo"), Tag = name };
        AutomationProperties.SetName(c, name);
        Fill(c, values, format, selected);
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
