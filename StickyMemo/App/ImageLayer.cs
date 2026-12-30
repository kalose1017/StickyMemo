using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace StickyMemo;

/// <summary>
/// 메모 안의 이미지를 놓고, 옮기고, 크기를 바꾼다.
/// 자리는 블록(본문, 업무, 일정) 사이의 네 곳과 글 위에 자유롭게 띄우기(3)가 있다.
/// 블록 사이에서는 글이나 다른 이미지와 겹치지 않게 서로 밀어낸다.
/// </summary>
class ImageLayer
{
    public const int Free = 3;
    const double Gap = 6, MinWidth = 40, MinHeight = 20;

    readonly NoteWindow _w;
    readonly Canvas[] _boards;
    readonly ScrollViewer?[] _scrolls;
    readonly Dictionary<NoteImage, Item> _items = new();

    /// <summary>이미지 배치가 바뀌었다. 저장하고 창 높이를 맞출 때 쓴다.</summary>
    public event Action? Changed;
    public event Action<NoteImage>? ViewRequested;

    public ImageLayer(NoteWindow window)
    {
        _w = window;
        _boards = new[] { window.Board0, window.Board1, window.Board2, window.FreeBoard, window.Board4, window.Board5 };
        _scrolls = new[] { window.Zone0, window.Zone1, window.Zone2, null, window.Zone4, window.Zone5 };
    }

    List<NoteImage> In(int zone) => _w.Note.Images.Where(i => i.Zone == zone).ToList();
    double BoardWidth => Math.Max(80, _w.Root.ActualWidth - 24);
    Rect Stored(NoteImage i) => new(i.X, i.Y, i.Width, i.Height > 0 ? i.Height : i.Width * _items[i].Ratio);

    /// <summary>모든 이미지를 자르지 않고 보여 주는 데 필요한 높이.</summary>
    public ScrollViewer Scroll(int zone) => _scrolls[zone]!;
    public double ZoneHeight(int zone) => _scrolls[zone]!.Visibility == Visibility.Visible ? _boards[zone].Height + 16 : 0; // 손잡이가 걸칠 여백 8씩 포함
    public double FreeBottom => In(Free).Select(i => Stored(i).Bottom).DefaultIfEmpty(0).Max();

    public void Load()
    {
        foreach (var b in _boards) foreach (var old in b.Children.OfType<Item>().ToList()) b.Children.Remove(old);
        _items.Clear();
        foreach (var image in _w.Note.Images)
        {
            var item = new Item(image, this);
            _items[image] = item;
            _boards[image.Zone].Children.Add(item);
        }
        Arrange();
    }

    // ---- 배치 ----

