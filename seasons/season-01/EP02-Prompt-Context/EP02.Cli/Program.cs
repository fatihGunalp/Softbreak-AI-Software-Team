using System.Text;
using EP02.Cli.Adapters.Inbound;
using EP02.Cli.Terminal;
using EP02.Core.Application.Services;
using EP02.Core.Ports.Inbound;
using EP02.Core.Ports.Outbound;
using EP02.Core.Prompts;
using EP02.Infrastructure.Adapters.Outbound.Agents;
using EP02.Infrastructure.Adapters.Outbound.ChatClients;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;
using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter.Guard;
using EP02.Infrastructure.Adapters.Outbound.Configuration;
using EP02.Infrastructure.Adapters.Outbound.Prompts;
using Microsoft.Extensions.AI;
using Spectre.Console;

// Composition Root

// Blok karakterlerin doğru görünmesi için çıktı UTF-8 olmalıdır.
Console.OutputEncoding = Encoding.UTF8;

// Promptlar doğrulanmadan API anahtarı okunmaz ve canlı mod hazırlanmaz.
PromptCatalog prompts;

try
{
    prompts = EmbeddedPromptLoader.Load();
}
catch (PromptIntegrityException exception)
{
    Console.Error.WriteLine($"Başlatılamadı: {exception.Message}");
    Environment.ExitCode = 1;
    return;
}

// Korunan klasöre yazacak veya tanınmayan argüman uygulamayı başlatmaz.
var (settingsDirectory, allowImport, argumentProblem) = SettingsStartup.Resolve(
    args, SeasonSettingsReader.DefaultDirectory, SeasonSettingsReader.ProtectedDirectories);

if (argumentProblem is not null)
{
    Console.Error.WriteLine($"Başlatılamadı: {argumentProblem}");
    Environment.ExitCode = 1;
    return;
}

IAnsiConsole console = AnsiConsole.Console;
var capabilities = console.Profile.Capabilities;

// Sade mod: yönlendirilmiş çıktı veya ANSI/Unicode desteği olmayan terminal.
bool plain = Console.IsOutputRedirected || !capabilities.Unicode || !capabilities.Ansi;
bool interactive = !plain && !Console.IsInputRedirected && capabilities.Interactive;

// Ayarlar P07'den bağımsız denetlenir; aktarım ve geri yükleme yalnız onayla yazar.
string? settingsNotice = await new SettingsStartup(console, console.Input).RunAsync(
    settingsDirectory,
    allowImport ? SeasonSettingsReader.ImportDirectory : null,
    new SettingsStore(settingsDirectory, SeasonSettingsReader.ProtectedDirectories),
    interactive);

// Canlı mod yalnız etkileşimli terminalde ve açık onayla açılır.
LiveModeResult mode = new(null, null);
string? apiKey = null;

// Katalog yalnız anahtarsız GET kullanır; /config için oturum boyunca açık kalır.
using HttpClient catalogHttp = new(ExecutionGuardHandler.CreateNetworkHandler())
{
    Timeout = TimeSpan.FromSeconds(30),
    MaxResponseContentBufferSize = 16 * 1024 * 1024,
};
OpenRouterCatalogClient catalog = new(catalogHttp);
LivePlanner planner = new(catalog);
LiveModeSetup setup = new(
    P07Approval.Current,
    new SeasonSettingsReader(settingsDirectory),
    planner,
    console,
    console.Input);

if (interactive)
{
    apiKey = Environment.GetEnvironmentVariable("OPENROUTER_API_KEY")
        ?? Environment.GetEnvironmentVariable("OPENROUTER_API_KEY", EnvironmentVariableTarget.User);

    mode = await setup.RunAsync(apiKey);
}

ExecutionGuard guard = new(P07Approval.Current);
HttpClient? liveHttp = null;
IChatClient chatClient;
LiveSession? liveSession = null;

if (mode.Approved is { } plan)
{
    guard.Approve(plan.Options, plan.Policy);
    (OpenRouterChatClient liveClient, liveHttp) = LiveChatClientFactory.Create(
        guard, plan, apiKey!, ExecutionGuardHandler.CreateNetworkHandler());
    chatClient = liveClient;
    liveSession = new LiveSession(guard, liveClient, setup, apiKey!);
}
else
{
    chatClient = new FakeChatClient();
}

bool live = liveHttp is not null;

// Her rol kendi oturumunu alır; istemci ve harcama koruması ortaktır.
RoleConversationService conversationService = new(
    prompts,
    profile => new MafAgentRuntime(chatClient, profile.Instructions));

Func<string> activeRole = () => conversationService.Current.ToString();

// Görünüm durumu bildirir, giriş alanı altında gösterir.
StatusBoard status = new(live);

IMessageInput input = interactive
    ? new PromptMessageInput(console, console.Input, status)
    : new PlainMessageInput(Console.In, Console.Out, activeRole, status);

IConversationView view = plain
    ? new PlainConversationView(console, status)
    : new SpectreConversationView(console, live, status);

// İlk Ctrl+C süren işi iptal eder; ikincisi süreci hemen kapatır.
using CancellationTokenSource cancellation = new();
ConsoleCancelEventHandler onCancel = (_, eventArgs) =>
{
    eventArgs.Cancel = !cancellation.IsCancellationRequested;
    cancellation.Cancel();
};
Console.CancelKeyPress += onCancel;

// Uygulamayı başlat
TitleScreen.Show(console, plain);

if (settingsNotice is not null)
{
    view.ShowWarning(settingsNotice);
}

if (mode.Notice is { } notice)
{
    view.ShowWarning(notice);
}

// Yalnız canlı oturumda değer üretir; oturum içinde canlıya geçiş mümkündür.
Func<SessionBudget?> budget = () => liveHttp is null
    ? null
    : new SessionBudget(
        guard.Calls, guard.Policy?.MaxCalls, guard.SpentUsd, guard.Policy?.BudgetUsd, guard.IsBlocked);

// DEMO açılan oturum, /config ile girilen anahtar ve insan onayıyla canlıya geçebilir.
LiveActivation? activation = liveSession is null && interactive
    ? new LiveActivation(
        guard,
        setup,
        ExecutionGuardHandler.CreateNetworkHandler,
        client =>
        {
            IChatClient previous = chatClient;
            chatClient = client;
            return previous;
        },
        http =>
        {
            liveHttp = http;
            status.Live = true;

            if (view is SpectreConversationView spectre)
            {
                spectre.Live = true;
            }
        })
    : null;

ConfigSession config = new(
    settingsDirectory,
    new SettingsStore(settingsDirectory, SeasonSettingsReader.ProtectedDirectories),
    planner,
    new ConfigMenu(view, input, catalog),
    view,
    input,
    conversationService,
    interactive,
    liveSession,
    allowImport ? SeasonSettingsReader.ImportDirectory : null,
    activation);

await new ConsoleConversationAdapter(
        conversationService, input, view, budget, () => config.BlockedReason ?? guard.ClosedReason,
        conversationService, config.RunAsync, () => config.ExitRequested,
        config.AccountAsync)
    .RunAsync(cancellation.Token);

chatClient.Dispose();
liveHttp?.Dispose();

Console.CancelKeyPress -= onCancel;
