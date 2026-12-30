using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;

namespace StickyMemo;

public partial class App : Application
{
    /// <summary>테스트에서 창만 쓸 때 끈다. WPF는 App을 만들기만 해도 OnStartup을 실행한다.</summary>
    internal static bool AutoStart = true;

    Mutex? _mutex;
    EventWaitHandle? _showEvent;
    TrayIcon? _tray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!AutoStart) return;
        // --data <폴더>: 저장 위치를 바꾼다. --startup: Windows 시작 시 자동 실행.
        int i = Array.IndexOf(e.Args, "--data");
        static string Local(string name) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), name);
        static string Id(string folder) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder.ToLowerInvariant())))[..16];
        var dir = i >= 0 && i + 1 < e.Args.Length
            ? Path.GetFullPath(e.Args[i + 1])
            : Local("StickyMemo");

        // 같은 저장 폴더를 두 프로세스가 동시에 쓰지 않도록 한 번만 실행한다.
        var id = Id(dir);
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\StickyMemo.Show." + id);
        _mutex = new Mutex(true, @"Local\StickyMemo." + id, out bool first);
        if (!first)
        {
            Native.AllowSetForegroundWindow(-1);
            _showEvent.Set();
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, a) =>
        {
            a.Handled = true;
            try { File.AppendAllText(Path.Combine(dir, "error.log"), $"{DateTime.Now:s} {a.Exception}\n"); } catch (IOException) { }
            MessageBox.Show("문제가 발생했습니다. 메모는 계속 사용할 수 있습니다.\n\n" + a.Exception.Message, "StickyMemo");
        };
        SessionEnding += (_, _) => Core.PrepareExit();

        // 이름이 바뀌기 전의 앱이 켜져 있으면 마지막에 쓴 내용이 빠질 수 있고, 두 앱에 따로 쓰게 된다.
        var renamed = Local(Core.OldName);
        if (i < 0 && Mutex.TryOpenExisting($@"Local\{Core.OldName}.{Id(renamed)}", out var running))
        {
            running.Dispose();
            MessageBox.Show("예전 이름의 앱(플로팅 메모)이 켜져 있습니다.\n\n그 앱의 메모 목록에서 설정(톱니바퀴) → '앱 종료 (열린 메모 유지)'를 누른 다음 StickyMemo를 다시 실행해 주세요. 쓰던 메모는 그대로 옮겨집니다.", "StickyMemo");
            Shutdown();
            return;
        }

        // 기본 위치를 쓸 때만 이전 앱의 메모를 가져온다.
        try { Core.Init(dir, i >= 0 ? null : Local("MyStickyNotes"), i >= 0 ? null : renamed); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 읽지 못한 채로 계속하면 기존 메모를 빈 내용으로 덮어쓸 수 있으므로 종료한다.
            MessageBox.Show("메모 파일을 열 수 없습니다.\n\n" + ex.Message, "StickyMemo");
            Shutdown();
            return;
        }
        ThreadPool.RegisterWaitForSingleObject(_showEvent, (_, _) => Dispatcher.BeginInvoke(() => Core.ShowList()), null, -1, false);
        if (i < 0) // 저장 위치를 바꿔 시험할 때는 자동 실행을 건드리지 않는다.
        {
            Core.MoveOldStartup();
            Core.EnableStartupOnce();
            Core.RefreshStartupPath();
        }
        _tray = new TrayIcon();
        Core.OpenInitial(e.Args.Contains("--startup"));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        base.OnExit(e);
    }
}
