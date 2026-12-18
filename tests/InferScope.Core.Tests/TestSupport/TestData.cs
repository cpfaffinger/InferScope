using InferScope.Core.Models;
using InferScope.Core.Persistence;

namespace InferScope.Core.Tests.TestSupport;

internal static class TestData
{
    public const string ApiKey = "sk-test-1234567890abcdef";

    public const string BaseUrl = "https://api.test.local/v1";

    public static VendorProfile Profile(ApiStyle style = ApiStyle.OpenAICompatible, string id = "p1", string name = "TestVendor") => new()
    {
        Id = id,
        Name = name,
        ApiStyle = style,
        BaseUrl = BaseUrl,
        ApiKey = ApiKey,
    };

    public static ModelInfo Model(string id, ModelCapability caps = ModelCapability.Chat, VendorProfile? profile = null) => new()
    {
        ProfileId = profile?.Id ?? "p1",
        ProfileName = profile?.Name ?? "TestVendor",
        Id = id,
        Capabilities = caps,
    };

    public static SecretResolver Secrets(Func<string, string?>? env = null) => new(new Base64SecretProtector(), env ?? (_ => null));

    public static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    public static string ChatJson(string content, int promptTokens = 10, int completionTokens = 5) =>
        $$$"""
        {"id":"chatcmpl-1","object":"chat.completion","choices":[{"index":0,"finish_reason":"stop","message":{"role":"assistant","content":{{{System.Text.Json.JsonSerializer.Serialize(content)}}}}}],
         "usage":{"prompt_tokens":{{{promptTokens}}},"completion_tokens":{{{completionTokens}}},"total_tokens":{{{promptTokens + completionTokens}}}}}
        """;

    public static ExecutionResult Result(string? text, ResultStatus status = ResultStatus.Succeeded) => new()
    {
        ProfileId = "p1",
        ProfileName = "TestVendor",
        ModelId = "m1",
        Status = status,
        Text = text,
    };
}

/// <summary>A temporary directory removed on dispose.</summary>
public sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "InferScope.Core.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name, byte[] content)
    {
        var path = System.IO.Path.Combine(Path, name);
        System.IO.File.WriteAllBytes(path, content);
        return path;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Synchronous progress sink (unlike <see cref="Progress{T}"/> it does not post to a sync context).</summary>
public sealed class SyncProgress<T> : IProgress<T>
{
    private readonly Action<T>? onReport;
    private readonly List<T> items = [];

    public SyncProgress(Action<T>? onReport = null)
    {
        this.onReport = onReport;
    }

    public IReadOnlyList<T> Items
    {
        get
        {
            lock (items)
            {
                return items.ToList();
            }
        }
    }

    public void Report(T value)
    {
        lock (items)
        {
            items.Add(value);
            onReport?.Invoke(value);
        }
    }
}
