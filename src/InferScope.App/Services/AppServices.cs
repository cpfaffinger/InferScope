using InferScope.Core.Execution;
using InferScope.Core.Persistence;
using InferScope.Core.Providers;
using InferScope.Core.Testing;

namespace InferScope.App.Services;

/// <summary>Composition root for the desktop app.</summary>
public sealed class AppServices
{
    private AppServices(SecretResolver secrets, AppDataStore store, ProviderRegistry registry)
    {
        Secrets = secrets;
        Store = store;
        Registry = registry;
        Engine = new RunEngine(registry);
        Catalog = new CatalogService(registry);
        SuiteRunner = new SuiteRunner(Engine);
        Dialogs = new DialogService();
        Workspace = new Workspace(store);
    }

    public SecretResolver Secrets { get; }

    public AppDataStore Store { get; }

    public ProviderRegistry Registry { get; }

    public RunEngine Engine { get; }

    public CatalogService Catalog { get; }

    public SuiteRunner SuiteRunner { get; }

    public DialogService Dialogs { get; }

    public Workspace Workspace { get; }

    public static AppServices Create()
    {
        var secrets = SecretResolver.CreateDefault();
        var root = Environment.GetEnvironmentVariable("INFERSCOPE_HOME") is { Length: > 0 } custom ? custom : AppDataStore.DefaultRoot;
        var store = new AppDataStore(root, secrets);
        var registry = ProviderRegistry.CreateDefault(secrets);
        return new AppServices(secrets, store, registry);
    }
}
