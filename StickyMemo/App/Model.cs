using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StickyMemo;

/// <summary>같은 서식이 이어지는 글자 조각.</summary>
public class Span
{
    public string Text { get; set; } = "";
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public bool Underline { get; set; }
    public bool Strike { get; set; }
    public SecureText? Secure { get; set; } // 보안 상자. 글자 조각이면 null이고, 상자면 Text가 비어 있다.
}

/// <summary>본문 속 보안 상자. 내용은 암호화한 값만 갖는다.</summary>
public class SecureText
{
    public string Label { get; set; } = ""; // 이름표가 있던 때의 값. 메모를 열면 상자 앞의 글로 옮긴다.
    public string Cipher { get; set; } = "";
}

/// <summary>한 문단. Level이 1 이상이면 글머리 기호의 들여쓰기 단계.</summary>
public class Para
{
    public int Level { get; set; }
    public List<Span> Spans { get; set; } = new();
}

public class NoteImage
{
    public string File { get; set; } = "";
    public string Description { get; set; } = "";
    public int Zone { get; set; }        // 위에서부터 0, 1, 4, 2번 자리(BlockFlow 참고). 3은 자유 배치
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }    // 0이면 아직 자리를 정하지 않은 이미지
    public double Height { get; set; }   // 0이면 원본 비율을 따른다
}

/// <summary>서식이 있을 수 있는 한 줄 글.</summary>
public abstract class RichLine
{
    public string Text { get; set; } = "";
    public List<Span>? Spans { get; set; } // 서식이 없으면 null. 예전에 저장한 항목도 null이다.

    public List<Span> GetSpans() => Spans ?? new List<Span> { new() { Text = Text } };

    public void SetSpans(List<Span> spans)
    {
        Text = string.Concat(spans.Select(s => s.Text));
        Spans = spans.Any(s => s.Bold || s.Italic || s.Underline || s.Strike) ? spans : null;
    }
}

/// <summary>업무 하나. 번호는 목록에서의 순서로 정해진다.</summary>
public class TaskItem : RichLine { }

/// <summary>완료한 업무.</summary>
public class DoneTask : RichLine
{
    public DateTime Done { get; set; }
}

/// <summary>일정 하나. 월이나 일이 0이면 아직 고르지 않은 것이다.</summary>
public class ScheduleItem : RichLine
{
    public int Month { get; set; }
    public int Day { get; set; }

    // 연속 일정의 종료일. EndYear가 0이면 하루짜리 일정이다.
    public int EndYear { get; set; }
    public int EndMonth { get; set; }
    public int EndDay { get; set; }

    [JsonIgnore]
    public bool IsRange => EndYear > 0;

    /// <summary>시작일. 시작 연도는 일정이 들어 있는 연도 칸이 정한다. 다 고르지 않았으면 null.</summary>
    public DateTime? Start(int year) => Date(year, Month, Day);

    [JsonIgnore]
    public DateTime? End => IsRange ? Date(EndYear, EndMonth, EndDay) : null;

    static DateTime? Date(int y, int m, int d) => m is < 1 or > 12 || d < 1 ? null : new DateTime(y, m, Math.Min(d, DateTime.DaysInMonth(y, m)));

    /// <summary>시작일부터 종료일까지의 날짜 수(양끝 포함). 정할 수 없으면 0.</summary>
    public int Days(int year) => Start(year) is { } s && End is { } e && e >= s ? (e - s).Days + 1 : 0;

    public void SetRange(int year, bool on)
    {
        (EndYear, EndMonth, EndDay) = (on ? year : 0, 0, 0);
        FixEnd(year);
    }

    /// <summary>종료일이 비었거나 시작일보다 늦지 않으면 바로잡는다. days는 고치기 전의 기간이다.</summary>
    public void FixEnd(int year, int days = 0)
    {
        if (!IsRange) return;
        if (Start(year) is not { } start) { EndYear = Math.Max(EndYear, year); return; }
        if (End is { } end && end > start) { EndDay = end.Day; return; }
        end = start.AddDays(Math.Max(days, 2) - 1);
        (EndYear, EndMonth, EndDay) = (end.Year, end.Month, end.Day);
    }

