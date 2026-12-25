/// <summary>
/// OPENROUTER_API_KEY ortam değişkeninin kapsam bazında okunması ve silinmesi. İşlemler dışarıdan verilir;
/// böylece testler kullanıcının gerçek ortamına dokunmaz. Machine kapsamı silinemez.
/// </summary>
internal sealed class ApiKeyEnvironment(
    Func<EnvironmentVariableTarget, string?> read, Action<EnvironmentVariableTarget> delete)
{
    public const string VariableName = "OPENROUTER_API_KEY";

    /// <summary>
    /// Gerçek ortam. User ve Machine kapsamları yalnız Windows'ta kalıcıdır; diğer sistemlerde boş okunur.
    /// </summary>
    public static readonly ApiKeyEnvironment System = new(
        target => global::System.Environment.GetEnvironmentVariable(VariableName, target),
        target => global::System.Environment.SetEnvironmentVariable(VariableName, null, target));

    /// <returns>Değer (yoksa null) ve kapsamın okunup okunamadığı.</returns>
    public (string? Value, bool Readable) Read(EnvironmentVariableTarget target)
    {
        try
        {
            string? value = read(target);
            return (string.IsNullOrWhiteSpace(value) ? null : value, true);
        }
        catch (Exception exception) when (IsAccessError(exception))
        {
            return (null, false);
        }
    }

    /// <summary>Kapsamdaki değişkeni siler ve sonucu yeniden okuyarak doğrular.</summary>
    /// <returns>Değişkenin artık bulunmadığı doğrulandıysa true.</returns>
    public bool TryDelete(EnvironmentVariableTarget target)
    {
        if (target is not (EnvironmentVariableTarget.Process or EnvironmentVariableTarget.User))
        {
            throw new ArgumentOutOfRangeException(nameof(target), "Yalnız Process ve User kapsamı silinebilir.");
        }

        try
        {
            delete(target);
        }
        catch (Exception exception) when (IsAccessError(exception))
        {
            return false;
        }

        return Read(target) is (null, true);
    }

    private static bool IsAccessError(Exception exception) =>
        exception is global::System.Security.SecurityException or UnauthorizedAccessException or IOException;
}
