using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace StickyMemo;

/// <summary>메모와 창을 관리하는 중심부.</summary>
static class Core
{
    public static Store Store = null!;
    public static readonly Dictionary<string, NoteWindow> Windows = new();
    public static ListWindow? List;
    public static event Action? Changed;
    public static bool Exiting { get; private set; }

    /// <summary>사용자에게 알린다. 테스트에서는 창 대신 콘솔로 바꿔 쓴다.</summary>
    public static Action<string> Alert = text => MessageBox.Show(text, "StickyMemo");

    static DispatcherTimer _saveTimer = null!;
    internal static Func<DateTime> Today = () => DateTime.Today; // 테스트에서 날짜를 바꿔 본다.
    internal static void NewDay() { foreach (var w in Windows.Values) w.Sections.NewDay(); }
    static bool _dirty, _saveFailed;

    public static Settings Settings => Store.Data.Settings;
    public static List<Note> Notes => Store.Data.Notes;
    public static List<Note> Trash => Store.Data.Trash;

    public static void Init(string dir, string? importFrom = null, string? renamedFrom = null)
    {
        Store = new Store(dir);
        if (renamedFrom != null) Store.CopyFrom(renamedFrom);
        if (importFrom != null) Store.ImportFrom(importFrom);
        var warning = Store.Load();
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _saveTimer.Tick += (_, _) => Flush();
        // PC를 켜 둔 채 날짜가 바뀌면 남은 날을 다시 센다.
        var day = Today();
        var dayTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        dayTimer.Tick += (_, _) => { if (Today() != day) { day = Today(); NewDay(); PurgeTrash(); } };
        dayTimer.Start();
        PurgeTrash();
        Theme.Apply(Settings.Theme);
        SystemEvents.UserPreferenceChanged += (_, _) => Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (Settings.Theme == "System") ApplyTheme();
        });
        if (warning != null) Alert(warning);
    }

    public static void OpenInitial(bool startup)
    {
        foreach (var note in Notes.Where(n => n.IsOpen).ToList()) OpenNote(note, activate: !startup);
        if (Notes.Count == 0 && !startup) NewNote(null);
        else if (Settings.ListOpen || (Windows.Count == 0 && !startup)) ShowList();
    }

    // ---- 저장 ----

    public static void MarkDirty()
    {
        _dirty = true;
        // 계속 입력하는 동안에도 0.5초마다 저장되도록 타이머를 다시 시작하지 않는다.
        if (!_saveTimer.IsEnabled) _saveTimer.Start();
    }

    public static void NotifyChanged() { MarkDirty(); Changed?.Invoke(); }

    public static void RefreshLists() => Changed?.Invoke();

    public static void Flush()
    {
        _saveTimer.Stop();
        foreach (var w in Windows.Values) w.CommitText();
        if (!_dirty) return;
        try { Store.Save(); _dirty = false; _saveFailed = false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _saveTimer.Interval = TimeSpan.FromSeconds(3);
            _saveTimer.Start();
            if (_saveFailed) return;
            _saveFailed = true;
            Alert("메모를 저장하지 못했습니다. 계속 다시 시도합니다.\n\n" + ex.Message);
            return;
        }
        _saveTimer.Interval = TimeSpan.FromMilliseconds(500);
    }

    // ---- 메모 ----

    public static NoteWindow NewNote(Window? near)
    {
        var note = new Note { Color = Settings.DefaultColor, IsOpen = true };
        if (near != null)
        {
            // 새 메모는 현재 창 옆에, 자리가 없으면 조금 비껴서 놓는다.
            bool room = near.Left + near.ActualWidth + note.Width <= SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth;
            note.Left = room ? near.Left + near.ActualWidth : near.Left - 40;
            note.Top = room ? near.Top : near.Top + 40;
        }
        Notes.Add(note);
        var window = OpenNote(note);
        NotifyChanged();
        return window;
    }

    public static NoteWindow OpenNote(Note note, bool activate = true)
    {
        if (!Windows.TryGetValue(note.Id, out var window))
        {
            note.IsOpen = true;
            window = new NoteWindow(note) { ShowActivated = activate };
            Windows[note.Id] = window;
            window.Show();
            NotifyChanged();
        }
        if (activate) Bring(window);
        return window;
    }

    public static void NoteClosed(NoteWindow window)
    {
        Windows.Remove(window.Note.Id);
        if (Exiting) return;
        window.Note.IsOpen = false;
        if (window.Note.IsEmpty) Notes.Remove(window.Note); // 빈 메모는 남기지 않는다.
        NotifyChanged();
    }

    public static void DeleteNote(Note note, Window owner)
    {
        if (Settings.ConfirmDelete && !note.IsEmpty)
        {
            var dialog = new ConfirmWindow { Owner = owner };
            if (dialog.ShowDialog() != true) return;
            if (dialog.DontAskAgain) Settings.ConfirmDelete = false;
        }
        Rect near = new(owner.Left, owner.Top, owner.ActualWidth, owner.ActualHeight);
        bool wasOpen = Windows.TryGetValue(note.Id, out var w);
        w?.CommitText();
        bool empty = note.IsEmpty;
        Notes.Remove(note);
        w?.Close();
        if (empty) { NotifyChanged(); return; } // 빈 메모는 휴지통에 남기지 않는다.
        note.Deleted = DateTime.Now;
        Trash.Insert(0, note);
        NotifyChanged();
        ToastWindow.Show(near, "휴지통으로 옮겼습니다.", "되돌리기", () => RestoreNote(note, wasOpen));
    }

    // ---- 휴지통 ----

    internal const int TrashDays = 30;

    /// <summary>완전히 지워질 때까지 남은 날.</summary>
    internal static int DaysLeft(Note note) => Math.Max(0, TrashDays - (Today() - (note.Deleted ?? Today()).Date).Days);

    public static void RestoreNote(Note note, bool open)
    {
        if (!Trash.Remove(note)) return;
        note.Deleted = null;
        Notes.Add(note);
        NotifyChanged();
        if (open) OpenNote(note);
    }

    /// <summary>휴지통의 메모를 이미지까지 완전히 지운다.</summary>
    public static void Purge(IEnumerable<Note> notes)
    {
        foreach (var note in notes.ToList())
        {
            if (!Trash.Remove(note)) continue;
            foreach (var image in note.Images) Store.DeleteImageFile(image);
        }
        NotifyChanged();
    }

    static void PurgeTrash()
    {
        var old = Trash.Where(n => DaysLeft(n) == 0).ToList();
        if (old.Count > 0) Purge(old);
    }

    // ---- 백업에서 가져오기 ----

    /// <summary>가져온 메모로 전부 바꾸거나 지금 메모에 더한다. 저장하지 못하면 원래대로 두고 예외를 던진다.</summary>
    internal static void TakeIn(StoreData data, bool replace)
    {
        var old = Store.Data;
        if (!replace)
        {
            var ids = data.Notes.Select(n => n.Id).ToHashSet();
            var restored = Trash.Where(n => ids.Contains(n.Id)).ToList(); // 지금 휴지통에 있는 메모를 백업에서 다시 가져왔다.
            foreach (var n in data.Notes) n.IsOpen = false; // 창이 한꺼번에 쏟아지지 않게 목록에만 더한다.
            var merged = new StoreData { Settings = Settings, Notes = Notes.Concat(data.Notes).ToList(), Trash = Trash.Except(restored).Concat(data.Trash).OrderByDescending(n => n.Deleted).ToList() };
            Store.Replace(merged);
            foreach (var image in restored.SelectMany(n => n.Images)) Store.DeleteImageFile(image);
            NotifyChanged();
            return;
        }
        // 이 PC에만 맞는 값은 그대로 둔다.
        (data.Settings.StartupApplied, data.Settings.ListOpen, data.Settings.ListDocked) = (Settings.StartupApplied, Settings.ListOpen, Settings.ListDocked);
        (data.Settings.ListLeft, data.Settings.ListTop, data.Settings.ListWidth, data.Settings.ListHeight) = (Settings.ListLeft, Settings.ListTop, Settings.ListWidth, Settings.ListHeight);
        Store.Replace(data);
        foreach (var w in Windows.Values.ToList()) w.Close();
        foreach (var image in old.Notes.Concat(old.Trash).SelectMany(n => n.Images)) Store.DeleteImageFile(image);
        PurgeTrash();
        ApplyTheme();
        foreach (var note in Notes.Where(n => n.IsOpen).ToList()) OpenNote(note, activate: false);
        NotifyChanged();
    }

    public static void CycleNote(NoteWindow current, int step)
    {
        var open = Windows.Values.ToList();
        Bring(open[(open.IndexOf(current) + step + open.Count) % open.Count]);
    }

    // ---- 목록 / 종료 ----

    public static void ShowList(bool search = false)
    {
        if (List == null)
        {
            List = new ListWindow();
            Settings.ListOpen = true;
            List.Show();
            MarkDirty();
        }
        Bring(List);
        if (search) List.FocusSearch();
    }

    public static void ListClosed()
    {
        List = null;
        if (Exiting) return;
        Settings.ListOpen = false;
        MarkDirty();
    }

    // 창을 모두 닫아도 시계 옆 아이콘으로 다시 열 수 있도록 끝내지 않는다. 끝낼 때는 ExitApp을 쓴다.

    public static void HideAll() { foreach (var w in Windows.Values.ToList()) w.Hide(); }

    public static void ShowAll()
    {
        foreach (var w in Windows.Values.ToList()) Bring(w);
    }

    /// <summary>열린 메모 상태를 유지한 채 저장한다. 다음 실행 때 같은 메모가 다시 열린다.</summary>
    public static void PrepareExit()
    {
        Flush();
        Exiting = true;
    }

    public static void ExitApp()
    {
        PrepareExit();
        foreach (var w in Windows.Values.ToList()) w.Close();
        List?.Close();
        Application.Current.Shutdown();
    }

    static void Bring(Window window)
    {
        if (!window.IsVisible) window.Show(); // 트레이 메뉴에서 숨긴 메모
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        Native.EnsureOnScreen(window);
        // Activate만으로는 다른 앱 창 뒤에 남을 수 있어, 잠깐 항상 위로 올렸다가 원래 상태로 돌린다.
        bool topmost = window.Topmost;
        window.Topmost = false;
        window.Topmost = true;
        window.Topmost = topmost;
        window.Activate();
    }

    public static void ApplyTheme()
    {
        Theme.Apply(Settings.Theme);
        foreach (var w in Windows.Values) w.ApplyColor();
        List?.ApplyColor();
        Changed?.Invoke();
    }

    /// <summary>새 메모에 쓸 색을 정한다. 목록 창도 이 색을 따른다.</summary>
    public static void SetDefaultColor(string key)
    {
        Settings.DefaultColor = key;
        List?.ApplyColor();
        MarkDirty();
    }

    public static void ApplyColorToAll(string key)
    {
        foreach (var n in Notes) n.Color = key;
        foreach (var w in Windows.Values) w.ApplyColor();
        NotifyChanged();
    }

    // ---- 이미지 ----

    public static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp" };

    public static bool IsImageFile(string path) => ImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    public static NoteImage ImportImage(string path)
    {
        LoadBitmap(path, 64); // 열 수 없는 파일이면 여기서 예외가 난다.
        var image = new NoteImage { File = Guid.NewGuid().ToString("N") + Path.GetExtension(path).ToLowerInvariant() };
        File.Copy(path, Store.ImagePath(image));
        return image;
    }

    public static NoteImage ImportImage(BitmapSource bitmap)
    {
        var image = new NoteImage { File = Guid.NewGuid().ToString("N") + ".png" };
        var encoder = new PngBitmapEncoder();
        // 클립보드와 화면 캡처 비트맵은 알파 값이 0인 경우가 있어 알파를 버린다.
        encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(bitmap, PixelFormats.Bgr24, null, 0)));
        using var stream = File.Create(Store.ImagePath(image));
        encoder.Save(stream);
        return image;
    }

    /// <summary>이미지 전체를 풀지 않고 픽셀 크기만 읽는다.</summary>
    public static Size ImageSize(string path)
    {
        using var stream = File.OpenRead(path);
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        return new Size(frame.PixelWidth, frame.PixelHeight);
    }

    public static BitmapImage LoadBitmap(string path, int decodeWidth = 0)
    {
        var b = new BitmapImage();
        b.BeginInit();
        b.CacheOption = BitmapCacheOption.OnLoad;
        b.UriSource = new Uri(path);
        if (decodeWidth > 0) b.DecodePixelWidth = decodeWidth;
        b.EndInit();
        b.Freeze();
        return b;
    }

    // ---- 기타 ----

    public static void OpenLink(string? target)
    {
        if (!Uri.TryCreate(target, UriKind.Absolute, out var uri)) return;
        if (uri.Scheme is not ("http" or "https" or "mailto" or "tel")) return;
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { Alert("이 링크를 열 수 있는 앱이 없습니다."); }
    }

    internal static string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    static string RunCommand => $"\"{Environment.ProcessPath}\" --startup";

    /// <summary>자동 실행이 켜져 있는데 프로그램을 다른 폴더로 옮겼으면 새 위치로 고쳐 등록한다.</summary>
    public static void RefreshStartupPath()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (k?.GetValue("StickyMemo") is string old && old != RunCommand) k.SetValue("StickyMemo", RunCommand);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException) { }
    }

    /// <summary>예전 이름(FloatingNotes)으로 등록된 자동 실행을 새 이름으로 옮긴다. 꺼져 있었으면 꺼진 채로 둔다.</summary>
    public static void MoveOldStartup()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (k?.GetValue(OldName) == null) return;
            k.SetValue("StickyMemo", RunCommand);
            k.DeleteValue(OldName, false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException) { }
    }

    /// <summary>1.0까지 쓰던 이름. 저장 폴더와 자동 실행을 이어받을 때만 쓴다.</summary>
    internal const string OldName = "FloatingNotes";

    /// <summary>자동 실행을 처음 한 번만 켠다. 사용자가 나중에 끄면 다시 켜지 않는다.</summary>
    public static void EnableStartupOnce()
    {
        if (Settings.StartupApplied) return;
        try { RunAtStartup = true; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException) { return; } // 회사 정책 등으로 막힌 PC
        Settings.StartupApplied = true;
        MarkDirty();
    }

    public static bool RunAtStartup
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("StickyMemo") != null; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue("StickyMemo", RunCommand);
            else k.DeleteValue("StickyMemo", false);
        }
    }
}