    /// <summary>"12월 31일 ~ 2027년 1월 3일" 같은 날짜 글.</summary>
    public string DateText(int year)
    {
        static string Part(int m, int d) => $"{(m > 0 ? $"{m}월" : "")}{(m > 0 && d > 0 ? " " : "")}{(d > 0 ? $"{d}일" : "")}";
        var text = Part(Month, Day);
        return End == null ? text : $"{text} ~ {(EndYear != year ? $"{EndYear}년 " : "")}{Part(EndMonth, EndDay)}".TrimStart();
    }
}

public class ScheduleYear
{
    public int Year { get; set; }
    public List<ScheduleItem> Items { get; set; } = new();

    /// <summary>시작일이 빠른 일정이 위로 오고, 시작일이 같으면 먼저 끝나는 일정이 위로 온다. 날짜를 다 고르지 않은 일정은 맨 아래에 둔다.</summary>
    public void Sort() => Items = Items.OrderBy(i => i.Start(Year) ?? DateTime.MaxValue).ThenBy(i => i.End ?? DateTime.MinValue).ToList();
}

/// <summary>매년 돌아오는 기념일. 월이나 일이 0이면 아직 고르지 않은 것이다.</summary>
public class Anniversary : RichLine
{
    public int Month { get; set; }
    public int Day { get; set; }
    public int StartYear { get; set; } // 0이면 몇 주년인지 표시하지 않는다.

    /// <summary>오늘이거나 앞으로 가장 먼저 오는 날. 2월 29일은 윤년이 아니면 2월 28일로 본다.</summary>
    public DateTime? Next(DateTime today)
    {
        if (Month == 0 || Day == 0) return null;
        DateTime In(int year) => new(year, Month, Math.Min(Day, DateTime.DaysInMonth(year, Month)));
        var next = In(Math.Max(today.Year, StartYear));
        return next < today.Date ? In(next.Year + 1) : next;
    }
}

public class Note
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public string Color { get; set; } = Theme.Default;
    public double Left { get; set; } = double.NaN;
    public double Top { get; set; } = double.NaN;
    public double Width { get; set; } = 344;  // 그림자 여백 포함
    public double Height { get; set; } = 364;
    public bool TwoRowToolbar { get; set; } // 기능바가 한 줄이던 1.2까지의 메모는 false. 처음 열 때 한 번 늘린다.
    public bool IsOpen { get; set; }
    public bool AlwaysOnTop { get; set; }
    public int FontScale { get; set; } = 100;            // 글자 크기(%)
    public DateTime? Deleted { get; set; }               // 휴지통에 넣은 때
    public DateTime Created { get; set; } = DateTime.Now;
    public DateTime Modified { get; set; } = DateTime.Now;
    public List<Para> Body { get; set; } = new();
    public List<NoteImage> Images { get; set; } = new();
    public List<TaskItem>? Tasks { get; set; }           // null이면 업무표를 넣지 않은 메모
    public List<DoneTask> Done { get; set; } = new();    // 완료한 업무. 최근에 끝낸 것이 앞에 온다.
    public List<ScheduleYear>? Schedule { get; set; }    // null이면 일정표를 넣지 않은 메모
    public List<Anniversary>? Anniversaries { get; set; } // null이면 기념일을 넣지 않은 메모
    public bool ScheduleFirst { get; set; }              // 예전 버전의 순서 값. Order가 없을 때만 쓴다.
    public List<string>? Order { get; set; }             // 본문, 업무표, 일정표, 기념일의 위아래 순서

    public List<string> Blocks()
    {
        string[] all = { BlockFlow.Text, BlockFlow.Tasks, BlockFlow.Schedule, BlockFlow.Anniversaries };
        if (Order != null && Order.Count == 4 && all.All(Order.Contains)) return Order.ToList();
        // 1.1까지는 기념일이 없었다. 그때 정한 순서 뒤에 붙인다.
        if (Order != null && Order.Count == 3 && all[..3].All(Order.Contains)) return Order.Append(all[3]).ToList();
        return ScheduleFirst ? new() { all[0], all[2], all[1], all[3] } : all.ToList();
    }

    [JsonIgnore]
    public string PlainText => Title == "" ? BodyText : Title + "\n" + BodyText;

    /// <summary>제목을 뺀 본문, 업무, 일정, 기념일.</summary>
    [JsonIgnore]
    public string BodyText
    {
        get
        {
            var sb = new StringBuilder();
            foreach (var p in Body)
            {
                if (sb.Length > 0) sb.Append('\n');
                if (p.Level > 0) sb.Append(' ', (p.Level - 1) * 2).Append("• ");
                foreach (var s in p.Spans) sb.Append(s.Secure == null ? s.Text : $"[{s.Secure.Label} {SecureBox.Mask}]".Replace("[ ", "["));
            }
            for (int i = 0; i < Tasks?.Count; i++) sb.Append($"\n{i + 1}. {Tasks[i].Text}");
            foreach (var y in (Schedule ?? new()).OrderBy(y => y.Year))
            {
                sb.Append($"\n{y.Year}년");
                foreach (var i in y.Items) sb.Append($"\n{i.DateText(y.Year)} {i.Text}".Replace("\n ", "\n"));
            }
            if (Anniversaries?.Count > 0) sb.Append("\n기념일");
            foreach (var a in Anniversaries ?? new()) sb.Append($"\n{(a.Month > 0 && a.Day > 0 ? $"{a.Month}월 {a.Day}일 " : "")}{a.Text}");
            return sb.ToString();
        }
    }

    /// <summary>검색할 때만 본문 뒤에 붙이는 완료한 업무.</summary>
    [JsonIgnore]
    public string DoneText => string.Concat(Done.Select(d => $"\n완료: {d.Text}"));

    [JsonIgnore]
    public bool IsEmpty => string.IsNullOrWhiteSpace(Title) && Images.Count == 0 && Tasks == null && Schedule == null && Anniversaries == null && Body.All(p => p.Spans.All(s => s.Secure == null && string.IsNullOrWhiteSpace(s.Text)));

    public bool Matches(string query) =>
        query.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word =>
            Has(PlainText, word) || Done.Any(d => Has(d.Text, word)) || Images.Any(i => Has(i.Description, word)));

    static bool Has(string? text, string word) =>
        text != null && text.Contains(word, StringComparison.CurrentCultureIgnoreCase);
}

