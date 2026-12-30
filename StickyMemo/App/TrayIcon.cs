using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;

namespace StickyMemo;

/// <summary>작업 표시줄 시계 옆의 아이콘. 왼쪽 클릭은 메모 목록, 오른쪽 클릭은 메뉴를 연다.</summary>
sealed class TrayIcon : IDisposable
{
    const int Message = 0x8000 + 78, Select = 0x400, KeySelect = 0x401, RightClick = 0x7B;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NOTIFYICONDATA
    {
        public int Size; public IntPtr Hwnd; public int Id; public int Flags; public int Callback; public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public int State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public int Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public int InfoFlags; public Guid Guid; public IntPtr BalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIcon(int message, ref NOTIFYICONDATA data);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern uint ExtractIconEx(string file, int index, IntPtr large, out IntPtr small, uint count);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] static extern IntPtr LoadIcon(IntPtr instance, IntPtr name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string name);

    readonly HwndSource _window;
    readonly IntPtr _icon;
    readonly int _restarted = RegisterWindowMessage("TaskbarCreated");
    ContextMenu? _menu;

    public TrayIcon()
    {
        // 탐색기가 다시 시작했다는 알림은 최상위 창에만 오므로 보이지 않는 창을 하나 둔다.
        _window = new HwndSource(new HwndSourceParameters("StickyMemo.Tray") { Width = 0, Height = 0, WindowStyle = unchecked((int)0x80000000), ExtendedWindowStyle = 0x80 });
        _window.AddHook(Hook);
        ExtractIconEx(Environment.ProcessPath!, 0, IntPtr.Zero, out _icon, 1);
        Add();
    }

    NOTIFYICONDATA Data() => new()
    {
        Size = Marshal.SizeOf<NOTIFYICONDATA>(), Hwnd = _window.Handle, Id = 1, Flags = 1 | 2 | 4 | 0x80, Callback = Message,
        Icon = _icon != IntPtr.Zero ? _icon : LoadIcon(IntPtr.Zero, 32512), Tip = "StickyMemo", Info = "", InfoTitle = "", Version = 4,
    };

    /// <summary>아이콘이 시계 옆에 등록됐는지.</summary>
    internal bool Added { get; private set; }

    void Add()
    {
        var data = Data();
        Added = Shell_NotifyIcon(0, ref data);
        if (Added) Shell_NotifyIcon(4, ref data);
    }

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == _restarted) Add();
        else if (msg == Message)
        {
            handled = true;
            int what = (int)(l.ToInt64() & 0xFFFF);
            if (what is Select or KeySelect) Core.ShowList();
            else if (what == RightClick) OpenMenu();
        }
        return IntPtr.Zero;
    }

    internal static ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        void Add(string text, Action action) => menu.Items.Add(NoteWindow.MenuItem(text, action));
        void Line() => menu.Items.Add(new MenuItem { Template = LineTemplate(), IsEnabled = false, Focusable = false });
        Add("새 메모", () => Core.NewNote(null));
        Add("메모 목록", () => Core.ShowList());
        if (Core.Windows.Count > 0)
        {
            Line();
            Add("모든 메모 앞으로", Core.ShowAll);
            if (Core.Windows.Values.Any(w => w.IsVisible)) Add("모든 메모 숨기기", Core.HideAll);
        }
        Line();
        Add("설정", () => { Core.ShowList(); Core.List!.ShowSettings(true); });
        Add("종료", Core.ExitApp);
        return menu;
    }

    static ControlTemplate LineTemplate()
    {
        var line = new FrameworkElementFactory(typeof(Border));
        line.SetValue(FrameworkElement.HeightProperty, 1.0);
        line.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 4, 8, 4));
        line.SetResourceReference(Border.BackgroundProperty, "Line");
        return new ControlTemplate(typeof(MenuItem)) { VisualTree = line };
    }

    void OpenMenu()
    {
        if (_menu != null) _menu.IsOpen = false;
        _menu = BuildMenu();
        _menu.Placement = PlacementMode.MousePoint;
        _menu.IsOpen = true;
        // 메뉴가 앞에 있어야 다른 곳을 눌렀을 때 닫힌다.
        if (PresentationSource.FromVisual(_menu) is HwndSource source) Native.SetForegroundWindow(source.Handle);
    }

    public void Dispose()
    {
        var data = Data();
        Shell_NotifyIcon(2, ref data);
        _window.Dispose();
        if (_icon != IntPtr.Zero) DestroyIcon(_icon);
    }
}
