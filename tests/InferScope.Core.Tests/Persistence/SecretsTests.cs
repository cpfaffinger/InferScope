using System.Security.Cryptography;
using InferScope.Core.Persistence;

namespace InferScope.Core.Tests.Persistence;

public class SecretResolverTests
{
    private static readonly Dictionary<string, string> Env = new() { ["OPENAI_API_KEY"] = "sk-env-value" };

    private static SecretResolver Resolver() => new(new Base64SecretProtector(), name => Env.GetValueOrDefault(name));

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("  sk-plain  ", "sk-plain")]
    [InlineData("env:OPENAI_API_KEY", "sk-env-value")]
    [InlineData("ENV: OPENAI_API_KEY ", "sk-env-value")]
    [InlineData("env:MISSING", null)]
    [InlineData("env:", null)]
    [InlineData("b64:c2stcHJvdGVjdGVk", "sk-protected")]
    [InlineData("b64:%%%not-base64", null)]
    public void Resolve(string? stored, string? expected) => Assert.Equal(expected, Resolver().Resolve(stored));

    [Fact]
    public void EncodeForStorage()
    {
        var resolver = Resolver();

        Assert.Equal("b64:c2stcHJvdGVjdGVk", resolver.EncodeForStorage("sk-protected"));
        Assert.Equal("env:OPENAI_API_KEY", resolver.EncodeForStorage("env:OPENAI_API_KEY"));
        Assert.Equal("b64:c2stcHJvdGVjdGVk", resolver.EncodeForStorage("b64:c2stcHJvdGVjdGVk"));
        Assert.Null(resolver.EncodeForStorage(null));
        Assert.Null(resolver.EncodeForStorage("  "));
    }

    [Fact]
    public void DecodeFromStorage()
    {
        var resolver = Resolver();

        Assert.Equal("sk-protected", resolver.DecodeFromStorage("b64:c2stcHJvdGVjdGVk"));
        Assert.Equal("env:OPENAI_API_KEY", resolver.DecodeFromStorage("env:OPENAI_API_KEY"));
        Assert.Equal("legacy-plain", resolver.DecodeFromStorage("legacy-plain"));
        Assert.Null(resolver.DecodeFromStorage("b64:!!!"));
        Assert.Null(resolver.DecodeFromStorage(" "));
    }

    [Fact]
    public void RoundTrip_AndClassification()
    {
        var resolver = Resolver();
        var encoded = resolver.EncodeForStorage("sk-ünïcode-key");

        Assert.True(resolver.IsProtected(encoded));
        Assert.False(resolver.IsProtected("sk-plain"));
        Assert.False(resolver.IsProtected(null));
        Assert.Equal("sk-ünïcode-key", resolver.DecodeFromStorage(encoded));
        Assert.Equal("sk-ünïcode-key", resolver.Resolve(encoded));
        Assert.True(SecretResolver.IsEnvironmentReference("Env:X"));
        Assert.False(SecretResolver.IsEnvironmentReference("environment"));
        Assert.False(SecretResolver.IsEnvironmentReference(null));
        Assert.IsType<Base64SecretProtector>(resolver.Protector);
        Assert.Equal("b64", resolver.Protector.Scheme);
    }

    [Fact]
    public void DefaultEnvironmentLookup_UsesProcessEnvironment()
    {
        var name = "INFERSCOPE_TEST_" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(name, "from-process");
        try
        {
            Assert.Equal("from-process", new SecretResolver(new Base64SecretProtector()).Resolve($"env:{name}"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    [Fact]
    public void CreateDefault_UsesDpapiOnWindows()
    {
        var resolver = SecretResolver.CreateDefault();

        Assert.Equal(OperatingSystem.IsWindows() ? "dpapi" : "b64", resolver.Protector.Scheme);
    }

    [Fact]
    public void Dpapi_RoundTrip_AndTamperDetection()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var protector = new DpapiSecretProtector();
        var protectedText = protector.Protect("sk-dpapi-secret");

        Assert.DoesNotContain("sk-dpapi-secret", protectedText);
        Assert.Equal("sk-dpapi-secret", protector.Unprotect(protectedText));
        Assert.Equal("dpapi", protector.Scheme);

        var bytes = Convert.FromBase64String(protectedText);
        bytes[^1] ^= 0xFF;
        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(Convert.ToBase64String(bytes)));

        var resolver = new SecretResolver(protector);
        var stored = resolver.EncodeForStorage("sk-dpapi-secret")!;
        Assert.StartsWith("dpapi:", stored);
        Assert.Equal("sk-dpapi-secret", resolver.Resolve(stored));
        Assert.Null(resolver.DecodeFromStorage("dpapi:" + Convert.ToBase64String(bytes)));
    }
}
