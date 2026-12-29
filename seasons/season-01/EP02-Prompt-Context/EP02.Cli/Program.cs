using System.Text;
using EP02.Cli.Adapters.Inbound;
using EP02.Cli.Terminal;
using EP02.Core.Application.Services;
using EP02.Core.Ports.Inbound;
using EP02.Core.Ports.Outbound;
using EP02.Infrastructure.Adapters.Outbound.Agents;
using EP02.Infrastructure.Adapters.Outbound.ChatClients;
using Spectre.Console;

// Composition Root

// Blok karakterlerin doğru görünmesi için çıktı UTF-8 olmalıdır.
Console.OutputEncoding = Encoding.UTF8;

IAnsiConsole console = AnsiConsole.Console;
var capabilities = console.Profile.Capabilities;

// Sade mod: yönlendirilmiş çıktı veya ANSI/Unicode desteği olmayan terminal.
bool plain = Console.IsOutputRedirected || !capabilities.Unicode || !capabilities.Ansi;
bool interactive = !plain && !Console.IsInputRedirected && capabilities.Interactive;

using FakeChatClient chatClient = new();

string instructions = """
    Sen bir yazılım gereksinim analistisin.
    Kullanıcının ihtiyaçlarını analiz et.
    Bir seferde yalnızca bir soru sor.
    """;

IAgentRuntime agentRuntime = new MafAgentRuntime(
    chatClient,
    instructions);

IConversationService conversationService =
    new ConversationService(agentRuntime);

IMessageInput input = interactive
    ? new PromptMessageInput(console, console.Input)
    : new PlainMessageInput(Console.In, Console.Out);

IConversationView view = plain
    ? new PlainConversationView(console)
    : new SpectreConversationView(console);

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
await new ConsoleConversationAdapter(conversationService, input, view).RunAsync(cancellation.Token);

Console.CancelKeyPress -= onCancel;
