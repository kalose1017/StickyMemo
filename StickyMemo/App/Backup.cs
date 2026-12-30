using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StickyMemo;

/// <summary>모든 메모, 휴지통, 설정, 이미지를 담은 백업 파일 하나.</summary>
public class BackupFile
{
    public string Format { get; set; } = "";
    public int Version { get; set; }
    public DateTime Created { get; set; }
    public BackupLock? Lock { get; set; } // 보안 상자를 비밀번호로 잠갔을 때만 있다. 비밀번호 자체는 어디에도 적지 않는다.
    public StoreData Data { get; set; } = new();
    public Dictionary<string, byte[]> Images { get; set; } = new();
}

public class BackupLock
{
    public byte[] Salt { get; set; } = [];
    public int Iterations { get; set; }
    public string Check { get; set; } = ""; // 비밀번호가 맞는지 확인하는 값
}

class WrongPasswordException : Exception;

static class Backup
{
    const string FormatName = "StickyMemo.Backup", CheckText = "StickyMemo";
    const string ByPassword = "pw:", ByWindows = "win:"; // 보안 상자를 무엇으로 잠갔는지
    const int Iterations = 1_000_000; // 숫자 비밀번호를 하나씩 넣어 보는 것을 늦춘다.
    public const int MinPassword = 4, MaxPassword = 30;

    public static string? PasswordError(string password) =>
        !password.All(char.IsAsciiDigit) ? "숫자만 입력할 수 있습니다."
        : password.Length is < MinPassword or > MaxPassword ? $"숫자 {MinPassword}~{MaxPassword}자리로 입력해 주세요." : null;

    public static IEnumerable<SecureText> Boxes(StoreData data) =>
        data.Notes.Concat(data.Trash).SelectMany(n => n.Body).SelectMany(p => p.Spans).Where(s => s.Secure != null).Select(s => s.Secure!);

    public static string Summary(int notes, int images, int trash) =>
        $"메모 {notes}개, 이미지 {images}개" + (trash > 0 ? $", 휴지통 {trash}개" : "");

    public static string Summary(StoreData d) => Summary(d.Notes.Count, d.Notes.Concat(d.Trash).Sum(n => n.Images.Count), d.Trash.Count);

    // ---- 내보내기 ----

