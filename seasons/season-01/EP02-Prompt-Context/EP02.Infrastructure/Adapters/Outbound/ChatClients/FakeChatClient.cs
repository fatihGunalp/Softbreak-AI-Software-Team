using Microsoft.Extensions.AI;

namespace EP02.Infrastructure.Adapters.Outbound.ChatClients;

/// <summary>
/// Gerçek model çağrısı yapmadan MAF ile
/// model iletişimini simüle eder.
/// </summary>
public sealed class FakeChatClient : IChatClient
{
    /// <summary>
    /// Mesajları alır ve bütün cevabı döndürür.
    /// </summary>
    /// <param name="messages"></param>
    /// <param name="options"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public Task<ChatResponse> GetResponseAsync(
    IEnumerable<ChatMessage> messages,
    ChatOptions? options = null,
    CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        List<ChatMessage> messageList = messages.ToList();

        Console.WriteLine("\n--- MAF İLETİŞİM DENETİMİ ---");

        Console.WriteLine("\nSistem Talimatı:");
        Console.WriteLine(options?.Instructions);

        Console.WriteLine($"\nMesaj Sayısı: {messageList.Count}");

        foreach (ChatMessage message in messageList)
        {
            Console.WriteLine($"\nRol: {message.Role}");
            Console.WriteLine($"İçerik: {message.Text}");
        }

        Console.WriteLine("\n--- DENETİM SONU ---");

        ChatMessage responseMessage = new(
            ChatRole.Assistant,
            "Mesajınız alındı.");

        ChatResponse response = new(responseMessage);

        return Task.FromResult(response);
    }

    /// <summary>
    /// Parça parça cevap üretir.
    /// </summary>
    /// <param name="messages"></param>
    /// <param name="options"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    /// <exception cref="NotSupportedException"></exception>
    public IAsyncEnumerable<ChatResponseUpdate>
        GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException(
            "Akışlı cevap desteklenmiyor.");
    }

    /// <summary>
    /// Desteklenen servislerin keşfedilmesini sağlar.
    /// </summary>
    /// <param name="serviceType"></param>
    /// <param name="serviceKey"></param>
    /// <returns></returns>
    public object? GetService(
        Type serviceType,
        object? serviceKey = null)
    {
        return serviceKey is null &&
               serviceType.IsInstanceOfType(this)
            ? this
            : null;
    }

    /// <summary>
    /// Kullanılan kaynakların serbest bırakılmasını sağlar.
    /// </summary>
    public void Dispose()
    {
    }
}