    public void Arrange(NoteImage? pinned = null)
    {
        if (_w.Root.ActualWidth < 1) return;
        foreach (int zone in BlockFlow.GapZones)
        {
            var images = In(zone);
            PlaceNew(images);
            var rects = Layout(images, pinned);
            for (int i = 0; i < images.Count; i++) _items[images[i]].Place(rects[i]);
            _boards[zone].Height = rects.Select(r => r.Bottom).DefaultIfEmpty(0).Max();
            _scrolls[zone]!.Visibility = images.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        foreach (var i in In(Free)) _items[i].Place(Fit(Stored(i), _w.FreeBoard.ActualHeight));
    }

    /// <summary>창이 좁아졌을 때도 보이도록 맞춘 위치. 저장된 값은 바꾸지 않는다.</summary>
    List<Rect> Layout(List<NoteImage> images, NoteImage? pinned) =>
        Resolve(images.Select(i => Fit(Stored(i), 0)).ToList(), pinned == null ? -1 : images.IndexOf(pinned));

    Rect Fit(Rect r, double height)
    {
        double w = Math.Min(r.Width, BoardWidth), h = r.Width > 0 ? r.Height * w / r.Width : 0;
        double y = height > 0 ? Math.Min(r.Y, height - h) : r.Y;
        return new Rect(Math.Clamp(r.X, 0, BoardWidth - w), Math.Max(0, y), w, h);
    }

    /// <summary>겹치는 이미지를 아래로 밀고 맨 위의 빈 자리를 없앤다. pinned는 먼저 자리를 차지한다.</summary>
    internal static List<Rect> Resolve(List<Rect> rects, int pinned)
    {
        var result = rects.ToList();
        var placed = new List<Rect>();
        foreach (int i in Enumerable.Range(0, rects.Count).OrderByDescending(i => i == pinned).ThenBy(i => rects[i].Y).ThenBy(i => rects[i].X))
        {
            var r = result[i];
            // 맞닿은 것은 겹친 것으로 보지 않는다.
            while (placed.Where(p => r.X < p.Right - 0.5 && p.X < r.Right - 0.5 && r.Y < p.Bottom - 0.5 && p.Y < r.Bottom - 0.5)
                       .Select(p => (Rect?)p).FirstOrDefault() is { } hit)
                r.Y = hit.Bottom + Gap;
            placed.Add(r);
            result[i] = r;
        }
        double top = result.Count > 0 ? result.Min(r => r.Y) : 0;
        return result.Select(r => new Rect(r.X, r.Y - top, r.Width, r.Height)).ToList();
    }

    /// <summary>새로 넣었거나 예전 버전에서 온, 자리가 없는 이미지를 빈 곳에 놓는다.</summary>
    void PlaceNew(List<NoteImage> images)
    {
        var fresh = images.Where(i => i.Width <= 0).ToList();
        if (fresh.Count == 0) return;
        double limit = fresh.Count > 1 ? (BoardWidth - Gap) / 2 : BoardWidth;
        double x = 0, y = images.Except(fresh).Select(i => Stored(i).Bottom + Gap).DefaultIfEmpty(0).Max(), bottom = y;
        foreach (var i in fresh)
        {
            var item = _items[i];
            i.Width = Math.Max(MinWidth, Math.Min(Math.Min(limit, item.NaturalWidth), 220 / item.Ratio));
            if (x > 0 && x + i.Width > BoardWidth + 0.5) { x = 0; y = bottom + Gap; }
            (i.X, i.Y) = (x, y);
            x += i.Width + Gap;
            bottom = Math.Max(bottom, Stored(i).Bottom);
        }
    }

    /// <summary>보이는 배치를 저장 값으로 굳힌다. 블록을 옮기기 전에 모든 크기가 정해져 있어야 한다.</summary>
    public void Freeze() { Arrange(); foreach (int zone in BlockFlow.GapZones) Store(zone, null); }

    void Store(int zone, NoteImage? pinned)
    {
        if (zone == Free) return;
        var images = In(zone);
        var rects = Layout(images, pinned);
        for (int i = 0; i < images.Count; i++) SetRect(images[i], rects[i]);
    }

    static void SetRect(NoteImage i, Rect r)
    {
        (i.X, i.Y, i.Width, i.Height) = (r.X, r.Y, r.Width, r.Height);
    }

    void Finish(NoteImage image)
    {
        Store(image.Zone, image);
        Arrange();
        Changed?.Invoke();
    }

    // ---- 이동 ----

    static double Mid(FrameworkElement e, Visual root) => e.TranslatePoint(new Point(0, e.ActualHeight / 2), (UIElement)root).Y;

    /// <summary>포인터 높이에 해당하는 이미지 자리와, 자리를 표시할 선의 높이.</summary>
    (int Zone, double Line) ZoneAt(NoteImage image, double rootY)
    {
        var order = _w.Note.Blocks();
        int from = 0;           // 바로 위 블록 다음 자리
        double line = double.NaN;
        for (int i = 0; i < order.Count; i++)
        {
            var host = _w.Flow.Host(order[i]);
            if (!_w.Flow.IsShown(order[i])) continue;
            double top = host.TranslatePoint(new Point(), _w.Root).Y;
            if (rootY < Mid(host, _w.Root)) return (Pick(from, i), double.IsNaN(line) ? top : line);
            from = i + 1;
            line = top + host.ActualHeight;
        }
        return (Pick(from, order.Count), line);

        // 숨은 블록 때문에 자리가 여러 개로 나뉘어 있으면 이미 이미지가 있는 쪽을 쓴다.
        int Pick(int lo, int hi)
        {
            var zones = BlockFlow.GapZones[lo..(hi + 1)];
            return zones.Contains(image.Zone) ? image.Zone : zones.Where(z => In(z).Count > 0).DefaultIfEmpty(zones[0]).First();
        }
    }

    /// <summary>이미지를 놓는다. topLeft와 pointerY는 메모 카드 기준 좌표.</summary>
    internal void Drop(NoteImage image, Point topLeft, double pointerY)
    {
        int from = image.Zone;
        double width = _items[image].Width; // 화면에 보이던 크기를 유지한다.
        (image.Width, image.Height) = (width, _items[image].Height);
        if (from != Free) image.Zone = ZoneAt(image, pointerY).Zone;
        var board = _boards[image.Zone];
        // 숨어 있던 자리는 좌표를 잴 수 없으므로 맨 위에 놓는다.
        bool visible = board.IsVisible;
        double y = visible ? _w.Root.TranslatePoint(topLeft, board).Y : 0;
        image.X = Math.Clamp(topLeft.X - 12, 0, Math.Max(0, BoardWidth - width));
        if (image.Zone == Free)
            image.Y = Math.Clamp(y, 0, Math.Max(0, board.ActualHeight - Stored(image).Height));
        else
        {
            double end = In(image.Zone).Where(i => i != image && i.Width > 0).Select(i => Stored(i).Bottom + Gap).DefaultIfEmpty(0).Max();
            image.Y = Math.Clamp(y, 0, end);
        }
        // 나중에 옮긴 이미지가 위에 보이도록 순서를 뒤로 보낸다.
        _w.Note.Images.Remove(image);
        _w.Note.Images.Add(image);
        var item = _items[image];
        ((Canvas)item.Parent).Children.Remove(item);
        board.Children.Add(item);
        if (from != image.Zone) Store(from, null);
        Finish(image);
        item.Focus();
    }

    internal void MoveToZone(NoteImage image, int zone)
    {
        var item = _items[image];
        var p = item.TranslatePoint(new Point(), _w.Root);
        (image.Width, image.Height) = (item.Width, item.Height);
        int from = image.Zone;
        image.Zone = zone;
        image.X = p.X - 12;
        image.Y = zone == Free
            ? Math.Max(0, _w.Root.TranslatePoint(p, _w.FreeBoard).Y)
            : In(zone).Where(i => i != image && i.Width > 0).Select(i => Stored(i).Bottom + Gap).DefaultIfEmpty(0).Max();
        ((Canvas)item.Parent).Children.Remove(item);
        _boards[zone].Children.Add(item);
        Store(from, null);
        Finish(image);
    }

    // ---- 크기 ----

    /// <summary>
    /// 손잡이를 끈 만큼 크기를 바꾼다. h는 왼쪽 -1, 오른쪽 1, v는 위쪽 -1, 아래쪽 1, 해당 없으면 0.
    /// 꼭짓점은 지금 비율을 지키고, 변은 그 방향으로만 늘린다. 반대쪽은 제자리에 있다.
    /// </summary>
    internal void Resize(NoteImage image, Rect start, int h, int v, Vector delta)
    {
        double maxWidth = h < 0 ? start.Right : BoardWidth - start.X;
        double maxHeight = image.Zone != Free ? 4000 : v < 0 ? start.Bottom : Math.Max(MinHeight, _w.FreeBoard.ActualHeight - start.Y);
        double width = start.Width, height = start.Height;
        if (h != 0 && v != 0)
        {
            double ratio = start.Height / start.Width;
            double dx = h * delta.X, dy = v * delta.Y / ratio;
            double max = Math.Min(maxWidth, maxHeight / ratio);
            // 비율을 지키면서 너비와 높이 모두 최소 크기보다 작아지지 않게 한다.
            double min = Math.Min(max, Math.Min(start.Width, Math.Max(MinWidth, MinHeight / ratio)));
            width = Math.Clamp(start.Width + (Math.Abs(dx) > Math.Abs(dy) ? dx : dy), min, max);
            height = width * ratio;
        }
        else if (h != 0) width = Math.Clamp(start.Width + h * delta.X, Math.Min(MinWidth, maxWidth), maxWidth);
        else height = Math.Clamp(start.Height + v * delta.Y, Math.Min(MinHeight, maxHeight), maxHeight);

        SetRect(image, new Rect(
            h < 0 ? start.Right - width : start.X,
            v < 0 ? Math.Max(0, start.Bottom - height) : start.Y, width, height));
        Arrange(image);
    }

    internal Rect Shown(NoteImage image)
    {
        var i = _items[image];
        return new Rect(Canvas.GetLeft(i), Canvas.GetTop(i), i.Width, i.Height);
    }

    /// <summary>너비를 바꾸고 높이는 비율에 맞춘다. ratio를 주지 않으면 지금 비율을 지킨다.</summary>
    internal void SetWidth(NoteImage image, double width, double? ratio = null)
    {
        var r = Shown(image);
        image.Width = Math.Clamp(width, MinWidth, BoardWidth);
        image.Height = image.Width * (ratio ?? r.Height / r.Width);
        image.X = Math.Min(r.X, BoardWidth - image.Width);
        Finish(image);
    }

    // ---- 이미지 하나 ----

    class Item : Grid
    {
        readonly NoteImage _image;
        readonly ImageLayer _layer;
        readonly BitmapSource? _bitmap;
        readonly Border _frame = new() { BorderThickness = new Thickness(2), Margin = new Thickness(-1), IsHitTestVisible = false, Visibility = Visibility.Hidden };
        readonly List<Border> _handles = new();

        Point _start;          // 누른 위치(카드 기준)
        Point _origin;         // 누를 때 이미지의 위치(카드 기준)
        Rect _startRect;
        (int H, int V)? _corner;
        bool _pressed, _dragging;
        Image? _ghost;
        Border? _line;

        public double Ratio { get; } = 1; // 높이 / 너비
        public double NaturalWidth { get; } = 64;

        public Item(NoteImage image, ImageLayer layer)
        {
            _image = image;
            _layer = layer;
            Focusable = true;
            FocusVisualStyle = null;
            Background = Brushes.Transparent;
            Cursor = Cursors.SizeAll;
            try
            {
                var path = Core.Store.ImagePath(image);
                var size = Core.ImageSize(path);
                Ratio = Math.Clamp(size.Height / size.Width, 0.02, 50);
                NaturalWidth = size.Width;
                _bitmap = Core.LoadBitmap(path, (int)Math.Min(size.Width, 1600));
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException) { }

            if (_bitmap != null)
            {
                var picture = new Image { Source = _bitmap, Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
                Children.Add(picture);
            }
            else
            {
                Children.Add(new TextBlock { Text = "\uE783", FontFamily = (FontFamily)Application.Current.FindResource("Icons"), FontSize = 24, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            }
            _frame.SetResourceReference(Border.BorderBrushProperty, "NoteDot");
            Children.Add(_frame);
            // 변을 먼저, 꼭짓점을 나중에 넣어 겹치는 곳에서는 꼭짓점이 잡히게 한다.
            foreach (var (h, v) in new[] { (0, -1), (0, 1), (-1, 0), (1, 0) }) AddEdge(h, v);
            foreach (var (h, v) in new[] { (0, -1), (0, 1), (-1, 0), (1, 0), (-1, -1), (1, -1), (-1, 1), (1, 1) }) AddHandle(h, v);

            var name = image.Description == "" ? "이미지" : image.Description;
            AutomationProperties.SetName(this, name);
            ToolTip = (image.Description == "" ? "" : image.Description + "\n") + "끌어서 이동 · 테두리를 끌어서 크기 조절\n더블클릭하면 크게 보기";
            ToolTipService.SetInitialShowDelay(this, 1200);

            MouseEnter += (_, _) => ShowHandles();
            MouseLeave += (_, _) => ShowHandles();
            GotKeyboardFocus += (_, _) => ShowHandles();
            LostKeyboardFocus += (_, _) => ShowHandles();
            MouseLeftButtonDown += (_, e) => Press(e, null);
            MouseMove += (_, e) => { if (_pressed) Drag(e.GetPosition(_layer._w.Root)); };
            MouseLeftButtonUp += (_, e) => Release(e.GetPosition(_layer._w.Root));
            LostMouseCapture += (_, _) => Cancel();
            KeyDown += OnKey;
            ContextMenuOpening += (_, _) => { Focus(); ContextMenu = BuildMenu(); };
            ContextMenu = new ContextMenu(); // 이것이 있어야 ContextMenuOpening 뒤에 열린다.
        }

        static HorizontalAlignment AlignH(int h) => h < 0 ? HorizontalAlignment.Left : h > 0 ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        static VerticalAlignment AlignV(int v) => v < 0 ? VerticalAlignment.Top : v > 0 ? VerticalAlignment.Bottom : VerticalAlignment.Center;
        static Cursor CursorOf(int h, int v) => h == 0 ? Cursors.SizeNS : v == 0 ? Cursors.SizeWE : h == v ? Cursors.SizeNWSE : Cursors.SizeNESW;

        /// <summary>손잡이가 아니어도 테두리 선 어디든 잡을 수 있게 하는 투명한 띠.</summary>
        void AddEdge(int h, int v)
        {
            var edge = new Border { Background = Brushes.Transparent, Margin = new Thickness(-4), Cursor = CursorOf(h, v) };
            if (h != 0) { edge.Width = 8; edge.HorizontalAlignment = AlignH(h); }
            else { edge.Height = 8; edge.VerticalAlignment = AlignV(v); }
            edge.MouseLeftButtonDown += (_, e) => Press(e, (h, v));
            Children.Add(edge);
        }

        /// <summary>중심이 이미지의 가장자리 선 위에 놓이는 동그란 손잡이.</summary>
        void AddHandle(int h, int v)
        {
            var handle = new Border
            {
                Width = 12, Height = 12, Margin = new Thickness(-6), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(2), Background = Brushes.White,
                HorizontalAlignment = AlignH(h), VerticalAlignment = AlignV(v), Cursor = CursorOf(h, v), Visibility = Visibility.Hidden, Tag = (h, v),
            };
            handle.SetResourceReference(Border.BorderBrushProperty, "NoteDot");
            handle.MouseLeftButtonDown += (_, e) => Press(e, (h, v));
            _handles.Add(handle);
            Children.Add(handle);
        }

        void ShowHandles()
        {
            var v = IsMouseOver || IsKeyboardFocused || _pressed ? Visibility.Visible : Visibility.Hidden;
            _frame.Visibility = v;
            Panel.SetZIndex(this, v == Visibility.Visible ? 1 : 0); // 옆 이미지가 손잡이를 가리지 않게 한다.
            foreach (var handle in _handles)
            {
                // 작은 이미지에서는 꼭짓점과 붙어 버리는 가운데 손잡이를 숨긴다.
                var (h, vert) = ((int, int))handle.Tag;
                bool room = (h != 0 || Width >= 44) && (vert != 0 || Height >= 44);
                handle.Visibility = room ? v : Visibility.Hidden;
            }
        }

        public void Place(Rect r)
        {
            Canvas.SetLeft(this, r.X);
            Canvas.SetTop(this, r.Y);
            Width = r.Width;
            Height = r.Height;
            ShowHandles();
        }

        void Press(MouseButtonEventArgs e, (int, int)? corner)
        {
            e.Handled = true;
            Focus();
            if (corner == null && e.ClickCount == 2) { _layer.ViewRequested?.Invoke(_image); return; }
            var root = _layer._w.Root;
            _start = e.GetPosition(root);
            _origin = TranslatePoint(new Point(), root);
            _startRect = _layer.Shown(_image);
            _corner = corner;
            _pressed = CaptureMouse();
        }

        void Drag(Point p)
        {
            var delta = p - _start;
            if (!_dragging)
            {
                if (delta.Length < 4) return;
                _dragging = true;
                if (_corner == null) BeginGhost();
            }
            if (_corner is { } c) { _layer.Resize(_image, _startRect, c.H, c.V, delta); return; }

            var canvas = _layer._w.DragBoard;
            var at = _origin + delta;
            Canvas.SetLeft(_ghost!, at.X);
            Canvas.SetTop(_ghost!, at.Y);
            // 놓으면 들어갈 자리를 선으로 보여 준다.
            var w = _layer._w;
            var (zone, y) = _image.Zone == Free ? (Free, 0) : _layer.ZoneAt(_image, p.Y);
            _line!.Visibility = zone == _image.Zone ? Visibility.Collapsed : Visibility.Visible;
            Canvas.SetLeft(_line, 12);
            Canvas.SetTop(_line, y - 2);
        }

        void BeginGhost()
        {
            Opacity = 0.3;
            _ghost = new Image { Source = _bitmap, Width = Width, Height = Height, Stretch = Stretch.Fill, Opacity = 0.8 };
            _line = new Border { Height = 4, Width = _layer.BoardWidth, CornerRadius = new CornerRadius(2), Visibility = Visibility.Collapsed };
            _line.SetResourceReference(Border.BackgroundProperty, "NoteDot");
            _layer._w.DragBoard.Children.Add(_line);
            _layer._w.DragBoard.Children.Add(_ghost);
        }

        void Release(Point p)
        {
            if (!_pressed) return;
            bool dragged = _dragging, resized = _corner != null;
            Reset();
            if (!dragged) return;
            if (resized) _layer.Finish(_image);
            else _layer.Drop(_image, _origin + (p - _start), p.Y);
        }

        /// <summary>Esc를 누르거나 다른 창이 끼어들면 원래대로 되돌린다.</summary>
        void Cancel()
        {
            if (!_pressed) return;
            bool restore = _dragging && _corner != null;
            Reset();
            if (!restore) return;
            SetRect(_image, _startRect);
            _layer.Arrange();
        }

        void Reset()
        {
            _pressed = _dragging = false; // 먼저 내려야 LostMouseCapture가 취소로 처리되지 않는다.
            ReleaseMouseCapture();
            Opacity = 1;
            _layer._w.DragBoard.Children.Clear();
            ShowHandles();
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (_pressed) { if (e.Key == Key.Escape) { Cancel(); e.Handled = true; } return; }
            double step = Keyboard.Modifiers == ModifierKeys.Shift ? 10 : 0;
            switch (e.Key)
            {
                case Key.Delete: _layer._w.RemoveImage(_image); break;
                case Key.Enter: _layer.ViewRequested?.Invoke(_image); break;
                case Key.Right or Key.Down when step > 0: _layer.SetWidth(_image, Width + step); break;
                case Key.Left or Key.Up when step > 0: _layer.SetWidth(_image, Width - step); break;
                case Key.Left or Key.Right or Key.Up or Key.Down:
                    var p = TranslatePoint(new Point(), _layer._w.Root);
                    p += e.Key switch { Key.Left => new Vector(-10, 0), Key.Right => new Vector(10, 0), Key.Up => new Vector(0, -10), _ => new Vector(0, 10) };
                    _layer.Drop(_image, p, p.Y + Height / 2);
                    break;
                default: return;
            }
            e.Handled = true;
        }

        ContextMenu BuildMenu()
        {
            var menu = new ContextMenu();
            void Add(string text, Action action) => menu.Items.Add(NoteWindow.MenuItem(text, action));
            Add("크게 보기", () => _layer.ViewRequested?.Invoke(_image));
            Add("메모 너비에 맞추기", () => _layer.SetWidth(_image, _layer.BoardWidth));
            Add("원래 크기", () => _layer.SetWidth(_image, NaturalWidth, Ratio));
            if (Math.Abs(Height / Width - Ratio) > 0.01) Add("원본 비율로 되돌리기", () => _layer.SetWidth(_image, Width, Ratio));
            int text = _layer._w.Note.Blocks().IndexOf(BlockFlow.Text);
            foreach (var (label, zone) in new[] { ("글 위쪽에 놓기", BlockFlow.GapZones[text]), ("글 아래쪽에 놓기", BlockFlow.GapZones[text + 1]) })
                if (_image.Zone != zone) Add(label, () => _layer.MoveToZone(_image, zone));
            if (_image.Zone != BlockFlow.GapZones[^1] && (_layer._w.Note.Tasks != null || _layer._w.Note.Schedule != null || _layer._w.Note.Anniversaries != null))
                Add("맨 아래에 놓기", () => _layer.MoveToZone(_image, BlockFlow.GapZones[^1]));
            if (_image.Zone != Free) Add("자유롭게 띄우기 (글과 겹침)", () => _layer.MoveToZone(_image, Free));
            Add("이미지 복사", () => { if (Exporter.CopyImage(_image)) _layer._w.ShowToast("이미지를 복사했습니다."); });
            Add("다른 이름으로 저장...", () => NoteWindow.SaveImageAs(_image, _layer._w));
            Add("이미지 삭제", () => _layer._w.RemoveImage(_image));
            return menu;
        }
    }
}
