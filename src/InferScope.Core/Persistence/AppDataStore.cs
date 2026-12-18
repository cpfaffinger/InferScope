using System.Text.Json;
using InferScope.Core.Models;
using InferScope.Core.Testing;

namespace InferScope.Core.Persistence;

/// <summary>User preferences.</summary>
public sealed class AppSettings
{
    public string Theme { get; set; } = "Dark";

    public int DefaultConcurrency { get; set; } = 4;

    public int DefaultTimeoutSeconds { get; set; } = 120;

    public bool PersistRunHistory { get; set; } = true;

    public int MaxRunHistory { get; set; } = 50;

    public List<string> SelectedModelKeys { get; set; } = [];

    public PromptDefinition? DraftPrompt { get; set; }

    public List<AssertionDefinition> DraftExpectations { get; set; } = [];

    public double CardWidth { get; set; } = 420;
}

/// <summary>Reads and writes InferScope's local files (atomically, API keys protected).</summary>
public sealed class AppDataStore
{
    private const string ProfilesFile = "profiles.json";
    private const string PromptsFile = "prompts.json";
    private const string SuitesFile = "suites.json";
    private const string SettingsFile = "settings.json";
    private const string ModelCacheFile = "models.cache.json";
    private const string RunsFolder = "runs";
    private const string SuiteRunsFolder = "suite-runs";

    private readonly SecretResolver secrets;

    public AppDataStore(string rootDirectory, SecretResolver secrets)
    {
        RootDirectory = rootDirectory;
        this.secrets = secrets;
        Directory.CreateDirectory(rootDirectory);
    }

    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "InferScope");

    public string RootDirectory { get; }

    /// <summary>Warnings collected while loading (e.g. keys that could not be decrypted).</summary>
    public List<string> Warnings { get; } = [];

    public List<VendorProfile> LoadProfiles()
    {
        var profiles = Read<List<VendorProfile>>(ProfilesFile) ?? [];
        foreach (var profile in profiles)
        {
            var stored = profile.ApiKey;
            profile.ApiKey = secrets.DecodeFromStorage(stored);
            if (stored is not null && profile.ApiKey is null)
            {
                Warnings.Add($"The API key of '{profile.Name}' could not be decrypted (different Windows user or machine). Please re-enter it.");
            }

            profile.Headers = new Dictionary<string, string>(profile.Headers ?? [], StringComparer.OrdinalIgnoreCase);
            profile.Upgrade();
        }

        return profiles;
    }

    public void SaveProfiles(IEnumerable<VendorProfile> profiles)
    {
        var encoded = profiles.Select(p =>
        {
            var clone = p.Clone();
            clone.ApiKey = secrets.EncodeForStorage(p.ApiKey);
            return clone;
        }).ToList();
        Write(ProfilesFile, encoded);
    }

    public List<PromptDefinition> LoadPrompts() => Read<List<PromptDefinition>>(PromptsFile) ?? [];

    public void SavePrompts(IEnumerable<PromptDefinition> prompts) => Write(PromptsFile, prompts.ToList());

    public List<TestSuite> LoadSuites() => Read<List<TestSuite>>(SuitesFile) ?? [];

    public void SaveSuites(IEnumerable<TestSuite> suites) => Write(SuitesFile, suites.ToList());

    public AppSettings LoadSettings() => Read<AppSettings>(SettingsFile) ?? new AppSettings();

    public void SaveSettings(AppSettings settings) => Write(SettingsFile, settings);

    public List<ModelInfo> LoadModelCache() => Read<List<ModelInfo>>(ModelCacheFile) ?? [];

    public void SaveModelCache(IEnumerable<ModelInfo> models) => Write(ModelCacheFile, models.ToList());

    public void SaveRun(RunSession session, int maxHistory)
    {
        Write(Path.Combine(RunsFolder, $"{session.StartedAt:yyyyMMdd-HHmmss}-{session.Id}.json"), session);
        Prune(RunsFolder, maxHistory);
    }

    public List<RunSession> LoadRuns() => LoadFolder<RunSession>(RunsFolder);

    public void DeleteRun(string runId) => DeleteFromFolder(RunsFolder, runId);

    public void SaveSuiteRun(SuiteRunResult run, int maxHistory)
    {
        Write(Path.Combine(SuiteRunsFolder, $"{run.StartedAt:yyyyMMdd-HHmmss}-{run.Id}.json"), run);
        Prune(SuiteRunsFolder, maxHistory);
    }

    public List<SuiteRunResult> LoadSuiteRuns() => LoadFolder<SuiteRunResult>(SuiteRunsFolder);

    private List<T> LoadFolder<T>(string folder)
    {
        var dir = Path.Combine(RootDirectory, folder);
        if (!Directory.Exists(dir))
        {
            return [];
        }

        var list = new List<T>();
        foreach (var file in Directory.GetFiles(dir, "*.json").OrderByDescending(f => f, StringComparer.Ordinal))
        {
            var item = Read<T>(Path.Combine(folder, Path.GetFileName(file)));
            if (item is not null)
            {
                list.Add(item);
            }
        }

        return list;
    }

    private void DeleteFromFolder(string folder, string id)
    {
        var dir = Path.Combine(RootDirectory, folder);
        if (!Directory.Exists(dir))
        {
            return;
        }

        foreach (var file in Directory.GetFiles(dir, $"*-{id}.json"))
        {
            File.Delete(file);
        }
    }

    private void Prune(string folder, int max)
    {
        var dir = Path.Combine(RootDirectory, folder);
        if (max <= 0 || !Directory.Exists(dir))
        {
            return;
        }

        foreach (var file in Directory.GetFiles(dir, "*.json").OrderByDescending(f => f, StringComparer.Ordinal).Skip(max))
        {
            File.Delete(file);
        }
    }

    private T? Read<T>(string relativePath)
    {
        var path = Path.Combine(RootDirectory, relativePath);
        if (!File.Exists(path))
        {
            return default;
        }

        try
        {
            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize<T>(stream, JsonDefaults.Options);
        }
        catch (JsonException ex)
        {
            Warnings.Add($"Could not read {relativePath}: {ex.Message}");
            var backup = path + ".corrupt";
            File.Copy(path, backup, overwrite: true);
            return default;
        }
    }

    private void Write<T>(string relativePath, T value)
    {
        var path = Path.Combine(RootDirectory, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        using (var stream = File.Create(temp))
        {
            JsonSerializer.Serialize(stream, value, JsonDefaults.Options);
        }

        File.Move(temp, path, overwrite: true);
    }
}
