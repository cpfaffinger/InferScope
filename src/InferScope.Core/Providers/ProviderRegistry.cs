using System.Reflection;
using System.Net;
using InferScope.Core.Models;
using InferScope.Core.Persistence;

namespace InferScope.Core.Providers;

/// <summary>Resolves the adapter for an <see cref="ApiStyle"/>.</summary>
public sealed class ProviderRegistry
{
    private readonly Dictionary<ApiStyle, IProviderAdapter> adapters = [];

    public ProviderRegistry(IEnumerable<IProviderAdapter> adapters)
    {
        foreach (var adapter in adapters)
        {
            this.adapters[adapter.Style] = adapter;
        }
    }

    public IReadOnlyCollection<IProviderAdapter> Adapters => adapters.Values;

    /// <summary>Creates the default registry with both built-in adapters sharing one <see cref="HttpClient"/>.</summary>
    public static ProviderRegistry CreateDefault(SecretResolver secrets, HttpMessageHandler? handler = null)
    {
        var http = new HttpClient(handler ?? CreateDefaultHandler(), disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan, // Per-request timeouts are applied with cancellation tokens.
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"InferScope/{ProductVersion} (+https://github.com/cpfaffinger/InferScope)");
        return new ProviderRegistry([new OpenAICompatibleAdapter(http, secrets), new AnthropicAdapter(http, secrets)]);
    }

    /// <summary>The product version (without build metadata), as sent in the User-Agent header.</summary>
    public static string ProductVersion { get; } =
        typeof(ProviderRegistry).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    public static HttpMessageHandler CreateDefaultHandler() => new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        MaxConnectionsPerServer = 32,
    };

    public IProviderAdapter Get(ApiStyle style) =>
        adapters.TryGetValue(style, out var adapter) ? adapter : throw new NotSupportedException($"No adapter registered for API style '{style}'.");
}
