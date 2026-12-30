using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace EP02.Infrastructure.Adapters.Outbound.Configuration;

/// <summary>
/// İnsana gösterilecek geri yükleme: onaylanırsa aynen bu ayarlar yazılır.
/// </summary>
/// <param name="Settings">Geri yükleme sonrasında oluşacak ayarlar.</param>
/// <param name="ModelBackup">Model dosyası geri yüklenecekse yedeğin adı.</param>
/// <param name="PolicyBackup">Politika dosyası geri yüklenecekse yedeğin adı.</param>
/// <param name="ModelHash">Plan kurulurken model dosyasının özeti; dosya yoksa null.</param>
/// <param name="PolicyHash">Plan kurulurken politika dosyasının özeti; dosya yoksa null.</param>
public sealed record RestorePlan(
    SeasonSettings Settings,
    string? ModelBackup,
    string? PolicyBackup,
    string? ModelHash,
    string? PolicyHash);

/// <summary>
/// Bir klasördeki iki ayar dosyasını yazan tek yer. Her yöntem, sorun yoksa null döndürür; sorun metni
/// hedefin değişip değişmediğini söyler ve dosya içeriği taşımaz.
/// </summary>
/// <param name="directory">Yazılacak ayar klasörü.</param>
/// <param name="protectedDirectories">Hiçbir koşulda yazılmayacak klasörler.</param>
/// <param name="checkpoint">Yalnız testte belirli adımda hata üretmek için.</param>
public sealed class SettingsStore(
    string directory,
    IReadOnlyList<string> protectedDirectories,
    Action<string>? checkpoint = null)
{
    private const string Protected = "Ayar klasörü korunan bir klasörle çakışıyor veya doğrulanamadı; yazılmadı.";
    private const string Busy = "Ayar kilidi alınamadı (başka bir örnek yazıyor olabilir); yazılmadı.";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly SeasonSettingsReader _reader = new(directory);

    /// <summary>
    /// Hedef korunan klasöre eşitse, içindeyse veya onu içeriyorsa ya da gerçek yolu alınamazsa reddeder.
    /// </summary>
    public static string? Refusal(string directory, IReadOnlyList<string> protectedDirectories)
    {
        try
        {
            if (RealPath(directory) is not { } target)
            {
                return Protected;
            }

            foreach (string candidate in protectedDirectories)
            {
                if (RealPath(candidate) is not { } guarded || Contains(guarded, target) || Contains(target, guarded))
                {
                    return Protected;
                }
            }

            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException)
        {
            return Protected;
        }
    }

    /// <summary>Klasör yokken veya boşken iki dosyayı tek adımda görünür kılar.</summary>
    public string? Create(SeasonSettings settings)
    {
        if (Refusal(directory, protectedDirectories) is { } refusal)
        {
            return refusal;
        }

        if (settings.Model.Validate() is not null || !IsWritable(settings.Policy))
        {
            return "Ayar geçersiz; hiçbir dosya yazılmadı.";
        }

        string target = Target;

        return Locked(() =>
        {
            if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
            {
                return "Ayar klasörü boş değil; hiçbir dosya yazılmadı.";
            }

            string staging = $"{target}.staging-{Guid.NewGuid():N}";
            bool moved = false;

            try
            {
                Directory.CreateDirectory(staging);
                Write(Path.Combine(staging, SeasonSettingsReader.ModelFile), settings.Model);
                Write(Path.Combine(staging, SeasonSettingsReader.PolicyFile), settings.Policy);
                checkpoint?.Invoke("create:written");

                if (new SeasonSettingsReader(staging).Read().Settings != settings)
                {
                    return "Hazırlık dosyaları doğrulanamadı; hiçbir ayar yazılmadı.";
                }

                checkpoint?.Invoke("create:verified");

                // Özyinelemesiz silme: klasör bu arada dolduysa başarısız olur.
                if (Directory.Exists(target))
                {
                    Directory.Delete(target);
                }

                checkpoint?.Invoke("create:cleared");
                Directory.Move(staging, target);
                moved = true;
                checkpoint?.Invoke("create:moved");

                return _reader.Read().Settings == settings
                    ? null
                    : "Ayar dosyaları yazıldı ancak doğrulanamadı.";
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return moved
                    ? "Ayar dosyaları yazıldı ancak doğrulama tamamlanamadı."
                    : "Ayar oluşturulamadı; hiçbir ayar yazılmadı.";
            }
            finally
            {
                if (!moved)
                {
                    DeleteOwnStaging(staging);
                }
            }
        });
    }

    /// <summary>Model dosyasını, yüklendiği andaki özeti değişmediyse yedekleyerek günceller.</summary>
    public string? Save(SeasonModel model, string expected) =>
        Refusal(directory, protectedDirectories)
        ?? (model.Validate() is not null
            ? "Ayar geçersiz; hiçbir dosya yazılmadı."
            : Locked(() => Replace(SeasonSettingsReader.ModelFile, model, expected, _reader.ReadModel, "bak")));

    /// <summary>Politika dosyasını günceller; yalnız şema 2 yazılır.</summary>
    public string? Save(SeasonPolicy policy, string expected) =>
        Refusal(directory, protectedDirectories)
        ?? (!IsWritable(policy)
            ? "Ayar geçersiz; hiçbir dosya yazılmadı."
            : Locked(() => Replace(SeasonSettingsReader.PolicyFile, policy, expected, _reader.ReadPolicy, "bak")));

    /// <summary>
    /// Bozuk veya eksik her dosya için geçerli en yeni yedeği bulur. Birinin yedeği yoksa plan üretilmez.
    /// Hiçbir dosya yazmaz. Her şey sağlamsa iki değer de null döner.
    /// </summary>
    public (RestorePlan? Plan, string? Problem) FindRestore()
    {
        try
        {
            var model = _reader.ReadModel();
            var policy = _reader.ReadPolicy();

            if (model.Value is not null && policy.Value is not null)
            {
                return (null, null);
            }

            if (IsUnreadable(SeasonSettingsReader.ModelFile, model.Hash)
                || IsUnreadable(SeasonSettingsReader.PolicyFile, policy.Hash))
            {
                return (null, "Ayar dosyası okunamadı; geri yükleme yapılamaz.");
            }

            (SeasonModel? restoredModel, string? modelBackup) =
                model.Value is null ? Newest(SeasonSettingsReader.ModelFile, _reader.ReadModel) : default;
            (SeasonPolicy? restoredPolicy, string? policyBackup) =
                policy.Value is null ? Newest(SeasonSettingsReader.PolicyFile, _reader.ReadPolicy) : default;

            SeasonModel? resultModel = model.Value ?? restoredModel;
            SeasonPolicy? resultPolicy = policy.Value ?? restoredPolicy?.ToCurrent();

            if (resultModel is null || resultPolicy is null)
            {
                string reason = resultModel is null ? model.Problem! : policy.Problem!;
                return (null, $"{reason} Geçerli yedek yok; hiçbir dosya geri yüklenmedi.");
            }

            return (new RestorePlan(
                new SeasonSettings(resultModel, resultPolicy), modelBackup, policyBackup, model.Hash, policy.Hash), null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return (null, "Yedekler okunamadı; geri yükleme yapılamaz.");
        }
    }

    /// <summary>Onaylanan planı tek kilit altında yazar; bozuk dosya ".rejected.json" olarak korunur.</summary>
    public string? Restore(RestorePlan plan) =>
        Refusal(directory, protectedDirectories) ?? Locked(() =>
        {
            if (_reader.ReadModel().Hash != plan.ModelHash || _reader.ReadPolicy().Hash != plan.PolicyHash)
            {
                return "Ayar dosyaları onay sırasında değişti; hiçbir dosya geri yüklenmedi.";
            }

            if (plan.ModelBackup is not null
                && Replace(SeasonSettingsReader.ModelFile, plan.Settings.Model, plan.ModelHash,
                    _reader.ReadModel, "rejected") is { } modelProblem)
            {
                return modelProblem;
            }

            if (plan.PolicyBackup is not null
                && Replace(SeasonSettingsReader.PolicyFile, plan.Settings.Policy, plan.PolicyHash,
                    _reader.ReadPolicy, "rejected") is { } policyProblem)
            {
                return plan.ModelBackup is null
                    ? policyProblem
                    : $"{SeasonSettingsReader.ModelFile} geri yüklendi. {policyProblem}";
            }

            return _reader.Read().Settings == plan.Settings
                ? null
                : "Geri yükleme sonrası ayarlar doğrulanamadı; bu oturumda kullanılmaz.";
        });

    /// <summary>
    /// Ayar klasörünü hiçbir dosyayı silmeden zaman damgalı yedek adına taşır ve SHA256 ile doğrular.
    /// Yedek null ise hiçbir şey değişmemiştir. Yedek ve neden birlikte doluysa klasör taşınmış,
    /// doğrulanamamış ve eski adına döndürülememiştir.
    /// </summary>
    public (string? Backup, string? Problem) Reset()
    {
        if (Refusal(directory, protectedDirectories) is { } refusal)
        {
            return (null, refusal);
        }

        string? backup = null;
        string? problem = Locked(() =>
        {
            if (!Directory.Exists(Target))
            {
                return "Ayar klasörü yok; sıfırlanacak bir şey yok.";
            }

            string[] before = Fingerprint(Target);
            string destination = $"{Target}.yedek-{DateTime.Now:yyyyMMdd-HHmmssfff}";

            if (Directory.Exists(destination) || File.Exists(destination))
            {
                return "Yedek adı zaten kullanılıyor; hiçbir şey değiştirilmedi.";
            }

            checkpoint?.Invoke("reset:hashed");

            // Aynı birimde tek adımda yeniden adlandırma: dosyalar kopyalanmaz ve silinmez.
            Directory.Move(Target, destination);
            backup = destination;

            try
            {
                checkpoint?.Invoke("reset:moved");

                if (before.SequenceEqual(Fingerprint(destination)))
                {
                    return null;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Doğrulanamayan yedek de aşağıda geri alınır.
            }

            try
            {
                Directory.Move(destination, Target);
                backup = null;
                return "Yedek doğrulanamadı; ayar klasörü eski adına döndürüldü.";
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return $"Yedek doğrulanamadı ve klasör geri döndürülemedi. Ayarlar burada: {destination}";
            }
        });

        return (backup, problem);
    }

    /// <summary>Klasördeki her dosyanın göreli adı ve SHA256 özeti.</summary>
    private static string[] Fingerprint(string folder) =>
        [.. Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(path =>
            {
                using FileStream stream = File.OpenRead(path);
                return $"{Path.GetRelativePath(folder, path)}|{Convert.ToHexString(SHA256.HashData(stream))}";
            })];

    /// <summary>Ayar klasörünün tam yolu.</summary>
    private string Target => Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));

    /// <summary>Geçici dosya, doğrulama, yedek ve taşıma ile tek dosyayı değiştirir.</summary>
    private string? Replace<T>(
        string name,
        T value,
        string? expected,
        Func<string, (T? Value, string? Problem, string? Hash)> read,
        string keepAs)
        where T : class
    {
        string path = Path.Combine(Target, name);
        string temporary = $"{name}.{Guid.NewGuid():N}.tmp";
        string temporaryPath = Path.Combine(Target, temporary);
        string? kept = null;
        bool replaced = false;

        bool Unchanged() => read(name).Hash == expected && !IsUnreadable(name, expected);

        try
        {
            if (!Unchanged())
            {
                return $"{name}: dosya bu arada değişti; yazılmadı.";
            }

            Write(temporaryPath, value);
            checkpoint?.Invoke($"save:written:{name}");

            if (!value.Equals(read(temporary).Value))
            {
                return $"{name}: geçici dosya doğrulanamadı; mevcut dosya değiştirilmedi.";
            }

            checkpoint?.Invoke($"save:verified:{name}");

            if (!Unchanged())
            {
                return $"{name}: dosya bu arada değişti; yazılmadı.";
            }

            if (File.Exists(path))
            {
                kept = $"{Path.GetFileNameWithoutExtension(name)}.{DateTime.UtcNow:yyyyMMdd'T'HHmmssfff'Z'}."
                    + $"{Guid.NewGuid():N}.{keepAs}.json";
                File.Copy(path, Path.Combine(Target, kept), overwrite: false);
            }

            checkpoint?.Invoke($"save:kept:{name}");
            File.Move(temporaryPath, path, overwrite: true);
            replaced = true;
            checkpoint?.Invoke($"save:replaced:{name}");

            return value.Equals(read(name).Value)
                ? null
                : Unverified(name, kept);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return replaced ? Unverified(name, kept) : $"{name}: yazılamadı; mevcut dosya değiştirilmedi.";
        }
        finally
        {
            TryDelete(temporaryPath);
        }
    }

    /// <summary>Taşıma yapıldıktan sonraki hata metni.</summary>
    private static string Unverified(string name, string? kept) =>
        $"{name}: yeni dosya yazıldı ancak doğrulanamadı."
        + (kept is null ? string.Empty : $" Önceki içerik: {kept}");

    /// <summary>Geçerli en yeni yedeği ve adını döndürür; yoksa ikisi de null.</summary>
    private (T? Value, string? Backup) Newest<T>(
        string name, Func<string, (T? Value, string? Problem, string? Hash)> read)
        where T : class =>
        Directory.Exists(Target)
            ? Directory.EnumerateFiles(Target, $"{Path.GetFileNameWithoutExtension(name)}.*.bak.json")
                .Select(path => Path.GetFileName(path))
                .OrderByDescending(file => file, StringComparer.Ordinal)
                .Select(file => (read(file).Value, (string?)file))
                .FirstOrDefault(found => found.Value is not null)
            : default;

    /// <summary>Dosya var ama özeti alınamıyor.</summary>
    private bool IsUnreadable(string name, string? hash) =>
        hash is null && File.Exists(Path.Combine(Target, name));

    /// <summary>Yalnız şema 2 ve kurallara uyan politika yazılır.</summary>
    private static bool IsWritable(SeasonPolicy policy) => policy.SchemaVersion == 2 && policy.Validate() is null;

    /// <summary>İşlemi klasörün yanındaki kilit dosyası altında yürütür.</summary>
    private string? Locked(Func<string?> action)
    {
        FileStream handle;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
            handle = new FileStream($"{Target}.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite,
                FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Busy;
        }

        using (handle)
        {
            try
            {
                return action();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return "Ayar klasörüne erişilemedi; yazılmadı.";
            }
        }
    }

    /// <summary>Yeni dosyayı yazar ve içeriğin diske aktarılmasını ister.</summary>
    private static void Write<T>(string path, T value)
    {
        using FileStream stream = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(stream, value, Json);
        stream.Flush(flushToDisk: true);
    }

    /// <summary>Yalnız bu çağrının oluşturduğu hazırlık klasörünü kaldırır.</summary>
    private static void DeleteOwnStaging(string staging)
    {
        TryDelete(Path.Combine(staging, SeasonSettingsReader.ModelFile));
        TryDelete(Path.Combine(staging, SeasonSettingsReader.PolicyFile));

        try
        {
            Directory.Delete(staging);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Klasör kalabilir; hiçbir zaman okunmaz.
        }
    }

    /// <summary>Kendi geçici dosyasını siler; silinemezse hedef etkilenmez.</summary>
    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Geçici dosya kalabilir.
        }
    }

    /// <summary>Üst klasör ilişkisi veya eşitlik; harf duyarsız.</summary>
    private static bool Contains(string parent, string child) =>
        child.Equals(parent, StringComparison.OrdinalIgnoreCase)
        || child.StartsWith(Path.EndsInDirectorySeparator(parent) ? parent : parent + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// En yakın var olan üst klasörün Windows'taki gerçek yoluna eksik parçaları ekler. Ağ ve aygıt
    /// yolları ile çözülemeyen yollar için null.
    /// </summary>
    private static string? RealPath(string path)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        string existing = Path.GetFullPath(path);

        if (existing.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return null;
        }

        Stack<string> missing = new();

        while (!Directory.Exists(existing))
        {
            missing.Push(Path.GetFileName(existing));

            if (Path.GetDirectoryName(existing) is not { } parent)
            {
                return null;
            }

            existing = parent;
        }

        using SafeFileHandle handle = CreateFile(existing, 0, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);
        char[] buffer = new char[32768];
        uint length = handle.IsInvalid ? 0 : GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Length, 0);

        if (length == 0 || length >= buffer.Length)
        {
            return null;
        }

        string real = new(buffer, 0, (int)length);

        if (real.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        real = real.StartsWith(@"\\?\", StringComparison.Ordinal) ? real[4..] : real;

        return Path.TrimEndingDirectorySeparator(missing.Aggregate(real, Path.Combine));
    }

    private const uint ShareAll = 7;
    private const uint OpenExisting = 3;
    private const uint BackupSemantics = 0x02000000;

    /// <summary>Klasörü yalnız kimliğini sormak için açar.</summary>
    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    /// <summary>Açık tutamacın bağlar çözülmüş yolunu verir.</summary>
    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, [Out] char[] path, uint length, uint flags);
}
