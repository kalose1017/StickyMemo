using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace StickyMemo;

public partial class ListWindow : Window
{
    const uint AppBarMessage = 0x8000 + 77;
    bool _ready, _docked, _refreshQueued;

    public ListWindow()
    {
        InitializeComponent();
        var s = Core.Settings;
        Width = s.ListWidth;
        Height = s.ListHeight;
        if (double.IsNaN(s.ListLeft) || double.IsNaN(s.ListTop)) WindowStartupLocation = WindowStartupLocation.CenterScreen;
        else { Left = s.ListLeft; Top = s.ListTop; }

        Theme.BuildPalette(DefaultPalette, Core.SetDefaultColor);
        ApplyColor();
        Core.Changed += QueueRefresh;
        SourceInitialized += (_, _) =>
        {
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)!.AddHook(WndProc);
        };
        Loaded += (_, _) =>
        {
            Native.EnsureOnScreen(this);
            _ready = true;
            if (s.ListDocked) SetDocked(true);
        };
        LocationChanged += (_, _) => SaveBounds();
        SizeChanged += (_, _) => SaveBounds();
        Closing += (_, _) => RemoveAppBar();
        Closed += (_, _) => { Core.Changed -= QueueRefresh; Core.ListClosed(); };
        PreviewKeyDown += OnKey;
        Refresh();
    }

    public void ApplyColor()
    {
        Theme.ApplyNote(this, Core.Settings.DefaultColor);
        Theme.ApplyPill(Toolbar);
        Theme.MarkPalette(DefaultPalette, Core.Settings.DefaultColor);
    }

    void ApplyAll_Click(object s, RoutedEventArgs e) => Core.ApplyColorToAll(Core.Settings.DefaultColor);

    void SaveBounds()
    {
        if (!_ready || _docked || WindowState != WindowState.Normal) return;
        var s = Core.Settings;
        (s.ListLeft, s.ListTop, s.ListWidth, s.ListHeight) = (Left, Top, ActualWidth, ActualHeight);
        Core.MarkDirty();
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        if (key == Key.Escape && !ListPage.IsVisible) ShowPage(ListPage);
        else if (key == Key.Escape && Search.Text != "") Search.Clear();
        else if (key == Key.Down && Search.IsKeyboardFocused && Items.Items.Count > 0)
        {
            Items.SelectedIndex = 0;
            ((ListBoxItem)Items.Items[0]).Focus();
        }
        else if (Keyboard.Modifiers != ModifierKeys.Control) return;
        else if (key == Key.N) Core.NewNote(this);
        else if (key == Key.F) FocusSearch();
        else if (key == Key.W) Close();
        else return;
        e.Handled = true;
    }

    // ---- 목록 ----

    void QueueRefresh()
    {
        if (_refreshQueued) return;
        _refreshQueued = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => { _refreshQueued = false; Refresh(); });
    }

    public void Refresh()
    {
        RefreshTrash();
        ShowLastBackup();
        var query = Search.Text.Trim();
        var selected = (Items.SelectedItem as ListBoxItem)?.Tag as Note;
        bool hadFocus = Items.IsKeyboardFocusWithin;
        var notes = Core.Notes.Where(n => n.Matches(query)).OrderByDescending(n => n.Modified).ToList();

        Items.Items.Clear();
        foreach (var note in notes)
        {
            var item = new ListBoxItem { Tag = note, Content = BuildCard(note, query) };
            System.Windows.Automation.AutomationProperties.SetName(item, note.PlainText);
            // 한 번 클릭하면 열고 맨 앞으로 가져온다. '...' 단추의 클릭은 단추가 처리해 여기로 오지 않는다.
            ((UIElement)item.Content).MouseLeftButtonUp += (_, e) => { e.Handled = true; Core.OpenNote(note); };
            var menu = new ContextMenu();
            menu.Items.Add(note.IsOpen
                ? NoteWindow.MenuItem("메모 닫기", () => { if (Core.Windows.TryGetValue(note.Id, out var w)) w.Close(); })
                : NoteWindow.MenuItem("메모 열기", () => Core.OpenNote(note)));
            menu.Items.Add(NoteWindow.MenuItem("메모 삭제", () => Core.DeleteNote(note, this)));
            item.ContextMenu = menu;
            Items.Items.Add(item);
            if (note == selected) { Items.SelectedItem = item; if (hadFocus) item.Focus(); }
        }
        EmptyText.Text = notes.Count > 0 ? "" : query != "" ? "검색 결과가 없습니다." : "아래 + 버튼을 눌러 새 메모를 만드세요.";
    }

    void RefreshTrash()
    {
        TrashItems.Children.Clear();
        TrashEmpty.Visibility = Core.Trash.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyButton.Visibility = Core.Trash.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (!TrashPage.IsVisible) return;
        foreach (var note in Core.Trash)
        {
            var card = BuildCard(note, "", trash: true);
            card.Margin = new Thickness(0, 0, 8, 9);
            TrashItems.Children.Add(card);
        }
    }

    void Empty_Click(object s, RoutedEventArgs e) => PurgeAsked(Core.Trash.ToList(), "휴지통을 비울까요?");

    /// <summary>되돌릴 수 없으므로 '다시 묻지 않음'과 상관없이 늘 묻는다.</summary>
    void PurgeAsked(List<Note> notes, string question)
    {
        if (new ConfirmWindow(question, "완전히 삭제하면 되돌릴 수 없습니다.", false) { Owner = this }.ShowDialog() == true) Core.Purge(notes);
    }

    FrameworkElement BuildCard(Note note, string query, bool trash = false)
    {
        var card = new Border { Cursor = trash ? null : Cursors.Hand, CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 7, 6, 11) };
        Theme.ApplyNote(card, note.Color);
        card.SetResourceReference(Border.BackgroundProperty, "NoteItem");

        var root = new StackPanel();
        var header = new DockPanel();
        var dot = new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Margin = new Thickness(0, 0, 7, 0) };
        dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "NoteDot");
        header.Children.Add(dot);
        var more = new Button { Style = (Style)FindResource("IconButton"), Content = "\uE712", Width = 28, Height = 22, ToolTip = "메뉴", Focusable = false };
        more.SetResourceReference(ForegroundProperty, "NoteAccent");
        more.Click += (_, _) =>
        {
            var item = Items.Items.Cast<ListBoxItem>().First(i => i.Tag == note);
            item.ContextMenu!.PlacementTarget = more;
            item.ContextMenu.IsOpen = true;
        };
        DockPanel.SetDock(more, Dock.Right);
        if (!trash) header.Children.Add(more);
        var info = Text(trash ? $"{Core.DaysLeft(note)}일 남음" : (note.IsOpen ? "열림 · " : "") + FormatDate(note.Modified), 11, "NoteAccent", default);
        info.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(info);
        root.Children.Add(header);

        var body = new StackPanel { Margin = new Thickness(0, 3, 6, 0) };
        if (note.Title.Trim() != "")
        {
            var title = Text("", 14, "NoteFg", new Thickness(0, 0, 0, 2));
            title.FontWeight = FontWeights.SemiBold;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            AddPreview(title, note.Title, query);
            body.Children.Add(title);
        }
        var preview = Text("", 13, "NoteFg", default);
        preview.TextWrapping = TextWrapping.Wrap;
        preview.TextTrimming = TextTrimming.CharacterEllipsis;
        preview.MaxHeight = 110;
        AddPreview(preview, note.BodyText + (query.Trim() != "" ? note.DoneText : ""), query);
        if (note.BodyText.Trim() != "") body.Children.Add(preview);

        if (note.Images.Count > 0)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            foreach (var image in note.Images.Take(3))
            {
                try
                {
                    row.Children.Add(new Image { Source = Core.LoadBitmap(Core.Store.ImagePath(image), 160), Height = 56, MaxWidth = 90, Margin = new Thickness(0, 0, 6, 0) });
                }
                catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException) { }
            }
            body.Children.Add(row);
        }
        if (trash)
        {
            Button Do(string text, Action action)
            {
                var b = new Button { Style = (Style)FindResource("BoxButton"), Content = text, MinWidth = 0, Height = 28, Margin = new Thickness(0, 0, 6, 0) };
                b.Click += (_, _) => action();
                return b;
            }
            body.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0),
                Children = { Do("되살리기", () => { Core.RestoreNote(note, false); ToastWindow.Show(this, "메모 목록으로 되살렸습니다."); }), Do("완전히 삭제", () => PurgeAsked(new() { note }, "이 메모를 완전히 삭제할까요?")) },
            });
        }
        root.Children.Add(body);
        card.Child = root;
        return card;
    }

    static TextBlock Text(string text, double size, string brush, Thickness margin)
    {
        var t = new TextBlock { Text = text, FontSize = size, Margin = margin };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    /// <summary>검색어가 뒤쪽에 있으면 그 주변부터 보여 주고, 일치하는 부분을 강조한다.</summary>
    static void AddPreview(TextBlock block, string text, string query)
    {
        text = text.Trim('\n');
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > 0)
        {
            int hit = text.IndexOf(words[0], StringComparison.CurrentCultureIgnoreCase);
            if (hit > 80) text = "…" + text[(hit - 30)..];
        }
        if (text.Length > 400) text = text[..400] + "…";
        int pos = 0;
        while (pos < text.Length)
        {
            int best = -1, length = 0;
            foreach (var w in words)
            {
                int i = text.IndexOf(w, pos, StringComparison.CurrentCultureIgnoreCase);
                if (i >= 0 && (best < 0 || i < best)) { best = i; length = Math.Min(w.Length, text.Length - i); }
            }
            if (best < 0) break;
            block.Inlines.Add(new Run(text[pos..best]));
            block.Inlines.Add(new Run(text.Substring(best, length)) { Background = Brushes.Gold, Foreground = Brushes.Black });
            pos = best + length;
        }
        block.Inlines.Add(new Run(text[pos..]));
    }

    static string FormatDate(DateTime t) =>
        t.Date == DateTime.Today ? t.ToString("HH:mm") : t.Year == DateTime.Today.Year ? t.ToString("M월 d일") : t.ToString("yyyy-MM-dd");

    void Items_KeyDown(object sender, KeyEventArgs e)
    {
        if ((Items.SelectedItem as ListBoxItem)?.Tag is not Note note) return;
        if (e.Key == Key.Enter) Core.OpenNote(note);
        else if (e.Key == Key.Delete || (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control)) Core.DeleteNote(note, this);
        else return;
        e.Handled = true;
    }

    void Search_TextChanged(object s, TextChangedEventArgs e)
    {
        SearchHint.Visibility = Search.Text == "" ? Visibility.Visible : Visibility.Collapsed;
        Refresh();
    }

    public void FocusSearch()
    {
        ShowSettings(false);
        Search.Focus();
        Search.SelectAll();
    }

    // ---- 설정 ----

    internal void ShowSettings(bool show) => ShowPage(show ? SettingsPage : ListPage);
    internal void ShowTrash() => ShowPage(TrashPage);

    void ShowPage(FrameworkElement page)
    {
        foreach (var p in new FrameworkElement[] { ListPage, TrashPage, SettingsPage }) p.Visibility = p == page ? Visibility.Visible : Visibility.Collapsed;
        Toolbar.Visibility = page == TrashPage ? Visibility.Collapsed : Visibility.Visible; // 휴지통에서는 되살리거나 지우는 일만 한다.
        BackButton.Visibility = page == ListPage ? Visibility.Collapsed : Visibility.Visible;
        PageTitle.Text = page == SettingsPage ? "설정" : page == TrashPage ? "휴지통" : "내 메모";
        if (page == TrashPage) { UpdateLayout(); RefreshTrash(); }
        if (page != SettingsPage) return;
        ShowLastBackup();
        var s = Core.Settings;
        ConfirmBox.IsChecked = s.ConfirmDelete;
        StartupBox.IsChecked = Core.RunAtStartup;
        (s.Theme == "Light" ? ThemeLight : s.Theme == "Dark" ? ThemeDark : ThemeSystem).IsChecked = true;
    }

    void Setting_Click(object s, RoutedEventArgs e)
    {
        Core.Settings.ConfirmDelete = ConfirmBox.IsChecked == true;
        Core.MarkDirty();
    }

    void Startup_Click(object s, RoutedEventArgs e) => Core.RunAtStartup = StartupBox.IsChecked == true;

    void Theme_Click(object s, RoutedEventArgs e)
    {
        Core.Settings.Theme = (string)((RadioButton)s).Tag;
        Core.ApplyTheme();
        Core.MarkDirty();
    }

    void ShowLastBackup() => LastBackupText.Text = Core.Settings.LastBackup is { } t ? $"마지막 백업: {t:yyyy년 M월 d일}" : "아직 백업하지 않았습니다.";

    void Backup_Click(object s, RoutedEventArgs e) => new BackupWindow { Owner = this }.ShowDialog();

    async void Restore_Click(object s, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "StickyMemo 백업 (*.json)|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        BackupFile file;
        try { file = await Backup.ReadAsync(dialog.FileName); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { Core.Alert("가져올 수 없습니다.\n\n" + ex.Message); return; }
        if (IsLoaded) new RestoreWindow(Path.GetFileName(dialog.FileName), file) { Owner = this }.ShowDialog();
    }

    void Folder_Click(object s, RoutedEventArgs e) => Process.Start("explorer.exe", $"\"{Core.Store.Dir}\"");
    void Exit_Click(object s, RoutedEventArgs e) => Core.ExitApp();

    // ---- 제목 줄 ----

    void Bar_MouseDown(object s, MouseButtonEventArgs e)
    {
        if (!_docked && e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    void New_Click(object s, RoutedEventArgs e) => Core.NewNote(this);
    void Back_Click(object s, RoutedEventArgs e) => ShowSettings(false);
    void Trash_Click(object s, RoutedEventArgs e) => ShowPage(TrashPage);
    void Settings_Click(object s, RoutedEventArgs e) => ShowSettings(!SettingsPage.IsVisible);
    void Close_Click(object s, RoutedEventArgs e) => Close();
    void Dock_Click(object s, RoutedEventArgs e) => SetDocked(DockButton.IsChecked == true);

    // ---- 화면 고정 (앱 바) ----
    // 작업 표시줄처럼 화면 오른쪽 공간을 예약해 다른 창이 최대화돼도 가리지 않는다.

    internal void SetDocked(bool dock)
    {
        if (dock && !_docked)
        {
            _docked = true;
            var data = AppBar();
            data.Callback = AppBarMessage;
            Native.SHAppBarMessage(0, ref data); // ABM_NEW
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowShadow(false);
            PositionAppBar();
        }
        else if (!dock && _docked)
        {
            RemoveAppBar();
            ResizeMode = ResizeMode.CanResize;
            Topmost = false;
            ShowShadow(true);
            var s = Core.Settings;
            (Left, Top, Width, Height) = (s.ListLeft, s.ListTop, s.ListWidth, s.ListHeight);
        }
        DockButton.IsChecked = _docked;
        Core.Settings.ListDocked = _docked;
        Core.MarkDirty();
    }

    /// <summary>화면에 고정하면 가장자리에 붙도록 그림자 여백과 둥근 모서리를 없앤다.</summary>
    void ShowShadow(bool floating)
    {
        Shadow.Visibility = floating ? Visibility.Visible : Visibility.Collapsed;
        Shell.Margin = new Thickness(floating ? 12 : 0);
        Shell.CornerRadius = new CornerRadius(floating ? 20 : 0);
    }

    Native.APPBARDATA AppBar() => new() { Size = Marshal.SizeOf<Native.APPBARDATA>(), Hwnd = new WindowInteropHelper(this).Handle };

    void PositionAppBar()
    {
        var data = AppBar();
        var info = new Native.MONITORINFO { Size = Marshal.SizeOf<Native.MONITORINFO>() };
        Native.GetMonitorInfo(Native.MonitorFromWindow(data.Hwnd, 2), ref info);
        int width = (int)(340 * VisualTreeHelper.GetDpi(this).DpiScaleX);
        data.Edge = 2; // 오른쪽
        data.Rc = info.Monitor;
        data.Rc.Left = data.Rc.Right - width;
        Native.SHAppBarMessage(2, ref data); // ABM_QUERYPOS: 작업 표시줄을 피한 위치
        data.Rc.Left = data.Rc.Right - width;
        Native.SHAppBarMessage(3, ref data); // ABM_SETPOS
        Native.SetWindowPos(data.Hwnd, IntPtr.Zero, data.Rc.Left, data.Rc.Top, data.Rc.Width, data.Rc.Height, 0x0014);
    }

    void RemoveAppBar()
    {
        if (!_docked) return;
        _docked = false;
        var data = AppBar();
        Native.SHAppBarMessage(1, ref data);
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == AppBarMessage && _docked)
        {
            if (w == 1) PositionAppBar();           // 다른 앱 바나 해상도 변경
            else if (w == 2) Topmost = l == 0;      // 전체 화면 앱이 뜨면 뒤로 물러난다
            handled = true;
        }
        return IntPtr.Zero;
    }
}
