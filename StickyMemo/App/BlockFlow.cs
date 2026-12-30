using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace StickyMemo;

/// <summary>
/// 본문, 작업 항목, 일정표, 기념일의 위아래 순서를 관리한다.
/// 메모는 이미지 자리와 블록이 번갈아 쌓이고, 이미지 자리로 시작해 이미지 자리로 끝난다.
/// </summary>
class BlockFlow
{
    public const string Text = "Text", Tasks = "Tasks", Schedule = "Schedule", Anniversaries = "Anniversaries";

    /// <summary>이미지 자리 순서대로 적은 NoteImage.Zone 값. 예전에 저장한 메모와 맞추느라 순서대로가 아니다.</summary>
    public static readonly int[] GapZones = { 0, 1, 4, 5, 2 };

    readonly NoteWindow _w;
    public event Action? Changed;

    public BlockFlow(NoteWindow window) { _w = window; }

    Note Note => _w.Note;

    public FrameworkElement Host(string block) => block switch { Tasks => _w.TaskScroll, Schedule => _w.ScheduleScroll, Anniversaries => _w.AnniversaryScroll, _ => _w.TextHost };

    public bool IsShown(string block) => block switch { Tasks => Note.Tasks != null, Schedule => Note.Schedule != null, Anniversaries => Note.Anniversaries != null, _ => true };

    public void Apply()
    {
        var order = Note.Blocks();
        for (int i = 0; i < order.Count; i++)
        {
            Grid.SetRow(Host(order[i]), 2 + i * 2);
        }
    }

    // ---- 순서 바꾸기 ----
    // 블록과 이미지 자리를 한 줄로 늘어놓은 목록에서 옮긴 뒤, 이미지 자리 번호를 다시 매긴다.

    List<string> Tokens()
    {
        var tokens = new List<string> { $"{GapZones[0]}" };
        foreach (var block in Note.Blocks()) { tokens.Add(block); tokens.Add($"{GapZones[tokens.Count / 2]}"); }
        return tokens;
    }

    bool IsSolid(string token) => int.TryParse(token, out int zone) ? Note.Images.Any(i => i.Zone == zone) : IsShown(token);

    FrameworkElement Element(string token) => int.TryParse(token, out int zone) ? _w.Pictures.Scroll(zone) : Host(token);

    /// <summary>블록을 before 앞으로 옮긴다. null이면 맨 끝으로 옮긴다.</summary>
    internal bool Move(string block, string? before)
    {
        if (before == block) return false;
        var tokens = Tokens();
        var visible = tokens.Where(IsSolid).ToList();
        tokens.Remove(block);
        tokens.Insert(before == null ? tokens.Count : tokens.IndexOf(before), block);
        if (tokens.Where(IsSolid).SequenceEqual(visible)) return false;

        _w.Pictures.Freeze();
        var order = new List<string>();
        var moved = new List<(NoteImage Image, int Zone, double Shift)>();
        var bottoms = new double[GapZones.Length];
        foreach (var token in tokens)
        {
            if (!int.TryParse(token, out int zone)) { order.Add(token); continue; }
            var images = Note.Images.Where(i => i.Zone == zone).ToList();
            if (images.Count == 0) continue;
            // 블록이 빠지면서 만난 두 이미지 묶음은 위아래로 이어 붙인다.
            int gap = order.Count;
            foreach (var i in images) moved.Add((i, GapZones[gap], bottoms[gap]));
            bottoms[gap] += images.Max(i => i.Y + i.Height) + 6;
        }
        foreach (var (image, zone, shift) in moved) { image.Zone = zone; image.Y += shift; }
        Note.Order = order;
        Apply();
        _w.Pictures.Load();
        Changed?.Invoke();
        return true;
    }

    /// <summary>새로 넣은 블록은 맨 아래에 둔다.</summary>
    public void PlaceLast(string block) { if (!Move(block, null)) Apply(); }

    internal bool Step(string block, int direction)
    {
        var solid = Tokens().Where(IsSolid).ToList();
        int i = solid.IndexOf(block);
        if (direction < 0) return i > 0 && Move(block, solid[i - 1]);
        if (i >= solid.Count - 1) return false;
        return Move(block, i + 2 < solid.Count ? solid[i + 2] : null);
    }