    /// <summary>비밀번호가 없으면 보안 상자는 Windows 계정으로 잠긴 채 들어가 이 PC에서만 열린다.</summary>
    public static async Task WriteAsync(string path, string? password)
    {
        Core.Flush();
        var data = Store.Clone(Core.Store.Data);
        var store = Core.Store;
        await Task.Run(() =>
        {
            var file = new BackupFile { Format = FormatName, Version = 1, Created = DateTime.Now, Data = data };
            byte[]? key = null;
            if (password != null)
            {
                file.Lock = new BackupLock { Salt = RandomNumberGenerator.GetBytes(16), Iterations = Iterations };
                key = Key(password, file.Lock);
                file.Lock.Check = Encrypt(key, CheckText);
            }
            foreach (var box in Boxes(data).Where(b => b.Cipher != ""))
                box.Cipher = key != null && SecureBox.Unprotect(box.Cipher) is { } text ? ByPassword + Encrypt(key, text) : ByWindows + box.Cipher;
            foreach (var image in data.Notes.Concat(data.Trash).SelectMany(n => n.Images))
                if (File.Exists(store.ImagePath(image))) file.Images[Path.GetFileName(image.File)] = File.ReadAllBytes(store.ImagePath(image));

            // 저장하다 실패해도 전에 만든 백업 파일이 망가지지 않게 한다.
            var temp = path + ".tmp";
            try
            {
                using (var stream = File.Create(temp)) JsonSerializer.Serialize(stream, file, Store.Json);
                File.Move(temp, path, true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        });
    }

    // ---- 가져오기 ----

    public static Task<BackupFile> ReadAsync(string path) => Task.Run(() =>
    {
        BackupFile? file;
        try
        {
            using var stream = File.OpenRead(path);
            file = JsonSerializer.Deserialize<BackupFile>(stream, Store.Json);
        }
        catch (Exception ex) when (ex is JsonException or FormatException) { file = null; }
        if (file?.Format != FormatName || file.Data == null) throw new InvalidDataException("StickyMemo의 백업 파일이 아니거나 파일이 손상됐습니다.");
        if (file.Version > 1) throw new InvalidDataException("더 새로운 버전의 StickyMemo에서 만든 백업입니다. 앱을 업데이트한 뒤 가져와 주세요.");
        file.Images ??= new();
        file.Data.Repair();
        return file;
    });

    /// <summary>
    /// 백업을 지금 메모에 넣는다. replace면 전부 바꾸고, 아니면 지금 없는 메모만 더한다.
    /// password가 null이면 비밀번호로 잠긴 보안 상자는 빈 상자가 된다. 더하거나 바꾼 메모 수를 돌려준다.
    /// </summary>
    public static async Task<int> ApplyAsync(BackupFile file, string? password, bool replace)
    {
        var data = Store.Clone(file.Data);
        var store = Core.Store;
        await Task.Run(() =>
        {
            byte[]? key = null;
            if (file.Lock != null && password != null)
            {
                if (file.Lock.Iterations is < 1 or > 10_000_000 || file.Lock.Salt == null) throw new InvalidDataException("백업 파일이 손상됐습니다.");
                key = Key(password, file.Lock);
                if (Decrypt(key, file.Lock.Check) != CheckText) throw new WrongPasswordException();
            }
            foreach (var box in Boxes(data))
                box.Cipher = box.Cipher.StartsWith(ByWindows) ? box.Cipher[ByWindows.Length..]
                    : key != null && box.Cipher.StartsWith(ByPassword) && Decrypt(key, box.Cipher[ByPassword.Length..]) is { } text ? SecureBox.Protect(text) : "";
        });

        // 잘못 가져왔을 때 되돌릴 수 있도록 지금 상태를 먼저 남긴다.
        await WriteAsync(SafetyPath(store), null);

        if (!replace)
        {
            var have = Core.Notes.Select(n => n.Id).ToHashSet();
            data.Notes.RemoveAll(n => !have.Add(n.Id));
            var trashed = Core.Trash.Select(n => n.Id).ToHashSet();
            data.Trash.RemoveAll(n => have.Contains(n.Id) || !trashed.Add(n.Id));
        }
        var written = new List<NoteImage>();
        try
        {
            // 이미지는 새 이름으로 풀어 지금 있는 파일과 섞이지 않게 한다.
            foreach (var note in data.Notes.Concat(data.Trash))
                foreach (var image in note.Images.ToList())
                {
                    if (!file.Images.TryGetValue(image.File, out var bytes) || bytes == null || !Core.IsImageFile(image.File)) { note.Images.Remove(image); continue; }
                    image.File = Guid.NewGuid().ToString("N") + Path.GetExtension(image.File).ToLowerInvariant();
                    written.Add(image);
                    await File.WriteAllBytesAsync(store.ImagePath(image), bytes);
                }
            Core.TakeIn(data, replace);
        }
        catch
        {
            foreach (var image in written) store.DeleteImageFile(image);
            throw;
        }
        return data.Notes.Count;
    }

    public static string SafetyDir(Store store) => Path.Combine(store.Dir, "가져오기 전 백업");

    /// <summary>자동으로 남기는 백업은 최근 다섯 개만 둔다.</summary>
    static string SafetyPath(Store store)
    {
        var dir = Directory.CreateDirectory(SafetyDir(store));
        foreach (var old in dir.GetFiles("StickyMemo_*.json").OrderByDescending(f => f.Name).Skip(4)) old.Delete();
        return Path.Combine(dir.FullName, $"StickyMemo_{DateTime.Now:yyyy-MM-dd_HHmmss_fff}.json");
    }

    // ---- 암호화 ----

    static byte[] Key(string password, BackupLock l) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), l.Salt, l.Iterations, HashAlgorithmName.SHA256, 32);

    static string Encrypt(byte[] key, string text)
    {
        byte[] nonce = RandomNumberGenerator.GetBytes(12), tag = new byte[16], plain = Encoding.UTF8.GetBytes(text), cipher = new byte[plain.Length];
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, plain, cipher, tag);
        return Convert.ToBase64String([.. nonce, .. tag, .. cipher]);
    }

    static string? Decrypt(byte[] key, string value)
    {
        try
        {
            var all = Convert.FromBase64String(value);
            if (all.Length < 28) return null;
            var plain = new byte[all.Length - 28];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(all.AsSpan(0, 12), all.AsSpan(28), all.AsSpan(12, 16), plain);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException) { return null; }
    }
}
