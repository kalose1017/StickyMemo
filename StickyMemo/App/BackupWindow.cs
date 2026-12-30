using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace StickyMemo;

/// <summary>둥근 카드 모양의 보조 창.</summary>
public abstract class CardWindow : ToolWindow
{
    protected readonly StackPanel Panel = new() { Margin = new Thickness(20, 14, 16, 18), Width = 300 };
    protected bool Busy;

    protected CardWindow(string title)
    {
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Theme.ApplyNote(this, Core.Settings.DefaultColor);
        var close = new Button { Style = (Style)FindResource("IconButton"), Content = "\uE711", FontSize = 11, ToolTip = "닫기 (Esc)" };
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Right);
        var bar = new DockPanel { Background = Brushes.Transparent, Children = { close, new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center } } };
        bar.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        Panel.Children.Add(bar);
        var card = new Border
        {
            Margin = new Thickness(14), CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1), Child = Panel,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Direction = 270, Opacity = 0.35 },
        };
        card.SetResourceReference(Border.BackgroundProperty, "WinBg");
        card.SetResourceReference(Border.BorderBrushProperty, "Line");
        Content = card;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && !Busy) Close(); };
        Closing += (_, e) => e.Cancel = Busy;
    }

    protected static TextBlock Note(string text, string color = "SubFg", Thickness margin = default)
    {
        var t = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = margin };
        t.SetResourceReference(TextBlock.ForegroundProperty, color);
        return t;
    }

    protected static TextBlock Head(string text)
    {
        var t = Note(text, "NoteAccent", new Thickness(0, 14, 0, 4));
        t.FontSize = 13;
        t.FontWeight = FontWeights.SemiBold;
        return t;
    }

    protected static Border Block(UIElement child)
    {
        var b = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 9, 12, 10), Margin = new Thickness(0, 10, 4, 0), Child = child };
        b.SetResourceReference(Border.BackgroundProperty, "NoteItem");
        return b;
    }

    protected Button Main(string text, Func<Task> click)
    {
        var b = new Button { Style = (Style)FindResource("BoxButton"), Content = text, Height = 36, Margin = new Thickness(0, 14, 4, 0), IsDefault = true };
        b.SetResourceReference(BackgroundProperty, "NotePill");
        b.SetResourceReference(ForegroundProperty, "NotePillFg");
        b.Click += async (_, _) => { if (!Busy) await click(); };
        return b;
    }

    /// <summary>숫자만 받는 비밀번호 칸. 다른 글자는 입력해도 들어가지 않는다.</summary>
    protected PasswordBox Digits(string name, TextBlock error)
    {
        var box = new PasswordBox { MaxLength = Backup.MaxPassword, Height = 32, FontSize = 14, Padding = new Thickness(7, 0, 7, 0), VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 4, 0) };
        System.Windows.Automation.AutomationProperties.SetName(box, name);
        InputMethod.SetIsInputMethodEnabled(box, false);
        box.SetResourceReference(BackgroundProperty, "CardBg");
        box.SetResourceReference(ForegroundProperty, "Fg");
        box.SetResourceReference(PasswordBox.CaretBrushProperty, "Fg");
        box.SetResourceReference(BorderBrushProperty, "Line");
        box.PreviewTextInput += (_, e) =>
        {
            if (e.Text.All(char.IsAsciiDigit)) return;
            error.Text = "숫자만 입력할 수 있습니다.";
            e.Handled = true;
        };
        box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Space) { error.Text = "숫자만 입력할 수 있습니다."; e.Handled = true; } };
        DataObject.AddPastingHandler(box, (_, e) =>
        {
            if (e.SourceDataObject.GetData(DataFormats.UnicodeText, true) is string text && text.Trim().All(char.IsAsciiDigit)) return;
            error.Text = "숫자만 입력할 수 있습니다.";
            e.CancelCommand();
        });
        box.PasswordChanged += (_, _) => error.Text = "";
        return box;
    }

    protected static TextBlock Error()
    {
        var t = Note("", "Fg", new Thickness(0, 6, 4, 0));
        t.Foreground = Theme.Brush(Theme.IsDark ? "#F09595" : "#A32D2D");
        return t;
    }
}

public class BackupWindow : CardWindow
{
    readonly bool _locked;
    internal readonly PasswordBox First, Second;
    internal readonly TextBlock Message = Error();
    readonly Button _save;

