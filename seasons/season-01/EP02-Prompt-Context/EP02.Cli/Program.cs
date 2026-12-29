using EP02.Core.Ports.Inbound;
using EP02.Core.Ports.Outbound;
using EP02.Core.Application.Services;
using EP02.Cli.Adapters.Inbound;
using EP02.Infrastructure.Adapters.Outbound.Agents;
using EP02.Infrastructure.Adapters.Outbound.ChatClients;

// Composition Root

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

ConsoleConversationAdapter consoleAdapter =
    new(conversationService);

// Uygulamayı başlat
await consoleAdapter.RunAsync();