public class Settings
{
    public string Theme { get; set; } = "System"; // System, Light, Dark
    public bool ConfirmDelete { get; set; } = true;
    public bool StartupApplied { get; set; }      // 자동 실행을 기본으로 한 번 켰는지. 그 뒤에는 사용자의 선택을 따른다.
    public string DefaultColor { get; set; } = StickyMemo.Theme.Default;
    public DateTime? LastBackup { get; set; }
    public bool ListOpen { get; set; }
    public bool ListDocked { get; set; }
    public double ListLeft { get; set; } = double.NaN;
    public double ListTop { get; set; } = double.NaN;
    public double ListWidth { get; set; } = 364;
    public double ListHeight { get; set; } = 624;
}

public class StoreData
{
    public Settings Settings { get; set; } = new();
    public List<Note> Notes { get; set; } = new();
    public List<Note> Trash { get; set; } = new(); // 최근에 지운 메모가 앞에 온다.

    /// <summary>밖에서 가져온 파일에 빠지거나 비어 있는 값이 있어도 열 수 있게 한다.</summary>
    public void Repair()
    {
        Settings ??= new();
        Notes = (Notes ?? new()).Where(n => n != null).ToList();
        Trash = (Trash ?? new()).Where(n => n != null).ToList();
        foreach (var n in Notes.Concat(Trash))
        {
            n.Id = string.IsNullOrEmpty(n.Id) ? Guid.NewGuid().ToString("N") : n.Id;
            n.Title ??= "";
            n.Color = Theme.Find(n.Color).Key;
            n.Body = (n.Body ?? new()).Where(p => p != null).ToList();
            foreach (var p in n.Body) p.Spans = (p.Spans ?? new()).Where(s => s != null).ToList();
            foreach (var s in n.Body.SelectMany(p => p.Spans)) { s.Text ??= ""; if (s.Secure != null) { s.Secure.Label ??= ""; s.Secure.Cipher ??= ""; } }
            n.Images = (n.Images ?? new()).Where(i => i?.File != null).ToList();
            n.Done ??= new();
        }
    }
}

