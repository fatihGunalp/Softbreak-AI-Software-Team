using EP02.Infrastructure.Adapters.Outbound.ChatClients.OpenRouter;
using EP02.Tests.TestDoubles;

namespace EP02.Tests.Infrastructure.OpenRouter;

/// <summary>
/// Model ve uç nokta listelerinin güvenilmeyen katalog verisine karşı davranışı.
/// </summary>
public sealed class CatalogListTests
{
    private readonly CatalogHttpHandler _handler = new();

    /// <summary>Kimliği kullanılamayan ve yinelenen model atlanır; ad yoksa kimlik gösterilir.</summary>
    [Fact]
    public async Task Model_listesi_ayiklanir()
    {
        _handler.ModelsJson = """
            {"data":[{"id":"z/b","name":"B"},{"id":"a/a","name":"  "},{"id":"z/b","name":"ikinci"},
             {"id":"tek"},{"id":"a/b/c"},{"id":"../x"},{"id":"a/.."},{"id":"a/b?c"},{"id":"a /b"},{"name":"kimliksiz"}]}
            """;

        IReadOnlyList<CatalogModel> models = await Client().ListModelsAsync(default);

        Assert.Equal([new CatalogModel("a/a", "a/a"), new CatalogModel("z/b", "B")], models);
    }

    /// <summary>Etiketsiz, fiyatsız ve yinelenen uç nokta atlanır; sağlayıcı adı yoksa etiket kullanılır.</summary>
    [Fact]
    public async Task Uc_nokta_listesi_ayiklanir()
    {
        _handler.EndpointsJson = """
            {"data":{"endpoints":[
             {"quantization":"fp8","pricing":{}},
             {"tag":"fiyatsiz"},
             {"tag":"p/1","provider_name":"Bir","pricing":{"prompt":"1","completion":"2"}},
             {"tag":"p/1","provider_name":"Kopya","pricing":{}},
             {"tag":"p/2","pricing":{}}]}}
            """;

        IReadOnlyList<EndpointCapabilities> endpoints = await Client().ListEndpointsAsync("m/x", default);

        Assert.Equal([("p/1", "Bir"), ("p/2", "p/2")], endpoints.Select(e => (e.Tag, e.ProviderName)));
        Assert.Equal(1m, endpoints[0].PromptPrice);
    }

    /// <summary>İstek yolunu değiştirebilecek kimlikle katalog çağrılmaz.</summary>
    [Fact]
    public async Task Gecersiz_kimlikle_istek_yok()
    {
        Assert.Empty(await Client().ListEndpointsAsync("../models", default));
        Assert.Null(await Client().FindAsync("m/x?y", "p", default));
        Assert.Empty(_handler.Requests);
    }

    /// <summary>Aranan uç nokta, başka bir bozuk kayıttan etkilenmeden bulunur.</summary>
    [Fact]
    public async Task Aranan_uc_nokta_bulunur()
    {
        _handler.EndpointsJson = """{"data":{"endpoints":[{"tag":"bozuk"},{"tag":"p/1","pricing":{}}]}}""";

        Assert.Equal("p/1", (await Client().FindAsync("m/x", "p/1", default))!.Tag);
    }

    /// <summary>Sahte ağ üzerinde katalog istemcisi.</summary>
    private OpenRouterCatalogClient Client() => new(new HttpClient(_handler));
}
