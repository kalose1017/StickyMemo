using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace StickyMemo;

/// <summary>메모를 복사하거나 파일로 저장하는 창.</summary>
public class ExportWindow : ToolWindow
{
    readonly NoteWindow _note;
    readonly CheckBox _images, _done, _secure;
    readonly Button _save;
    readonly List<RadioButton> _formats = new();
    static string _last = ".pdf"; // 앱을 켜 둔 동안은 마지막에 고른 형식을 기억한다.
    bool _busy;

    ExportFormat Format => Exporter.Formats[_formats.FindIndex(f => f.IsChecked == true)];
    ExportOptions Options => new(_images.IsChecked == true, _done.IsChecked == true, _secure.IsChecked == true);

    public ExportWindow(NoteWindow note)
    {
        _note = note;
        note.CommitText();
        var n = note.Note;
        Title = "내보내기";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = note.Topmost;
        Theme.ApplyNote(this, n.Color);

        var close = new Button { Style = (Style)FindResource("IconButton"), Content = "\uE711", FontSize = 11, ToolTip = "닫기 (Esc)" };
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Right);
        var bar = new DockPanel { Background = Brushes.Transparent, Children = { close, new TextBlock { Text = "내보내기", FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center } } };
        bar.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        var panel = new StackPanel { Margin = new Thickness(20, 14, 16, 18), Width = 316, Children = { bar } };

