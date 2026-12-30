using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace StickyMemo;

/// <summary>테마가 적용된 보조 창의 공통 부분.</summary>
public abstract class ToolWindow : Window
{
    protected ToolWindow()
    {
        SetResourceReference(BackgroundProperty, "WinBg");
        SetResourceReference(ForegroundProperty, "Fg");
        FontFamily = (FontFamily)Application.Current.FindResource("TextFont");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SourceInitialized += (_, _) => Native.DarkTitle(this, Theme.IsDark);
    }

    protected Button Box(string text, Action click)
    {
        var b = new Button { Style = (Style)FindResource("BoxButton"), Content = text, Margin = new Thickness(6, 0, 0, 0) };
        b.Click += (_, _) => click();
        return b;
    }
}

public class ConfirmWindow : ToolWindow
{
    readonly CheckBox _dontAsk = new() { Content = "다시 묻지 않음", Margin = new Thickness(0, 14, 0, 16) };
    public bool DontAskAgain => _dontAsk.IsChecked == true;

    public ConfirmWindow(string question = "이 메모를 삭제할까요?", string detail = "삭제한 메모는 되돌릴 수 없습니다.", bool offerDontAsk = true)
    {
        Title = "삭제 확인";
        if (!offerDontAsk) _dontAsk.Visibility = Visibility.Hidden;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        _dontAsk.SetResourceReference(ForegroundProperty, "Fg");
        var yes = Box("삭제", () => DialogResult = true);
        var no = Box("유지", () => DialogResult = false);
        no.IsCancel = true;
        no.IsDefault = true;
        var panel = new StackPanel
        {
            Margin = new Thickness(22, 20, 20, 18), MinWidth = 260,
            Children =
            {
                new TextBlock { Text = question, FontSize = 15, FontWeight = FontWeights.SemiBold },
                new TextBlock { Text = detail, Margin = new Thickness(0, 6, 0, 0) },
                _dontAsk,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { yes, no } },
            },
        };
        var card = new Border
        {
            Margin = new Thickness(14), CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1), Child = panel,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Direction = 270, Opacity = 0.35 },
        };
        card.SetResourceReference(Border.BackgroundProperty, "WinBg");
        card.SetResourceReference(Border.BorderBrushProperty, "Line");
        Content = card;
        Loaded += (_, _) => no.Focus();
    }
}

public class ImageWindow : ToolWindow
{
    public ImageWindow(NoteWindow note, NoteImage image)
    {
        Title = "이미지";
        Width = 760;
        Height = 600;
        var text = new TextBox { Text = image.Description, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 0, 6, 0) };
        text.SetResourceReference(BackgroundProperty, "CardBg");
        text.SetResourceReference(ForegroundProperty, "Fg");
        text.SetResourceReference(TextBox.CaretBrushProperty, "Fg");
        text.TextChanged += (_, _) => { image.Description = text.Text; Core.NotifyChanged(); };
        var bar = new DockPanel { Margin = new Thickness(10), Height = 34 };
        var delete = Box("이미지 삭제", () => { note.RemoveImage(image); Close(); });
        var save = Box("저장...", () => NoteWindow.SaveImageAs(image, this));
        DockPanel.SetDock(delete, Dock.Right);
        DockPanel.SetDock(save, Dock.Right);
        bar.Children.Add(delete);
        bar.Children.Add(save);
        bar.Children.Add(new TextBlock { Text = "설명", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        bar.Children.Add(text);
        DockPanel.SetDock(bar, Dock.Bottom);
        var root = new DockPanel();
        root.Children.Add(bar);
        root.Children.Add(new Image { Source = Core.LoadBitmap(Core.Store.ImagePath(image)), Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(10, 10, 10, 0) });
        Content = root;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Closed += (_, _) => { if (note.IsLoaded) note.ShowImages(); };
    }
}

public class DrawWindow : ToolWindow
{
    /// <summary>흰 배경과 검은 배경 어느 쪽에서도 구분되는 색들. 검정과 하양은 배경에 따라 서로 바뀐다.</summary>
    internal static readonly (string Name, string Hex)[] Pens =
    {
        ("검정", "#000000"), ("하양", "#FFFFFF"), ("회색", "#8A8A8A"), ("빨강", "#E5383B"), ("주황", "#F77F00"),
        ("노랑", "#F2B705"), ("초록", "#2BA84A"), ("하늘", "#1FA2D6"), ("파랑", "#3F6FE8"), ("보라", "#9B51E0"),
    };

    internal readonly InkCanvas Ink = new();
    internal readonly StackPanel PenPanel = new() { Orientation = Orientation.Horizontal };
    internal readonly StackPanel PaperPanel = new() { Orientation = Orientation.Horizontal };
    readonly ToggleButton _eraser;
    Color _pen = Colors.Black, _paper = Colors.White;