    // ---- 끌기 ----

    double Edge(FrameworkElement e, double part) => e.TranslatePoint(new Point(0, e.ActualHeight * part), _w.Root).Y;

    /// <summary>포인터 높이에 해당하는 자리. 돌려주는 블록이나 이미지 묶음의 바로 앞이다.</summary>
    string? TargetAt(string block, double y) =>
        Tokens().Where(t => t != block && IsSolid(t)).FirstOrDefault(t => Edge(Element(t), 0.5) > y);

    /// <summary>끄는 방향의 앞쪽 가장자리. 이 선이 옆 블록의 가운데를 넘으면 자리가 바뀐다.</summary>
    internal static double LeadingEdge(double top, double height, double delta) => top + delta + (delta > 0 ? height : 0);

    internal bool DropAt(string block, double y) => Move(block, TargetAt(block, y));

    /// <summary>제목 줄을 잡고 블록 전체를 끌 수 있게 한다.</summary>
    public void MakeDraggable(FrameworkElement header, string block)
    {
        Point start = default, origin = default;
        bool pressed = false, dragging = false;
        Border? ghost = null, line = null;
        var host = Host(block);

        void Reset()
        {
            pressed = dragging = false;
            header.ReleaseMouseCapture();
            host.Opacity = 1;
            _w.DragBoard.Children.Clear();
        }

        header.MouseLeftButtonDown += (_, e) =>
        {
            start = e.GetPosition(_w.Root);
            origin = host.TranslatePoint(new Point(), _w.Root);
            _w.Focus(); // Esc로 취소할 수 있게 키 입력을 창이 받는다.
            pressed = header.CaptureMouse();
            e.Handled = true;
        };
        header.MouseMove += (_, e) =>
        {
            if (!pressed) return;
            if (Keyboard.IsKeyDown(Key.Escape)) { Reset(); return; }
            var p = e.GetPosition(_w.Root);
            if (!dragging)
            {
                if ((p - start).Length < 4) return;
                dragging = true;
                var content = (FrameworkElement)((ScrollViewer)host).Content;
                ghost = new Border
                {
                    Width = host.ActualWidth, Height = host.ActualHeight, Opacity = 0.85, CornerRadius = new CornerRadius(12),
                    Child = new System.Windows.Shapes.Rectangle { Fill = new VisualBrush(content) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top } },
                };
                ghost.SetResourceReference(Border.BackgroundProperty, "NoteBg");
                line = new Border { Height = 4, Width = Math.Max(0, _w.Root.ActualWidth - 24), CornerRadius = new CornerRadius(2) };
                line.SetResourceReference(Border.BackgroundProperty, "NoteDot");
                host.Opacity = 0.3;
                Canvas.SetLeft(line, 12);
                _w.DragBoard.Children.Add(ghost);
                _w.DragBoard.Children.Add(line);
            }
            Canvas.SetLeft(ghost!, origin.X);
            Canvas.SetTop(ghost!, origin.Y + (p.Y - start.Y));
            var solid = Tokens().Where(t => t != block && IsSolid(t)).ToList();
            var target = TargetAt(block, LeadingEdge(origin.Y, host.ActualHeight, p.Y - start.Y));
            Canvas.SetTop(line!, (target != null ? Edge(Element(target), 0) : Edge(Element(solid[^1]), 1)) - 2);
        };
        header.MouseLeftButtonUp += (_, e) =>
        {
            if (!pressed) return;
            bool drop = dragging;
            double y = LeadingEdge(origin.Y, host.ActualHeight, e.GetPosition(_w.Root).Y - start.Y);
            Reset();
            if (drop) DropAt(block, y);
        };
        header.LostMouseCapture += (_, _) => { if (pressed) Reset(); };

        header.ContextMenu = new ContextMenu();
        header.ContextMenu.Items.Add(NoteWindow.MenuItem("위로 이동", () => Step(block, -1)));
        header.ContextMenu.Items.Add(NoteWindow.MenuItem("아래로 이동", () => Step(block, 1)));
    }
}
