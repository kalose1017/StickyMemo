using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace StickyMemo;

/// <summary>메모를 쓰기 직전에 보던 창을 기억해 출처로 기록한다. 정보는 로컬 파일에만 저장된다.</summary>
static partial class SourceTracker
{
    static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
        { "chrome", "msedge", "firefox", "whale", "brave", "opera", "vivaldi" };
    static readonly HashSet<string> ShellClasses = new()
        { "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW", "XamlExplorerHostIslandWindow", "Windows.UI.Core.CoreWindow" };

    static Native.WinEventProc? _proc; // GC가 콜백을 수거하지 않도록 잡아 둔다.
    static IntPtr _hook, _last;

    public static void Start()
    {
        _proc = (_, _, hwnd, _, _, _, _) => { if (IsCandidate(hwnd)) { _last = hwnd; Core.RefreshLists(); } };
        _hook = Native.SetWinEventHook(3, 3, IntPtr.Zero, _proc, 0, 0, 2); // 활성 창 변경, 자기 프로세스 제외
        var now = Native.GetForegroundWindow();
        if (IsCandidate(now)) _last = now;
    }

    public static void Stop() { if (_hook != IntPtr.Zero) Native.UnhookWinEvent(_hook); _hook = IntPtr.Zero; }

    static bool IsCandidate(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        Native.GetWindowThreadProcessId(hwnd, out uint pid);
        return pid != Environment.ProcessId && !ShellClasses.Contains(Native.ClassName(hwnd)) && Native.Title(hwnd) != "";
    }

    /// <summary>마지막으로 보던 창의 앱과 제목. URL은 포함하지 않는다.</summary>
    public static SourceInfo? Current() => _last == IntPtr.Zero ? null : Describe(_last);

    public static SourceInfo? Describe(IntPtr hwnd)
    {
        var title = Native.Title(hwnd);
        if (title == "") return null;
        Native.GetWindowThreadProcessId(hwnd, out uint pid);
        try
        {
            using var p = Process.GetProcessById((int)pid);
            return new SourceInfo { App = p.ProcessName, Title = CleanTitle(title) };
        }
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    public static async Task<SourceInfo?> CurrentBrowserAsync()
    {
        var info = Current();
        return info != null && Browsers.Contains(info.App) ? await AddUrlAsync(info, _last) : null;
    }

    public static async Task<SourceInfo> AddUrlAsync(SourceInfo info, IntPtr hwnd)
    {
        if (!Browsers.Contains(info.App)) return info;
        var read = Task.Run(() => ReadUrl(hwnd));
        if (await Task.WhenAny(read, Task.Delay(3000)) == read) info.Url = await read;
        return info;
    }

    public static bool IsSame(SourceInfo? a, SourceInfo? b) =>
        a != null && b != null && a.App == b.App && a.Title == b.Title;

    internal static string CleanTitle(string title)
    {
        title = EdgeSuffix().Replace(title.Replace("\u200b", ""), "");
        return BrowserSuffix().Replace(title, "").Trim();
    }

    /// <summary>브라우저 주소창의 값을 읽는다. 웹 페이지 본문(Document) 안쪽은 보지 않는다.</summary>
    static string? ReadUrl(IntPtr hwnd)
    {
        try
        {
            var walker = TreeWalker.ControlViewWalker;
            var stack = new Stack<AutomationElement>();
            stack.Push(AutomationElement.FromHandle(hwnd));
            for (int visited = 0; stack.Count > 0 && visited < 800; visited++)
            {
                var el = stack.Pop();
                var type = el.Current.ControlType;
                if (type == ControlType.Document) continue;
                if (type == ControlType.Edit && el.TryGetCurrentPattern(ValuePattern.Pattern, out var p) &&
                    NormalizeUrl(((ValuePattern)p).Current.Value) is { } url) return url;
                for (var c = walker.GetFirstChild(el); c != null; c = walker.GetNextSibling(c)) stack.Push(c);
            }
        }
        catch (Exception) { /* 창이 닫히거나 접근이 거부되면 URL 없이 제목만 남긴다. */ }
        return null;
    }

    internal static string? NormalizeUrl(string value)
    {
        value = value.Trim();
        if (!UrlLike().IsMatch(value)) return null;
        if (!value.Contains("://")) value = "https://" + value;
        return Uri.TryCreate(value, UriKind.Absolute, out var u) ? u.AbsoluteUri : null;
    }

    [GeneratedRegex(@"^(https?://\S+|(localhost|[\w-]+(\.[\w-]+)+)(:\d+)?([/?#]\S*)?)$", RegexOptions.IgnoreCase)]
    private static partial Regex UrlLike();
    [GeneratedRegex(@"( 외 페이지 \d+개| 및 추가 페이지 \d+개| 외 \d+개 페이지| and \d+ more pages?)?( - [^-]+)? - Microsoft Edge$")]
    private static partial Regex EdgeSuffix();
    [GeneratedRegex(@" [-—] (Google Chrome|Chrome|Mozilla Firefox|Whale|Brave|Opera|Vivaldi)$")]
    private static partial Regex BrowserSuffix();
}
