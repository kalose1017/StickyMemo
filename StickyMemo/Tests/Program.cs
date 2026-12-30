using System.IO;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using StickyMemo;
using System.Windows.Controls;
using Span = StickyMemo.Span;

// 실제 창을 띄워 기능을 확인한다. 사용법: StickyMemo.Tests <결과 이미지를 둘 폴더> [sections images drawing blocks]
static class Program
{
    static int _failed;

    static void Check(string name, bool ok, string detail = "")
    {
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(ok ? "" : "  " + detail)}");
        if (!ok) _failed++;
    }

    static void Pump(int ms = 60)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    static void Shot(Window w, string path)
    {
        Pump(150);
        var dpi = VisualTreeHelper.GetDpi(w);
        var root = (FrameworkElement)w.Content;
        var b = new RenderTargetBitmap((int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        b.Render(root);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(b));
        using var s = File.Create(path);
        enc.Save(s);
    }

    static TextRange Find(NoteWindow w, string text)
    {
        for (var p = w.Editor.Document.ContentStart; p != null; p = p.GetNextContextPosition(LogicalDirection.Forward))
        {
            if (p.GetPointerContext(LogicalDirection.Forward) != TextPointerContext.Text) continue;
            int i = p.GetTextInRun(LogicalDirection.Forward).IndexOf(text, StringComparison.Ordinal);
            if (i >= 0) return new TextRange(p.GetPositionAtOffset(i), p.GetPositionAtOffset(i + text.Length));
        }
        throw new Exception("없는 글자: " + text);
    }

    static void Select(NoteWindow w, string text) { var r = Find(w, text); w.Editor.Selection.Select(r.Start, r.End); }

    static Span? SpanOf(Note n, string text) => n.Body.SelectMany(p => p.Spans).FirstOrDefault(s => s.Text.Contains(text));

    static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (var x in All<T>(c)) yield return x;
        }
    }

    static void Click(DependencyObject root, string tip, int index = 0) =>
        All<Button>(root).Where(b => (b.ToolTip as string) == tip).ElementAt(index).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    static ComboBox Named(DependencyObject root, string name) => All<ComboBox>(root).First(c => System.Windows.Automation.AutomationProperties.GetName(c) == name);

    static void TestSections(string output, string dir)
    {
        var w = Core.NewNote(null);
        var n = w.Note;
        w.SetColor("Ocean");
        w.TitleBox.Text = "이번 주 계획";
        w.Editor.AppendText("금요일까지 정리하기");
        w.Left = 300; w.Top = 60;
        Click(w, "업무표 넣기"); Pump();
        Click(w, "업무 추가"); Click(w, "업무 추가"); Pump();
        var names = new[] { "보고서 작성", "발표자료 준비", "분석자료 확인" };
        var fields = All<RichField>(w.Root).ToList();
        for (int i = 0; i < 3; i++) fields[i].Text = names[i];
        Pump();
        string Order() => string.Join(",", n.Tasks!.Select(t => t.Text));
        string Shown() => string.Join(",", All<Grid>(w.Root).Where(g => g.Tag is TaskItem).Select(g => ((TextBlock)((Border)g.Children[0]).Child).Text + ((RichField)g.Children[1]).Text));
        Check("업무 추가와 번호", Shown() == "1보고서 작성,2발표자료 준비,3분석자료 확인", Shown());
        // 업무 글의 서식: 선택한 부분에만, 본문에는 영향 없이
        void Pick(RichField f, int from, int length)
        {
            var run = f.Document.ContentStart;
            while (run.GetPointerContext(LogicalDirection.Forward) != TextPointerContext.Text) run = run.GetNextContextPosition(LogicalDirection.Forward);
            f.Selection.Select(run.GetPositionAtOffset(from), run.GetPositionAtOffset(from + length));
            w.SetActive(f);
        }
        Check("서식 없는 항목은 글만 저장", n.Tasks!.All(t => t.Spans == null));
        Pick(fields[0], 0, 3);
        w.HandleKey(Key.B, ModifierKeys.Control); w.HandleKey(Key.U, ModifierKeys.Control);
        Check("업무에 굵게와 밑줄", n.Tasks[0].Spans is [{ Text: "보고서", Bold: true, Underline: true, Strike: false }, { Text: " 작성", Bold: false, Underline: false }]);
        fields[2].SelectAll(); w.SetActive(fields[2]);
        w.HandleKey(Key.I, ModifierKeys.Control); w.HandleKey(Key.T, ModifierKeys.Control);
        Check("업무에 기울임과 취소선", n.Tasks[2].Spans is [{ Text: "분석자료 확인", Italic: true, Strike: true }] && w.StrikeButton.IsChecked == true && w.ItalicButton.IsChecked == true);
        w.CommitText();
        Check("본문 서식은 그대로", n.Body.SelectMany(p => p.Spans).All(s => !s.Bold && !s.Italic && !s.Underline && !s.Strike) && !w.BulletButton.IsEnabled);
        w.HandleKey(Key.T, ModifierKeys.Control);
        Check("취소선만 해제(업무)", n.Tasks[2].Spans is [{ Italic: true, Strike: false }]);
        w.HandleKey(Key.T, ModifierKeys.Control);
        w.SetActive(w.Editor);
        Check("본문으로 돌아오면 단추 상태도 바뀜", w.StrikeButton.IsChecked == false && w.BulletButton.IsEnabled);
        double tall = fields[1].ActualHeight; fields[1].Text = "아주 긴 업무 내용은 잘리지 않고 다음 줄로 넘어가면서 칸의 높이가 늘어나야 합니다"; Pump();
        Check("긴 업무는 줄바꿈", fields[1].ActualHeight > tall * 1.5, $"{tall} {fields[1].ActualHeight}");
        fields[1].Text = names[1]; Pump();
        Check("한 줄이면 원래 높이", fields[1].ActualHeight == tall && tall < 32, $"{tall}");

        w.Sections.BeginDrag(2); w.Sections.DragTo(2); w.Sections.EndDrag(); Pump();
        Check("드래그로 맨 위로", Shown() == "1분석자료 확인,2보고서 작성,3발표자료 준비", Shown());
        w.Sections.BeginDrag(0); w.Sections.DragTo(1000); w.Sections.EndDrag(); Pump();
        Check("드래그로 맨 아래로", Order() == "보고서 작성,발표자료 준비,분석자료 확인", Order());
        Click(w, "업무 삭제", 1); Pump();
        Check("업무 삭제 후 번호", Shown() == "1보고서 작성,2분석자료 확인", Shown());

        Click(w, "일정표 넣기"); Pump();
        Click(w, "연도 추가"); Pump();
        int year = DateTime.Today.Year;
        Check("연도 추가", n.Schedule!.Select(y => y.Year).SequenceEqual(new[] { year, year + 1 }));
        void Plan(int card, int row, int month, int day, string text)
        {
            Click(w, "일정 추가", card); Pump();
            var item = n.Schedule![card].Items[^1];
            var g = All<Grid>(w.Root).First(x => x.Tag == item);
            Named(g, "월").SelectedIndex = month - 1;
            Named(g, "일").SelectedIndex = day - 1;
            All<RichField>(g).First().Text = text;
            Pump();
        }
        Plan(0, 0, 12, 24, "송년회"); Plan(0, 1, 3, 10, "워크숍"); Plan(0, 2, 3, 2, "개강"); Plan(1, 0, 1, 2, "신년회");
        var party = All<RichField>(All<Grid>(w.Root).First(g => g.Tag == n.Schedule![0].Items[^1])).First();
        party.SelectAll(); w.SetActive(party);
        foreach (var k in new[] { Key.B, Key.I, Key.U, Key.T }) w.HandleKey(k, ModifierKeys.Control);
        Check("일정에 네 가지 서식 함께", n.Schedule![0].Items[^1].Spans is [{ Text: "송년회", Bold: true, Italic: true, Underline: true, Strike: true }]);
        var expect = "개강,워크숍,송년회";
        var ui = string.Join(",", All<Grid>(w.Root).Where(g => g.Tag is ScheduleItem i && n.Schedule![0].Items.Contains(i)).Select(g => All<RichField>(g).First().Text));
        Check("날짜순 자동 정렬", string.Join(",", n.Schedule![0].Items.Select(i => i.Text)) == expect && ui == expect, ui);
        var first = All<Grid>(w.Root).First(g => g.Tag == n.Schedule[0].Items[0]);
        Named(first, "일").SelectedIndex = 30;
        Named(first, "월").SelectedIndex = 1; Pump();
        Check("2월로 바꾸면 날짜 보정", Named(first, "일").Items.Count == DateTime.DaysInMonth(year, 2) && n.Schedule[0].Items.First(i => i.Text == "개강").Day == DateTime.DaysInMonth(year, 2));
        Click(w, "일정 삭제", 0); Pump();
        Check("일정 삭제", n.Schedule[0].Items.Count == 2);

        var blocks = new FrameworkElement[] { w.TaskScroll, w.ScheduleScroll };
        Check("업무와 일정이 겹치지 않음", blocks[1].TranslatePoint(new Point(), w.Root).Y >= blocks[0].TranslatePoint(new Point(), w.Root).Y + blocks[0].ActualHeight);
        Check("메모가 자동으로 길어짐", w.ActualHeight > 364 && w.TaskScroll.ScrollableHeight < 1 && w.ScheduleScroll.ScrollableHeight < 1, $"{w.ActualHeight}");
        Shot(w, Path.Combine(output, "sections-ocean.png"));
        w.SetColor("Coral");
        Shot(w, Path.Combine(output, "sections-coral.png"));
        Core.Settings.Theme = "Dark"; Core.ApplyTheme();
        Shot(w, Path.Combine(output, "sections-dark.png"));
        Core.Settings.Theme = "Light"; Core.ApplyTheme();

        for (int i = 0; i < 40; i++) Click(w, "업무 추가");
        Pump(300);
        var area = Native.WorkArea(w);
        Check("화면보다 길면 화면 안에서 스크롤", w.ActualHeight <= area.Height + 1 && w.Top + w.ActualHeight <= area.Bottom + 1 && w.TaskScroll.ScrollableHeight > 0 && w.Toolbar.TranslatePoint(new Point(0, 0), w).Y <= w.ActualHeight, $"{w.Top} {w.ActualHeight} {area}");

        Core.Flush();
        var s = new Store(dir); s.Load();
        var c = s.Data.Notes.First(x => x.Id == n.Id);
        Check("업무와 일정 저장", c.Tasks!.Count == 42 && c.Schedule![1].Items[0] is { Month: 1, Day: 2, Text: "신년회" });
        Check("업무와 일정 서식 저장", c.Tasks![0].Spans is [{ Bold: true, Underline: true }, _] && c.Schedule![0].Items[^1].Spans is [{ Strike: true, Italic: true }]);
        w.Close(); w = Core.OpenNote(n); Pump(200);
        Check("다시 열어도 서식 유지", All<RichField>(w.Root).First().GetSpans() is [{ Text: "보고서", Bold: true, Underline: true }, _]);
        Check("업무와 일정 검색", n.Matches("분석자료") && n.Matches("신년회"));

        // 일정표가 먼저 있으면 업무표는 그 아래에 놓인다.
        Core.Settings.ConfirmDelete = false;
        Click(w, "업무표 전체 삭제"); Pump();
        Check("업무표 전체 삭제", n.Tasks == null && !w.TaskScroll.IsVisible && w.ScheduleScroll.IsVisible);
        Click(w, "업무표 넣기"); Pump();
        Check("나중에 넣은 항목이 아래로", n.Blocks().Where(b => b != "Anniversaries").SequenceEqual(new[] { "Text", "Schedule", "Tasks" }) && w.TaskScroll.TranslatePoint(new Point(), w.Root).Y > w.ScheduleScroll.TranslatePoint(new Point(), w.Root).Y);
        Core.DeleteNote(n, w);
        Core.Settings.ConfirmDelete = true;
    }

    static void TestBlocks(string output, string dir)
    {
        // 예전 버전의 순서와 이미지 자리는 화면에서 같은 뜻이어야 한다.
        Check("예전 순서 읽기", new Note().Blocks().SequenceEqual(new[] { "Text", "Tasks", "Schedule", "Anniversaries" }) && new Note { ScheduleFirst = true }.Blocks().SequenceEqual(new[] { "Text", "Schedule", "Tasks", "Anniversaries" })
            && new Note { Order = new() { "Text", "Text", "Tasks" } }.Blocks().Distinct().Count() == 4);

        var w = Core.NewNote(null);
        var n = w.Note;
        w.Left = 300; w.Top = 40;
        w.TitleBox.Text = "블록 이동";
        w.Editor.AppendText("본문입니다");
        Click(w, "업무표 넣기"); Pump(); All<RichField>(w.TaskScroll).First().Text = "보고서 작성";
        Click(w, "일정표 넣기"); Pump(); Click(w, "일정 추가"); Pump(); All<RichField>(w.ScheduleScroll).First().Text = "워크숍";
        NoteImage Add(Color c, int zone)
        {
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen()) dc.DrawRectangle(new SolidColorBrush(c), null, new Rect(0, 0, 120, 40));
            var b = new RenderTargetBitmap(120, 40, 96, 96, PixelFormats.Pbgra32); b.Render(v);
            w.AddImage(Core.ImportImage(b)); Pump();
            w.Pictures.MoveToZone(n.Images[^1], zone); Pump();
            return n.Images[^1];
        }
        var red = Add(Colors.IndianRed, 1);   // 본문과 업무 사이
        var blue = Add(Colors.SteelBlue, 4);  // 업무와 일정 사이
        double Y(FrameworkElement e, double part = 0.5) => e.TranslatePoint(new Point(0, e.ActualHeight * part), w.Root).Y;
        double ImageY(NoteImage i) => (i.Zone switch { 0 => w.Board0, 1 => w.Board1, 2 => w.Board2, 5 => w.Board5, _ => w.Board4 }).TranslatePoint(new Point(0, i.Y + i.Height / 2), w.Root).Y;
        string Seen()
        {
            Pump(100);
            return string.Join(" ", new (string, double)[] { ("글", Y(w.TextHost)), ("업무", Y(w.TaskScroll)), ("일정", Y(w.ScheduleScroll)), ("빨강", ImageY(red)), ("파랑", ImageY(blue)) }.OrderBy(x => x.Item2).Select(x => x.Item1));
        }
        void Expect(string name, string order) { var seen = Seen(); Check(name, seen == order, seen); }

        Expect("처음 배치", "글 빨강 업무 파랑 일정");
        w.Flow.DropAt("Tasks", Y(w.TextHost, 0) + 2);
        Expect("업무표를 글 위로", "업무 글 빨강 파랑 일정");
        Check("만난 이미지끼리 겹치지 않음", Math.Abs(ImageY(blue) - ImageY(red)) >= 40);
        Shot(w, Path.Combine(output, "blocks-top.png"));
        w.Flow.DropAt("Schedule", 0);
        Expect("일정표를 맨 위로", "일정 업무 글 빨강 파랑");
        w.Flow.DropAt("Tasks", w.Root.ActualHeight);
        Expect("업무표를 맨 아래로", "일정 글 빨강 파랑 업무");
        Check("같은 자리에 놓으면 그대로", !w.Flow.DropAt("Tasks", Y(w.TaskScroll)));
        Check("메뉴로 위로 이동", w.Flow.Step("Tasks", -1)); Expect("이미지 위로 한 칸", "일정 글 업무 빨강 파랑");
        Check("메뉴로 아래로 이동", w.Flow.Step("Schedule", 1)); Expect("글 아래로 한 칸", "글 일정 업무 빨강 파랑");
        Check("더 내려갈 수 없으면 그대로", w.Flow.Step("Tasks", 1) && !w.Flow.Step("Tasks", 1));
        Expect("맨 아래", "글 일정 빨강 파랑 업무");
        w.Pictures.Drop(red, new Point(12, 0), Y(w.TextHost, 0) + 1);
        Expect("순서를 바꾼 뒤에도 이미지 이동", "빨강 글 일정 파랑 업무");
        Check("내용은 그대로", n.Tasks![0].Text == "보고서 작성" && n.Schedule![0].Items[0].Text == "워크숍");
        Check("메모가 길어져 잘리지 않음", w.TaskScroll.ScrollableHeight < 1 && w.ScheduleScroll.ScrollableHeight < 1 && w.Editor.ExtentHeight <= w.Editor.ViewportHeight + 1);

        // 끌기 준비가 된 제목 줄인지 실제 화면 위치로 확인한다.
        var header = (Grid)((StackPanel)w.TaskScroll.Content).Children[0];
        var hit = w.Root.InputHitTest(header.TranslatePoint(new Point(header.ActualWidth / 2, 16), w.Root));
        Check("제목 줄 빈 곳도 잡힘", hit == header, $"{hit}");

        Core.Flush();
        w.Close(); w = Core.OpenNote(n); Pump(100);
        Expect("다시 열어도 같은 순서", "빨강 글 일정 파랑 업무");
        var s = new Store(dir); s.Load();
        Check("순서 저장", s.Data.Notes.First(x => x.Id == n.Id).Blocks().Where(b => b != "Anniversaries").SequenceEqual(new[] { "Text", "Schedule", "Tasks" }));
        Core.Settings.ConfirmDelete = false;
        Core.DeleteNote(n, w);
        Core.Settings.ConfirmDelete = true;
    }

    /// <summary>본문 칸이 적힌 줄만큼만 차지하고, 조금만 끌어도 블록이 본문을 넘어가는지 확인한다.</summary>
    static void TestTextArea(string output)
    {
        var w = Core.NewNote(null);
        var n = w.Note;
        w.Left = 300; w.Top = 40; w.Height = 560;
        Click(w, "업무표 넣기"); Pump();
        for (int i = 0; i < 3; i++) Click(w, "업무 추가");
        Pump(100);
        double Top(FrameworkElement e) => e.TranslatePoint(new Point(), w.Root).Y;
        double line = w.TextHost.ActualHeight;
        Check("빈 메모 칸은 한 줄", line is > 20 and < 40, $"{line}");
        Check("업무표가 메모 칸 바로 아래", Math.Abs(Top(w.TaskScroll) - Top(w.TextHost) - line) < 1);
        bool Drag(double delta) => w.Flow.DropAt("Tasks", BlockFlow.LeadingEdge(Top(w.TaskScroll), w.TaskScroll.ActualHeight, delta));
        Check("살짝 움직이면 그대로", !Drag(-5) && !Drag(5));
        Check("30만큼 올리면 메모 위로", Drag(-30) && n.Blocks()[0] == "Tasks"); Pump(100);
        Shot(w, Path.Combine(output, "text-empty.png"));
        Check("30만큼 내리면 다시 메모 아래로", Drag(30) && n.Blocks()[0] == "Text"); Pump(100);
        w.Editor.AppendText("한 줄\r\n두 줄\r\n세 줄"); Pump(100);
        double three = w.TextHost.ActualHeight;
        Check("세 줄이면 세 줄 높이", three > line * 2 && three < line * 3 && w.Editor.ExtentHeight <= w.Editor.ViewportHeight + 1, $"{line} {three}");
        w.Editor.AppendText(string.Concat(Enumerable.Repeat("\r\n긴 본문", 60))); Pump(150);
        Check("아주 긴 본문은 안에서 스크롤", w.Editor.ExtentHeight > w.Editor.ViewportHeight + 50 && w.Toolbar.TranslatePoint(new Point(0, w.Toolbar.ActualHeight), w).Y <= w.ActualHeight - 12 && w.TaskScroll.TranslatePoint(new Point(0, w.TaskScroll.ActualHeight), w.Body).Y <= w.Body.ActualHeight + 1 && w.TaskScroll.ActualHeight > 100, $"{w.TextHost.ActualHeight} {w.TaskScroll.ActualHeight}");
        w.Editor.Document.Blocks.Clear(); Pump(150);
        Check("지우면 다시 한 줄", Math.Abs(w.TextHost.ActualHeight - line) < 2, $"{w.TextHost.ActualHeight}");
        Check("아래 빈 곳을 누르면 본문 입력", w.Root.InputHitTest(w.Blank.TranslatePoint(new Point(40, w.Blank.ActualHeight / 2), w.Root)) == w.Blank);
        Core.Settings.ConfirmDelete = false;
        Core.DeleteNote(n, w);
        Core.Settings.ConfirmDelete = true;
    }

    /// <summary>메모 크기와 내용에 상관없이 기능바가 항상 같은 자리에 온전히 보이는지 확인한다.</summary>
    static void TestToolbar(string output)
    {
        var w = Core.NewNote(null);
        var n = w.Note;
        w.Left = 300; w.Top = 40;
        double barHeight = 0;
        Pump(150); // 창이 열리면서 스스로 맞추는 것이 끝난 뒤에 조작한다.
        string Problem()
        {
            // 다른 창을 보다가 메모를 클릭한 상황: 숨었다가 다시 나타난다.
            w.SetChromeVisible(false); Pump(40);
            if (w.Toolbar.IsVisible) return "숨지 않음";
            w.SetChromeVisible(true); Pump(40);
            var at = w.Toolbar.TranslatePoint(new Point(), w);
            double gap = w.ActualHeight - 12 - (at.Y + w.Toolbar.ActualHeight);
            if (barHeight == 0) barHeight = w.Toolbar.ActualHeight;
            if (Math.Abs(gap - 11) > 1.5) return $"아래 여백 {gap}";
            if (w.Toolbar.ActualHeight != barHeight || barHeight > 70) return $"높이 {w.Toolbar.ActualHeight}";
            if (at.X < 12 || at.X + w.Toolbar.ActualWidth > w.ActualWidth - 12) return $"좌우 {at.X}";
            foreach (var b in All<System.Windows.Controls.Primitives.ButtonBase>(w.Toolbar))
            {
                if (b.ActualWidth < 18) return $"단추 너비 {b.ActualWidth}";
                var hit = w.InputHitTest(b.TranslatePoint(new Point(b.ActualWidth / 2, b.ActualHeight / 2), w)) as DependencyObject;
                while (hit != null && hit != b) hit = VisualTreeHelper.GetParent(hit);
                if (hit == null && b.IsEnabled) return $"누를 수 없음: {b.ToolTip}";
            }
            return "";
        }
        void Sizes(string name)
        {
            var bad = new List<string>();
            foreach (var (width, height) in new (double, double)[] { (344, 600), (344, 364), (344, 260), (344, 200), (270, 200), (270, 364), (600, 200) })
            {
                w.Width = width; w.Height = height; Pump(40);
                if (Problem() is { Length: > 0 } p) bad.Add($"{width}x{height}: {p}");
            }
            Check(name, bad.Count == 0, string.Join(" / ", bad));
        }
        Sizes("빈 메모");
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen()) dc.DrawRectangle(Brushes.SteelBlue, null, new Rect(0, 0, 280, 220));
        var bmp = new RenderTargetBitmap(280, 220, 96, 96, PixelFormats.Pbgra32); bmp.Render(v);
        w.AddImage(Core.ImportImage(bmp)); Pump(80);
        Sizes("이미지가 있는 메모");
        w.Width = 344; w.Height = 200; Pump(60);
        Shot(w, Path.Combine(output, "toolbar-image.png"));
        Check("작은 메모에서 이미지는 스크롤", w.Zone0.ScrollableHeight > 0);
        w.Editor.AppendText(string.Concat(Enumerable.Repeat("긴 본문입니다\r\n", 40))); Pump(60);
        Sizes("이미지와 긴 글");
        Click(w, "업무표 넣기"); Pump();
        for (int i = 0; i < 6; i++) Click(w, "업무 추가");
        Click(w, "일정표 넣기"); Pump(); Click(w, "일정 추가"); Pump(80);
        Sizes("모든 항목");
        w.Width = 270; w.Height = 260; Pump(60);
        Shot(w, Path.Combine(output, "toolbar-all.png"));
        Core.Settings.ConfirmDelete = false;
        Core.DeleteNote(n, w);
        Core.Settings.ConfirmDelete = true;
    }

    /// <summary>기능바가 숨으면 메모가 접히고, 보이면 원래 크기로 돌아오는지 확인한다.</summary>
    static void TestFold(string output, string dir)
    {
        var w = Core.NewNote(null);
        var n = w.Note;
        w.TitleBox.Text = "접기";
        w.Editor.AppendText("첫 줄\r\n둘째 줄\r\n셋째 줄");
        Click(w, "업무표 넣기"); Pump();
        w.Left = 300; w.Top = 60; Pump(100);
        w.SetChromeVisible(true); Pump();
        Rect Where(FrameworkElement e) => new(e.PointToScreen(new Point()), e.RenderSize);
        double full = w.ActualHeight, top = w.Top, bar = w.Toolbar.ActualHeight;
        var text = Where(w.TextHost); var tasks = Where(w.TaskScroll); var body = Where(w.Body);
        Shot(w, Path.Combine(output, "fold-open.png"));
        w.SetChromeVisible(false); Pump();
        Check("기능바가 숨으면 메모가 접힘", Math.Abs(full - w.ActualHeight - (bar + 8)) < 1 && w.Top == top, $"{full} {w.ActualHeight} {bar}");
        Check("접혀도 내용은 제자리", Where(w.TextHost) == text && Where(w.TaskScroll) == tasks && Where(w.Body) == body);
        Shot(w, Path.Combine(output, "fold-closed.png"));
        Check("접힌 동안에도 펼친 크기로 저장", Math.Abs(n.Height - full) < 0.5, $"{n.Height} {full}");
        w.SetChromeVisible(true); Pump();
        Check("클릭하면 원래 크기로", w.ActualHeight == full && w.Top == top && Where(w.TextHost) == text);
        for (int i = 0; i < 20; i++) { w.SetChromeVisible(false); w.SetChromeVisible(true); }
        Pump();
        Check("여러 번 반복해도 크기 그대로", w.ActualHeight == full && n.Height == full && w.Top == top, $"{w.ActualHeight}");

        w.Height = 228; Pump();
        w.SetChromeVisible(false); Pump(); double small = w.ActualHeight;
        w.SetChromeVisible(true); Pump();
        Check("가장 작은 메모도 접고 펼침", small < 165 && w.ActualHeight == 228, $"{small} {w.ActualHeight}");

        // 화면 맨 아래에 놓인 메모
        w.Height = 300; w.SetChromeVisible(false); Pump();
        var area = Native.WorkArea(w);
        w.Top = area.Bottom - w.ActualHeight + 12; Pump();
        double low = w.Top;
        w.SetChromeVisible(true); Pump();
        double cardBottom = w.Top + w.ActualHeight - 12;
        Check("화면 아래에서는 위로 올려 기능바가 보임", cardBottom <= area.Bottom + 1 && w.Top < low, $"{cardBottom} {area.Bottom}");
        w.SetChromeVisible(false); Pump();
        Check("다시 접으면 원래 자리", Math.Abs(w.Top - low) < 1, $"{w.Top} {low}");
        w.SetChromeVisible(true); w.Top = 100; Pump();
        w.SetChromeVisible(false); Pump();
        Check("펼친 동안 옮긴 메모는 그 자리", Math.Abs(w.Top - 100) < 1, $"{w.Top}");

        w.WindowState = WindowState.Minimized; Pump();
        w.SetChromeVisible(true); w.SetChromeVisible(false); Pump();
        w.WindowState = WindowState.Normal; Pump(150); w.SetChromeVisible(true); Pump();
        // 복원 직후에는 창이 다시 비활성화되어 접혀 있을 수 있으므로 기능바 상태에 맞는 높이인지 본다.
        double Full() => w.ActualHeight + (w.Toolbar.IsVisible ? 0 : bar + 8);
        var restored = new List<double> { Full() };
        for (int i = 0; i < 6; i++)
        {
            // 접힌 채로, 펼친 채로 번갈아 가며 기다리는 시간도 바꿔 본다.
            w.SetChromeVisible(i % 2 == 0); Pump(5 + i * 15);
            w.WindowState = WindowState.Minimized; Pump(5 + i * 15);
            w.WindowState = WindowState.Normal; Pump(200);
            w.SetChromeVisible(true); Pump(30);
            restored.Add(Full());
            if (!w.Toolbar.IsVisible) Console.WriteLine($"      (참고: {i}번째는 접힌 상태, 활성={w.IsActive})");
        }
        Check("최소화했다 열어도 원래 크기", restored.All(h => Math.Abs(h - 300) < 1) && Math.Abs(n.Height - 300) < 1, string.Join(" ", restored));

        w.SetChromeVisible(false); Pump();
        Core.Flush();
        w.Close();
        n.IsOpen = true;
        w = Core.OpenNote(n, activate: false); Pump(200);
        Check("다시 열어도 크기가 줄지 않음", Math.Abs(n.Height - 300) < 1 && Math.Abs(w.ActualHeight + (w.Toolbar.IsVisible ? 0 : bar + 8) - 300) < 1, $"{n.Height} {w.ActualHeight} {w.Toolbar.IsVisible}");
        Core.Settings.ConfirmDelete = false;
        Core.DeleteNote(n, w);
        Core.Settings.ConfirmDelete = true;
    }

    /// <summary>연속 일정의 종료일 고르기, 다음 연도에 이어서 보이기, 저장을 확인한다.</summary>
    static void TestRange(string output, string dir)
    {
        var w = Core.NewNote(null);
        var n = w.Note;
        w.TitleBox.Text = "연말 계획"; w.Left = 300; w.Top = 40;
        Click(w, "일정표 넣기"); Pump();
        n.Schedule![0].Year = 2026;
        Click(w, "연도 추가"); Pump();
        var (y26, y27) = (n.Schedule[0], n.Schedule[1]);
        Grid RowOf(ScheduleItem i) => All<Grid>(w.ScheduleScroll).First(g => g.Tag == i);
        ComboBox Box(ScheduleItem i, string name) => All<ComboBox>(RowOf(i)).First(c => System.Windows.Automation.AutomationProperties.GetName(c) == name);
        void Choose(ScheduleItem i, string name, int value) { var c = Box(i, name); c.SelectedItem = c.Items.Cast<ComboBoxItem>().First(x => (int)x.Tag == value); Pump(30); }
        int[] Options(ScheduleItem i, string name) => Box(i, name).Items.Cast<ComboBoxItem>().Select(x => (int)x.Tag).ToArray();
        void Toggle(ScheduleItem i) { Click(RowOf(i), i.IsRange ? "하루 일정으로 바꾸기" : "연속 일정으로 바꾸기"); Pump(); }
        ScheduleItem Add(int card, string text)
        {
            Click(w, "일정 추가", card); Pump();
            var i = n.Schedule[card].Items[^1];
            All<RichField>(RowOf(i)).First().Text = text;
            return i;
        }
        string Carried() => string.Join(" | ", All<Grid>(w.ScheduleScroll).Where(g => (g.ToolTip as string)?.Contains("이어집니다") == true).Select(System.Windows.Automation.AutomationProperties.GetName));
        string EndOf(ScheduleItem i) => $"{i.EndYear}-{i.EndMonth}-{i.EndDay}";

        var party = Add(0, "송년회"); Choose(party, "월", 12); Choose(party, "일", 24);
        var trip = Add(0, "신년 휴가"); Choose(trip, "월", 12); Choose(trip, "일", 31);
        var shop = Add(1, "워크숍"); Choose(shop, "월", 1); Choose(shop, "일", 10);
        Check("하루 일정은 종료일 없이 한 줄", !Box(party, "종료 일").IsVisible && RowOf(party).ActualHeight < 40, $"{RowOf(party).ActualHeight}");
        Toggle(trip);
        Check("12월 31일의 종료일은 다음 해부터", EndOf(trip) == "2027-1-1" && Options(trip, "종료 연도")[0] == 2027, EndOf(trip));
        Choose(trip, "종료 일", 3);
        Check("26년 12월 31일부터 27년 1월 3일", EndOf(trip) == "2027-1-3" && trip.Days(2026) == 4 && All<TextBlock>(RowOf(trip)).Any(t => t.Text == "4일간" && t.IsVisible));
        Check("2027년에도 이어서 보임", Carried() == "↳ 1월 3일까지 신년 휴가", Carried());
        Check("2027년에 저장된 것은 원래 일정뿐", y27.Items.Count == 1 && y26.Items.Count == 2);
        double YOf(FrameworkElement e) => e.TranslatePoint(new Point(0, e.ActualHeight / 2), RowOf(trip)).Y;
        Check("시작일, 종료일, 며칠간이 한 줄에", new[] { "일", "종료 연도", "종료 일" }.All(x => Math.Abs(YOf(Box(trip, x)) - YOf(Box(trip, "월"))) < 1) && RowOf(trip).ActualHeight < 66, $"{RowOf(trip).ActualHeight}");
        Shot(w, Path.Combine(output, "range-light.png"));
        Core.Settings.Theme = "Dark"; Core.ApplyTheme();
        double oldWidth = w.Width; w.Width = 270;
        Shot(w, Path.Combine(output, "range-dark-narrow.png"));
        var endBox = Box(trip, "종료 일");
        Check("가장 좁은 메모에서도 종료일이 안 잘림", endBox.TranslatePoint(new Point(endBox.ActualWidth, 0), RowOf(trip)).X <= RowOf(trip).ActualWidth);
        w.Width = oldWidth; Core.Settings.Theme = "Light"; Core.ApplyTheme();

        var field = All<RichField>(RowOf(trip)).First();
        field.Text = "가족 여행"; Pump();
        Check("원래 글을 고치면 이어진 줄도", Carried() == "↳ 1월 3일까지 가족 여행", Carried());
        w.Sections.GoTo(trip); Pump(100);
        Check("이어진 줄을 누르면 원래 일정으로", FocusManager.GetFocusedElement(w) == field);

        Choose(trip, "월", 11);
        Check("시작을 앞당기면 종료일 유지", trip.Day == 30 && EndOf(trip) == "2027-1-3");
        Choose(trip, "종료 연도", 2026);
        Check("시작보다 이른 종료일은 바로잡음", trip.End > trip.Start(2026) && trip.EndYear == 2026, EndOf(trip));
        Check("같은 해에 끝나면 이어진 줄 없음", Carried() == "");
        Check("같은 해면 종료 연도를 숨김", !Box(trip, "종료 연도").IsVisible);
        Choose(trip, "종료 월", 13);
        Check("다음 해로", EndOf(trip) == "2027-1-1" && Box(trip, "종료 연도").IsVisible, EndOf(trip));
        Choose(trip, "종료 연도", 2026);
        Choose(trip, "종료 월", 12); Choose(trip, "종료 일", 5);
        Check("종료일 목록은 시작일 다음부터", Options(trip, "종료 연도")[0] == 2026 && Options(trip, "종료 월").SequenceEqual(new[] { 12, 13 }), string.Join(",", Options(trip, "종료 월")));
        Choose(trip, "월", 12); Choose(trip, "일", 24);
        Check("시작을 뒤로 옮기면 기간을 유지하며 따라감", EndOf(trip) == "2027-1-4", EndOf(trip));
        Check("같은 날 시작하면 먼저 끝나는 일정이 위", y26.Items[0] == party && y26.Items[1] == trip);
        Choose(trip, "종료 연도", 2028);
        Check("여러 해에 걸친 일정", Carried() == "↳ 2028년 1월 4일까지 가족 여행", Carried());

        Core.Flush();
        var s = new Store(dir); s.Load();
        var saved = s.Data.Notes.First(x => x.Id == n.Id).Schedule![0].Items[1];
        Check("종료일 저장", EndOf(saved) == EndOf(trip) && saved.IsRange && !s.Data.Notes.First(x => x.Id == n.Id).Schedule![0].Items[0].IsRange);
        Check("검색과 목록에 기간 표시", n.BodyText.Contains("12월 24일 ~ 2028년 1월 4일 가족 여행") && n.BodyText.Contains("\n12월 24일 송년회") && n.Matches("2028년"), n.BodyText);
        w.Close(); w = Core.OpenNote(n); Pump(200);
        Check("다시 열어도 그대로", Carried() == "↳ 2028년 1월 4일까지 가족 여행" && Box(trip, "종료 연도").IsVisible);

        Toggle(trip);
        Check("하루 일정으로 되돌리기", !trip.IsRange && Carried() == "" && RowOf(trip).ActualHeight < 40);
        Toggle(trip); Choose(trip, "종료 연도", 2027);
        Check("다시 이어짐", Carried() == "↳ 1월 1일까지 가족 여행", Carried());
        void ChooseYear(int value) { var c = All<ComboBox>(w.ScheduleScroll).First(c => System.Windows.Automation.AutomationProperties.GetName(c) == "연도"); c.SelectedItem = c.Items.Cast<ComboBoxItem>().First(x => (int)x.Tag == value); Pump(); }
        ChooseYear(2025);
        Check("연도를 바꾸면 종료일도 같이 옮겨짐", EndOf(trip) == "2026-1-1" && trip.Days(2025) == 9 && Carried() == "", EndOf(trip));
        ChooseYear(2026);
        Check("연도를 되돌리면 다시 이어짐", Carried() == "↳ 1월 1일까지 가족 여행", Carried());
        Click(RowOf(trip), "일정 삭제"); Pump();
        Check("원래 일정을 지우면 이어진 줄도 사라짐", Carried() == "" && y26.Items.Count == 1);
        var blank = Add(0, "날짜 미정"); Toggle(blank);
        Check("날짜를 안 고른 연속 일정", blank.IsRange && blank.End == null && y26.Items[^1] == blank);
        Choose(blank, "월", 2); Choose(blank, "일", 28);
        Check("시작일을 고르면 종료일이 다음 날로", EndOf(blank) == "2026-3-1", EndOf(blank));
        Core.Settings.ConfirmDelete = false;
        Core.DeleteNote(n, w);
        Core.Settings.ConfirmDelete = true;
    }

    /// <summary>빈 메모의 안내 문구가 메모를 쓰는 동안에만 보이는지 확인한다.</summary>
    static void TestHint()
    {
        var w = Core.NewNote(null);
        var n = w.Note;
        Pump(200);
        bool Shown() { Pump(); return All<TextBlock>(w.Editor).Any(t => t.Text == "메모를 작성하세요..." && t.IsVisible); }
        w.SetChromeVisible(true);
        Check("메모를 클릭하면 안내 문구가 보임", Shown());
        double height = w.TextHost.ActualHeight;
        w.SetChromeVisible(false);
        Check("다른 화면을 클릭하면 안내 문구가 숨음", !Shown() && w.TextHost.ActualHeight == height);
        w.SetChromeVisible(true);
        Check("다시 클릭하면 보임", Shown());
        w.Editor.AppendText("글");
        Check("글이 있으면 안 보임", !Shown());
        w.SetChromeVisible(false); w.Editor.Document.Blocks.Clear();
        Check("숨은 동안 비워도 안 보임", !Shown());
        w.SetChromeVisible(true);
        Check("비운 뒤 클릭하면 보임", Shown());
        n.IsOpen = true; w.Close();
        w = Core.OpenNote(n, activate: false); Pump(200);
        Check("클릭하지 않고 열린 메모에는 안 보임", w.Toolbar.IsVisible || !Shown());
        Core.Settings.ConfirmDelete = false;
        Core.DeleteNote(n, w);
        Core.Settings.ConfirmDelete = true;
    }

    /// <summary>이름이 바뀌기 전 앱의 메모, 설정, 자동 실행을 이어받는지 확인한다.</summary>
    static void TestRename(string output)
    {
        var root = Path.Combine(output, "rename");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        var (oldDir, newDir) = (Path.Combine(root, "FloatingNotes"), Path.Combine(root, "StickyMemo"));
        var old = new Store(oldDir);
        old.Data.Settings.StartupApplied = true; old.Data.Settings.Theme = "Dark";
        var image = new NoteImage { File = "a.png", Width = 120 };
        File.WriteAllBytes(old.ImagePath(image), new byte[] { 1, 2, 3 });
        old.Data.Notes.Add(new Note { Title = "예전 메모", Left = 123, Width = 400, Color = "Mint", IsOpen = true, Images = { image }, Tasks = new() { new() { Text = "할 일" } }, Schedule = new() { new() { Year = 2026, Items = { new() { Month = 12, Day = 31, EndYear = 2027, EndMonth = 1, EndDay = 3, Text = "휴가" } } } } });
        old.Save(); old.Save();
        var before = File.ReadAllText(Path.Combine(oldDir, "notes.json"));
        var now = new Store(newDir);
        Check("예전 폴더의 메모 가져오기", now.CopyFrom(oldDir) && now.Load() == null && now.Data.Notes.Count == 1);
        Check("내용, 위치, 설정이 그대로", File.ReadAllText(Path.Combine(newDir, "notes.json")) == before && now.Data.Notes[0] is { Title: "예전 메모", Left: 123, Width: 400, Color: "Mint", IsOpen: true } && now.Data.Settings is { StartupApplied: true, Theme: "Dark" });
        Check("이미지와 백업도 가져옴", File.ReadAllBytes(now.ImagePath(image)).Length == 3 && File.Exists(Path.Combine(newDir, "notes.bak.json")));
        Check("예전 폴더는 그대로 남음", File.ReadAllText(Path.Combine(oldDir, "notes.json")) == before && File.Exists(old.ImagePath(image)));
        now.Data.Notes[0].Title = "고친 메모"; now.Save();
        var again = new Store(newDir);
        Check("두 번째부터는 가져오지 않음", !again.CopyFrom(oldDir) && again.Load() == null && again.Data.Notes[0].Title == "고친 메모");
        Check("예전 폴더가 없으면 그냥 시작", !new Store(Path.Combine(root, "empty")).CopyFrom(Path.Combine(root, "none")));

        var real = Core.RunKey;
        Core.RunKey = @"Software\StickyMemo.Tests";
        try
        {
            Core.MoveOldStartup();
            Check("자동 실행이 꺼져 있었으면 꺼진 채로", !Core.RunAtStartup);
            using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Core.RunKey)) k.SetValue("FloatingNotes", "\"C:\\old\\FloatingNotes.exe\" --startup");
            Core.MoveOldStartup();
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Core.RunKey))
                Check("켜져 있었으면 새 이름으로 하나만", k!.GetValueNames().SequenceEqual(new[] { "StickyMemo" }) && (string?)k.GetValue("StickyMemo") == $"\"{Environment.ProcessPath}\" --startup");
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(Core.RunKey, false);
            Core.RunKey = real;
        }
        Check("창 이름", new ListWindow().Title == "StickyMemo 목록");
    }

    /// <summary>자동 실행이 처음 한 번만 켜지는지 확인한다. 실제 자동 실행 목록 대신 시험용 레지스트리 키를 쓴다.</summary>
    static void TestStartup(string dir)
    {
        var real = Core.RunKey;
        Core.RunKey = @"Software\StickyMemo.Tests";
        try
        {
            Check("처음에는 꺼져 있음", !Core.RunAtStartup && !Core.Settings.StartupApplied);
            Core.EnableStartupOnce();
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Core.RunKey))
                Check("첫 실행에 자동으로 켜짐", Core.RunAtStartup && (string?)k?.GetValue("StickyMemo") == $"\"{Environment.ProcessPath}\" --startup");
            using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Core.RunKey)) k.SetValue("StickyMemo", "\"C:\\old\\StickyMemo.exe\" --startup");
            Core.RefreshStartupPath();
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Core.RunKey))
                Check("폴더를 옮기면 새 위치로 고침", (string?)k?.GetValue("StickyMemo") == $"\"{Environment.ProcessPath}\" --startup");
            Core.ShowList(); Pump(100);
            Click(Core.List!, "설정"); Pump();
            Check("설정 화면에 체크됨", Core.List!.StartupBox.IsChecked == true);
            Core.List.StartupBox.IsChecked = false;
            Core.List.StartupBox.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Check("설정에서 끄기", !Core.RunAtStartup);
            Core.EnableStartupOnce(); Core.RefreshStartupPath();
            Check("끈 뒤에는 다시 켜지지 않음", !Core.RunAtStartup);
            Core.Flush();
            var s = new Store(dir); s.Load();
            Check("선택 기억", s.Data.Settings.StartupApplied);
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(Core.RunKey, false);
            Core.RunKey = real;
        }
    }

    /// <summary>예시 메모로 사용 가이드에 넣을 화면을 만든다. 실제 메모나 바탕 화면은 찍지 않는다.</summary>
    /// <summary>예시 메모 하나를 모든 형식으로 내보낸다. 결과 화면은 Guide/make-export-shots.py가 만든다.</summary>
    static void GuideExport(string output)
    {
        var photo = new DrawingVisual();
        using (var dc = photo.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x8F, 0xC9, 0xF2), Color.FromRgb(0xFD, 0xE7, 0xC8), 90), null, new Rect(0, 0, 640, 300));
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xFF, 0xD1, 0x66)), null, new Point(470, 90), 42, 42);
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0x6F, 0xA5, 0x8C)), null, Geometry.Parse("M0,220 L170,80 L330,220 L450,130 L640,240 L640,300 L0,300 Z"));
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0x3E, 0x7C, 0x63)), null, Geometry.Parse("M0,260 C160,210 300,290 420,250 S580,230 640,260 L640,300 L0,300 Z"));
        }
        var bmp = new RenderTargetBitmap(640, 300, 96, 96, PixelFormats.Pbgra32); bmp.Render(photo);
        var picture = Core.ImportImage(bmp); picture.Zone = 1; picture.Width = 220; picture.Height = 103;
        var note = new Note
        {
            Title = "제주 여행 준비", TwoRowToolbar = true, Height = 740, Left = 320, Top = 10, Images = { picture },
            Body =
            {
                new() { Spans = { new Span { Text = "토요일 아침 8시", Bold = true }, new Span { Text = " 공항에서 " }, new Span { Text = "만나기", Underline = true } } },
                new() { Level = 1, Spans = { new Span { Text = "신분증, 충전기" } } },
                new() { Level = 1, Spans = { new Span { Text = "우산", Strike = true }, new Span { Text = " 비 안 옴" } } },
                new() { Spans = { new Span { Text = "숙소 와이파이 " }, new Span { Secure = new SecureText { Cipher = SecureBox.Protect("sample-1234") } } } },
            },
            Tasks = new() { new() { Text = "렌터카 예약" }, new() { Text = "숙소에 도착 시간 알리기" } },
            Done = { new() { Text = "항공권 예매", Done = new DateTime(2026, 12, 28) } },
            Schedule = new() { new() { Year = 2027, Items = { new() { Month = 1, Day = 9, EndYear = 2027, EndMonth = 1, EndDay = 11, Text = "제주 여행" } } } },
            Anniversaries = new() { new() { Month = 1, Day = 11, StartYear = 2022, Text = "결혼기념일" } },
        };
        Core.Notes.Add(note);
        Core.Today = () => new DateTime(2026, 12, 30);
        var w = Core.OpenNote(note); Pump(400); w.SetChromeVisible(true); Pump(200);
        var e = (FrameworkElement)w.Content;
        var b = new RenderTargetBitmap((int)(e.ActualWidth * 2.5), (int)(e.ActualHeight * 2.5), 240, 240, PixelFormats.Pbgra32); b.Render(e);
        using (var s = File.Create(Path.Combine(output, "export-note.png"))) { var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(b)); enc.Save(s); }
        var folder = Directory.CreateDirectory(Path.Combine(output, "files")).FullName;
        foreach (var f in Exporter.Formats) WaitFor(Exporter.WriteAsync(ExportDoc.From(note, new ExportOptions()), Path.Combine(folder, Exporter.FileName(note) + f.Ext)));
        Core.Today = () => DateTime.Today;
    }

    static void GuideShots(string output)
    {
        void Snap(FrameworkElement e, string name)
        {
            Pump(150);
            var b = new RenderTargetBitmap((int)(e.ActualWidth * 2.5), (int)(e.ActualHeight * 2.5), 240, 240, PixelFormats.Pbgra32);
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen()) dc.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, e.ActualWidth, e.ActualHeight) }, null, new Rect(0, 0, e.ActualWidth, e.ActualHeight));
            b.Render(v);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(b));
            using var s = File.Create(Path.Combine(output, name + ".png")); enc.Save(s);
        }
        void Window(Window w, string name) => Snap((FrameworkElement)w.Content, name);
        void ShowCard(Window x, string name) { var card = (Border)x.Content; card.Margin = new Thickness(0); card.Effect = null; x.Show(); Pump(200); Snap(card, name); x.Close(); Pump(50); }
        NoteWindow New(string title, string text, string color = "Ocean", double height = 364)
        {
            var w = Core.NewNote(null);
            w.Left = 320; w.Top = 30; w.Height = height + 28; // 기능바 둘째 줄
            w.SetColor(color); w.TitleBox.Text = title; w.Editor.AppendText(text);
            Pump(200); w.SetChromeVisible(true); Pump();
            return w;
        }
        void Mark(NoteWindow w, string text, Key key, ModifierKeys mods = ModifierKeys.Control) { Select(w, text); w.HandleKey(key, mods); }
        void NoSelection(NoteWindow w) { w.Editor.Selection.Select(w.Editor.Document.ContentEnd, w.Editor.Document.ContentEnd); w.SetActive(w.Editor); Pump(); }
        void Tasks(NoteWindow w, params string[] names)
        {
            Click(w, "업무표 넣기"); Pump();
            foreach (var _ in names.Skip(1)) Click(w, "업무 추가");
            Pump();
            var fields = All<RichField>(w.TaskScroll).ToList();
            for (int i = 0; i < names.Length; i++) fields[i].Text = names[i];
        }
        void Plans(NoteWindow w)
        {
            w.Note.Schedule = new()
            {
                new() { Year = 2026, Items = { new() { Month = 12, Day = 24, Text = "송년회" }, new() { Month = 12, Day = 31, EndYear = 2027, EndMonth = 1, EndDay = 3, Text = "신년 휴가" } } },
                new() { Year = 2027, Items = { new() { Month = 1, Day = 10, Text = "워크숍" } } },
            };
        }
        NoteWindow Reopen(NoteWindow w, double height)
        {
            var n = w.Note; Core.Flush(); w.Close(); n.Height = height + 28;
            w = Core.OpenNote(n); w.Left = 320; w.Top = 30; Pump(250); w.SetChromeVisible(true); Pump();
            return w;
        }
        Core.List!.Left = 0;

        // 한눈에 보기
        var w = New("이번 주 할 일", "금요일까지 마무리하기\r\n참고: https://example.com", height: 420);
        Mark(w, "금요일", Key.B); Mark(w, "마무리", Key.U); NoSelection(w);
        Tasks(w, "보고서 작성", "발표 자료 준비", "회의실 예약");
        w.Note.Schedule = new() { new() { Year = 2026, Items = { new() { Month = 12, Day = 24, Text = "송년회" } } } };
        w = Reopen(w, 470);
        Window(w, "overview");
        void Points(IEnumerable<FrameworkElement> items, string name) => File.WriteAllLines(Path.Combine(output, name + ".txt"),
            items.Select(b => { var p = b.TranslatePoint(new Point(b.ActualWidth / 2, b.ActualHeight / 2), (UIElement)w.Content); return FormattableString.Invariant($"{p.X:0.0} {p.Y:0.0} {b.ToolTip}"); }).Append(FormattableString.Invariant($"{w.ActualWidth} {w.ActualHeight} size")));
        Points(All<System.Windows.Controls.Primitives.ButtonBase>(w.Bar).Concat(All<System.Windows.Controls.Primitives.ButtonBase>(w.Toolbar)), "overview");
        w.SetChromeVisible(false); Window(w, "folded"); w.SetChromeVisible(true);
        // 색 고르기 메뉴
        w.Menu.IsOpen = true; Pump(400); Snap((FrameworkElement)w.Menu.Child, "menu"); w.Menu.IsOpen = false;

        // 글 서식
        var f = New("장보기", "굵게, 기울임, 밑줄, 취소선\r\n우유\r\n계란 한 판\r\n식빵\r\n마트 010-1234-5678", height: 270);
        Mark(f, "굵게", Key.B); Mark(f, "기울임", Key.I); Mark(f, "밑줄", Key.U); Mark(f, "취소선", Key.T);
        f.Editor.Selection.Select(Find(f, "우유").Start, Find(f, "식빵").End); f.HandleKey(Key.L, ModifierKeys.Control | ModifierKeys.Shift);
        NoSelection(f); Window(f, "format");

        // 보안 상자
        var z = New("집 정보", "와이파이 ", height: 272);
        SecureBox Put(string text)
        {
            NoSelection(z); var b = z.InsertSecureBox(); Pump(100);
            All<RichField>(b).First().Text = text; Pump(); return b;
        }
        Put("sample-1234");
        z.Editor.Document.Blocks.Add(new Paragraph(new Run("현관 ")));
        Put("sample").Toggle();
        z.Editor.Document.Blocks.Add(new Paragraph(new Run("관리실 번호는 냉장고 메모 참고")));
        NoSelection(z); z.Editor.Focus(); Pump(100); Window(z, "secure");
        Core.Settings.ConfirmDelete = false; ShowCard(new ExportWindow(z), "export");
        Core.DeleteNote(z.Note, z); ToastWindow.Current?.Close(); Core.Purge(Core.Trash); Core.Settings.ConfirmDelete = true;

        // 업무표
        var t = New("업무표", "", height: 300);
        Tasks(t, "자료 조사", "초안 작성", "검토 요청\n금요일까지 답 받기", "최종 제출");
        t.Note.Done.AddRange(new DoneTask[] { new() { Text = "주제 정하기", Done = DateTime.Now }, new() { Text = "회의 자료 전달", Done = DateTime.Now.AddDays(-1) }, new() { Text = "견적서 확인", Done = DateTime.Now.AddDays(-1) } });
        t.Note.Tasks![1].SetSpans(new() { new() { Text = "초안", Bold = true }, new() { Text = " 작성" } });
        t = Reopen(t, 372); Window(t, "tasks");
        t.Sections.ToggleDone(); Pump(200); Window(t, "done"); t.Sections.ToggleDone();

        // 일정표와 연속 일정
        var c = New("연말 계획", "", height: 300);
        Plans(c); c = Reopen(c, 440); Window(c, "schedule");

        // 기념일
        Core.Today = () => new DateTime(2026, 12, 30);
        var a = New("가족", "", height: 300);
        a.Note.Anniversaries = new() { new() { Month = 1, Day = 11, StartYear = 2022, Text = "결혼기념일" }, new() { Month = 3, Day = 2, Text = "엄마 생신" }, new() { Month = 9, Day = 20, StartYear = 2024, Text = "입사일" } };
        a = Reopen(a, 320); Window(a, "anniversary");
        Core.Today = () => DateTime.Today;

        // 이미지
        var photo = new DrawingVisual();
        using (var dc = photo.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x8F, 0xC9, 0xF2), Color.FromRgb(0xFD, 0xE7, 0xC8), 90), null, new Rect(0, 0, 640, 400));
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xFF, 0xD1, 0x66)), null, new Point(470, 130), 48, 48);
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0x6F, 0xA5, 0x8C)), null, Geometry.Parse("M0,300 L170,140 L330,300 L450,200 L640,330 L640,400 L0,400 Z"));
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0x3E, 0x7C, 0x63)), null, Geometry.Parse("M0,350 C160,290 300,390 420,340 S580,320 640,350 L640,400 L0,400 Z"));
        }
        var bmp = new RenderTargetBitmap(640, 400, 96, 96, PixelFormats.Pbgra32); bmp.Render(photo);
        var g = New("여행 메모", "산 위에서 본 노을", height: 380);
        g.AddImage(Core.ImportImage(bmp)); Pump(100);
        g.Pictures.SetWidth(g.Note.Images[0], 240); Pump(100);
        g.Activate(); ((Grid)g.Board0.Children[0]).Focus(); Pump(100); g.SetChromeVisible(true);
        Window(g, "image");

        // 그리기
        var d = new DrawWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = 100, Top = 40, Height = 460 };
        d.Show();
        void Line(string hex, Func<double, Point> at, double from, double to) => d.Ink.Strokes.Add(new Stroke(new StylusPointCollection(Enumerable.Range(0, 61).Select(i => at(from + (to - from) * i / 60)))) { DrawingAttributes = { Color = (Color)ColorConverter.ConvertFromString(hex), Width = 5, Height = 5, FitToCurve = true } });
        Line("#F2B705", a => new(480 + 42 * Math.Cos(a), 90 + 42 * Math.Sin(a)), 0, 2 * Math.PI);
        for (int i = 0; i < 8; i++) { double q = i * Math.PI / 4; Line("#F77F00", r => new(480 + r * Math.Cos(q), 90 + r * Math.Sin(q)), 54, 74); }
        Line("#2BA84A", x => new(x, 260 + 14 * Math.Sin(x / 45)), 40, 600);
        Line("#E5383B", x => new(130 + x, 150 - (x < 70 ? x : 140 - x) * 0.9), 0, 140);
        Line("#FFFFFF", s => s < 1 ? new(145, 150 + s * 95) : s < 2 ? new(145 + (s - 1) * 110, 245) : new(255, 245 - (s - 2) * 95), 0, 3);
        Line("#1FA2D6", s => s < 1 ? new(185 + s * 34, 180) : s < 2 ? new(219, 180 + (s - 1) * 32) : s < 3 ? new(219 - (s - 2) * 34, 212) : new(185, 212 - (s - 3) * 32), 0, 4);
        d.SetPaper(Colors.Black); d.SetPen((Color)ColorConverter.ConvertFromString("#F2B705"));
        Window(d, "draw"); d.Close();

        // 6가지 색과 어두운 테마
        var small = new List<NoteWindow>();
        foreach (var (key, name) in new[] { ("Ocean", "오션"), ("Lavender", "라벤더"), ("Mint", "민트"), ("Coral", "코랄"), ("Rose", "로즈"), ("Mono", "모노") })
        {
            var x = New(name, "", key, 200); x.Width = 290; Tasks(x, "업무표 예시"); x.Height = 228; Pump(); Window(x, "color-" + key); small.Add(x);
        }
        Core.Settings.Theme = "Dark"; Core.ApplyTheme(); Window(c, "dark"); Core.Settings.Theme = "Light"; Core.ApplyTheme();

        // 글자 크기
        var big = New("장보기", "우유, 계란, 식빵", height: 200); Tasks(big, "마트 들르기", "택배 보내기");
        Window(big, "size-100"); big.SetScale(150); Pump(200); NoSelection(big); Window(big, "size-150");
        big.Close(); Core.Notes.Remove(big.Note);

        // 트레이 메뉴
        var tray = TrayIcon.BuildMenu(); tray.PlacementTarget = c; tray.IsOpen = true; Pump(300);
        Snap((FrameworkElement)VisualTreeHelper.GetChild(tray, 0), "tray"); tray.IsOpen = false;
        Core.Settings.ConfirmDelete = false; foreach (var x in small) Core.DeleteNote(x.Note, x); ToastWindow.Current?.Close(); Core.Purge(Core.Trash); Core.Settings.ConfirmDelete = true;

        // 목록과 설정
        t.SetColor("Mint"); c.SetColor("Lavender"); g.SetColor("Coral"); f.SetColor("Rose"); a.SetColor("Mono");
        Core.List.Height = 560; Pump(300);
        Core.List.Items.SelectedIndex = -1;
        Window(Core.List, "list");
        Core.List.Height = 624; Core.List.ShowSettings(true); Pump(); Core.List.StartupBox.IsChecked = true;
        Window(Core.List, "settings");

        // 휴지통
        foreach (var (title, text, color, days) in new[] { ("지난달 장보기", "우유, 식빵", "Rose", 18), ("회의 준비", "발표 자료 확인", "Ocean", 0) })
            Core.Trash.Insert(0, new Note { Title = title, Color = color, TwoRowToolbar = true, Deleted = DateTime.Now.AddDays(-days), Body = { new() { Spans = { new Span { Text = text } } } } });
        Core.List.Height = 440; Core.List.ShowTrash(); Window(Core.List, "trash");

        // 백업과 가져오기
        Core.Notes.Add(new Note { Title = "집 정보", TwoRowToolbar = true, Body = { new() { Spans = { new Span { Secure = new SecureText { Cipher = SecureBox.Protect("sample") } } } } } });
        ShowCard(new BackupWindow(), "backup");
        var path = Path.Combine(output, "guide-backup.json");
        WaitFor(Backup.WriteAsync(path, "12345678"));
        var read = Backup.ReadAsync(path); WaitFor(read); File.Delete(path);
        ShowCard(new RestoreWindow($"StickyMemo_백업_{DateTime.Today:yyyy-MM-dd}.json", read.Result), "restore");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] keys);

    /// <summary>이 테스트 창에만 키를 보낸다. 다른 프로그램의 입력에는 영향이 없다.</summary>
    static void Press(Window w, int virtualKey, int modifier = 0)
    {
        if (!w.IsActive) { w.Activate(); Pump(80); }
        var keys = new byte[256];
        if (modifier != 0) keys[modifier] = 0x80;
        SetKeyboardState(keys);
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w), Environment.TickCount, KeyInterop.KeyFromVirtualKey(virtualKey)) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        // Alt와 함께 누른 키는 WPF가 Key.System으로 바꿔 전달한다.
        if (modifier == 0xA4) typeof(KeyEventArgs).GetMethod("MarkSystem", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(e, null);
        if (Keyboard.FocusedElement == null) Console.WriteLine("키를 받을 곳이 없음");
        InputManager.Current.ProcessInput(e);
        SetKeyboardState(new byte[256]);
        Pump(80);
    }

    static void TestLines(string output, string dir)
    {
        const int Enter = 0x0D, Shift = 0xA0, Alt = 0xA4; // WPF는 왼쪽과 오른쪽 키를 따로 읽는다.
        Core.Settings.ConfirmDelete = false;
        var w = Core.NewNote(null);
        var n = w.Note;
        w.TitleBox.Text = "여러 줄"; w.Left = 300; w.Top = 40;
        Click(w, "업무표 넣기"); Pump(200);
        List<RichField> Fields() => All<RichField>(w.TaskScroll).ToList();
        var f = Fields()[0];
        w.Activate(); f.Focus(); Pump();
        f.Text = "발표 자료 준비"; f.CaretPosition = f.Document.ContentEnd;
        double one = w.ActualHeight, rowOne = All<Grid>(w.TaskScroll).First(g => g.Tag is TaskItem).ActualHeight;
        Press(w, Enter, Alt);
        Check("Alt+Enter는 업무를 늘리지 않고 줄을 나눔", n.Tasks!.Count == 1 && n.Tasks[0].Text == "발표 자료 준비\n", $"{n.Tasks.Count} {n.Tasks[0].Text}");
        f.InsertText("표지 다시 만들기");
        Press(w, Enter, Shift); f.InsertText("숫자 확인하기");
        Check("Shift+Enter도 같음, 이어서 입력", n.Tasks.Count == 1 && n.Tasks[0].Text == "발표 자료 준비\n표지 다시 만들기\n숫자 확인하기", n.Tasks[0].Text);
        Pump(150);
        var row = All<Grid>(w.TaskScroll).First(g => g.Tag is TaskItem);
        Check("줄이 늘어난 만큼 높아지고 잘리지 않음", row.ActualHeight > rowOne + 25 && w.TaskScroll.ScrollableHeight < 1, $"{rowOne} {row.ActualHeight}");
        Press(w, Enter);
        Check("Enter는 그대로 다음 업무 추가", n.Tasks.Count == 2);
        Pump(150);
        f = Fields()[1]; f.Text = "회의실 예약";
        f.CaretPosition = f.Document.ContentStart.GetInsertionPosition(LogicalDirection.Forward).GetPositionAtOffset(3)!;
        f.Focus(); Press(w, Enter, Alt);
        Check("글 가운데에서 나누기", n.Tasks[1].Text == "회의실\n 예약", n.Tasks[1].Text);
        f.Undo(); Check("실행 취소", n.Tasks[1].Text == "회의실 예약", n.Tasks[1].Text);
        f.SelectAll(); Press(w, Enter, Alt);
        Check("선택한 글은 줄바꿈으로 바뀜", n.Tasks[1].Text == "\n", n.Tasks[1].Text);
        var paste = new DataObjectPastingEventArgs(new DataObject(DataFormats.UnicodeText, "가\r\n나\r\n"), false, DataFormats.UnicodeText);
        f.SelectAll(); f.RaiseEvent(paste);
        Check("붙여 넣은 줄을 유지", paste.CommandCancelled && n.Tasks[1].Text == "가\n나", n.Tasks[1].Text);
        f.Text = "";
        // 서식이 있는 글을 나눠도 서식이 남는다
        n.Tasks[1].SetSpans(new() { new() { Text = "굵게\n둘째", Bold = true }, new() { Text = " 보통" } });
        w.Close(); Core.Flush();
        var s = new Store(dir); s.Load();
        Check("줄바꿈과 서식 저장", s.Data.Notes.First(x => x.Id == n.Id).Tasks![1].Spans is [{ Text: "굵게\n둘째", Bold: true }, _]);
        w = Core.OpenNote(n); Pump(200);
        Fields()[1].InsertText("x"); // 다시 읽어도 줄이 유지되는지
        Check("다시 열어도 줄 유지", n.Tasks[0].Text.Split('\n').Length == 3 && n.Tasks[1].Text == "x굵게\n둘째 보통", n.Tasks[1].Text);
        Click(w, "일정표 넣기"); Pump(100); Click(w, "일정 추가"); Pump(150);
        All<RichField>(w.ScheduleScroll).First().Text = "워크숍\n준비물 챙기기"; Pump(150);
        Shot(w, Path.Combine(output, "lines.png"));
        Click(w.TaskScroll, "업무 완료"); Pump(100);
        Shot(w, Path.Combine(output, "lines-check.png"));
        Pump(700);
        Check("완료 목록에도 나눈 줄 그대로", n.Done[0].Text.Split('\n').Length == 3);
        w.Sections.ToggleDone(); Shot(w, Path.Combine(output, "lines-done.png"));
        Core.DeleteNote(n, w);
        Core.Settings.ConfirmDelete = true;
    }

    static void WaitFor(Task t) { var until = DateTime.Now.AddSeconds(30); while (!t.IsCompleted && DateTime.Now < until) Pump(30); t.GetAwaiter().GetResult(); }

    static NoteImage TestPicture()
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen()) dc.DrawRectangle(Brushes.SteelBlue, null, new Rect(0, 0, 120, 60));
        var b = new RenderTargetBitmap(120, 60, 96, 96, PixelFormats.Pbgra32); b.Render(v);
        return Core.ImportImage(b);
    }

    static void TestTrash(string output)
    {
        Core.Settings.ConfirmDelete = false;
        var picture = TestPicture(); var file = Core.Store.ImagePath(picture);
        var note = new Note { Title = "회의 준비", TwoRowToolbar = true, Images = { picture }, Body = { new() { Spans = { new Span { Text = "발표 자료" } } } } };
        Core.Notes.Add(note);
        var w = Core.OpenNote(note); Pump(200);
        w.Editor.AppendText(" 확인");
        int notes = Core.Notes.Count;
        Core.DeleteNote(note, w); Pump(150);
        Check("삭제하면 휴지통으로 가고 이미지는 남음", Core.Notes.Count == notes - 1 && Core.Trash.FirstOrDefault() == note && File.Exists(file) && note.Deleted != null);
        Check("지우기 직전에 쓴 글도 남음", note.PlainText.Contains("발표 자료 확인"), note.PlainText);
        Check("되돌리기 알림", ToastWindow.Current is { IsVisible: true, Act: not null });
        Shot(ToastWindow.Current!, Path.Combine(output, "trash-toast.png"));
        ToastWindow.Current!.Act!.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump(200);
        Check("되돌리면 다시 열림", Core.Trash.Count == 0 && Core.Notes.Contains(note) && Core.Windows.ContainsKey(note.Id) && note.Deleted == null);
        Core.DeleteNote(note, Core.Windows[note.Id]);
        var second = new Note { Title = "장보기", Color = "Mint", TwoRowToolbar = true }; Core.Notes.Add(second);
        Core.DeleteNote(second, Core.List!); Pump(2300); bool shown = ToastWindow.Current != null; Pump(1200);
        Check("되돌리기 알림은 3초 뒤 사라짐", shown && ToastWindow.Current == null);
        second.Deleted = DateTime.Now.AddDays(-18);
        var blank = Core.NewNote(null); Core.DeleteNote(blank.Note, blank);
        Check("빈 메모는 휴지통에 안 남음", Core.Trash.Count == 2);
        Core.Flush();
        var again = new Store(Core.Store.Dir); again.Load();
        Check("휴지통이 저장됨", again.Data.Trash.Count == 2 && again.Data.Trash[0].Deleted != null);

        Core.List!.ShowTrash(); Pump(200);
        Check("휴지통 화면", Core.List.TrashItems.Children.Count == 2 && Core.List.PageTitle.Text == "휴지통" && All<TextBlock>(Core.List).Any(t => t.Text == "12일 남음") && All<TextBlock>(Core.List).Any(t => t.Text == "30일 남음"));
        Shot(Core.List, Path.Combine(output, "trash-page.png"));
        All<Button>(Core.List).Last(b => b.IsVisible && b.Content as string == "되살리기").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump(200);
        Check("되살리기", Core.Notes.Contains(note) && Core.Trash.Count == 1 && Core.List.TrashItems.Children.Count == 1);

        // 30일이 지나면 완전히 지워진다
        Core.DeleteNote(note, Core.List); note.Deleted = DateTime.Now.AddDays(-29); Core.Flush();
        var real = Core.Today;
        void Purge() => typeof(Core).GetMethod("PurgeTrash", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, null);
        Purge(); Check("29일째에는 남아 있음", Core.Trash.Contains(note) && Core.DaysLeft(note) == 1);
        Core.Today = () => DateTime.Today.AddDays(1); Purge(); Core.Today = real;
        Check("30일이 지나면 이미지까지 삭제", !Core.Trash.Contains(note) && !File.Exists(file) && Core.Trash.Count == 1);
        Core.Purge(Core.Trash); Pump(100);
        Check("비우면 안내 문구", Core.List.TrashEmpty.IsVisible && !Core.List.EmptyButton.IsVisible);
        Check("휴지통에서는 기능바가 안 보임", !Core.List.Toolbar.IsVisible && Core.List.BackButton.IsVisible);
        Core.List.ShowSettings(true); Pump(50); Check("설정에서는 기능바가 보임", Core.List.Toolbar.IsVisible);
        Core.List.ShowTrash(); Pump(50); Core.List.BackButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump(50);
        Check("목록으로 돌아오면 다시 보임", Core.List.ListPage.IsVisible && Core.List.Toolbar.IsVisible);
        ToastWindow.Current?.Close();
        Core.Settings.ConfirmDelete = true;
    }

    static void TestBackup(string output, string dir)
    {
        Core.Settings.ConfirmDelete = false;
        const string Secret = "sample-1234", Pin = "482915";
        foreach (var n in Core.Notes.ToList()) { if (Core.Windows.TryGetValue(n.Id, out var open)) open.Close(); Core.Notes.Remove(n); }
        Core.Purge(Core.Trash);
        var picture = TestPicture(); var gone = TestPicture();
        var note = new Note
        {
            Title = "여행 준비", TwoRowToolbar = true, FontScale = 120, Color = "Coral", Images = { picture },
            Body = { new() { Level = 1, Spans = { new Span { Text = "여권 ", Bold = true }, new Span { Secure = new SecureText { Cipher = SecureBox.Protect(new List<Span> { new() { Text = Secret, Bold = true } }) } } } } },
            Tasks = new() { new() { Text = "예약" } }, Done = { new() { Text = "환전", Done = new DateTime(2026, 12, 1) } },
            Schedule = new() { new() { Year = 2027, Items = { new() { Month = 1, Day = 2, Text = "출발" } } } }, Anniversaries = new() { new() { Month = 5, Day = 8, Text = "어버이날" } },
        };
        var trashed = new Note { Title = "버린 메모", TwoRowToolbar = true, Images = { gone }, Deleted = DateTime.Now };
        Core.Notes.Add(note); Core.Trash.Add(trashed); Core.Settings.DefaultColor = "Coral";
        Core.OpenNote(note); Pump(150); Core.NotifyChanged(); Core.Flush();
        string Bytes(NoteImage i) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Core.Store.ImagePath(i))));
        string pictureHash = Bytes(picture), goneHash = Bytes(gone);
        var path = Path.Combine(output, "backup.json");

        // 비밀번호 규칙
        Check("비밀번호는 숫자 4~30자리", Backup.PasswordError("123") != null && Backup.PasswordError("1234") == null && Backup.PasswordError(new string('1', 30)) == null
            && Backup.PasswordError(new string('1', 31)) != null && Backup.PasswordError("12a4") != null && Backup.PasswordError("１２３４") != null && Backup.PasswordError("") != null);
        Core.List!.ShowSettings(true); Pump(100);
        var b = new BackupWindow { Owner = Core.List }; b.Show(); Pump(200);
        void TypeIn(System.Windows.Controls.PasswordBox box, string text)
        {
            box.Focus();
            foreach (var c in text) InputManager.Current.ProcessInput(new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, box, c.ToString())) { RoutedEvent = TextCompositionManager.PreviewTextInputEvent });
            Pump(50);
        }
        TypeIn(b.First, "a"); TypeIn(b.First, "가");
        Check("글자는 입력되지 않고 알려 줌", b.First.Password == "" && b.Message.Text.StartsWith("숫자만"), b.First.Password + "/" + b.Message.Text);
        Check("30자리까지만 입력", b.First.MaxLength == 30 && b.Second.MaxLength == 30);
        b.First.Password = "123"; b.Second.Password = "123"; Check("짧으면 막음", !b.Check() && b.Message.Text.Contains("4~30"));
        b.First.Password = Pin; b.Second.Password = "482916"; Check("서로 다르면 막음", !b.Check() && b.Message.Text.Contains("다릅니다"));
        Shot(b, Path.Combine(output, "backup-window.png"));
        b.Second.Password = Pin;
        Check("맞으면 통과", b.Check());
        WaitFor(b.SaveToAsync(path)); Pump(150);
        Check("백업 뒤 창이 닫히고 날짜가 남음", !b.IsVisible && Core.Settings.LastBackup?.Date == DateTime.Today && Core.List.LastBackupText.Text.StartsWith("마지막 백업"));
        Shot(Core.List, Path.Combine(output, "backup-settings.png")); Core.List.ShowSettings(false);

        var raw = File.ReadAllText(path);
        Check("JSON 파일 하나에 전부", System.Text.Json.JsonDocument.Parse(raw).RootElement.GetProperty("Images").EnumerateObject().Count() == 2 && raw.Contains("여행 준비") && raw.Contains("버린 메모") && raw.Contains("환전"));
        Check("비밀번호와 보안 상자 내용은 없음", !raw.Contains(Pin) && !raw.Contains(Secret) && !raw.Contains(((Span)note.Body[0].Spans[1]).Secure!.Cipher));

        // 내용을 바꾸고 하나를 더한 뒤 전부 바꾸기
        var before = System.Text.Json.JsonSerializer.Serialize(Store.Clone(Core.Store.Data).Notes[0].Tasks);
        note.Title = "바뀐 제목"; note.Tasks!.Clear();
        var other = new Note { Title = "새로 쓴 메모", TwoRowToolbar = true }; Core.Notes.Add(other);
        Core.Settings.DefaultColor = "Mint"; Core.NotifyChanged(); Core.Flush();
        BackupFile file = null!; var reading = Backup.ReadAsync(path); WaitFor(reading); file = reading.Result;
        var x = new RestoreWindow("backup.json", file) { Owner = Core.List }; x.Show(); Pump(200);
        Shot(x, Path.Combine(output, "restore-window.png"));
        x.Password.Password = "0000"; WaitFor(x.ApplyAsync());
        Check("비밀번호가 틀리면 그대로", x.IsVisible && x.Message.Text.Contains("맞지 않습니다") && Core.Notes.Count == 2 && Core.Notes[0].Title == "바뀐 제목");
        x.Password.Password = Pin; WaitFor(x.ApplyAsync()); Pump(300);
        var got = Core.Notes[0];
        Check("전부 바꾸기", !x.IsVisible && Core.Notes.Count == 1 && got.Title == "여행 준비" && got.FontScale == 120 && got.Color == "Coral" && System.Text.Json.JsonSerializer.Serialize(got.Tasks) == before
            && got.Done[0].Text == "환전" && got.Schedule![0].Items[0].Text == "출발" && got.Anniversaries![0].Text == "어버이날" && got.Body[0].Level == 1 && got.Body[0].Spans[0].Bold && Core.Settings.DefaultColor == "Coral");
        Check("휴지통도 돌아옴", Core.Trash.Count == 1 && Core.Trash[0].Title == "버린 메모" && Core.Trash[0].Deleted != null);
        Check("이미지가 똑같이 돌아옴", Bytes(got.Images[0]) == pictureHash && Bytes(Core.Trash[0].Images[0]) == goneHash && Directory.GetFiles(Core.Store.ImageDir).Length == 2, $"{Directory.GetFiles(Core.Store.ImageDir).Length}");
        Check("보안 상자가 서식까지 열림", SecureBox.Decrypt(got.Body[0].Spans[1].Secure!.Cipher) is [{ Text: Secret, Bold: true }]);
        Check("열려 있던 메모는 다시 열림", Core.Windows.Count == 1 && Core.Windows.ContainsKey(got.Id));
        Core.Flush(); var saved = new Store(Core.Store.Dir); saved.Load();
        Check("파일에도 저장됨", saved.Data.Notes.Count == 1 && saved.Data.Notes[0].Title == "여행 준비");

        // 가져오기 직전 상태가 자동으로 남고, 그것으로 되돌릴 수 있다
        var safety = Directory.GetFiles(Backup.SafetyDir(Core.Store));
        Check("직전 상태를 자동 백업", safety.Length == 1 && !File.ReadAllText(safety[0]).Contains(Secret), $"{safety.Length}");
        reading = Backup.ReadAsync(safety[0]); WaitFor(reading);
        WaitFor(Backup.ApplyAsync(reading.Result, null, true)); Pump(200);
        Check("자동 백업으로 되돌리기", Core.Notes.Count == 2 && Core.Notes.Any(n => n.Title == "새로 쓴 메모") && Core.Notes[0].Title == "바뀐 제목" && SecureBox.Decrypt(Core.Notes[0].Body[0].Spans[1].Secure!.Cipher) is [{ Text: Secret }]);

        // 합치기: 있는 메모는 그대로, 없는 메모만
        var mine = Core.Notes.First(n => n.Title == "바뀐 제목");
        var merge = Backup.ApplyAsync(file, Pin, false); WaitFor(merge);
        Check("같은 메모는 더하지 않음", merge.Result == 0 && Core.Notes.Count == 2 && mine.Title == "바뀐 제목" && Core.Trash.Count == 1);
        Core.DeleteNote(mine, Core.List); Core.Purge(new[] { mine });
        merge = Backup.ApplyAsync(file, null, false); WaitFor(merge); Pump(100);
        var added = Core.Notes.FirstOrDefault(n => n.Title == "여행 준비");
        Check("없는 메모만 더함, 비밀번호가 없으면 빈 상자", merge.Result == 1 && Core.Notes.Count == 2 && added is { IsOpen: false } && added.Body[0].Spans[1].Secure!.Cipher == "" && added.Images.Count == 1);
        Core.DeleteNote(added!, Core.List);
        merge = Backup.ApplyAsync(file, Pin, false); WaitFor(merge);
        Check("휴지통에 있던 메모도 하나로 돌아옴", merge.Result == 1 && Core.Notes.Count(n => n.Id == note.Id) == 1 && Core.Trash.All(n => n.Id != note.Id));

        // 잘못된 파일
        string Fails(string text) { var p = Path.Combine(output, "bad.json"); File.WriteAllText(p, text); try { WaitFor(Backup.ReadAsync(p)); return ""; } catch (InvalidDataException e) { return e.Message; } }
        Check("백업이 아닌 파일은 거절", Fails("{ 손상").Contains("아니거나") && Fails("{\"Notes\":[]}").Contains("아니거나") && Fails("[]").Contains("아니거나") && Fails("{\"Format\":\"StickyMemo.Backup\",\"Version\":9}").Contains("업데이트"));
        for (int i = 0; i < 4; i++) WaitFor(Backup.ApplyAsync(file, null, false));
        Check("자동 백업은 다섯 개까지", Directory.GetFiles(Backup.SafetyDir(Core.Store)).Length == 5);
        foreach (var n in Core.Notes.ToList()) Core.DeleteNote(n, Core.List);
        Core.Purge(Core.Trash); Core.Settings.DefaultColor = "Ocean"; Core.ApplyTheme();
        ToastWindow.Current?.Close(); Core.Settings.ConfirmDelete = true;
    }

    static void TestTray(string output)
    {
        string[] Items() => TrayIcon.BuildMenu().Items.OfType<MenuItem>().Select(m => m.Header as string).Where(h => h != null).ToArray()!;
        void Do(string name) { TrayIcon.BuildMenu().Items.OfType<MenuItem>().First(m => m.Header as string == name).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump(200); }
        foreach (var w in Core.Windows.Values.ToList()) w.Close();
        Check("열린 메모가 없을 때의 메뉴", Items().SequenceEqual(new[] { "새 메모", "메모 목록", "설정", "종료" }), string.Join(",", Items()));
        Do("새 메모"); var a = Core.Windows.Values.Single(); a.Editor.AppendText("하나");
        var b = Core.NewNote(a); b.Editor.AppendText("둘"); Pump(150);
        Check("메뉴", Items().SequenceEqual(new[] { "새 메모", "메모 목록", "모든 메모 앞으로", "모든 메모 숨기기", "설정", "종료" }), string.Join(",", Items()));
        double top = a.Top, height = a.Note.Height;
        Do("모든 메모 숨기기");
        Check("숨기기", !a.IsVisible && !b.IsVisible && a.Note.IsOpen && b.Note.IsOpen && !Items().Contains("모든 메모 숨기기"));
        Core.OpenNote(a.Note); Pump(100);
        Check("숨긴 메모를 목록에서 열면 보임", a.IsVisible && !b.IsVisible);
        Do("모든 메모 앞으로"); Pump(200);
        Check("앞으로", a.IsVisible && b.IsVisible && a.Note.Height == height && a.Top == top, $"{a.Note.Height} {height} {a.Top} {top}");
        Do("설정"); Check("설정 열기", Core.List!.SettingsPage.IsVisible); Core.List.ShowSettings(false);
        using (var tray = new TrayIcon()) { Pump(300); Check("아이콘 등록", tray.Added); }
        var menu = TrayIcon.BuildMenu(); menu.PlacementTarget = a; menu.IsOpen = true; Pump(200);
        var popup = (FrameworkElement)PresentationSource.FromVisual(menu)!.RootVisual;
        var shot = new RenderTargetBitmap((int)popup.ActualWidth, (int)popup.ActualHeight, 96, 96, PixelFormats.Pbgra32); shot.Render(popup);
        using (var f = File.Create(Path.Combine(output, "tray-menu.png"))) { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(shot)); e.Save(f); }
        menu.IsOpen = false;
        Core.Settings.ConfirmDelete = false;
        a.Close(); b.Close(); Core.List.Close(); Pump(200);
        Check("창을 모두 닫아도 끝나지 않음", !Core.Exiting && Core.List == null);
        Core.ShowList(); Pump(100);
        foreach (var n in new[] { a.Note, b.Note }) Core.DeleteNote(n, Core.List!);
        Core.Purge(Core.Trash); ToastWindow.Current?.Close(); Core.Settings.ConfirmDelete = true;
    }

    static void TestScale(string output)
    {
        Core.Settings.ConfirmDelete = false;
        var note = new Note
        {
            Title = "이번 주 할 일", TwoRowToolbar = true, Height = 620, Left = 200, Top = 20,
            Body = { new() { Spans = { new Span { Text = "금요일까지 마무리 " }, new Span { Secure = new SecureText { Cipher = SecureBox.Protect("abc") } } } } },
            Tasks = new() { new() { Text = "보고서 작성" }, new() { Text = "검토 요청" } }, Done = { new() { Text = "주제", Done = DateTime.Now } },
            Schedule = new() { new() { Year = 2026, Items = { new() { Month = 12, Day = 24, Text = "송년회" }, new() { Month = 12, Day = 31, EndYear = 2027, EndMonth = 1, EndDay = 3, Text = "신년 휴가" } } } },
            Anniversaries = new() { new() { Month = 1, Day = 11, StartYear = 2022, Text = "결혼기념일" } },
        };
        Core.Notes.Add(note);
        var w = Core.OpenNote(note); Pump(300);
        Shot(w, Path.Combine(output, "scale-100.png"));
        double before = w.Height, top = w.Top;
        RichField FieldOf(string text) => All<RichField>(w).First(t => t.Text == text);
        double task = FieldOf("보고서 작성").FontSize, icon = All<Button>(w).First(b => b.ToolTip as string == "업무 삭제").ActualHeight, bar = w.Toolbar.ActualHeight;
        Check("기본 크기는 그대로", w.Editor.FontSize == 14.5 && task == 13 && w.ScaleText.Text == "100%");
        var field = FieldOf("검토 요청"); field.Focus(); field.CaretPosition = field.Document.ContentEnd; Pump(50);
        Check("Ctrl++로 키움", w.HandleKey(Key.OemPlus, ModifierKeys.Control) && note.FontScale == 110); Pump(100);
        Check("입력하던 칸을 유지", Keyboard.FocusedElement is RichField { Text: "검토 요청" }, $"{Keyboard.FocusedElement}");
        w.SetScale(150); Pump(200);
        Check("본문, 제목, 업무, 일정이 함께 커짐", w.Editor.FontSize == 14.5 * 1.5 && w.TitleBox.FontSize == 22.5 && FieldOf("보고서 작성").FontSize == 19.5 && FieldOf("송년회").FontSize == 19.5 && FieldOf("결혼기념일").FontSize == 19.5);
        Check("단추와 기능바는 그대로", All<Button>(w).First(b => b.ToolTip as string == "업무 삭제").ActualHeight == icon && w.Toolbar.ActualHeight == bar);
        Shot(w, Path.Combine(output, "scale-150.png"));
        foreach (int p in new[] { 200, 80 })
        {
            w.SetScale(p); Pump(250);
            Shot(w, Path.Combine(output, $"scale-{p}.png"));
            Check($"{p}%에서 내용 칸이 좁아지지 않음", new[] { "보고서 작성", "송년회", "신년 휴가", "결혼기념일" }.All(t => FieldOf(t).ActualWidth >= 90), string.Join(",", new[] { "보고서 작성", "송년회", "신년 휴가", "결혼기념일" }.Select(t => $"{FieldOf(t).ActualWidth:0}")));
        }
        Check("글자를 줄이면 늘어난 창도 돌아옴", Math.Abs(w.Height - before) < 1 && Math.Abs(w.Top - top) < 1, $"{w.Height} {before} / {w.Top} {top}");
        w.SetScale(200); Pump(200);
        Check("200%에서도 삭제 단추가 줄 안에 있음", All<Button>(w).Where(b => b.ToolTip as string is "기념일 삭제" or "일정 삭제" or "업무 삭제").All(b => b.TranslatePoint(new Point(b.ActualWidth, 0), w).X <= w.ActualWidth - 24));
        w.SetScale(500); Check("200%까지", note.FontScale == 200); w.SetScale(10); Check("80%부터", note.FontScale == 80);
        w.SetScale(130); w.Close(); Core.Flush();
        var again = new Store(Core.Store.Dir); again.Load();
        w = Core.OpenNote(note); Pump(150);
        Check("다시 열어도 유지", again.Data.Notes.First(n => n.Id == note.Id).FontScale == 130 && w.Editor.FontSize == 14.5 * 1.3 && note.Body[0].Spans[1].Secure != null);
        Check("Ctrl+0은 기본 크기", w.HandleKey(Key.D0, ModifierKeys.Control) && note.FontScale == 100);
        w.Menu.IsOpen = true; Pump(250);
        var card = (FrameworkElement)w.Menu.Child;
        var shot = new RenderTargetBitmap((int)card.ActualWidth, (int)card.ActualHeight, 96, 96, PixelFormats.Pbgra32); shot.Render(card);
        using (var f = File.Create(Path.Combine(output, "scale-menu.png"))) { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(shot)); e.Save(f); }
        w.Menu.IsOpen = false;
        Core.DeleteNote(note, w); Core.Purge(Core.Trash); ToastWindow.Current?.Close();
        Core.Settings.ConfirmDelete = true;
    }

    static void TestExport(string output, string dir)
    {
        Core.Settings.ConfirmDelete = false;
        const string Secret = "sample-1234";
        var folder = Path.Combine(output, "export"); Directory.CreateDirectory(folder);
        void Wait(Task t) { var until = DateTime.Now.AddSeconds(45); while (!t.IsCompleted && DateTime.Now < until) Pump(50); t.GetAwaiter().GetResult(); }
        Span S(string t, bool b = false, bool i = false, bool u = false, bool s = false) => new() { Text = t, Bold = b, Italic = i, Underline = u, Strike = s };
        var photo = new DrawingVisual();
        using (var dc = photo.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x8F, 0xC9, 0xF2), Color.FromRgb(0xFD, 0xE7, 0xC8), 90), null, new Rect(0, 0, 640, 400));
            dc.DrawEllipse(Brushes.Gold, null, new Point(470, 130), 48, 48);
        }
        var bmp = new RenderTargetBitmap(640, 400, 96, 96, PixelFormats.Pbgra32); bmp.Render(photo);
        var picture = Core.ImportImage(bmp); picture.Width = 240; picture.Zone = 2;
        var note = new Note
        {
            Title = "이번 주 할 일", TwoRowToolbar = true, Height = 560, Images = { picture },
            Body = new()
            {
                new() { Spans = { S("금요일", b: true), S("까지 "), S("마무리", u: true), S("하기, "), S("기울임", i: true), S(" "), S("취소", s: true) } },
                new() { Spans = { S("와이파이 "), new Span { Secure = new SecureText { Cipher = SecureBox.Protect(Secret) } }, S(" 뒤") } },
                new() { Spans = { S("특수 문자 <a & b> \"c\" *d* _e_") } },
                new(),
                new() { Level = 1, Spans = { S("우유") } }, new() { Level = 2, Spans = { S("저지방") } }, new() { Level = 1, Spans = { S("계란") } },
            },
            Tasks = new() { new() { Text = "보고서 작성" }, new() { Text = "검토 요청\n금요일까지 답 받기" }, new() { Text = "" }, new() { Text = "초안 정리", Spans = new() { S("초안", b: true), S(" 정리") } } },
            Done = { new() { Text = "주제 정하기", Done = new DateTime(2026, 12, 29) } },
            Schedule = new() { new() { Year = 2026, Items = { new() { Month = 12, Day = 24, Text = "송년회" }, new() { Month = 12, Day = 31, EndYear = 2027, EndMonth = 1, EndDay = 3, Text = "신년 휴가" } } }, new() { Year = 2027, Items = { new() { Month = 1, Day = 10, Text = "워크숍" } } } },
            Anniversaries = new() { new() { Month = 1, Day = 11, StartYear = 2022, Text = "결혼기념일" } },
        };
        Core.Notes.Add(note);
        var w = Core.OpenNote(note); w.Left = 300; w.Top = 40; Pump(300);
        var doc = ExportDoc.From(note, new());

        var text = Exporter.PlainText(doc).Replace("\r\n", "\n");
        var expect = "이번 주 할 일\n\n금요일까지 마무리하기, 기울임 취소\n와이파이 [보안 상자] 뒤\n특수 문자 <a & b> \"c\" *d* _e_\n\n• 우유\n  • 저지방\n• 계란\n\n■ 업무표\n1. 보고서 작성\n2. 검토 요청\n   금요일까지 답 받기\n3. 초안 정리\n\n■ 일정표\n2026년\n12/24 송년회\n12/31 ~ 2027/1/3 신년 휴가 (4일간)\n2027년\n1/10 워크숍\n\n■ 기념일\n1/11 결혼기념일 (2022년부터)\n";
        Check("글로 내보낸 모양", text == expect, text);
        Check("업무만 복사", Exporter.TaskLines(note) == "보고서 작성\r\n검토 요청 금요일까지 답 받기\r\n초안 정리", Exporter.TaskLines(note));
        Check("완료한 업무는 켰을 때만", !text.Contains("주제 정하기") && Exporter.PlainText(ExportDoc.From(note, new(Done: true))).Contains("■ 완료한 업무\r\n2026/12/29 주제 정하기"));
        note.Order = new() { "Schedule", "Text", "Tasks", "Anniversaries" };
        var moved = Exporter.PlainText(ExportDoc.From(note, new())); note.Order = null;
        Check("옮겨 둔 순서를 따름", moved.IndexOf("일정표") < moved.IndexOf("금요일") && moved.IndexOf("금요일") < moved.IndexOf("업무표"));
        Check("파일 이름", Exporter.FileName(new Note { Title = "a/b: c?" }) == "a b  c" && Exporter.FileName(new Note()) == "메모", Exporter.FileName(new Note { Title = "a/b: c?" }));

        // 모든 형식으로 저장
        foreach (var f in Exporter.Formats)
        {
            var path = Path.Combine(folder, "sample" + f.Ext);
            Wait(Exporter.WriteAsync(doc, path));
            var all = new List<string>();
            if (f.Ext is ".docx" or ".hwpx" or ".pptx")
            {
                using var zip = System.IO.Compression.ZipFile.OpenRead(path);
                foreach (var e in zip.Entries.Where(e => !e.FullName.EndsWith(".png") && e.FullName != "mimetype"))
                {
                    using var reader = new StreamReader(e.Open()); var xml = reader.ReadToEnd(); all.Add(xml);
                    System.Xml.Linq.XDocument.Parse(xml); // 잘못된 XML이면 여기서 예외가 난다.
                }
                if (f.Ext == ".hwpx") Check("hwpx의 첫 파일은 압축하지 않은 mimetype", zip.Entries[0].FullName == "mimetype" && zip.Entries[0].CompressedLength == zip.Entries[0].Length);
                if (f.Ext == ".pptx") Check("슬라이드는 한 장", zip.Entries.Count(e => e.FullName.StartsWith("ppt/slides/slide")) == 1);
                Check(f.Name + "에 이미지가 들어감", zip.Entries.Any(e => e.FullName.EndsWith("image1.png") && e.Length > 500));
            }
            else all.Add(File.ReadAllText(path));
            Check(f.Name + ": 저장되고 보안 상자 내용이 없음", new FileInfo(path).Length > 200 && all.All(x => !x.Contains(Secret)) && (f.Ext == ".pdf" ? all[0].StartsWith("%PDF") : all.Any(x => x.Contains("보안 상자"))));
        }
        // 보안 상자의 내용은 켰을 때만 들어간다
        var shown = ExportDoc.From(note, new(Secure: true));
        Check("켜면 보안 상자 내용이 글에 들어감", Exporter.PlainText(shown).Contains("와이파이 " + Secret + " 뒤") && !Exporter.PlainText(shown).Contains("[보안 상자]"));
        foreach (var f in Exporter.Formats)
        {
            var path = Path.Combine(folder, "secure" + f.Ext); Wait(Exporter.WriteAsync(shown, path));
            if (f.Ext == ".pdf") continue; // 글이 압축되어 있어 화면으로 확인한다.
            string all;
            if (f.Ext is ".docx" or ".hwpx" or ".pptx")
            {
                using var zip = System.IO.Compression.ZipFile.OpenRead(path);
                all = string.Concat(zip.Entries.Where(e => e.FullName.EndsWith(".xml")).Select(e => { using var r = new StreamReader(e.Open()); return r.ReadToEnd(); }));
            }
            else all = File.ReadAllText(path);
            Check(f.Name + ": 켜면 내용이 들어감", all.Contains(Secret));
        }
        Note Boxed(string cipher) => new() { Body = { new() { Spans = { new Span { Secure = new SecureText { Cipher = cipher } } } } } };
        Check("서식 유지, 빈 상자와 열 수 없는 상자는 표시만", ((TextPart)ExportDoc.From(Boxed(SecureBox.Protect(new List<Span> { S("가"), S("나", b: true) })), new(Secure: true)).Parts[0]).Spans is [{ Bold: false }, { Text: "나", Bold: true }]
            && new[] { "", "AAAA" }.All(c => Exporter.PlainText(ExportDoc.From(Boxed(c), new(Secure: true))).Trim() == "[보안 상자]"));
        Check("MD 이미지 폴더", File.Exists(Path.Combine(folder, "sample_이미지", "1.png")));
        Console.WriteLine(File.ReadAllText(Path.Combine(folder, "sample.md")));
        Check("PDF 임시 파일이 남지 않음", Directory.GetDirectories(Path.GetTempPath(), "StickyMemo-*").Length == 0);

        // 내용이 많아도 PPT는 한 장에 들어간다
        var longNote = new Note { Title = "아주 긴 메모", Tasks = new(), Anniversaries = new(), Schedule = new() { new() { Year = 2027 } }, Images = { picture } };
        for (int i = 1; i <= 40; i++) longNote.Body.Add(new() { Spans = { S($"{i}번째 문단입니다. 여러 줄로 이어지는 조금 긴 글을 넣어 단을 나누고 글자를 줄이는지 확인합니다.") } });
        for (int i = 1; i <= 40; i++) longNote.Tasks.Add(new() { Text = $"{i}번째 업무" });
        for (int i = 1; i <= 20; i++) longNote.Schedule[0].Items.Add(new() { Month = 1 + i % 12, Day = i, Text = $"{i}번째 일정" });
        var many = ExportDoc.From(longNote, new());
        var layout = Pptx.Arrange(many);
        Console.WriteLine($"long {layout.Size}pt {layout.Columns}"); Check("긴 메모도 한 장 안에", layout.Items.All(p => p.Y + p.H <= 540 && p.X + p.W <= 960) && layout.Items.Count == 40 + 41 + 21 + 1, $"{layout.Size}pt {layout.Columns}단 {layout.Items.Count}");
        var little = Pptx.Arrange(ExportDoc.From(new Note { Title = "짧음", Body = new() { new() { Spans = { S("한 줄") } } } }, new()));
        Check("짧은 메모는 큰 글자로", little.Size == 20 && little.Columns == 1);
        foreach (var ext in new[] { ".pptx", ".docx", ".hwpx" }) Wait(Exporter.WriteAsync(many, Path.Combine(folder, "long" + ext)));
        foreach (var f in Exporter.Formats.Where(f => f.Ext != ".pdf")) Wait(Exporter.WriteAsync(ExportDoc.From(new Note(), new()), Path.Combine(folder, "empty" + f.Ext)));

        // 창
        var x = new ExportWindow(w) { Owner = w, WindowStartupLocation = WindowStartupLocation.Manual, Left = 700, Top = 60 };
        x.Show(); Pump(300);
        string[] Labels() => All<System.Windows.Controls.Primitives.ButtonBase>(x).Where(b => b.IsVisible).Select(b => b.Content as string ?? "").ToArray();
        Check("창의 단추", new[] { "전체 복사", "업무만 복사", "PDF", "Word", "한글", "PPT", "HTML", "MD", "TXT", "이미지와 그림", "완료한 업무", "PDF로 저장" }.All(Labels().Contains), string.Join(",", Labels()));
        Shot(x, Path.Combine(output, "export-window.png"));
        void Push(string label) => All<System.Windows.Controls.Primitives.ButtonBase>(x).First(b => b.Content as string == label).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        All<RadioButton>(x).First(b => (string)b.Content == "TXT").IsChecked = true; Pump();
        Check("형식을 고르면 단추가 바뀜", Labels().Contains("TXT로 저장"));
        Wait(x.SaveToAsync(Path.Combine(folder, "window.txt"))); Pump(200);
        Check("저장하면 닫히고 알림이 뜸", !x.IsVisible && w.Toast.IsVisible && w.ToastText.Text.StartsWith("저장했습니다") && File.ReadAllText(Path.Combine(folder, "window.txt")) == Exporter.PlainText(doc));
        string? alert = null; var before = Core.Alert; Core.Alert = t => alert = t;
        x = new ExportWindow(w) { Owner = w }; x.Show(); Pump(200);
        using (File.Open(Path.Combine(folder, "window.txt"), FileMode.Open, FileAccess.Read, FileShare.None)) Wait(x.SaveToAsync(Path.Combine(folder, "window.txt")));
        Check("열려 있는 파일이면 알려 주고 창은 그대로", alert?.StartsWith("저장하지 못했습니다") == true && x.IsVisible && x.IsEnabled);
        Core.Alert = before;

        // 복사. 쓰던 클립보드의 글은 되돌려 놓는다.
        var kept = Clipboard.ContainsText() ? Clipboard.GetText() : null;
        Push("전체 복사"); Pump(200);
        Check("전체 복사", Clipboard.GetText() == Exporter.PlainText(doc) && w.ToastText.Text == "복사했습니다.\n보안 상자 내용과 이미지는 뺐습니다." && !x.IsVisible, w.ToastText.Text);
        Shot(w, Path.Combine(output, "export-toast.png"));
        x = new ExportWindow(w) { Owner = w, WindowStartupLocation = WindowStartupLocation.Manual, Left = 700, Top = 60 }; x.Show(); Pump(200);
        var secure = All<CheckBox>(x).First(c => (string)c.Content == "보안 상자의 내용");
        bool off = secure.IsChecked == false; secure.IsChecked = true; Pump(150);
        Shot(x, Path.Combine(output, "export-secure.png"));
        Push("전체 복사"); Pump(200);
        Check("보안 상자까지 복사, 클립보드 기록에서는 제외", off && Clipboard.GetText().Contains(Secret) && Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing") && w.ToastText.Text == "복사했습니다.\n이미지는 뺐습니다.", w.ToastText.Text);
        x = new ExportWindow(w) { Owner = w }; x.Show(); Pump(150);
        Check("다시 열면 꺼져 있음", All<CheckBox>(x).First(c => (string)c.Content == "보안 상자의 내용").IsChecked == false); x.Close();
        Check("이미지 복사", Exporter.CopyImage(picture) && Clipboard.GetImage() is { PixelWidth: 640, PixelHeight: 400 });
        if (kept != null) Clipboard.SetText(kept); else Clipboard.Clear();

        // 실제 메뉴에서 열기
        ExportWindow? opened = null;
        w.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () => { opened = Application.Current.Windows.OfType<ExportWindow>().FirstOrDefault(v => v.IsVisible); opened?.Close(); });
        var item = LogicalTreeHelper.GetChildren(w.Menu.Child).OfType<Panel>().Append((w.Menu.Child as Border)?.Child as Panel).Where(p => p != null).SelectMany(p => p!.Children.OfType<Button>()).First(b => b.Content as string == "내보내기");
        item.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump(200);
        Check("⋯ 메뉴의 내보내기로 창이 열림", opened != null);
        var frame = All<FrameworkElement>(w).First(e => e.GetType().GetMethod("BuildMenu", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance) != null);
        var imageMenu = (ContextMenu)frame.GetType().GetMethod("BuildMenu", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(frame, null)!;
        Check("이미지 메뉴에 이미지 복사", imageMenu.Items.OfType<MenuItem>().Any(m => m.Header as string == "이미지 복사"));

        var plain = new Note { Title = "글만", TwoRowToolbar = true }; Core.Notes.Add(plain);
        var pw = Core.OpenNote(plain); Pump(150);
        x = new ExportWindow(pw) { Owner = pw }; x.Show(); Pump(200);
        Check("없는 내용의 선택은 숨김", !Labels().Contains("업무만 복사") && !Labels().Contains("이미지와 그림") && !Labels().Contains("완료한 업무"));
        x.Close(); Core.DeleteNote(plain, pw); Core.DeleteNote(note, w);
        Core.Settings.ConfirmDelete = true;
    }

    static void TestSecure(string output, string dir)
    {
        Core.Settings.ConfirmDelete = false;
        const string Secret = "sample-1234";
        var w = Core.NewNote(null);
        var n = w.Note;
        w.TitleBox.Text = "보안"; w.Left = 300; w.Top = 40; Pump(200);
        var rows = All<System.Windows.Controls.Primitives.UniformGrid>(w.Toolbar).ToList();
        string Tips(int i) => string.Join(",", rows[i].Children.Cast<FrameworkElement>().Select(b => ((string)b.ToolTip).Split(" (")[0]));
        Check("기능바 두 줄", rows.Count == 2 && Tips(0) == "굵게,기울임꼴,밑줄,취소선,글머리 기호,보안 상자 넣기" && Tips(1) == "이미지 추가,그리기,화면 캡처,업무표 넣기,일정표 넣기,기념일 넣기", Tips(0) + " / " + Tips(1));
        w.Editor.AppendText("와이파이 는 이것"); w.Editor.CaretPosition = w.Editor.Document.ContentStart.GetInsertionPosition(LogicalDirection.Forward).GetPositionAtOffset(5);
        Click(w, "보안 상자 넣기"); Pump(200);
        List<SecureBox> Boxes() => All<SecureBox>(w.Editor).ToList();
        RichField Box(SecureBox b, string name) => All<RichField>(b).First(t => (string)t.Tag == name);
        string Seen(SecureBox b) => string.Join("|", All<RichField>(b).Where(t => t.IsVisible).Select(t => t.Text).Concat(All<TextBlock>(b).Where(t => t.IsVisible && t.Name != "hint").Select(t => t.Text)));
        string Lines() { w.CommitText(); return string.Join("/", n.Body.Select(p => string.Concat(p.Spans.Select(s => s.Secure != null ? "#" : s.Text)))); }
        var box = Boxes().Single();
        w.Activate(); Pump(100);
        Check("넣으면 내용 칸에 커서", Box(box, "숨길 내용").IsKeyboardFocused, $"{Keyboard.FocusedElement}");
        Box(box, "숨길 내용").Text = Secret; Pump();
        Check("커서 자리, 글 사이에 놓임", Lines() == "와이파이 #는 이것", Lines());
        var line = w.Editor.Document.ContentStart.GetInsertionPosition(LogicalDirection.Forward).GetCharacterRect(LogicalDirection.Forward);
        double boxTop = box.TranslatePoint(new Point(0, 0), w.Editor).Y;
        Check("글과 같은 줄에 나란히", Math.Abs(boxTop + box.ActualHeight / 2 - (line.Top + line.Height / 2)) < 4 && box.TranslatePoint(new Point(0, 0), w.Editor).X > line.X + 40, $"{boxTop} {box.ActualHeight} {line}");
        double shortWidth = box.ActualWidth;
        var eye = All<Button>(box).Single();
        double Gap() => box.ActualWidth - eye.TranslatePoint(new Point(eye.ActualWidth, 0), box).X;
        Check("눈은 상자 안 오른쪽 끝", Gap() is >= 0 and < 6, $"{Gap()}");
        Box(box, "숨길 내용").Text = Secret + "-longer"; Pump();
        Check("내용이 길어지면 상자와 눈이 함께 늘어남", box.ActualWidth > shortWidth + 20 && Gap() is >= 0 and < 6, $"{shortWidth} {box.ActualWidth}");
        Box(box, "숨길 내용").Text = new string('가', 80); Pump();
        double right = box.TranslatePoint(new Point(box.ActualWidth, 0), w.Editor).X;
        Check("메모 너비에서 멈춤", right <= w.Editor.ActualWidth && Gap() is >= 0 and < 6 && box.ActualHeight < 38, $"{right} {w.Editor.ActualWidth} {box.ActualHeight}");
        Shot(w, Path.Combine(output, "secure-long.png"));
        Box(box, "숨길 내용").Text = Secret; Pump();
        Click(box, "내용 가리기"); Pump();
        Check("가리면 별표만 남음", Seen(box) == SecureBox.Mask, Seen(box));
        Check("가린 동안 내용이 화면 요소에 없음", All<RichField>(box).All(t => t.Text != Secret) && !Box(box, "숨길 내용").CanUndo);
        double masked = box.ActualWidth;
        Click(box, "내용 보기"); Pump();
        Check("다시 누르면 보임", Seen(box).Contains(Secret));

        // 상자 안에서 누른 키가 본문을 고치지 않는다
        var content = Box(box, "숨길 내용"); content.Focus(); content.Text = "xy"; content.CaretPosition = content.Document.ContentStart; Pump();
        Press(w, 0x08); Press(w, 0x2E); Press(w, 0x42, 0xA2); Press(w, 0x5A, 0xA2); Press(w, 0x5A, 0xA2);
        Check("상자의 키가 본문에 닿지 않음", Boxes().Count == 1 && Lines() == "와이파이 #는 이것", Lines());
        content.Text = Secret; Pump();
        Press(w, 0x0D); w.Editor.Selection.Text = "뒤"; Pump();
        Check("Enter로 상자 바로 뒤에 이어 쓰기", w.Editor.IsKeyboardFocused && Lines() == "와이파이 #뒤는 이것", Lines());

        // 둘째 상자: 짧은 내용
        w.Editor.Document.Blocks.Add(new Paragraph(new Run("출입 번호 "))); w.Editor.CaretPosition = w.Editor.Document.ContentEnd;
        var second = w.InsertSecureBox(); Pump(150);
        Box(second, "숨길 내용").Text = "12"; Click(second, "내용 가리기"); Pump();
        Check("글자 수가 드러나지 않음", Seen(second) == SecureBox.Mask);
        Check("줄 끝에도 넣음", Lines() == "와이파이 #뒤는 이것/출입 번호 #", Lines());
        w.Editor.Focus(); w.Editor.CaretPosition = w.Editor.Document.ContentEnd; Box(second, "숨길 내용"); Click(second, "내용 보기"); Box(second, "숨길 내용").Focus(); Press(w, 0x0D); w.Editor.Selection.Text = " 끝"; Pump();
        Check("줄 끝 상자 뒤에도 이어 씀", Lines() == "와이파이 #뒤는 이것/출입 번호 # 끝", Lines());
        Click(second, "내용 가리기"); Pump();
        Shot(w, Path.Combine(output, "secure.png"));

        // 글자 크기와 서식
        var rich = Box(box, "숨길 내용");
        Check("본문과 같은 글자 크기", rich.FontSize == w.Editor.FontSize && All<TextBlock>(second).First(t => t.Text == SecureBox.Mask).FontSize == w.Editor.FontSize);
        List<Span> Saved(int i) { w.CommitText(); return SecureBox.Decrypt(n.Body.SelectMany(p => p.Spans).Where(s => s.Secure != null).ElementAt(i).Secure!.Cipher)!; }
        string Marks() => string.Join(",", Saved(0).Select(s => s.Text + ":" + (s.Bold ? "B" : "") + (s.Italic ? "I" : "") + (s.Underline ? "U" : "") + (s.Strike ? "S" : "")));
        rich.Text = ""; w.Activate(); rich.Focus(); Pump();
        Press(w, 0x20); Pump();
        Check("띄어쓰기 입력", rich.Text == " ", $"[{rich.Text}]");
        rich.Text = Secret; Pump();
        void Pick(int from, int to) { var p = rich.Document.ContentStart.GetInsertionPosition(LogicalDirection.Forward); rich.SelectAll(); var end = rich.Selection.End; rich.Selection.Select(At(p, from), At(p, to)); }
        TextPointer At(TextPointer p, int k) { for (; k > 0; k--) p = p.GetNextInsertionPosition(LogicalDirection.Forward)!; return p; }
        double plainWidth = box.ActualWidth;
        Pick(0, 6); w.BoldButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Pump();
        Check("굵게: 고른 글만, 본문은 그대로", Marks() == "sample:B,-1234:" && n.Body.SelectMany(p => p.Spans).All(s => !s.Bold), Marks());
        Check("굵어진 만큼 넓어지고 한 줄 그대로", box.ActualWidth > plainWidth && box.ActualHeight < 34, $"{plainWidth} {box.ActualWidth}");
        Pick(7, 11); Press(w, 0x55, 0xA2); Press(w, 0x54, 0xA2); Press(w, 0x49, 0xA2); Pump();
        Check("밑줄, 취소선, 기울임꼴 단축키", Marks() == "sample:B,-:,1234:IUS", Marks());
        Check("기능바에 서식 표시, 글머리 기호는 꺼짐", w.UnderlineButton.IsChecked == true && w.BoldButton.IsChecked == false && !w.BulletButton.IsEnabled);
        Shot(w, Path.Combine(output, "secure-format.png"));
        Press(w, 0x5A, 0xA2); Pump();
        Check("상자 안에서 실행 취소", Marks() == "sample:B,-:,1234:US" && Boxes().Count == 2, Marks());
        Press(w, 0x59, 0xA2); Pump();
        Click(box, "내용 가리기"); Pump();
        Check("가리면 기능바는 본문으로", w.BulletButton.IsEnabled && Seen(box) == SecureBox.Mask && rich.Text == "");
        Click(box, "내용 보기"); Pump();
        Check("다시 보면 서식까지 그대로", Marks() == "sample:B,-:,1234:IUS" && string.Concat(rich.GetSpans().Where(s => s.Bold).Select(s => s.Text)) == "sample", Marks());
        rich.InsertText("a\r\nb"); Pump(); Check("여러 줄은 한 줄로 붙음", rich.Text.Contains("a b") && !rich.Text.Contains('\n'), rich.Text);
        rich.Text = new string('가', 60); w.Activate(); rich.Focus(); Press(w, 0x23); Press(w, 0x20); Pump(150);
        Check("넘치면 끝까지 옆으로 밀림", rich.HorizontalOffset > 100 && box.ActualHeight < 34, $"{rich.HorizontalOffset} {rich.ExtentWidth} {rich.ViewportWidth} {rich.IsKeyboardFocused}");
        Shot(w, Path.Combine(output, "secure-scroll.png"));
        Press(w, 0x24); Pump(100); Check("Home으로 처음으로", rich.HorizontalOffset < 1, $"{rich.HorizontalOffset}");
        w.Editor.Focus(); w.Editor.SelectAll(); w.Format("Bold"); Pump();
        Check("본문 서식이 상자 안으로 번지지 않음", rich.GetSpans().All(s => !s.Bold));
        w.Format("Bold"); rich.Text = Secret; w.Editor.CaretPosition = w.Editor.Document.ContentEnd; Pump();

        // 저장
        w.CommitText(); Core.Flush();
        var file = File.ReadAllText(Path.Combine(dir, "notes.json"));
        Check("파일에 내용이 그대로 남지 않음", !file.Contains(Secret) && file.Contains("Cipher") && !File.ReadAllText(Path.Combine(dir, "notes.bak.json")).Contains(Secret));
        Check("목록과 검색에는 내용이 없음", n.Matches("와이파이") && !n.Matches(Secret) && !n.BodyText.Contains(Secret) && n.BodyText.Contains("와이파이 [********]뒤"), n.BodyText);

        // 삭제와 실행 취소
        box.Delete(); Pump(150);
        Check("상자 삭제", Lines() == "와이파이 뒤는 이것/출입 번호 # 끝", Lines());
        w.Editor.Undo(); Pump(150);
        var back = Boxes().FirstOrDefault(b => b != second);
        Check("실행 취소하면 내용까지 돌아오고 가려져 있음", back != null && Seen(back) == SecureBox.Mask && SecureBox.Unprotect(back.Cipher) == Secret, Lines());
        if (back != null) { Click(back, "내용 보기"); Pump(); Check("되살린 상자도 열리고 고칠 수 있음", Seen(back).Contains(Secret)); Box(back, "숨길 내용").Text = Secret + "!"; Pump(); w.CommitText(); Check("고친 내용 저장", n.Body.SelectMany(p => p.Spans).Any(s => s.Secure != null && SecureBox.Unprotect(s.Secure.Cipher) == Secret + "!")); }
        w.Editor.Redo(); w.Editor.Undo(); Pump(100); // 여러 번 되돌려도 유지되는지
        Check("다시 실행과 실행 취소", Boxes().Count == 2 && Lines().StartsWith("와이파이 #뒤"), Lines());
        var all = new TextRange(w.Editor.Document.ContentStart, w.Editor.Document.ContentEnd);
        Check("전체 선택해 복사해도 내용이 없음", !all.Text.Contains(Secret));

        w.Close(); Core.Flush();
        var s2 = new Store(dir); s2.Load();
        Check("저장한 메모에서 다시 읽기", s2.Data.Notes.First(x => x.Id == n.Id).Body.SelectMany(p => p.Spans).Count(s => s.Secure != null) == 2);
        w = Core.OpenNote(n); Pump(250);
        Check("다시 열면 모두 가려짐", Boxes().Count == 2 && Boxes().All(b => !b.IsOpen && Seen(b).EndsWith(SecureBox.Mask)));
        Core.Settings.Theme = "Dark"; Core.ApplyTheme(); Shot(w, Path.Combine(output, "secure-dark.png")); Core.Settings.Theme = "Light"; Core.ApplyTheme();
        w.Width = 270; Pump(150);
        Check("좁은 메모에서도 안에 들어감", Boxes().All(b => b.TranslatePoint(new Point(b.ActualWidth, 0), w.Editor).X <= w.Editor.ActualWidth));
        Shot(w, Path.Combine(output, "secure-narrow.png"));

        // 다른 PC에서 가져온 것처럼 풀 수 없는 값
        var place = SecureBox.Container(new SecureText { Cipher = Convert.ToBase64String(new byte[40]) });
        var broken = (SecureBox)place.Child;
        ((Paragraph)w.Editor.Document.Blocks.LastBlock).Inlines.Add(place); Pump(150);
        var cipher = broken.Cipher; Click(broken, "내용 보기"); Pump();
        Check("풀 수 없으면 알려 주고 값은 보존", Seen(broken).Contains("이 PC에서는 열 수 없음") && broken.Cipher == cipher, Seen(broken));

        // 빈 상자는 Backspace로 지운다
        w.Editor.CaretPosition = w.Editor.Document.ContentEnd;
        var blank = w.InsertSecureBox(); Pump(150); w.Activate(); Box(blank, "숨길 내용").Focus();
        int count = Boxes().Count; Press(w, 0x08);
        Check("빈 상자는 Backspace로 삭제", Boxes().Count == count - 1, $"{count} {Boxes().Count}");
        w.Close();

        var labelled = new Note { Title = "이름표", TwoRowToolbar = true, Body = [new Para { Spans = [new Span { Secure = new SecureText { Label = "사무실", Cipher = SecureBox.Protect(Secret) } }] }] };
        Core.Notes.Add(labelled);
        var lw = Core.OpenNote(labelled); Pump(200); lw.Editor.AppendText("!"); lw.CommitText();
        Check("이름표가 있던 상자는 이름표를 글로 옮김", labelled.Body[0].Spans[0].Text == "사무실 " && labelled.Body[0].Spans[1].Secure is { Label: "" } kept && SecureBox.Unprotect(kept.Cipher) == Secret, labelled.BodyText);
        Core.DeleteNote(labelled, lw);

        // 굵은 글 가운데에 넣어도 서식이 남는다
        var bold = new Note { Title = "서식", TwoRowToolbar = true, Body = [new Para { Spans = [new Span { Text = "앞글뒷글", Bold = true }] }] };
        Core.Notes.Add(bold);
        var bw = Core.OpenNote(bold); Pump(200);
        bw.Editor.CaretPosition = bw.Editor.Document.ContentStart.GetInsertionPosition(LogicalDirection.Forward).GetPositionAtOffset(2);
        bw.InsertSecureBox(); Pump(100); bw.CommitText();
        Check("굵은 글 가운데", bold.Body[0].Spans is [{ Text: "앞글", Bold: true }, { Secure: not null }, { Text: "뒷글", Bold: true }], bold.BodyText);
        bw.Editor.Undo(); Pump(100); bw.CommitText();
        Check("넣기를 실행 취소하면 글이 그대로", bold.BodyText.Trim() == "앞글뒷글", bold.BodyText);
        Core.DeleteNote(bold, bw);

        var old = new Note { Title = "1.2 메모", Height = 364 }; Core.Notes.Add(old);
        var o = Core.OpenNote(old); Pump(200);
        Check("1.2 메모는 기능바만큼 한 번 늘어남", Math.Abs(old.Height - 392) < 1, $"{old.Height}");
        o.Close(); o = Core.OpenNote(old); Pump(200);
        Check("다시 열 때는 그대로", Math.Abs(old.Height - 392) < 1, $"{old.Height}");
        Core.DeleteNote(old, o); Core.DeleteNote(n, Core.OpenNote(n));
        Core.Settings.ConfirmDelete = true;
    }

    static void TestAnniversary(string output, string dir)
    {
        Core.Settings.ConfirmDelete = false;
        var today = new DateTime(2026, 12, 30);
        Core.Today = () => today;
        DateTime? Next(int m, int d, int y = 0, DateTime? at = null) => new Anniversary { Month = m, Day = d, StartYear = y }.Next(at ?? today);
        Check("올해 지났으면 내년", Next(1, 11) == new DateTime(2027, 1, 11) && Next(12, 31) == new DateTime(2026, 12, 31));
        Check("당일은 오늘", Next(12, 30) == today);
        Check("2월 29일", Next(2, 29) == new DateTime(2027, 2, 28) && Next(2, 29, 0, new(2028, 1, 1)) == new DateTime(2028, 2, 29) && Next(2, 29, 0, new(2027, 3, 1)) == new DateTime(2028, 2, 29));
        Check("아직 시작하지 않은 해", Next(5, 1, 2028) == new DateTime(2028, 5, 1));
        Check("날짜를 덜 고르면 없음", Next(5, 0) == null && Next(0, 5) == null);

        var w = Core.NewNote(null);
        var n = w.Note;
        w.TitleBox.Text = "가족"; w.Left = 300; w.Top = 40;
        Click(w, "기념일 넣기"); Pump(200);
        Check("일정표 없이 따로 넣기", n.Anniversaries?.Count == 1 && n.Schedule == null && n.Tasks == null && w.AnniversaryScroll.IsVisible);
        Click(w, "기념일 추가"); Click(w, "기념일 추가"); Pump(200);
        List<Grid> Rows() => All<Grid>(w.AnniversaryScroll).Where(g => g.Tag is Anniversary).ToList();
        Grid Of(string name) => Rows().First(g => ((Anniversary)g.Tag).Text == name);
        void Pick(Grid row, string combo, int value) { var c = Named(row, combo); c.SelectedItem = c.Items.Cast<ComboBoxItem>().First(i => (int)i.Tag == value); Pump(30); }
        string Pill(Grid row) => All<Border>(row).Where(b => b.IsVisible && b.Child is TextBlock).Select(b => ((TextBlock)b.Child).Text).FirstOrDefault(t => t.StartsWith("D-") || t == "오늘") ?? "";
        Button Since(Grid row) => All<Button>(row).First(b => b.Content is string c && (c.EndsWith("주년") || c.EndsWith("년")));
        var names = new[] { "입사일", "결혼기념일", "엄마 생신" };
        for (int i = 0; i < 3; i++) All<RichField>(Rows()[i]).First().Text = names[i];
        Check("날짜를 고르기 전에는 남은 날 없음", Pill(Of("입사일")) == "");
        Pick(Of("입사일"), "기념일 월", 9); Pick(Of("입사일"), "기념일 일", 20);
        Pick(Of("엄마 생신"), "기념일 월", 3); Pick(Of("엄마 생신"), "기념일 일", 2);
        Pick(Of("결혼기념일"), "기념일 월", 1); Pick(Of("결혼기념일"), "기념일 일", 11);
        string Order() => string.Join(",", Rows().Select(g => ((Anniversary)g.Tag).Text));
        Check("가까운 날이 위로", Order() == "결혼기념일,엄마 생신,입사일" && n.Anniversaries!.Select(a => a.Text).SequenceEqual(Order().Split(',')), Order());
        Check("남은 날", Pill(Of("결혼기념일")) == "D-12" && Pill(Of("엄마 생신")) == "D-62" && Pill(Of("입사일")) == "D-264", Pill(Of("입사일")));
        Click(Of("결혼기념일"), "시작 연도를 넣어 몇 주년인지 표시"); Pump(100);
        var year = Named(Of("결혼기념일"), "시작 연도");
        Check("연도 목록이 열림", year.IsDropDownOpen && year.Items.Count > 100);
        year.SelectedItem = year.Items.Cast<ComboBoxItem>().First(i => (int)i.Tag == 2022); year.IsDropDownOpen = false; Pump(100);
        Check("시작 연도를 넣으면 몇 주년", (string)Since(Of("결혼기념일")).Content == "5주년" && n.Anniversaries![0].StartYear == 2022);
        w.TitleBox.Focus(); Pump(100);
        bool over = Of("엄마 생신").IsMouseOver;
        Check("연도가 없으면 평소에는 숨김", over || (!Since(Of("엄마 생신")).IsVisible && Since(Of("결혼기념일")).IsVisible));
        Shot(w, Path.Combine(output, "anniversary.png"));
        w.Width = 270; Pump(100); Shot(w, Path.Combine(output, "anniversary-narrow.png")); w.Width = 344; Pump(100);

        today = new DateTime(2027, 1, 11); Core.NewDay(); Pump(100);
        Check("날이 바뀌면 당일 강조", Pill(Of("결혼기념일")) == "오늘" && Order().StartsWith("결혼기념일"));
        Core.Settings.Theme = "Dark"; Core.ApplyTheme(); Shot(w, Path.Combine(output, "anniversary-today-dark.png")); Core.Settings.Theme = "Light"; Core.ApplyTheme();
        today = new DateTime(2027, 1, 12); Core.NewDay(); Pump(100);
        Check("지나면 내년으로 넘어가 맨 아래로", Order() == "엄마 생신,입사일,결혼기념일" && Pill(Of("결혼기념일")) == "D-364" && (string)Since(Of("결혼기념일")).Content == "6주년", Order());
        Click(Of("결혼기념일"), "2022년부터 (눌러서 바꾸기)"); Pump(50);
        year = Named(Of("결혼기념일"), "시작 연도"); year.SelectedIndex = 0; year.IsDropDownOpen = false; Pump(50);
        Check("시작 연도 지우기", n.Anniversaries!.Last().StartYear == 0 && (string)Since(Of("결혼기념일")).Content == "+주년");

        Click(w, "업무표 넣기"); Click(w, "일정표 넣기"); Pump(150);
        double Y(FrameworkElement e) => e.TranslatePoint(new Point(), w.Root).Y;
        Check("나중에 넣은 항목은 아래로", Y(w.AnniversaryScroll) < Y(w.TaskScroll) && Y(w.TaskScroll) < Y(w.ScheduleScroll));
        Check("통째로 옮기기", w.Flow.Step("Anniversaries", 1) && w.Flow.Step("Anniversaries", 1) && !w.Flow.Step("Anniversaries", 1)); Pump(100);
        Check("맨 아래에 놓임", Y(w.AnniversaryScroll) > Y(w.ScheduleScroll) && w.AnniversaryScroll.ScrollableHeight < 1);
        Shot(w, Path.Combine(output, "anniversary-all.png"));
        Core.Flush();
        var s = new Store(dir); s.Load();
        var saved = s.Data.Notes.First(x => x.Id == n.Id);
        Check("저장", saved.Anniversaries!.Count == 3 && saved.Anniversaries[0] is { Text: "엄마 생신", Month: 3, Day: 2 } && saved.Blocks().SequenceEqual(n.Blocks()));
        Check("검색", n.Matches("생신") && n.BodyText.Contains("3월 2일 엄마 생신"));
        Check("1.1에서 저장한 순서 읽기", new Note { Order = new() { "Tasks", "Text", "Schedule" } }.Blocks().SequenceEqual(new[] { "Tasks", "Text", "Schedule", "Anniversaries" }));
        Click(w, "기념일 삭제"); Pump(50); Check("하나 삭제", n.Anniversaries.Count == 2);
        Click(w, "기념일 전체 삭제"); Pump(50); Check("전체 삭제", n.Anniversaries == null && !w.AnniversaryScroll.IsVisible && n.Schedule != null);
        Core.DeleteNote(n, w);
        Core.Today = () => DateTime.Today;
        Core.Settings.ConfirmDelete = true;
    }

    /// <summary>업무 완료, 완료 목록 펼치기와 닫기, 되돌리기를 확인한다.</summary>
    static void TestDone(string output, string dir)
    {
        Core.Settings.ConfirmDelete = false;
        var w = Core.NewNote(null);
        var n = w.Note;
        w.TitleBox.Text = "이번 주"; w.Left = 300; w.Top = 40;
        Click(w, "업무표 넣기"); Pump();
        for (int i = 0; i < 3; i++) Click(w, "업무 추가");
        Pump(200);
        var fields = All<RichField>(w.TaskScroll).ToList();
        var names = new[] { "샘플 정리", "문서 업데이트", "체커 추가", "보고서 수정" };
        for (int i = 0; i < 4; i++) fields[i].Text = names[i];
        n.Tasks![1].SetSpans(new() { new() { Text = "문서", Bold = true }, new() { Text = " 업데이트" } });
        Click(w, "일정표 넣기"); Pump(200);
        string Shown() => string.Join(",", All<Grid>(w.TaskScroll).Where(g => g.Tag is TaskItem).Select(g => ((TextBlock)((Border)g.Children[0]).Child).Text + All<RichField>(g).First().Text));
        string Done() => string.Join(",", n.Done.Select(d => d.Text));
        Button? Chip() => All<Button>(w.TaskScroll).FirstOrDefault(b => b.IsVisible && b.Content is string s && s.StartsWith("완료 "));
        void Check1(int index) => Click(w.TaskScroll, "업무 완료", index);
        double Y(FrameworkElement e) => e.TranslatePoint(new Point(), w.Body).Y;

        Check("완료한 것이 없으면 단추 숨김", Chip() == null);
        Check1(1); Pump(100);
        Check("누른 직후에는 남아 있음", n.Tasks.Count == 4 && n.Done.Count == 0);
        Shot(w, Path.Combine(output, "done-check.png"));
        Pump(600);
        Check("완료하면 뒤 업무가 한 단계씩 올라옴", Shown() == "1샘플 정리,2체커 추가,3보고서 수정", Shown());
        Check("완료한 업무 저장", Done() == "문서 업데이트" && n.Done[0].Done.Date == DateTime.Today && n.Done[0].Spans is [{ Text: "문서", Bold: true }, _]);
        Check("제목 옆에 개수", (string?)Chip()?.Content == "완료 1");
        Check1(0); Pump(80); Check1(0); Pump(800);
        Check("바로 다시 누르면 취소", Shown() == "1샘플 정리,2체커 추가,3보고서 수정" && n.Tasks.All(t => t.Spans == null));
        Check1(0); Check1(1); Pump(900);
        Check("연달아 완료", Shown() == "1보고서 수정" && n.Done.Count == 3 && (string?)Chip()?.Content == "완료 3", Shown() + " / " + Done());
        n.Done[1].Done = DateTime.Now.AddDays(-1); n.Done[2].Done = DateTime.Now.AddDays(-400);

        // 펼치면 밀려나고 닫으면 올라온다
        double height = w.Height, top = w.Top, row = Y(All<Grid>(w.TaskScroll).First(g => g.Tag is TaskItem)), schedule = Y(w.ScheduleScroll);
        Click(w, "완료한 업무 보기"); Pump(200);
        double rowOpen = Y(All<Grid>(w.TaskScroll).First(g => g.Tag is TaskItem)), scheduleOpen = Y(w.ScheduleScroll);
        Check("펼치면 아래 내용이 밀려남", rowOpen > row + 100 && Math.Abs((rowOpen - row) - (scheduleOpen - schedule)) < 1, $"{row}>{rowOpen} {schedule}>{scheduleOpen}");
        Check("메모도 길어져 잘리지 않음", w.Height >= height && w.TaskScroll.ScrollableHeight < 1 && w.ScheduleScroll.ScrollableHeight < 1, $"{height}>{w.Height}");
        var texts = All<TextBlock>(w.TaskScroll).Select(t => t.Text).ToList();
        Check("날짜별로 묶음", texts.Contains("오늘") && texts.Contains("어제") && texts.Any(t => t.StartsWith($"{DateTime.Today.AddDays(-400).Year}년")), string.Join("|", texts));
        Shot(w, Path.Combine(output, "done-open.png"));
        Click(w.TaskScroll, "완료한 업무 닫기"); Pump(200);
        Check("닫으면 원래 크기와 자리로", w.Height == height && w.Top == top && Math.Abs(Y(w.ScheduleScroll) - schedule) < 1, $"{height} {w.Height}");
        for (int i = 0; i < 5; i++) { w.Sections.ToggleDone(); Pump(30); w.Sections.ToggleDone(); Pump(30); }
        Check("여러 번 여닫아도 크기 그대로", w.Height == height && w.Top == top, $"{w.Height}");
        w.Sections.ToggleDone(); Pump(); w.SetChromeVisible(false); Pump(); w.SetChromeVisible(true); Pump(); w.Sections.ToggleDone(); Pump();
        Check("펼친 채 다른 화면에 다녀와도 원래 크기", w.Height == height && w.Top == top, $"{w.Height}");
        w.Sections.ToggleDone(); Pump(); double own = w.Height + 60; w.Height = own; Pump(); w.Sections.ToggleDone(); Pump();
        Check("펼친 동안 직접 바꾼 크기는 유지", w.Height == own, $"{own} {w.Height}");
        w.Height = height; Pump();

        w.Width = 270; w.Sections.ToggleDone(); Pump(100);
        Core.Settings.Theme = "Dark"; Core.ApplyTheme(); Shot(w, Path.Combine(output, "done-dark-narrow.png")); Core.Settings.Theme = "Light"; Core.ApplyTheme();
        w.Width = 344;
        Click(w, "할 일로 되돌리기", 2); Pump(100);
        Check("되돌리면 맨 아래로", Shown() == "1보고서 수정,2문서 업데이트" && n.Done.Count == 2 && n.Tasks[1].Spans is [{ Bold: true }, _], Shown());
        Click(w, "기록 지우기", 0); Pump(100);
        Check("기록 하나 지우기", n.Done.Count == 1 && n.Tasks.Count == 2);

        Core.Flush();
        var s = new Store(dir); s.Load();
        Check("완료 목록 저장", s.Data.Notes.First(x => x.Id == n.Id).Done is [{ Text: "샘플 정리" or "체커 추가" }]);
        Check("완료한 업무도 검색됨", n.Matches(n.Done[0].Text) && !n.BodyText.Contains(n.Done[0].Text));
        w.Close(); w = Core.OpenNote(n); Pump(200);
        Check("다시 열면 접힌 채로", (string?)Chip()?.Content == "완료 1" && !All<TextBlock>(w.TaskScroll).Any(t => t.Text == "완료한 업무"));
        w.Sections.ToggleDone(); Pump();
        Click(w, "완료한 업무 모두 지우기"); Pump(100);
        Check("모두 지우면 목록과 단추가 사라짐", n.Done.Count == 0 && Chip() == null && n.Tasks.Count == 2);
        for (int i = 0; i < 12; i++) n.Done.Add(new DoneTask { Text = "지난 일 " + i, Done = DateTime.Now });
        w.Sections.ToggleDone(); Pump(100);
        Check("많이 쌓이면 목록 안에서 스크롤", All<ScrollViewer>(w.TaskScroll).Any(v => v.ScrollableHeight > 50 && v.ActualHeight <= 190));
        w.Sections.ToggleDone(); Click(w, "업무 추가"); Pump(100);
        int before = n.Done.Count; Check1(n.Tasks.Count - 1); Pump(700);
        Check("내용이 빈 업무는 완료되지 않음", n.Done.Count == before);
        Click(w, "업무표 전체 삭제"); Pump(100);
        Check("전체 삭제하면 완료 기록도 삭제", n.Tasks == null && n.Done.Count == 0);
        Core.DeleteNote(n, w);
        Core.Settings.ConfirmDelete = true;
    }

    static void TestDrawing(string output)
    {
        var d = new DrawWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = 100, Top = 60 };
        d.Show(); Pump();
        void Pick(Panel panel, int i) { ((Button)panel.Children[i]).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); }
        Check("펜 색 10가지", d.PenPanel.Children.Count == 10 && DrawWindow.Pens.Select(p => p.Hex).Distinct().Count() == 10);
        bool all = true;
        for (int i = 0; i < 10; i++)
        {
            Pick(d.PenPanel, i);
            var color = (Color)((Button)d.PenPanel.Children[i]).Tag;
            all &= d.Ink.DefaultDrawingAttributes.Color == color;
            d.Ink.Strokes.Add(new Stroke(new StylusPointCollection(new[] { new Point(40, 30 + i * 36), new Point(560, 50 + i * 36) })) { DrawingAttributes = { Color = color, Width = 5, Height = 5 } });
        }
        Check("고른 색으로 그려짐", all);
        Shot(d, Path.Combine(output, "draw-white.png"));
        Pick(d.PenPanel, 0);
        Pick(d.PaperPanel, 1); Pump();
        Check("검은 배경", ((SolidColorBrush)d.Ink.Background).Color == Colors.Black);
        Check("검은 배경에서는 검은 펜이 흰 펜으로", d.Ink.DefaultDrawingAttributes.Color == Colors.White && d.Ink.Strokes.All(s => s.DrawingAttributes.Color != Colors.Black));
        Shot(d, Path.Combine(output, "draw-black.png"));
        var pixel = new byte[4];
        var saved = Core.LoadBitmap(Core.Store.ImagePath(Core.ImportImage(DrawWindow.Render(d.Ink.Strokes, Colors.Black)!)));
        bool black = true;
        foreach (var (x, y) in new[] { (0, 0), (saved.PixelWidth - 1, saved.PixelHeight - 1) })
        {
            new FormatConvertedBitmap(saved, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
            black &= pixel[0] == 0 && pixel[1] == 0 && pixel[2] == 0;
        }
        Check("메모에 넣어도 검은 배경 유지", black);
        Pick(d.PaperPanel, 0);
        Check("흰 배경으로 되돌리기", d.Ink.DefaultDrawingAttributes.Color == Colors.Black && d.Ink.Strokes.All(s => s.DrawingAttributes.Color != Colors.White));
        d.Close();
    }

    static void TestImages(string output, string dir)
    {
        var w = Core.NewNote(null);
        var n = w.Note;
        var p = w.Pictures;
        w.Left = 300; w.Top = 60;
        w.TitleBox.Text = "이미지 배치";
        w.Editor.AppendText("본문은 이미지에 가려지지 않습니다.");
        NoteImage Add(Color c, int width, int height)
        {
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen()) dc.DrawRectangle(new SolidColorBrush(c), null, new Rect(0, 0, width, height));
            var b = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); b.Render(v);
            w.AddImage(Core.ImportImage(b)); Pump();
            return n.Images[^1];
        }
        bool Overlap(NoteImage x, NoteImage y) { var r = Rect.Intersect(p.Shown(x), p.Shown(y)); return !r.IsEmpty && r.Width > 1 && r.Height > 1; }
        double TextTop() => w.Editor.TranslatePoint(new Point(), w.Root).Y;
        double TextBottom() => w.Editor.TranslatePoint(new Point(0, w.Editor.ActualHeight), w.Root).Y;
        double Mid(NoteImage i) => (i.Zone switch { 0 => w.Board0, 1 => w.Board1, 2 => w.Board2, 4 => w.Board4, 5 => w.Board5, _ => w.FreeBoard }).TranslatePoint(new Point(0, p.Shown(i).Y + p.Shown(i).Height / 2), w.Root).Y;

        var a = Add(Colors.SteelBlue, 200, 100);
        Check("이미지 처음 크기", p.Shown(a).Width == 200 && p.Shown(a).Height == 100, p.Shown(a).ToString());
        p.Resize(a, p.Shown(a), 1, 1, new Vector(-80, -10));
        Check("오른쪽 아래 모서리로 줄이기", p.Shown(a) == new Rect(0, 0, 120, 60), p.Shown(a).ToString());
        p.Resize(a, p.Shown(a), 1, 1, new Vector(5000, 0));
        Check("메모보다 커지지 않음", p.Shown(a).Right <= w.Root.ActualWidth - 23, p.Shown(a).ToString());
        p.Resize(a, p.Shown(a), 1, 1, new Vector(-5000, 0));
        Check("너무 작아지지 않음", p.Shown(a).Width == 40);
        p.Resize(a, p.Shown(a), 1, 1, new Vector(80, 0));
        var top = w.Board0.TranslatePoint(new Point(), w.Root).Y;
        p.Drop(a, new Point(12 + 100, top), top + 30); Pump();
        Check("좌우 이동", a.X == 100 && a.Zone == 0, $"{a.X} {a.Zone}");
        var before = p.Shown(a);
        p.Resize(a, before, -1, 1, new Vector(-40, 0));
        Check("왼쪽 모서리는 오른쪽 끝을 고정", p.Shown(a).Right == before.Right && p.Shown(a).Width == 160, p.Shown(a).ToString());

        // 상하좌우: 한 방향으로만 바뀌고 반대쪽 변은 그대로다.
        before = p.Shown(a);
        p.Resize(a, before, 1, 0, new Vector(-30, 50));
        Check("오른쪽 변", p.Shown(a) == new Rect(before.X, before.Y, before.Width - 30, before.Height), p.Shown(a).ToString());
        p.Resize(a, before, -1, 0, new Vector(30, 50));
        Check("왼쪽 변", p.Shown(a) == new Rect(before.X + 30, before.Y, before.Width - 30, before.Height), p.Shown(a).ToString());
        p.Resize(a, before, 0, 1, new Vector(50, 25));
        Check("아래쪽 변", p.Shown(a) == new Rect(before.X, before.Y, before.Width, before.Height + 25), p.Shown(a).ToString());
        p.Resize(a, before, 0, -1, new Vector(50, 25));
        Check("위쪽 변", p.Shown(a).Size == new Size(before.Width, before.Height - 25), p.Shown(a).ToString());
        p.Resize(a, before, 0, 1, new Vector(0, 40));
        var wide = p.Shown(a);
        p.Resize(a, wide, 1, 1, new Vector(-32, 0));
        Check("꼭짓점은 바뀐 비율을 유지", Math.Abs(p.Shown(a).Height / p.Shown(a).Width - wide.Height / wide.Width) < 0.001);
        p.SetWidth(a, 160, 0.5);
        Check("원본 비율로 되돌리기", p.Shown(a).Size == new Size(160, 80), p.Shown(a).ToString());
        p.Resize(a, p.Shown(a), 0, 1, new Vector(0, 20));

        // 손잡이 중심과 테두리 선이 이미지 가장자리에 있는지 실제 좌표로 확인한다.
        Pump();
        var holder = (Grid)w.Board0.Children[0];
        var knobs = holder.Children.OfType<Border>().Where(k => k.Tag is ValueTuple<int, int>).ToList();
        bool centered = knobs.Count == 8 && knobs.All(k =>
        {
            var (kh, kv) = ((int, int))k.Tag;
            var at = k.TranslatePoint(new Point(k.ActualWidth / 2, k.ActualHeight / 2), holder);
            return Math.Abs(at.X - holder.ActualWidth * (kh + 1) / 2) <= 0.5 && Math.Abs(at.Y - holder.ActualHeight * (kv + 1) / 2) <= 0.5;
        });
        Check("손잡이 8개가 가장자리 위에 있음", centered);
        var corner = holder.TranslatePoint(new Point(-4, -4), w.Root);
        holder.Focus(); Pump();
        Check("이미지 바깥쪽 절반도 잡힘", w.Root.InputHitTest(corner) is Border { Tag: ValueTuple<int, int> }, $"{w.Root.InputHitTest(corner)}");

        var b2 = Add(Colors.Coral, 180, 90);
        Check("새 이미지는 겹치지 않음", !Overlap(a, b2));
        p.Drop(b2, new Point(12 + 60, top), top + 20); Pump();
        Check("겹치게 놓으면 밀어냄", !Overlap(a, b2) && b2.Y == 0, $"{p.Shown(a)} {p.Shown(b2)}");
        p.Drop(b2, new Point(12, TextBottom() - 30), TextBottom() - 5); Pump();
        Check("글 아래로 이동", b2.Zone == 1 && Mid(b2) > TextBottom() && Mid(a) < TextTop(), $"{b2.Zone}");
        Shot(w, Path.Combine(output, "images.png"));

        Click(w, "업무표 넣기"); Pump();
        double sections = w.TaskScroll.TranslatePoint(new Point(0, w.TaskScroll.ActualHeight - 3), w.Root).Y;
        p.Drop(b2, new Point(12, sections), sections); Pump();
        Check("업무표 아래로 이동", Mid(b2) > w.TaskScroll.TranslatePoint(new Point(0, w.TaskScroll.ActualHeight), w.Root).Y);

        p.MoveToZone(a, ImageLayer.Free); Pump();
        p.Drop(a, new Point(12 + 120, TextTop() + 10), TextTop() + 40); Pump();
        Check("자유 배치", a.Zone == 3 && Math.Abs(p.Shown(a).X - 120) < 1 && Mid(a) > TextTop() && Mid(a) < TextBottom() + 80);
        Shot(w, Path.Combine(output, "images-free.png"));

        var big = Add(Colors.SeaGreen, 280, 200);
        double h = w.ActualHeight;
        p.Resize(big, p.Shown(big), 1, 1, new Vector(200, 0));
        p.Drop(big, new Point(12, top), top); Pump(200);
        Check("이미지가 잘리지 않게 메모가 길어짐", w.Zone0.ScrollableHeight < 1 && w.Zone4.ScrollableHeight < 1 && w.Zone2.ScrollableHeight < 1 && w.ActualHeight >= h, $"{w.Zone0.ScrollableHeight} {w.Zone2.ScrollableHeight}");
        w.Height = 330; Pump(100);
        Check("메모를 줄여도 도구 막대가 보임", w.Toolbar.TranslatePoint(new Point(0, w.Toolbar.ActualHeight), w).Y <= w.ActualHeight + 1 && w.Zone0.ScrollableHeight > 0);
        double saved = big.Width;
        w.Width = 280; Pump(100);
        Check("좁혀도 저장된 크기는 유지", p.Shown(big).Right <= w.Root.ActualWidth - 23 && big.Width == saved);

        Core.Flush();
        var s = new Store(dir); s.Load();
        var c = s.Data.Notes.First(x => x.Id == n.Id).Images;
        Check("이미지 위치와 크기 저장", c.Count == 3 && c.Zip(n.Images).All(x => (x.First.Zone, x.First.X, x.First.Y, x.First.Width, x.First.Height) == (x.Second.Zone, x.Second.X, x.Second.Y, x.Second.Width, x.Second.Height)));
        w.Close(); w = Core.OpenNote(n); p = w.Pictures; Pump(100);
        Check("다시 열어도 같은 자리", a.Zone == 3 && w.FreeBoard.Children.Count == 1 && w.Board0.Children.Count == 1 && w.Board2.Children.Count + w.Board4.Children.Count == 1);
        Core.Settings.ConfirmDelete = false;
        Core.DeleteNote(n, w);
        Core.Settings.ConfirmDelete = true;
    }

    [STAThread]
    static int Main(string[] args)
    {
        var output = Directory.CreateDirectory(args[0]).FullName;
        var dir = Path.Combine(output, "data");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        App.AutoStart = false;
        var app = new App();
        app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext()); // 앱에서처럼 await 뒤에도 화면 스레드로 돌아온다.
        app.DispatcherUnhandledException += (_, e) => { Check("처리되지 않은 예외", false, e.Exception.ToString()); e.Handled = true; };

        Core.Alert = t => Check("예상하지 못한 알림", false, t);
        // 창이 멈춰도 테스트가 끝나도록 한다.
        new Thread(() => { Thread.Sleep(args.Length > 1 ? 60000 : 120000); Console.WriteLine("FAIL  시간 초과"); Environment.Exit(99); }) { IsBackground = true }.Start();
        Core.Init(dir);
        Core.Settings.Theme = "Light";
        Core.ApplyTheme();
        Core.ShowList();

        // 두 번째 인수로 고친 기능만 골라 테스트한다. 없으면 전체를 돌린다.
        bool basic = args.Length == 2 && args[1] == "basic"; // 작성, 목록, 검색, 캡처, 저장 같은 기본 기능만
        if (args.Length > 1 && !basic)
        {
            foreach (var group in args[1..])
                switch (group)
                {
                    case "sections": TestSections(output, dir); break; // 업무표, 일정표, 글 서식
                    case "images": TestImages(output, dir); break;     // 이미지 이동, 크기
                    case "drawing": TestDrawing(output); break;        // 그리기
                    case "blocks": TestBlocks(output, dir); TestTextArea(output); break;     // 업무표, 일정표 통째로 이동
                    case "toolbar": TestToolbar(output); break;        // 하단 기능바
                    case "range": TestRange(output, dir); break;       // 연속 일정
                    case "hint": TestHint(); break;                    // 빈 메모의 안내 문구
                    case "startup": TestStartup(dir); break;           // Windows 시작 시 자동 실행
                    case "guide-export": GuideExport(output); break;   // 사용 가이드에 넣을 내보내기 예시 만들기(테스트 아님)
                    case "guide": GuideShots(output); break;           // 사용 가이드에 넣을 화면 만들기(테스트 아님)
                    case "rename": TestRename(output); break;          // 예전 이름에서 메모와 자동 실행 이어받기
                    case "done": TestDone(output, dir); break;         // 업무 완료와 완료 목록
                    case "trash": TestTrash(output); break;            // 휴지통
                    case "backup": TestBackup(output, dir); break;     // JSON 백업과 가져오기
                    case "tray": TestTray(output); break;              // 트레이 아이콘
                    case "scale": TestScale(output); break;            // 글자 크기
                    case "export": TestExport(output, dir); break;     // 내보내기와 복사
                    case "secure": TestSecure(output, dir); break;     // 보안 상자
                    case "lines": TestLines(output, dir); break;       // Alt+Enter 줄바꿈
                    case "anniversary": TestAnniversary(output, dir); break;
                    case "fold": TestFold(output, dir); break;         // 기능바에 맞춰 접고 펼치기
                    default: Check("테스트 이름: " + group, false, "basic, sections, images, drawing, blocks, toolbar, fold, range, hint, startup, rename, done, lines, anniversary, secure, export, trash, backup, tray, scale 중 하나"); break;
                }
            Console.WriteLine(_failed == 0 ? "모두 통과" : $"{_failed}개 실패");
            return _failed;
        }

        // 작성과 서식
        var w = Core.NewNote(null);
        var note = w.Note;
        w.Editor.AppendText("장보기 목록\r\n굵게 기울임 밑줄 취소선\r\n우유\r\n계란\r\n자세히: https://example.com/a?b=1. 메일 a@b.co.kr");
        Select(w, "굵게"); w.HandleKey(Key.B, ModifierKeys.Control);
        Select(w, "기울임"); w.HandleKey(Key.I, ModifierKeys.Control);
        Select(w, "밑줄"); w.HandleKey(Key.U, ModifierKeys.Control);
        Select(w, "취소선"); w.HandleKey(Key.T, ModifierKeys.Control);
        var a = Find(w, "우유"); var b = Find(w, "계란");
        w.Editor.Selection.Select(a.Start, b.End); w.HandleKey(Key.L, ModifierKeys.Control | ModifierKeys.Shift);
        Core.Flush();
        Check("굵게", SpanOf(note, "굵게") is { Bold: true, Italic: false });
        Check("기울임", SpanOf(note, "기울임") is { Italic: true, Bold: false });
        Check("밑줄", SpanOf(note, "밑줄") is { Underline: true, Strike: false });
        Check("취소선", SpanOf(note, "취소선") is { Strike: true, Underline: false });
        Check("글머리 기호", note.Body.Count(p => p.Level == 1) == 2 && note.Body.Count == 5, note.PlainText);
        Select(w, "밑줄"); w.HandleKey(Key.T, ModifierKeys.Control); w.CommitText();
        Check("밑줄+취소선 함께", SpanOf(note, "밑줄") is { Strike: true, Underline: true });
        Select(w, "밑줄"); w.HandleKey(Key.T, ModifierKeys.Control); w.CommitText();
        Check("취소선만 해제", SpanOf(note, "밑줄") is { Strike: false, Underline: true });
        w.Editor.Undo(); w.CommitText();
        Check("실행 취소", SpanOf(note, "밑줄") is { Strike: true });
        w.Editor.Redo(); w.CommitText();
        w.Editor.CaretPosition = w.Editor.Document.ContentEnd;
        w.HandleKey(Key.T, ModifierKeys.Control);
        Check("선택 없이 서식 켜기", w.StrikeButton.IsChecked == true);
        w.HandleKey(Key.T, ModifierKeys.Control);
        Check("선택 없이 서식 끄기", w.StrikeButton.IsChecked == false);

        // 링크
        Pump();
        Check("링크 인식", w.Links.Links.Select(l => l.Target).SequenceEqual(new[] { "https://example.com/a?b=1", "mailto:a@b.co.kr" }), string.Join(" ", w.Links.Links.Select(l => l.Target)));
        Check("전화번호 인식", LinkAdorner.FindLinks("전화 010-1234-5678").Single().Target == "tel:010-1234-5678");
        var linkRect = w.Links.Links[0].Chars[3].GetCharacterRect(LogicalDirection.Forward);
        Check("링크 위치 판정", w.Links.HitTest(new Point(linkRect.X + 1, linkRect.Y + 4)) != null);

        // 이미지와 그리기
        var stroke = new Stroke(new StylusPointCollection(new[] { new Point(0, 0), new Point(120, 60), new Point(240, 10) })) { DrawingAttributes = { Color = Colors.Crimson, Width = 4, Height = 4 } };
        var drawing = DrawWindow.Render(new StrokeCollection { stroke }, Colors.White)!;
        w.AddImage(Core.ImportImage(drawing));
        var file = Core.Store.ImagePath(note.Images[0]);
        w.AddImageFiles(new[] { file });
        note.Images[0].Description = "빨간 그림";
        Check("이미지 추가", note.Images.Count == 2 && note.Images.All(i => File.Exists(Core.Store.ImagePath(i))));
        var second = Core.Store.ImagePath(note.Images[1]);
        Shot(w, Path.Combine(output, "note.png"));
        w.RemoveImage(note.Images[1]);
        Check("이미지 삭제", note.Images.Count == 1 && !File.Exists(second));

        // 색상
        foreach (var c in StickyMemo.Theme.Colors) w.SetColor(c.Key);
        Check("색상 변경", note.Color == "Mono");
        Shot(w, Path.Combine(output, "note-mono.png"));
        w.SetColor("Mint");

        // 두 번째 메모, 검색
        var w2 = Core.NewNote(w);
        w2.Editor.AppendText("회의 준비 자료");
        w2.SetColor("Ocean");
        Core.Flush(); Pump();
        Check("목록 표시", Core.List!.Items.Items.Count == 2);
        Core.List.Search.Text = "우유";
        Check("본문 검색", Core.List.Items.Items.Count == 1, $"{Core.List.Items.Items.Count} / " + string.Join(" | ", Core.Notes.Select(x => x.PlainText.Length + ":" + x.Matches("우유"))));
        Shot(Core.List, Path.Combine(output, "list-search.png"));
        Core.List.Search.Text = "빨간";
        Check("이미지 설명 검색", Core.List.Items.Items.Count == 1);
        Core.List.Search.Text = "없는말";
        Check("검색 결과 없음", Core.List.Items.Items.Count == 0 && Core.List.EmptyText.Text != "");
        Core.List.Search.Text = "";
        Shot(Core.List, Path.Combine(output, "list.png"));

        // 저장과 불러오기
        w.Left = 200; w.Top = 150; w.Width = 400;
        Pump(700);
        var loaded = new Store(dir);
        Check("자동 저장", loaded.Load() == null && loaded.Data.Notes.Count == 2);
        var copy = loaded.Data.Notes.First(n => n.Id == note.Id);
        Check("위치와 크기 저장", copy.Left == 200 && copy.Top == 150 && copy.Width == 400, $"{copy.Left},{copy.Top},{copy.Width}");
        var doc = new FlowDocument();
        RichText.Write(doc, copy.Body);
        static string Json(object o) => System.Text.Json.JsonSerializer.Serialize(o);
        Check("서식 왕복", Json(RichText.Read(doc)) == Json(note.Body));
        var nested = new List<Para> { new() { Level = 1, Spans = { new Span { Text = "가" } } }, new() { Level = 2, Spans = { new Span { Text = "나" } } }, new() { Level = 1, Spans = { new Span { Text = "다" } } }, new() };
        RichText.Write(doc, nested);
        Check("중첩 목록 왕복", Json(RichText.Read(doc)) == Json(nested));

        // 닫기, 다시 열기
        w2.HandleKey(Key.W, ModifierKeys.Control);
        Check("닫아도 메모 유지", Core.Notes.Count == 2 && !w2.Note.IsOpen);
        w2 = Core.OpenNote(w2.Note);
        w2.CommitText();
        Check("다시 열기", w2.Note.PlainText == "회의 준비 자료");
        var blank = Core.NewNote(w);
        blank.Close();
        Check("빈 메모는 남지 않음", Core.Notes.Count == 2);

        // 붙여넣기 정리: 실제 클립보드는 건드리지 않고 이벤트만 확인한다.
        var rich = new DataObject();
        rich.SetData(DataFormats.UnicodeText, "평문");
        rich.SetData(DataFormats.Rtf, @"{\rtf1 rich}");
        var paste = new DataObjectPastingEventArgs(rich, false, DataFormats.Rtf);
        w.Editor.RaiseEvent(paste);
        Check("붙여넣기는 텍스트만", paste.FormatToApply == DataFormats.UnicodeText && !paste.DataObject.GetDataPresent(DataFormats.Rtf));

        if (!basic)
        {
            TestSections(output, dir);
            TestImages(output, dir);
            TestDrawing(output);
            TestBlocks(output, dir);
            TestBlocks(output, dir);
            TestTextArea(output);
            TestToolbar(output);
            TestFold(output, dir);
            TestRange(output, dir);
            TestHint();
            TestStartup(dir);
            TestRename(output);
            TestDone(output, dir);
            TestLines(output, dir);
            TestAnniversary(output, dir);
            TestSecure(output, dir);
            TestExport(output, dir);
            TestTrash(output);
            TestBackup(output, dir);
            TestTray(output);
            TestScale(output);
        }
        // 목록에서 클릭하면 맨 앞으로
        Core.RefreshLists(); Pump();
        int Depth(Window x)
        {
            int depth = 0, found = -1; var target = new System.Windows.Interop.WindowInteropHelper(x).Handle;
            Native.EnumWindows((hwnd, _) => { if (hwnd == target) found = depth; depth++; return true; }, IntPtr.Zero);
            return found;
        }
        void ClickCard(Note target) =>
            ((UIElement)Core.List!.Items.Items.Cast<ListBoxItem>().First(i => i.Tag == target).Content).RaiseEvent(
                new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
        ClickCard(note); Pump(); bool one = Depth(w) < Depth(w2) && Depth(w) < Depth(Core.List!);
        ClickCard(w2.Note); Pump(); bool two = Depth(w2) < Depth(w) && Depth(w2) < Depth(Core.List!);
        Check("목록에서 클릭하면 맨 앞으로", one && two && !w.Topmost && !w2.Topmost);
        w.WindowState = WindowState.Minimized; Pump();
        ClickCard(note); Pump();
        Check("최소화한 메모도 복원", w.WindowState == WindowState.Normal && Depth(w) < Depth(w2));
        w2.Close(); Pump();
        ClickCard(w2.Note); Pump();
        Check("닫힌 메모도 열림", Core.Windows.TryGetValue(w2.Note.Id, out var reopened) && Depth(reopened) < Depth(w));
        w2 = Core.Windows[w2.Note.Id];

        // 제목, 기본 색, 전체 적용
        w.TitleBox.Text = "주말 할 일";
        Check("제목 저장과 검색", note.Title == "주말 할 일" && note.Matches("주말") && w.Title == "주말 할 일");
        Check("처음 기본 색은 오션", new Settings().DefaultColor == "Ocean" && new Note().Color == "Ocean");
        Core.SetDefaultColor("Lavender");
        var colored = Core.NewNote(w);
        Check("새 메모는 기본 색을 따름", colored.Note.Color == "Lavender" && note.Color == "Mint");
        colored.Close();
        Shot(Core.List, Path.Combine(output, "list-light.png"));
        Core.List.ShowSettings(true);
        Shot(Core.List, Path.Combine(output, "settings-light.png"));
        Core.List.ShowSettings(false);
        Core.ApplyColorToAll("Rose");
        Check("모든 메모에 색 적용", Core.Notes.All(x => x.Color == "Rose"));
        Core.SetDefaultColor("Ocean");
        Core.ApplyColorToAll("Ocean");

        // 이전 앱의 메모 가져오기
        var old = Path.Combine(output, "old"); var fresh = Path.Combine(output, "fresh");
        foreach (var d in new[] { old, fresh }) if (Directory.Exists(d)) Directory.Delete(d, true);
        Directory.CreateDirectory(Path.Combine(old, "images"));
        File.Copy(file, Path.Combine(old, "images", "p.png"));
        var oldJson = "{\"Settings\":{\"LastColor\":\"Pink\"},\"Notes\":[{\"Id\":\"x\",\"Color\":\"Green\",\"Left\":\"NaN\",\"Top\":50,\"Width\":320,\"Body\":[{\"Spans\":[{\"Text\":\"옛 메모\",\"Bold\":true}]}],\"Images\":[{\"File\":\"p.png\"}],\"Tasks\":[{\"Text\":\"할 일\"}]}]}";
        File.WriteAllText(Path.Combine(old, "notes.json"), oldJson);
        var import = new Store(fresh);
        bool did = import.ImportFrom(old);
        var again = new Store(fresh); again.Load();
        var moved = again.Data.Notes.Single();
        Check("이전 메모 가져오기", did && moved is { Color: "Mint", Width: 344 } && moved.PlainText.StartsWith("옛 메모") && moved.Tasks!.Count == 1 && File.Exists(again.ImagePath(moved.Images[0])));
        Check("원본은 그대로", File.ReadAllText(Path.Combine(old, "notes.json")) == oldJson && Directory.GetFiles(old).Length == 1);
        Check("두 번 가져오지 않음", !again.ImportFrom(old));

        // 어두운 테마, 설정
        Core.Settings.Theme = "Dark"; Core.ApplyTheme();
        Shot(w, Path.Combine(output, "note-dark.png"));
        Core.List.ShowSettings(true);
        Shot(Core.List, Path.Combine(output, "settings-dark.png"));
        Core.List.ShowSettings(false);

        // 화면 고정: 업무 영역이 줄었다가 원래대로 돌아와야 한다.
        double before = Native.WorkArea(Core.List).Width;
        Core.List.SetDocked(true); Pump(500);
        double during = Native.WorkArea(Core.List).Width;
        Core.List.SetDocked(false); Pump(500);
        Check("화면 고정/해제", during < before && Native.WorkArea(Core.List).Width == before, $"{before} {during} {Native.WorkArea(Core.List).Width}");

        // 1.3까지의 메모에 남은 출처 기록은 무시한다
        var legacy = System.Text.Json.JsonSerializer.Deserialize<Note>("{\"Left\":1,\"Top\":1,\"Title\":\"옛 메모\",\"Source\":{\"Title\":\"페이지\",\"App\":\"chrome\",\"Url\":\"https://example.com/\"}}")!;
        Check("출처가 붙은 예전 메모도 열림", legacy.Title == "옛 메모" && !legacy.Matches("페이지") && !System.Text.Json.JsonSerializer.Serialize(legacy).Contains("example.com"));

        // 화면 캡처 함수
        var shot = Native.CaptureScreen(new Native.RECT { Left = 0, Top = 0, Right = 50, Bottom = 40 });
        Check("화면 캡처", shot.PixelWidth == 50 && shot.PixelHeight == 40);
        var capture = new CaptureWindow();
        capture.Show(); Pump(200);
        Native.GetWindowRect(new System.Windows.Interop.WindowInteropHelper(capture).Handle, out var covered);
        var virt = Native.VirtualScreen();
        capture.Close();
        Check("캡처 창이 전체 화면을 덮음", covered.Width == virt.Width && covered.Height == virt.Height, $"{covered.Width}x{covered.Height} / {virt.Width}x{virt.Height}");

        // 삭제
        Core.Settings.ConfirmDelete = false;
        w.HandleKey(Key.D, ModifierKeys.Control);
        Check("삭제하면 휴지통으로", Core.Notes.Count == 1 && File.Exists(file));
        Core.Purge(Core.Trash);
        Check("휴지통을 비우면 이미지도 삭제", Core.Trash.Count == 0 && !File.Exists(file));

        // 손상된 파일 복구
        Core.Flush();
        var json = Path.Combine(dir, "notes.json");
        File.WriteAllText(json, "{ 손상");
        var recovered = new Store(dir);
        Check("손상 시 백업 복구", recovered.Load() != null && recovered.Data.Notes.Count >= 1 && Directory.GetFiles(dir, "notes.damaged-*").Length == 1);

        Console.WriteLine(_failed == 0 ? "모두 통과" : $"{_failed}개 실패");
        return _failed;
    }
}