    public BitmapSource? Result { get; private set; }

    public DrawWindow()
    {
        Title = "그리기";
        Width = 660;
        Height = 580;
        MinWidth = 520;
        MinHeight = 320;
        foreach (var (name, hex) in Pens) PenPanel.Children.Add(Swatch(name + " 펜", hex, SetPen));
        PaperPanel.Children.Add(Swatch("흰 배경", "#FFFFFF", SetPaper));
        PaperPanel.Children.Add(Swatch("검은 배경", "#000000", SetPaper));

        _eraser = new ToggleButton { Style = (Style)FindResource("BoxButton"), Content = "지우개", ToolTip = "선을 클릭하거나 문질러 지우기" };
        _eraser.Click += (_, _) => UpdateMode();
        var add = Box("메모에 추가", () => { Result = Render(Ink.Strokes, _paper); DialogResult = Result != null; });
        DockPanel.SetDock(add, Dock.Right);

        var colors = new DockPanel { LastChildFill = false, Margin = new Thickness(10, 8, 10, 0) };
        DockPanel.SetDock(PaperPanel, Dock.Right);
        var paperLabel = Label("배경");
        DockPanel.SetDock(paperLabel, Dock.Right);
        colors.Children.Add(Label("펜"));
        colors.Children.Add(PenPanel);
        colors.Children.Add(PaperPanel);
        colors.Children.Add(paperLabel);
        var actions = new DockPanel { LastChildFill = false, Margin = new Thickness(10, 8, 10, 10), Height = 34 };
        actions.Children.Add(_eraser);
        actions.Children.Add(Box("모두 지우기", () => Ink.Strokes.Clear()));
        actions.Children.Add(add);

        var root = new DockPanel();
        foreach (var bar in new[] { actions, colors }) { DockPanel.SetDock(bar, Dock.Bottom); root.Children.Add(bar); }
        var frame = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Child = Ink };
        frame.SetResourceReference(Border.BorderBrushProperty, "Line");
        root.Children.Add(frame);
        Content = root;
        SetPaper(Colors.White);
        SetPen(Colors.Black);
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    static TextBlock Label(string text) => new() { Text = text, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 6, 0) };

    Button Swatch(string name, string hex, Action<Color> pick)
    {
        var color = (Color)ColorConverter.ConvertFromString(hex);
        var b = new Button { Style = (Style)FindResource("Swatch"), Background = new SolidColorBrush(color), Tag = color, ToolTip = name };
        // 밝은 색 위의 선택 표시는 검은색이어야 보인다.
        b.Foreground = 0.299 * color.R + 0.587 * color.G + 0.114 * color.B > 160 ? Brushes.Black : Brushes.White;
        b.Click += (_, _) => pick(color);
        return b;
    }

    static void Mark(Panel panel, Color? current)
    {
        foreach (Button b in panel.Children) b.Content = (Color)b.Tag == current ? "\uE73E" : "";
    }

    void UpdateMode()
    {
        bool erase = _eraser.IsChecked == true;
        Ink.EditingMode = erase ? InkCanvasEditingMode.EraseByStroke : InkCanvasEditingMode.Ink;
        Mark(PenPanel, erase ? null : _pen);
    }

    internal void SetPen(Color color)
    {
        _pen = color;
        _eraser.IsChecked = false;
        Ink.DefaultDrawingAttributes = new DrawingAttributes { Color = color, Width = 3, Height = 3, FitToCurve = true };
        UpdateMode();
    }

    /// <summary>배경을 바꾼다. 새 배경과 같은 색이라 안 보이게 될 선과 펜은 반대색으로 바꾼다.</summary>
    internal void SetPaper(Color color)
    {
        var opposite = color == Colors.Black ? Colors.White : Colors.Black;
        _paper = color;
        Ink.Background = new SolidColorBrush(color);
        foreach (var stroke in Ink.Strokes.Where(s => s.DrawingAttributes.Color == color)) stroke.DrawingAttributes.Color = opposite;
        if (_pen == color)
        {
            _pen = opposite;
            Ink.DefaultDrawingAttributes.Color = opposite;
        }
        Mark(PaperPanel, color);
        UpdateMode();
    }

    /// <summary>그린 부분만 잘라 2배 해상도로 만든다.</summary>
    internal static BitmapSource? Render(StrokeCollection strokes, Color paper)
    {
        if (strokes.Count == 0) return null;
        var bounds = strokes.GetBounds();
        bounds.Inflate(12, 12);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(-bounds.X, -bounds.Y));
            // 반올림으로 생기는 가장자리 한 줄까지 배경색으로 채운다.
            dc.DrawRectangle(new SolidColorBrush(paper), null, Rect.Inflate(bounds, 1, 1));
            strokes.Draw(dc);
        }
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(bounds.Width * 2), (int)Math.Ceiling(bounds.Height * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }
}

