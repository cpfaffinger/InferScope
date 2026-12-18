using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace InferScope.Core.Persistence;

/// <summary>Encrypts secrets at rest.</summary>
public interface ISecretProtector
{
    /// <summary>Scheme prefix written before the protected value, e.g. "dpapi".</summary>
    string Scheme { get; }

    string Protect(string plainText);

    string Unprotect(string protectedText);
}

/// <summary>Windows DPAPI protection bound to the current user.</summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiSecretProtector : ISecretProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("InferScope.v1");

    public string Scheme => "dpapi";

    public string Protect(string plainText) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plainText), Entropy, DataProtectionScope.CurrentUser));

    public string Unprotect(string protectedText) =>
        Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(protectedText), Entropy, DataProtectionScope.CurrentUser));
}

/// <summary>Obfuscation only (base64). Used on non-Windows platforms and in tests.</summary>
public sealed class Base64SecretProtector : ISecretProtector
{
    public string Scheme => "b64";

    public string Protect(string plainText) => Convert.ToBase64String(Encoding.UTF8.GetBytes(plainText));

    public string Unprotect(string protectedText) => Encoding.UTF8.GetString(Convert.FromBase64String(protectedText));
}

/// <summary>Encodes, decodes and resolves API key values.</summary>
/// <remarks>
/// Supported forms: plain keys, <c>env:VARIABLE</c> references (resolved at call time and stored verbatim),
/// and protected values <c>scheme:payload</c> written by an <see cref="ISecretProtector"/>.
/// </remarks>
public sealed class SecretResolver
{
    public const string EnvPrefix = "env:";

    private readonly ISecretProtector protector;
    private readonly Func<string, string?> environment;

    public SecretResolver(ISecretProtector protector, Func<string, string?>? environment = null)
    {
        this.protector = protector;
        this.environment = environment ?? Environment.GetEnvironmentVariable;
    }

    public ISecretProtector Protector => protector;

    public static SecretResolver CreateDefault() =>
        new(OperatingSystem.IsWindows() ? new DpapiSecretProtector() : new Base64SecretProtector());

    public static bool IsEnvironmentReference(string? value) =>
        value is not null && value.StartsWith(EnvPrefix, StringComparison.OrdinalIgnoreCase);

    public bool IsProtected(string? value) =>
        value is not null && value.StartsWith(protector.Scheme + ":", StringComparison.Ordinal);

    /// <summary>Returns the effective key to send on the wire.</summary>
    public string? Resolve(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (IsEnvironmentReference(value))
        {
            var name = value[EnvPrefix.Length..].Trim();
            return name.Length == 0 ? null : environment(name);
        }

        if (IsProtected(value))
        {
            return TryUnprotect(value, out var plain) ? plain : null;
        }

        return value.Trim();
    }

    /// <summary>Encodes a key for storage. Environment references and already protected values stay unchanged.</summary>
    public string? EncodeForStorage(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || IsEnvironmentReference(value) || IsProtected(value))
        {
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        return $"{protector.Scheme}:{protector.Protect(value)}";
    }

    /// <summary>Decodes a stored key into the in-memory form (plain or env reference).</summary>
    public string? DecodeFromStorage(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (IsProtected(value))
        {
            return TryUnprotect(value, out var plain) ? plain : null;
        }

        return value;
    }

    private bool TryUnprotect(string value, out string? plain)
    {
        try
        {
            plain = protector.Unprotect(value[(protector.Scheme.Length + 1)..]);
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            plain = null;
            return false;
        }
    }
}
