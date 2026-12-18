using InferScope.Core.Models;
using InferScope.Core.Providers;

namespace InferScope.Core.Execution;

/// <summary>Outcome of refreshing one profile's models.</summary>
public sealed record CatalogRefreshResult(VendorProfile Profile, ModelListResult Result);

/// <summary>Fetches model lists for several profiles in parallel.</summary>
public sealed class CatalogService
{
    private readonly ProviderRegistry registry;

    public CatalogService(ProviderRegistry registry)
    {
        this.registry = registry;
    }

    public async Task<ModelListResult> ListAsync(VendorProfile profile, CancellationToken cancellationToken = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(Math.Max(10, profile.TimeoutSeconds)));
        try
        {
            return await registry.Get(profile.ApiStyle).ListModelsAsync(profile, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            var result = new ModelListResult { Error = "Model listing timed out." };
            return result;
        }
    }

    public async Task<IReadOnlyList<CatalogRefreshResult>> RefreshAsync(
        IEnumerable<VendorProfile> profiles,
        IProgress<CatalogRefreshResult>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var tasks = profiles.Where(p => p.Enabled).Select(async profile =>
        {
            var result = await ListAsync(profile, cancellationToken).ConfigureAwait(false);
            var item = new CatalogRefreshResult(profile, result);
            progress?.Report(item);
            return item;
        });
        return await Task.WhenAll(tasks).ConfigureAwait(false);
    }
}