/// <summary>정지된 화면 위에서 영역을 끌어 고르거나, 창을 클릭해 창 전체를 캡처한다.</summary>
public class CaptureWindow : Window
{
    readonly Native.RECT _screen = Native.VirtualScreen();
    readonly BitmapSource _shot;
    readonly List<(IntPtr Hwnd, Native.RECT Rect)> _windows = new();
    readonly Overlay _overlay;
    Native.POINT? _start;
    Native.RECT _area;

    public BitmapSource? Result { get; private set; }
    public IntPtr SourceWindow { get; private set; }

    public CaptureWindow()
    {
        _shot = Native.CaptureScreen(_screen);
        Native.EnumWindows((h, _) =>
        {
            Native.GetWindowThreadProcessId(h, out uint pid);
            if (pid == Environment.ProcessId || !Native.IsWindowVisible(h) || Native.IsIconic(h) || Native.IsCloaked(h) || Native.Title(h) == "") return true;
            var r = Native.FrameBounds(h);
            if (r.Width > 20 && r.Height > 20) _windows.Add((h, r));
            return true;
        }, IntPtr.Zero);

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Cursor = Cursors.Cross;
        Background = Brushes.Black;
        _overlay = new Overlay(this);
        Content = _overlay;
        SourceInitialized += (_, _) => Cover();
        Loaded += (_, _) => { Cover(); Activate(); Track(); };
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Cover);
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        MouseRightButtonUp += (_, _) => Close();
        MouseMove += (_, _) => Track();
        MouseLeftButtonDown += (_, _) => { Native.GetCursorPos(out var p); _start = p; CaptureMouse(); };
        MouseLeftButtonUp += (_, _) => Finish();
    }

    // 모니터마다 배율이 달라도 맞도록 좌표는 모두 실제 픽셀로 다룬다.
    void Cover() => Native.SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), _screen.Left, _screen.Top, _screen.Width, _screen.Height, 0x0040);

    (IntPtr Hwnd, Native.RECT Rect) WindowAt(Native.POINT p) => _windows.FirstOrDefault(w => w.Rect.Contains(p));

    void Track()
    {
        Native.GetCursorPos(out var p);
        if (_start is { } s && (Math.Abs(p.X - s.X) > 4 || Math.Abs(p.Y - s.Y) > 4))
            _area = new Native.RECT { Left = Math.Min(s.X, p.X), Top = Math.Min(s.Y, p.Y), Right = Math.Max(s.X, p.X), Bottom = Math.Max(s.Y, p.Y) };
        else
            _area = WindowAt(p).Rect;
        _overlay.InvalidateVisual();
    }

    void Finish()
    {
        if (_start is not { } start) return;
        Track();
        ReleaseMouseCapture();
        SourceWindow = WindowAt(start).Hwnd;
        int left = Math.Max(_area.Left, _screen.Left) - _screen.Left, top = Math.Max(_area.Top, _screen.Top) - _screen.Top;
        int right = Math.Min(_area.Right, _screen.Right) - _screen.Left, bottom = Math.Min(_area.Bottom, _screen.Bottom) - _screen.Top;
        if (right > left && bottom > top) Result = new CroppedBitmap(_shot, new Int32Rect(left, top, right - left, bottom - top));
        Close();
    }

    class Overlay(CaptureWindow owner) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            double k = 1 / VisualTreeHelper.GetDpi(this).DpiScaleX;
            var full = new Rect(0, 0, owner._screen.Width * k, owner._screen.Height * k);
            dc.DrawImage(owner._shot, full);
            var a = owner._area;
            var hole = new Rect((a.Left - owner._screen.Left) * k, (a.Top - owner._screen.Top) * k, a.Width * k, a.Height * k);
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(110, 0, 0, 0)), null,
                new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(full), new RectangleGeometry(hole)));
            if (a.Width > 0) dc.DrawRectangle(null, new Pen(Brushes.DeepSkyBlue, 2), hole);
            var hint = new FormattedText("드래그: 영역 캡처   클릭: 창 캡처   Esc: 취소", System.Globalization.CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, new Typeface("Malgun Gothic"), 15, Brushes.White, 1 / k);
            // 안내문은 기본 모니터의 위쪽 가운데에 둔다.
            double x = (-owner._screen.Left + Native.GetSystemMetrics(0) / 2.0) * k - hint.Width / 2, y = -owner._screen.Top * k + 24;
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(200, 0, 0, 0)), null, new Rect(x - 14, y - 8, hint.Width + 28, hint.Height + 16), 6, 6);
            dc.DrawText(hint, new Point(x, y));
        }
    }
}
