using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using InferScope.Core.Models;
using InferScope.Core.Persistence;
using InferScope.Core.Util;

namespace InferScope.App.ViewModels;

/// <summary>Write-through, observable wrapper for a <see cref="VendorProfile"/>.</summary>
public sealed partial class ProfileViewModel : ObservableObject
{
    public ProfileViewModel(VendorProfile model)
    {
        Model = model;
        headersText = FormatHeaders(model.Headers);
    }

    public VendorProfile Model { get; }

    public string Id => Model.Id;

    public string Name
    {
        get => Model.Name;
        set
        {
            if (Model.Name != value)
            {
                Model.Name = value;
                OnPropertyChanged();
                MarkDirty();
            }
        }
    }

    public ApiStyle ApiStyle
    {
        get => Model.ApiStyle;
        set
        {
            if (Model.ApiStyle != value)
            {
                Model.ApiStyle = value;
                OnPropertyChanged();
                MarkDirty();
            }
        }
    }

    public string BaseUrl
    {
        get => Model.BaseUrl;
        set
        {
            if (Model.BaseUrl != value)
            {
                Model.BaseUrl = value?.Trim() ?? string.Empty;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsBaseUrlValid));
                MarkDirty();
            }
        }
    }

    public bool IsBaseUrlValid => UrlBuilder.IsValidHttpUrl(Model.BaseUrl);

    public string ApiKey
    {
        get => Model.ApiKey ?? string.Empty;
        set
        {
            var v = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (Model.ApiKey != v)
            {
                Model.ApiKey = v;
                OnPropertyChanged();
                OnPropertyChanged(nameof(KeyStatus));
                MarkDirty();
            }
        }
    }

    public string KeyStatus
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Model.ApiKey))
            {
                return Preset?.RequiresApiKey == false ? "No key needed" : "No API key";
            }

            if (SecretResolver.IsEnvironmentReference(Model.ApiKey))
            {
                var name = Model.ApiKey[SecretResolver.EnvPrefix.Length..];
                return string.IsNullOrEmpty(Environment.GetEnvironmentVariable(name)) ? $"env:{name} is not set" : $"From environment ({name})";
            }

            return $"Key {Redactor.MaskSecret(Model.ApiKey)} · encrypted at rest";
        }
    }

    public string? CatalogUrl
    {
        get => Model.CatalogUrl;
        set
        {
            var v = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (Model.CatalogUrl != v)
            {
                Model.CatalogUrl = v;
                OnPropertyChanged();
                MarkDirty();
            }
        }
    }

    public string? ModelsPath
    {
        get => Model.ModelsPath;
        set
        {
            var v = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (Model.ModelsPath != v)
            {
                Model.ModelsPath = v;
                OnPropertyChanged();
                MarkDirty();
            }
        }
    }

    public string? VideoGenerationPath
    {
        get => Model.VideoGenerationPath;
        set
        {
            var v = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (Model.VideoGenerationPath != v)
            {
                Model.VideoGenerationPath = v;
                OnPropertyChanged();
                MarkDirty();
            }
        }
    }

    public bool UseMaxCompletionTokens
    {
        get => Model.UseMaxCompletionTokens;
        set
        {
            if (Model.UseMaxCompletionTokens != value)
            {
                Model.UseMaxCompletionTokens = value;
                OnPropertyChanged();
                MarkDirty();
            }
        }
    }

    public bool Enabled
    {
        get => Model.Enabled;
        set
        {
            if (Model.Enabled != value)
            {
                Model.Enabled = value;
                OnPropertyChanged();
                MarkDirty();
            }
        }
    }

    public int TimeoutSeconds
    {
        get => Model.TimeoutSeconds;
        set
        {
            var v = Math.Clamp(value, 5, 3600);
            if (Model.TimeoutSeconds != v)
            {
                Model.TimeoutSeconds = v;
                OnPropertyChanged();
                MarkDirty();
            }
        }
    }

    public string? Notes
    {
        get => Model.Notes;
        set
        {
            if (Model.Notes != value)
            {
                Model.Notes = value;
                OnPropertyChanged();
                MarkDirty();
            }
        }
    }

    private string headersText;

    /// <summary>Extra headers as "Name: value" lines.</summary>
    public string HeadersText
    {
        get => headersText;
        set
        {
            if (SetProperty(ref headersText, value))
            {
                Model.Headers = ParseHeaders(value);
                MarkDirty();
            }
        }
    }

    public VendorPreset? Preset => VendorPresets.Find(Model.PresetId);

    public string PresetName => Preset?.Name ?? "Custom";

    public string? DocsUrl => Preset?.DocsUrl;

    public string? PresetEnvVar => Preset?.ApiKeyEnvironmentVariable;

    [ObservableProperty]
    public partial int ModelCount { get; set; }

    [ObservableProperty]
    public partial bool IsDirty { get; set; }

    [ObservableProperty]
    public partial string? LastStatus { get; set; }

    [ObservableProperty]
    public partial bool? LastStatusOk { get; set; }

    private void MarkDirty() => IsDirty = true;

    internal static string FormatHeaders(IDictionary<string, string> headers)
    {
        var sb = new StringBuilder();
        foreach (var (k, v) in headers)
        {
            sb.Append(k).Append(": ").AppendLine(v);
        }

        return sb.ToString().TrimEnd();
    }

    internal static Dictionary<string, string> ParseHeaders(string? text)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in (text ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var colon = line.IndexOf(':');
            if (colon > 0)
            {
                headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
            }
        }

        return headers;
    }

    public void RaiseAll() => OnPropertyChanged(string.Empty);
}
