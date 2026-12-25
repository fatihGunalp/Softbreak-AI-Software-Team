using System.Diagnostics;
using Spectre.Console;
using Spectre.Console.Rendering;

/// <summary>Kullanıcının API anahtarı adımındaki sonucu. Anahtar yalnız bellekte tutulur.</summary>
internal sealed record ApiKeyChoice(bool Exit, string? Key)
{
    // Kayıt veya hata çıktısına yanlışlıkla anahtar yazılmasın.
    public override string ToString() => $"ApiKeyChoice(Exit={Exit}, Key={(Key is null ? "yok" : "gizli")})";
}

/// <summary>API anahtarı yönetim menüsü: kullan, değiştir, kaldır, yeniden kontrol et.</summary>
internal sealed class ApiKeyFlow(
    IAnsiConsole console, ApiKeyEnvironment environment, Func<string, bool> openUrl, CancellationToken cancellationToken)
{
    public const string KeysUrl = "https://openrouter.ai/settings/keys";

    private string? sessionKey;

    /// <summary>Anahtar her girildiğinde veya kaldırıldığında artar; verilmiş canlı onayı geçersizleştirmek içindir.</summary>
    public int Revision { get; private set; }

    private enum Scope
    {
        Session,
        Process,
        User,
        Machine,
    }

    private enum Command
    {
        Use,
        Open,
        Enter,
        Remove,
        Recheck,
        Exit,
    }

    /// <summary>Bir okumadaki bütün kapsamlar. Değerler ekrana yazılmaz.</summary>
    private sealed record KeyState(IReadOnlyList<(Scope Scope, string Value)> Found, IReadOnlyList<Scope> Unreadable)
    {
        /// <summary>Öncelik: oturum, process, user, machine. Biçimi geçersiz değer atlanır.</summary>
        public (Scope Scope, string Key)? Effective =>
            Found.Select(item => (item.Scope, Key: Normalize(item.Value)))
                .Where(item => item.Key is not null)
                .Select(item => ((Scope, string)?)(item.Scope, item.Key!))
                .FirstOrDefault();

        public bool Has(Scope scope) => Found.Any(item => item.Scope == scope);

        public string? Value(Scope scope) => Found.FirstOrDefault(item => item.Scope == scope).Value;
    }

    public static bool OpenInBrowser(string url)
    {
        try
        {
            using Process? process = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception
            or InvalidOperationException or PlatformNotSupportedException or FileNotFoundException)
        {
            return false;
        }
    }

    private IReadOnlyList<string> notices = [];

    /// <param name="previous">Önceki aşamanın kısa sonuç satırları.</param>
    /// <param name="returning">Ayarlardan açıldı: son seçenek ve Esc çıkmak yerine ayarlara döner.</param>
    public async Task<ApiKeyChoice> RunAsync(IReadOnlyList<string>? previous = null, bool returning = false)
    {
        notices = previous ?? [];
        string message = string.Empty;
        while (true)
        {
            KeyState state = ReadState();
            List<(Command Command, string Label)> items = Items(state);
            if (returning)
            {
                items[^1] = (Command.Exit, "Ayarlara dön");
            }

            int choice = await ListPicker.MenuAsync(
                console, Header(state, message), [.. items.Select(item => item.Label)], items.Count - 1,
                cancellationToken); // İlk seçenek: anahtar varsa "kullan", yoksa "gir".

            switch (items[choice].Command)
            {
                case Command.Use:
                    // Menü açıkken ortam değişmiş olabilir; ekranda görülenden farklı bir anahtar kullanılmaz.
                    KeyState current = ReadState();
                    if (current.Effective is { } effective && effective == state.Effective)
                    {
                        return new ApiKeyChoice(false, effective.Key);
                    }

                    message = "Anahtar durumu değişti; yeniden seçin.";
                    break;
                case Command.Open:
                    message = openUrl(KeysUrl)
                        ? $"Sayfa için tarayıcıya istek gönderildi: {KeysUrl}"
                        : $"Tarayıcı açılamadı; adresi elle açın: {KeysUrl}";
                    break;
                case Command.Enter:
                    message = await EnterAsync();
                    break;
                case Command.Remove:
                    message = await RemoveAsync(state);
                    break;
                case Command.Recheck:
                    message = "Bütün kapsamlar yeniden kontrol edildi.";
                    break;
                default:
                    return new ApiKeyChoice(true, null);
            }
        }
    }

    /// <summary>Anahtar hâlâ herhangi bir kapsamda tanımlı mı.</summary>
    public bool IsDefined(string key) => ReadState().Found.Any(item => Normalize(item.Value) == key);

    private KeyState ReadState()
    {
        var found = new List<(Scope, string)>();
        var unreadable = new List<Scope>();
        if (sessionKey is not null)
        {
            found.Add((Scope.Session, sessionKey));
        }

        foreach ((Scope scope, EnvironmentVariableTarget target) in new[]
        {
            (Scope.Process, EnvironmentVariableTarget.Process),
            (Scope.User, EnvironmentVariableTarget.User),
            (Scope.Machine, EnvironmentVariableTarget.Machine),
        })
        {
            (string? value, bool readable) = environment.Read(target);
            if (!readable)
            {
                unreadable.Add(scope);
            }
            else if (value is not null)
            {
                found.Add((scope, value));
            }
        }

        return new KeyState(found, unreadable);
    }

    private static List<(Command, string)> Items(KeyState state)
    {
        // Sıra: kullan, gir, kaldır, sayfa, kontrol, çıkış. Yalnız geçerli olanlar listelenir.
        var items = new List<(Command, string)>();
        bool usable = state.Effective is not null;
        if (usable)
        {
            items.Add((Command.Use, "Mevcut API anahtarını kullan"));
        }

        items.Add((Command.Enter, usable ? "API anahtarını gir / değiştir" : "API anahtarını gir"));
        if (state.Has(Scope.Session) || state.Has(Scope.Process) || state.Has(Scope.User))
        {
            items.Add((Command.Remove, "API anahtarını kaldır"));
        }

        items.Add((Command.Open, "API Keys sayfasını aç"));
        items.Add((Command.Recheck, "Yeniden kontrol et"));
        items.Add((Command.Exit, "Çıkış"));
        return items;
    }

    private IRenderable Header(KeyState state, string message)
    {
        var muted = new Style(TerminalUi.Muted);
        var value = new Style(TerminalUi.Value);
        string status = state.Effective is not null ? "● API anahtarı tanımlı"
            : state.Found.Count > 0 ? "! API anahtarı tanımlı, ancak biçimi geçersiz"
            : state.Unreadable.Count > 0 ? "! API anahtarı durumu doğrulanamadı"
            : "○ API anahtarı tanımlı değil";

        var lines = new List<IRenderable> { new Text(status, value) };
        if (state.Effective is not null)
        {
            lines.Add(new Text($"Kaynak      {SourceName(state)}", muted));
            lines.Add(new Text("Geçerlilik  Doğrulanmadı", muted));
        }

        if (state.Found.Count > 1)
        {
            lines.Add(new Text($"Kapsamlar   {string.Join(", ", state.Found.Select(item => Name(item.Scope)))}", muted));
        }

        if (state.Has(Scope.Machine))
        {
            lines.Add(new Text("Machine kapsamındaki anahtar uygulamadan kaldırılmaz.", muted));
        }

        if (state.Unreadable.Count > 0)
        {
            lines.Add(new Text($"Okunamayan kapsam: {string.Join(", ", state.Unreadable.Select(Name))}", muted));
        }

        return TerminalUi.Stack(
            console,
            notices.Count == 0 ? null : new Rows(notices.Select(notice => new Text(notice, new Style(TerminalUi.Success)))),
            TerminalUi.Heading("API Key Management"),
            new Rows(lines),
            message.Length == 0 ? null : new Text(message, new Style(TerminalUi.Primary)));
    }

    // Process değeri genellikle User veya Machine değişkeninin açılışta alınan kopyasıdır.
    private static string SourceName(KeyState state)
    {
        Scope scope = state.Effective!.Value.Scope;
        if (scope == Scope.Process)
        {
            string? process = state.Value(Scope.Process);
            scope = process == state.Value(Scope.User) ? Scope.User
                : process == state.Value(Scope.Machine) ? Scope.Machine
                : Scope.Process;
        }

        return scope == Scope.Session ? "Session Memory" : $"{scope} Environment";
    }

    private static string Name(Scope scope) => scope == Scope.Session ? "Oturum belleği" : scope.ToString();

    private async Task<string> EnterAsync()
    {
        TerminalUi.NewScreen(console);
        console.Write(TerminalUi.Stack(console, TerminalUi.Brand(console), TerminalUi.Heading("API anahtarını gir")));
        console.WriteLine();
        string entered = await new TextPrompt<string>("API anahtarı (boş bırakırsanız vazgeçilir):")
            .Secret('*')
            .AllowEmpty()
            .ShowAsync(console, cancellationToken);
        if (entered.Trim().Length == 0)
        {
            return "Giriş iptal edildi; mevcut durum korunuyor.";
        }

        if (Normalize(entered) is not { } key)
        {
            return "Anahtar boşluk veya geçersiz karakter içeriyor; mevcut durum korunuyor.";
        }

        sessionKey = key;
        Revision++;
        return "Yeni anahtar yalnız bu oturumun belleğinde; ortam değişkenleri değiştirilmedi.";
    }

    private async Task<string> RemoveAsync(KeyState state)
    {
        List<Scope> removable = [.. state.Found.Select(item => item.Scope).Where(scope => scope != Scope.Machine)];
        const string back = "Hayır, geri dön";

        List<string> options = [.. removable.Select(Name)];
        if (removable.Count > 1)
        {
            options.Add("Listelenen tüm kapsamlar");
        }

        options.Add(back);
        string machine = state.Has(Scope.Machine) ? "\nMachine kapsamında da anahtar var; ona dokunulmaz." : string.Empty;
        int picked = await ListPicker.MenuAsync(
            console,
            new Text($"API anahtarını kaldır\nHangi kapsam kaldırılsın?{machine}", new Style(TerminalUi.Value)),
            options, options.Count - 1, cancellationToken, start: options.Count - 1);
        if (picked == options.Count - 1)
        {
            return "Kaldırma iptal edildi.";
        }

        List<Scope> targets = picked < removable.Count ? [removable[picked]] : removable;
        int confirm = await ListPicker.MenuAsync(
            console,
            new Text(
                $"API anahtarını kaldır\n\nKapsam:\n  {string.Join("\n  ", targets.Select(Name))}\n\n"
                + $"OpenRouter hesabındaki API anahtarı iptal edilmez.{machine}\n\n"
                + "Bu işlem seçilen kapsamdaki anahtarı kaldıracaktır.",
                new Style(TerminalUi.Value)),
            [back, "Evet, kaldır"], 0, cancellationToken);
        return confirm == 1 ? Remove(targets) : "Kaldırma iptal edildi.";
    }

    private string Remove(List<Scope> targets)
    {
        var removed = new List<Scope>();
        var failed = new List<Scope>();
        foreach (Scope scope in targets)
        {
            bool done = scope == Scope.Session
                ? (sessionKey = null) is null
                : environment.TryDelete(scope == Scope.User ? EnvironmentVariableTarget.User : EnvironmentVariableTarget.Process);
            (done ? removed : failed).Add(scope);
        }

        var result = new List<string>();
        if (removed.Count > 0)
        {
            Revision++;
            result.Add($"Kaldırıldı: {string.Join(", ", removed.Select(Name))}.");
        }

        if (failed.Count > 0)
        {
            result.Add($"KALDIRILAMADI: {string.Join(", ", failed.Select(Name))}.");
        }

        KeyState after = ReadState();
        if (after.Found.Count > 0)
        {
            result.Add($"Anahtar hâlâ var: {string.Join(", ", after.Found.Select(item => Name(item.Scope)))}.");
        }

        if (removed.Contains(Scope.User))
        {
            result.Add("Açık terminal ve Visual Studio, yeniden başlatılana kadar eski kopyayı taşıyabilir.");
        }

        return string.Join(" ", result);
    }

    // HTTP başlığına konamayacak değer anahtar sayılmaz.
    private static string? Normalize(string? value)
    {
        string? key = value?.Trim();
        return string.IsNullOrEmpty(key) || key.Any(c => c <= ' ' || c > '~') ? null : key;
    }
}