    public BackupWindow() : base("백업하기")
    {
        Core.Flush();
        var data = Core.Store.Data;
        _locked = Backup.Boxes(data).Any(b => b.Cipher != "");
        Panel.Children.Add(Block(new TextBlock { Text = Backup.Summary(data), TextWrapping = TextWrapping.Wrap }));
        Panel.Children.Add(Note("메모, 이미지, 휴지통, 설정을 JSON 파일 하나에 담습니다.", margin: new Thickness(0, 8, 4, 0)));
        First = Digits("비밀번호", Message);
        Second = Digits("비밀번호 확인", Message);
        if (_locked)
        {
            Panel.Children.Add(Head("보안 상자 비밀번호"));
            Panel.Children.Add(Note("다른 PC에서 보안 상자를 열 때 필요합니다. 잊으면 되찾을 수 없습니다."));
            Panel.Children.Add(Note("비밀번호 (숫자 4~30자리, 길수록 안전합니다)", margin: new Thickness(0, 8, 0, 0)));
            Panel.Children.Add(First);
            Panel.Children.Add(Note("비밀번호 확인", margin: new Thickness(0, 8, 0, 0)));
            Panel.Children.Add(Second);
            Loaded += (_, _) => First.Focus();
        }
        Panel.Children.Add(Message);
        Panel.Children.Add(_save = Main("JSON 파일로 저장", SaveAsync));
    }

    internal bool Check()
    {
        if (!_locked) return true;
        Message.Text = Backup.PasswordError(First.Password) ?? (First.Password != Second.Password ? "두 비밀번호가 다릅니다." : "");
        return Message.Text == "";
    }

    async Task SaveAsync()
    {
        if (!Check()) return;
        var dialog = new SaveFileDialog { FileName = $"StickyMemo_백업_{DateTime.Today:yyyy-MM-dd}.json", DefaultExt = ".json", Filter = "StickyMemo 백업 (*.json)|*.json" };
        if (dialog.ShowDialog(this) == true) await SaveToAsync(dialog.FileName);
    }

    internal async Task SaveToAsync(string path)
    {
        Busy = true;
        Panel.IsEnabled = false;
        _save.Content = "저장하는 중...";
        string? error = null;
        try { await Backup.WriteAsync(path, _locked ? First.Password : null); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { error = ex.Message; }
        Busy = false;
        Panel.IsEnabled = true;
        _save.Content = "JSON 파일로 저장";
        if (error != null) { Message.Text = "저장하지 못했습니다. " + error; return; }
        Core.Settings.LastBackup = DateTime.Now;
        Core.NotifyChanged();
        var owner = Owner;
        Close();
        ToastWindow.Show(owner, "백업했습니다.");
    }
}

public class RestoreWindow : CardWindow
{
    readonly BackupFile _file;
    readonly bool _locked;
    internal readonly RadioButton Replace, Merge;
    internal readonly CheckBox Skip;
    internal readonly PasswordBox Password;
    internal readonly TextBlock Message = Error();
    readonly Button _go;

