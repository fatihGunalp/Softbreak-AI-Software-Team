using System.Text;
using Spectre.Console;

// Blok karakterlerin doğru görünmesi için çıktı UTF-8 olmalıdır.
Console.OutputEncoding = Encoding.UTF8;

var console = AnsiConsole.Console;
var capabilities = console.Profile.Capabilities;
bool plain = Console.IsOutputRedirected || !capabilities.Unicode || !capabilities.Ansi;

TerminalUi.ShowTitleScreen(console, plain);

// --config-dir yalnız kayıt dizinini değiştirir (deneme ve test için).
string configurationDirectory = ConfigurationStore.DefaultDirectory;
// Eski kayıt yalnız varsayılan dizin kullanılırken aranır: --config-dir gerçek kullanıcı dizinine dokunmaz.
ConfigurationStore? legacy = new(ConfigurationStore.LegacyDirectory);
if (args is ["--config-dir", { Length: > 0 } directory])
{
    (configurationDirectory, legacy) = (directory, null);
}
else if (args.Length > 0)
{
    TerminalUi.ShowError(console, "Kullanım: EP01-LLM-Integration [--config-dir <dizin>]");
    return 1;
}

// Ctrl+C süreci aniden kesmek yerine bekleyen işi iptal eder.
using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
};

// Katalog istemcisi yalnız GET yapar ve API anahtarı taşımaz.
using var http = new HttpClient
{
    BaseAddress = OpenRouterCatalog.BaseAddress,
    Timeout = TimeSpan.FromSeconds(30),
    MaxResponseContentBufferSize = 10 * 1024 * 1024,
};

try
{
    IReadOnlyList<CatalogModel> models = await TerminalUi.WithStatusAsync(
        console, plain, "Model kataloğu alınıyor...",
        () => OpenRouterCatalog.GetModelsAsync(http, cancellation.Token));

    if (models.Count == 0)
    {
        TerminalUi.ShowWarning(console, "Katalogda model bulunamadı.");
        return 1;
    }

    if (plain || Console.IsInputRedirected || !capabilities.Interactive)
    {
        console.WriteLine($"{models.Count} model alındı. Model seçimi etkileşimli terminal gerektirir.");
        return 0;
    }

    var store = new ConfigurationStore(configurationDirectory);

    var flow = new ModelConfigurationFlow(console, plain, http, store, cancellation.Token, legacy);
    ConfigurationFlowResult result = await flow.RunAsync(models);

    // Yalnız Ready sonucu iletişime geçer; canlı çağrı API anahtarından sonra ayrıca onaylanır.
    var communication = new LlmCommunicationFlow(
        console, plain, ApiKeyEnvironment.System, ApiKeyFlow.OpenInBrowser, cancellation.Token,
        new ExecutionPolicyStore(configurationDirectory),
        changeConfiguration: current => flow.ChangeAsync(models, current));
    return await communication.RunAsync(result);
}
catch (CatalogException exception)
{
    TerminalUi.ShowError(console, exception.Message);
    return 1;
}
catch (OperationCanceledException)
{
    TerminalUi.ShowWarning(console, "İptal edildi.");
    return 0;
}
