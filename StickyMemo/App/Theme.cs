using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace StickyMemo;

/// <summary>한 색 계열. Tint(가장 옅음)부터 Deep(가장 짙음)까지.</summary>
public record NoteColor(string Key, string Name, string Tint, string Line, string Dot, string Accent, string Deep);

static class Theme
{
    public const string Default = "Ocean";

    public static readonly NoteColor[] Colors =
    {
        new("Ocean", "오션", "#E6F1FB", "#B5D4F4", "#378ADD", "#185FA5", "#042C53"),
        new("Lavender", "라벤더", "#EEEDFE", "#CECBF6", "#7F77DD", "#534AB7", "#26215C"),
        new("Mint", "민트", "#E1F5EE", "#9FE1CB", "#1D9E75", "#0F6E56", "#04342C"),
        new("Coral", "코랄", "#FAECE7", "#F5C4B3", "#D85A30", "#993C1D", "#4A1B0C"),
        new("Rose", "로즈", "#FBEAF0", "#F4C0D1", "#D4537E", "#993556", "#4B1528"),
        new("Mono", "모노", "#EFEFEF", "#D1D1D1", "#5E5E5E", "#444444", "#2C2C2C"),
    };

    /// <summary>이전 스티커 메모 앱의 색을 가까운 새 색으로 바꾼다.</summary>
    public static string FromLegacy(string key) => key switch
    {
        "Yellow" => "Coral", "Green" => "Mint", "Pink" => "Rose", "Purple" => "Lavender",
        "Blue" => "Ocean", "Gray" or "Charcoal" => "Mono",
        _ => Find(key).Key,
    };

    public static bool IsDark { get; private set; }

    public static NoteColor Find(string key) => Colors.FirstOrDefault(c => c.Key == key) ?? Colors[0];

    public static Brush Brush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    public static void Apply(string setting)
    {
        IsDark = setting == "Dark" || (setting != "Light" && SystemIsDark());
        var r = Application.Current.Resources;
        r["WinBg"] = Brush(IsDark ? "#232326" : "#FFFFFF");
        r["CardBg"] = Brush(IsDark ? "#333338" : "#FFFFFF");
        r["Fg"] = Brush(IsDark ? "#F2F2F2" : "#1F1F24");
        r["SubFg"] = Brush(IsDark ? "#B8B8BE" : "#5F5F66");
        r["Line"] = Brush(IsDark ? "#4C4C53" : "#DCDCE2");
        r["Hover"] = Brush(IsDark ? "#24FFFFFF" : "#12000000");
        r["Pressed"] = Brush(IsDark ? "#3CFFFFFF" : "#24000000");
    }

    /// <summary>색 하나를 지정한 요소의 리소스로 넣는다. 안쪽 요소는 이 이름들만 참조한다.</summary>
    public static void ApplyNote(FrameworkElement element, string key)
    {
        var c = Find(key);
        var r = element.Resources;
        r["NoteBg"] = Brush(IsDark ? "#232326" : "#FFFFFF");
        r["NoteFg"] = Brush(IsDark ? "#F2F2F2" : c.Deep);
        r["NoteSub"] = Brush(IsDark ? "#B8B8BE" : "#5F5F66");
        r["NoteItem"] = Brush(IsDark ? "#333338" : c.Tint);
        r["NoteLine"] = Brush(IsDark ? "#4C4C53" : c.Line);
        r["NoteDot"] = Brush(c.Dot);
        r["NoteAccent"] = Brush(IsDark ? c.Line : c.Accent);
        r["NoteLink"] = r["NoteAccent"];
        r["NotePill"] = Brush(IsDark ? c.Line : c.Deep);
        r["NotePillFg"] = Brush(IsDark ? c.Deep : c.Tint);
    }

    /// <summary>떠 있는 도구 막대는 바탕과 명암이 반대라 강조색도 반대로 둔다.</summary>
    public static void ApplyPill(FrameworkElement pill)
    {
        pill.Resources["Hover"] = Brush(IsDark ? "#1E000000" : "#28FFFFFF");
        pill.Resources["Pressed"] = Brush(IsDark ? "#38000000" : "#48FFFFFF");
    }

    /// <summary>색 고르기 단추들을 만든다.</summary>
    public static void BuildPalette(Panel panel, Action<string> pick)
    {
        foreach (var c in Colors)
        {
            var b = new Button { Style = (Style)Application.Current.FindResource("Swatch"), Tag = c.Key, ToolTip = c.Name, Background = Brush(c.Dot) };
            b.Click += (_, _) => pick(c.Key);
            panel.Children.Add(b);
        }
    }

    public static void MarkPalette(Panel panel, string current)
    {
        foreach (Button b in panel.Children) b.Content = (string)b.Tag == current ? "\uE73E" : "";
    }

    static bool SystemIsDark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is 0;
    }
}
