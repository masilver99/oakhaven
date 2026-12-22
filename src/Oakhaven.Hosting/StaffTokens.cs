using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace Oakhaven.Hosting;

public sealed class StaffTokens(IDataProtectionProvider provider)
{
    internal sealed record Reset(Guid Id, Guid Stamp);
    internal sealed record Challenge(Guid Id, Guid Stamp, Guid? Version, string? Setup, string? Destination);
    internal sealed record Factor(string Key, long Step, string[] Hashes);

    private IDataProtector Purpose<T>() => provider.CreateProtector($"Oakhaven.Staff.{typeof(T).Name}.v1");

    internal string Seal<T>(T data, TimeSpan lifetime) =>
        Purpose<T>().ToTimeLimitedDataProtector().Protect(JsonSerializer.Serialize(data), lifetime);

    internal T? Open<T>(string? token) where T : class
    {
        if (token is not { Length: > 0 and <= 8192 }) return null;
        try { return JsonSerializer.Deserialize<T>(Purpose<T>().ToTimeLimitedDataProtector().Unprotect(token)); }
        catch (Exception ex) when (ex is CryptographicException or FormatException or JsonException) { return null; }
    }

    internal string Protect(Guid id, Factor data) =>
        Purpose<Factor>().CreateProtector(id.ToString()).Protect(JsonSerializer.Serialize(data));

    internal Factor Read(Guid id, string value) =>
        JsonSerializer.Deserialize<Factor>(Purpose<Factor>().CreateProtector(id.ToString()).Unprotect(value))!;
}