        TextBlock Head(string text)
        {
            var t = new TextBlock { Text = text, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 6) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "NoteAccent");
            return t;
        }
        bool tasks = Exporter.TaskLines(n) != "";
        var copies = new UniformGrid { Rows = 1, Margin = new Thickness(-3, 0, 1, 0) };
        copies.Children.Add(CopyButton("전체 복사", () => Exporter.PlainText(ExportDoc.From(n, Options)), true));
        if (tasks) copies.Children.Add(CopyButton("업무만 복사", () => Exporter.TaskLines(n), false));
        panel.Children.Add(Head("복사"));
        panel.Children.Add(copies);

        panel.Children.Add(Head("파일로 저장"));
        var grid = new UniformGrid { Columns = 4, Margin = new Thickness(-3, -3, 1, -3) };
        foreach (var f in Exporter.Formats)
        {
            var b = new RadioButton { Style = (Style)FindResource("BoxButton"), Content = f.Name, MinWidth = 0, Padding = new Thickness(0), Margin = new Thickness(3), GroupName = "Format", IsChecked = f.Ext == _last };
            b.Checked += (_, _) => Mark();
            _formats.Add(b);
            grid.Children.Add(b);
        }
        panel.Children.Add(grid);

        _images = Check("이미지와 그림", true, n.Images.Count > 0);
        _done = Check("완료한 업무", false, n.Tasks != null && n.Done.Count > 0);
        _secure = Check("보안 상자의 내용", false, HasSecure); // 창을 열 때마다 꺼진 상태로 시작한다.
        if (HasSecure || n.Images.Count > 0 || _done.Visibility == Visibility.Visible) panel.Children.Add(Head("넣을 내용"));
        panel.Children.Add(_images);
        panel.Children.Add(_done);
        panel.Children.Add(_secure);
        var warning = new TextBlock { Text = "암호화되지 않아 누구나 읽을 수 있습니다.", FontSize = 12, Margin = new Thickness(22, 1, 0, 0), Visibility = Visibility.Collapsed };
        warning.SetResourceReference(TextBlock.ForegroundProperty, "NoteAccent");
        _secure.Checked += (_, _) => warning.Visibility = Visibility.Visible;
        _secure.Unchecked += (_, _) => warning.Visibility = Visibility.Collapsed;
        panel.Children.Add(warning);

        _save = new Button { Style = (Style)FindResource("BoxButton"), Height = 36, Margin = new Thickness(0, 14, 4, 0), IsDefault = true };
        _save.SetResourceReference(BackgroundProperty, "NotePill");
        _save.SetResourceReference(ForegroundProperty, "NotePillFg");
        _save.Click += async (_, _) => await SaveAsync();
        panel.Children.Add(_save);

        var card = new Border
        {
            Margin = new Thickness(14), CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1), Child = panel,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Direction = 270, Opacity = 0.35 },
        };
        card.SetResourceReference(Border.BackgroundProperty, "WinBg");
        card.SetResourceReference(Border.BorderBrushProperty, "Line");
        Content = card;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && !_busy) Close(); };
        Closing += (_, e) => e.Cancel = _busy; // 저장하는 동안에는 닫지 않는다.
        Mark();
    }

    bool HasSecure => _note.Note.Body.Any(p => p.Spans.Any(s => s.Secure != null));

    CheckBox Check(string text, bool on, bool show)
    {
        var c = new CheckBox { Content = text, IsChecked = on, Margin = new Thickness(0, 3, 0, 3), Visibility = show ? Visibility.Visible : Visibility.Collapsed };
        c.SetResourceReference(ForegroundProperty, "Fg");
        return c;
    }

    Button CopyButton(string text, Func<string> make, bool whole)
    {
        var b = Box(text, () =>
        {
            bool secret = whole && HasSecure && Options.Secure;
            if (!Exporter.Copy(make(), secret)) return;
            Close();
            var left = whole ? new[] { HasSecure && !secret ? "보안 상자 내용" : "", _note.Note.Images.Count > 0 ? "이미지" : "" }.Where(t => t != "").ToList() : new();
            _note.ShowToast("복사했습니다." + (left.Count > 0 ? $"\n{string.Join("과 ", left)}{(left[^1] == "이미지" ? "는" : "은")} 뺐습니다." : ""));
        });
        b.Margin = new Thickness(3, 0, 3, 0);
        return b;
    }

    void Mark()
    {
        foreach (var b in _formats)
        {
            bool on = b.IsChecked == true;
            b.SetResourceReference(BackgroundProperty, on ? "NotePill" : "CardBg");
            b.SetResourceReference(ForegroundProperty, on ? "NotePillFg" : "Fg");
            // 고른 단추는 마우스를 올려도 진한 색을 그대로 둔다.
            foreach (var key in new[] { "Pressed", "Hover" })
                if (on) b.Resources[key] = FindResource("NotePill"); else b.Resources.Remove(key);
        }
        if (_formats.Any(f => f.IsChecked == true)) _save.Content = $"{Format.Name}로 저장".Replace("한글로", "한글(hwpx)로");
        _last = Format.Ext;
    }

    async Task SaveAsync()
    {
        if (_busy) return;
        var f = Format;
        var dialog = new SaveFileDialog { FileName = Exporter.FileName(_note.Note) + f.Ext, DefaultExt = f.Ext, AddExtension = true, Filter = $"{f.Filter} (*{f.Ext})|*{f.Ext}" };
        if (dialog.ShowDialog(this) != true) return;
        var path = Path.GetExtension(dialog.FileName).Equals(f.Ext, StringComparison.OrdinalIgnoreCase) ? dialog.FileName : dialog.FileName + f.Ext;
        await SaveToAsync(path);
    }

    internal async Task SaveToAsync(string path)
    {
        _busy = true;
        IsEnabled = false;
        _save.Content = "저장하는 중...";
        string? error = null;
        try { await Exporter.WriteAsync(ExportDoc.From(_note.Note, Options), path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.ComponentModel.Win32Exception) { error = ex.Message; }
        _busy = false;
        IsEnabled = true;
        Mark();
        if (error != null) { Core.Alert("저장하지 못했습니다. 같은 파일이 다른 프로그램에서 열려 있으면 닫고 다시 해 주세요.\n\n" + error); return; }
        Close();
        _note.ShowToast("저장했습니다. 누르면 열립니다.", path);
    }
}