/// <summary>메모를 로컬 JSON 파일에 저장한다. 네트워크는 사용하지 않는다.</summary>
public class Store
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string Dir { get; }
    public string ImageDir => Path.Combine(Dir, "images");
    string FilePath => Path.Combine(Dir, "notes.json");
    string BackupPath => Path.Combine(Dir, "notes.bak.json");
    public StoreData Data { get; private set; } = new();

    internal static StoreData Clone(StoreData data) => JsonSerializer.Deserialize<StoreData>(JsonSerializer.Serialize(data, Json), Json)!;

    /// <summary>내용을 통째로 바꿔 저장한다. 저장하지 못하면 원래대로 둔다.</summary>
    internal void Replace(StoreData data)
    {
        var old = Data;
        Data = data;
        try { Save(); }
        catch { Data = old; throw; }
    }

    public Store(string dir)
    {
        Dir = dir;
        Directory.CreateDirectory(ImageDir);
    }

    /// <summary>
    /// 처음 실행할 때 이전 스티커 메모 앱의 메모를 복사해 온다. 원본은 읽기만 한다.
    /// 가져온 뒤에는 두 앱의 메모가 서로 영향을 주지 않는다.
    /// </summary>
    public bool ImportFrom(string oldDir)
    {
        var source = Path.Combine(oldDir, "notes.json");
        if (File.Exists(FilePath) || File.Exists(BackupPath) || !File.Exists(source)) return false;
        if (TryRead(source) is not { } old) return false;
        foreach (var note in old.Notes)
        {
            foreach (var image in note.Images)
            {
                var from = Path.Combine(oldDir, "images", Path.GetFileName(image.File));
                if (File.Exists(from)) File.Copy(from, ImagePath(image), true);
            }
            note.Color = Theme.FromLegacy(note.Color);
            // 새 창 크기에는 사방 12씩 그림자 여백이 들어 있다.
            note.Left -= 12; note.Top -= 12; note.Width += 24; note.Height += 24;
        }
        old.Settings.ListDocked = false;
        old.Settings.ListWidth += 24;
        old.Settings.ListHeight += 24;
        Data = old;
        Save();
        return true;
    }

    /// <summary>프로그램 이름이 바뀌기 전의 폴더에서 메모와 설정을 그대로 복사해 온다. 원본은 남겨 둔다.</summary>
    public bool CopyFrom(string oldDir)
    {
        if (File.Exists(FilePath) || File.Exists(BackupPath)) return false;
        var names = new[] { "notes.bak.json", "notes.json" }.Where(n => File.Exists(Path.Combine(oldDir, n))).ToList();
        if (names.Count == 0) return false;
        var images = Path.Combine(oldDir, "images");
        if (Directory.Exists(images))
            foreach (var file in Directory.GetFiles(images)) File.Copy(file, Path.Combine(ImageDir, Path.GetFileName(file)), true);
        // 메모 파일은 이미지까지 다 옮긴 뒤 한꺼번에 놓는다. 도중에 실패하면 다음 실행 때 처음부터 다시 한다.
        foreach (var n in names) File.Copy(Path.Combine(oldDir, n), Path.Combine(Dir, n + ".tmp"), true);
        foreach (var n in names) File.Move(Path.Combine(Dir, n + ".tmp"), Path.Combine(Dir, n), true);
        return true;
    }

    /// <summary>불러온다. 본 파일이 손상됐으면 보관해 두고 백업을 쓴다. 경고 문구가 있으면 반환한다.</summary>
    public string? Load()
    {
        if (!File.Exists(FilePath) && !File.Exists(BackupPath)) return null;
        if (TryRead(FilePath) is { } data) { Data = data; return null; }

        string? kept = null;
        if (File.Exists(FilePath))
        {
            kept = Path.Combine(Dir, $"notes.damaged-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.Copy(FilePath, kept, true);
        }
        if (TryRead(BackupPath) is { } backup)
        {
            Data = backup;
            return "메모 파일을 읽을 수 없어 직전 백업에서 복구했습니다." + (kept == null ? "" : $"\n손상된 파일: {kept}");
        }
        return "메모 파일을 읽을 수 없어 새로 시작합니다." + (kept == null ? "" : $"\n손상된 파일은 보관했습니다: {kept}");
    }

    static StoreData? TryRead(string path)
    {
        // 파일 잠금 같은 입출력 오류는 손상이 아니므로 그대로 던진다.
        if (!File.Exists(path)) return null;
        var text = File.ReadAllText(path);
        try { return JsonSerializer.Deserialize<StoreData>(text, Json); }
        catch (JsonException) { return null; }
    }

    public void Save()
    {
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(Data, Json));
        if (File.Exists(FilePath)) File.Replace(temp, FilePath, BackupPath);
        else File.Move(temp, FilePath);
    }

    public string ImagePath(NoteImage image) => Path.Combine(ImageDir, Path.GetFileName(image.File));

    public void DeleteImageFile(NoteImage image)
    {
        try { File.Delete(ImagePath(image)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