    public RestoreWindow(string name, BackupFile file) : base("가져오기")
    {
        _file = file;
        _locked = file.Lock != null;
        var about = new StackPanel { Children = { new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap }, new TextBlock { Text = Backup.Summary(file.Data), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) }, Note($"{file.Created:yyyy년 M월 d일 HH:mm}에 백업", margin: new Thickness(0, 2, 0, 0)) } };
        Panel.Children.Add(Block(about));
        Panel.Children.Add(Head("가져오는 방법"));
        RadioButton Choice(string text, string detail, bool on)
        {
            var c = new RadioButton { Content = text, IsChecked = on, GroupName = "How", Margin = new Thickness(0, 4, 0, 0) };
            c.SetResourceReference(ForegroundProperty, "Fg");
            Panel.Children.Add(c);
            Panel.Children.Add(Note(detail, margin: new Thickness(20, 1, 4, 4)));
            return c;
        }
        Replace = Choice("전부 바꾸기", "지금 메모와 설정을 백업 내용으로 바꿉니다.", true);
        Merge = Choice("합치기", "지금 메모는 두고 없는 메모만 더합니다.", false);
        Password = Digits("비밀번호", Message);
        Skip = new CheckBox { Content = "비밀번호 없이 가져오기", Margin = new Thickness(0, 9, 0, 0) };
        Skip.SetResourceReference(ForegroundProperty, "Fg");
        if (_locked)
        {
            Panel.Children.Add(Head("보안 상자 비밀번호"));
            Panel.Children.Add(Note("백업할 때 정한 숫자 비밀번호"));
            Panel.Children.Add(Password);
            Panel.Children.Add(Skip);
            var lost = Note("보안 상자는 빈 상자로 들어옵니다.", "NoteAccent", new Thickness(20, 1, 4, 0));
            lost.Visibility = Visibility.Collapsed;
            Panel.Children.Add(lost);
            Skip.Click += (_, _) => { lost.Visibility = Skip.IsChecked == true ? Visibility.Visible : Visibility.Collapsed; Password.IsEnabled = Skip.IsChecked != true; Message.Text = ""; };
            Loaded += (_, _) => Password.Focus();
        }
        Panel.Children.Add(Message);
        Panel.Children.Add(Note("가져오기 직전의 메모는 저장 폴더에 자동으로 백업됩니다.", margin: new Thickness(0, 12, 4, 0)));
        Panel.Children.Add(_go = Main("가져오기", ApplyAsync));
    }

    internal async Task ApplyAsync()
    {
        string? password = _locked && Skip.IsChecked != true ? Password.Password : null;
        if (password != null && Backup.PasswordError(password) is { } wrong) { Message.Text = wrong; return; }
        bool replace = Replace.IsChecked == true;
        Busy = true;
        Panel.IsEnabled = false;
        _go.Content = "가져오는 중...";
        string? error = null;
        int count = 0;
        try { count = await Backup.ApplyAsync(_file, password, replace); }
        catch (WrongPasswordException) { error = "비밀번호가 맞지 않습니다."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { error = "가져오지 못했습니다. " + ex.Message; }
        Busy = false;
        Panel.IsEnabled = true;
        _go.Content = "가져오기";
        if (error != null) { Message.Text = error; Password.Focus(); Password.SelectAll(); return; }
        var owner = Owner;
        Close();
        ToastWindow.Show(owner, replace ? $"메모 {count}개로 바꿨습니다." : count == 0 ? "새로 더할 메모가 없습니다." : $"메모 {count}개를 더했습니다.");
    }
}

/// <summary>화면에 잠깐 떠 있는 알림. 메모 창이 닫힌 뒤에도 남는다.</summary>
public class ToastWindow : Window
{
    internal static ToastWindow? Current;
    internal readonly Button? Act;

    ToastWindow(string text, string? label, Action? action)
    {
        Title = "StickyMemo 알림";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        FontFamily = (FontFamily)Application.Current.FindResource("TextFont");
        Theme.ApplyNote(this, Core.Settings.DefaultColor);
        var words = new TextBlock { Text = text, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        words.SetResourceReference(TextBlock.ForegroundProperty, "NotePillFg");
        var row = new StackPanel { Orientation = Orientation.Horizontal, MinHeight = 28, Children = { words } };
        if (action != null)
        {
            Act = new Button { Style = (Style)FindResource("MenuButton"), Content = label, FontWeight = FontWeights.SemiBold, Height = 28, Margin = new Thickness(10, 0, -6, 0), Focusable = false };
            Act.SetResourceReference(ForegroundProperty, "NotePillFg");
            Theme.ApplyPill(Act);
            Act.Click += (_, _) => { Close(); action(); };
            row.Children.Add(Act);
        }
        var card = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 6, 16, 6), Child = row };
        card.SetResourceReference(Border.BackgroundProperty, "NotePill");
        Content = card;
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) => { if (!IsMouseOver) Close(); };
        timer.Start();
        Closed += (_, _) => { timer.Stop(); if (Current == this) Current = null; };
    }

    public static void Show(Window? near, string text, string? label = null, Action? action = null) =>
        Show(near is { IsVisible: true } ? new Rect(near.Left, near.Top, near.ActualWidth, near.ActualHeight) : null, text, label, action);

    /// <summary>near의 아래쪽 가운데에 띄운다. 없으면 화면 아래쪽에 띄운다.</summary>
    public static void Show(Rect? near, string text, string? label = null, Action? action = null)
    {
        Current?.Close();
        var area = near ?? SystemParameters.WorkArea;
        var t = Current = new ToastWindow(text, label, action) { Left = area.Left, Top = area.Top };
        t.Show();
        t.Left = area.Left + (area.Width - t.ActualWidth) / 2;
        t.Top = area.Bottom - t.ActualHeight - 28;
        Native.EnsureOnScreen(t);
    }
}
