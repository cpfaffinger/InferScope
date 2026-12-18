using System.Globalization;
using System.Text.Json.Nodes;
using InferScope.Core.Models;
using InferScope.Core.Util;

namespace InferScope.Core.Providers;

/// <summary>Asynchronous video generation: submit a job, poll it, download the result.</summary>
public sealed partial class OpenAICompatibleAdapter
{
    internal const string DefaultVideoPath = "videos";

    /// <summary>Waits between polls; replaced by tests.</summary>
    internal Func<TimeSpan, CancellationToken, Task> PollDelay { get; set; } = Task.Delay;

    /// <summary>Back-off between status polls: 2 s, 3 s, 5 s, then every 8 s.</summary>
    internal static TimeSpan PollInterval(int attempt) => TimeSpan.FromSeconds(attempt switch
    {
        0 => 2,
        1 => 3,
        2 => 5,
        _ => 8,
    });

    internal static JsonObject BuildVideoBody(ModelInfo model, PromptDefinition prompt)
    {
        var body = new JsonObject { ["model"] = model.Id, ["prompt"] = prompt.UserPrompt };
        if (prompt.VideoDurationSeconds is > 0 and var seconds)
        {
            body["duration"] = seconds;
        }

        if (!string.IsNullOrWhiteSpace(prompt.VideoResolution))
        {
            body["resolution"] = prompt.VideoResolution.Trim();
        }

        if (!string.IsNullOrWhiteSpace(prompt.VideoAspectRatio))
        {
            body["aspect_ratio"] = prompt.VideoAspectRatio.Trim();
        }

        if (prompt.VideoGenerateAudio is { } audio)
        {
            body["generate_audio"] = audio;
        }

        if (prompt.VideoMaxCostUsd is > 0 and var maxCost)
        {
            body["max_cost"] = maxCost;
        }

        ProviderSupport.ApplyExtraBody(body, prompt);
        return body;
    }

    private async Task VideoAsync(VendorProfile profile, ModelInfo model, PromptDefinition prompt, ExecutionResult result, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(prompt.UserPrompt))
        {
            throw new ProviderException("Video generation needs a prompt.");
        }

        var path = string.IsNullOrWhiteSpace(profile.VideoGenerationPath) ? DefaultVideoPath : profile.VideoGenerationPath.Trim().Trim('/');
        var created = await PostJsonAsync(profile, path, BuildVideoBody(model, prompt), result, ct).ConfigureAwait(false);
        var job = VideoJob.Parse(created.BodyText);
        if (job.Id is null && !job.IsTerminal)
        {
            throw new ProviderException("The video job response contained no job id.");
        }

        Publish(result, job);
        var cancelUrl = ResolveUrl(profile.BaseUrl, job.CancelUrl);
        var pollUrl = ResolveUrl(profile.BaseUrl, job.PollUrl) ?? UrlBuilder.Combine(profile.BaseUrl, $"{path}/{Uri.EscapeDataString(job.Id ?? string.Empty)}");
        try
        {
            for (var attempt = 0; !job.IsTerminal; attempt++)
            {
                await PollDelay(PollInterval(attempt), ct).ConfigureAwait(false);
                using var request = CreateVendorRequest(HttpMethod.Get, profile, pollUrl);
                var response = await HttpCapture.SendAsync(http, request, null, result.Exchanges, ct).ConfigureAwait(false);
                if (!response.IsSuccess)
                {
                    throw new ProviderException($"Polling the video job failed: {ProviderSupport.ExtractError(response)}", response.Exchange.StatusCode);
                }

                job = VideoJob.Parse(response.BodyText);
                cancelUrl ??= ResolveUrl(profile.BaseUrl, job.CancelUrl);
                Publish(result, job);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Cancel, timeout or any polling failure: stop the (billed) job at the vendor, best effort.
            await TryCancelAsync(profile, cancelUrl, result).ConfigureAwait(false);
            throw;
        }

        if (job.CostUsd is { } cost)
        {
            result.ReportedCostUsd = cost;
        }

        if (job.State != VideoJobState.Completed)
        {
            throw new ProviderException(job.Error is { Length: > 0 } error
                ? $"Video job {job.Status}: {error}"
                : $"Video job ended with status '{job.Status}'.");
        }

        var output = job.Outputs.FirstOrDefault()
            ?? new VideoOutput(UrlBuilder.Combine(profile.BaseUrl, $"{path}/{Uri.EscapeDataString(job.Id ?? string.Empty)}/content"), null, null, null, null, null);
        var video = await FetchVideoAsync(profile, output, result, ct).ConfigureAwait(false);
        result.Video = video;
        result.FinishReason = job.Status;
        result.Text = DescribeVideo(video, job.Outputs.Count);
    }

    /// <summary>
    /// Makes a vendor URL absolute: MartLLM returns origin-relative paths (<c>/v1/video/generations/{id}</c>),
    /// others return full URLs. Paths without a leading slash are taken relative to the base URL.
    /// </summary>
    internal static string? ResolveUrl(string baseUrl, string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        url = url.Trim();
        if (UrlBuilder.IsValidHttpUrl(url))
        {
            return url;
        }

        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri))
        {
            return url;
        }

        return url.StartsWith('/') ? new Uri(baseUri, url).ToString() : UrlBuilder.Combine(baseUrl, url);
    }

    private static void Publish(ExecutionResult result, VideoJob job)
    {
        result.JobId ??= job.Id;
        result.JobExpectedSeconds = job.ExpectedSeconds ?? result.JobExpectedSeconds;
        result.JobStatus = job.Status ?? job.State.ToString().ToLowerInvariant();
        result.JobProgress = job.State == VideoJobState.Completed ? 1d : job.Progress ?? result.JobProgress;
        result.JobUpdated?.Invoke();
    }

    private async Task<MediaArtifact> FetchVideoAsync(VendorProfile profile, VideoOutput output, ExecutionResult result, CancellationToken ct)
    {
        var artifact = new MediaArtifact
        {
            MimeType = output.ContentType ?? "video/mp4",
            Width = output.Width,
            Height = output.Height,
            DurationSeconds = output.DurationSeconds,
        };
        if (output.Base64 is { } inline)
        {
            var parsed = ProviderSupport.FromDataUriOrUrl(inline.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? inline : $"data:{artifact.MimeType};base64,{inline}", artifact.MimeType)!;
            artifact.MimeType = parsed.MimeType;
            artifact.Base64Data = parsed.Base64Data;
            return artifact;
        }

        artifact.Url = ResolveUrl(profile.BaseUrl, output.Url);
        if (!UrlBuilder.IsValidHttpUrl(artifact.Url))
        {
            throw new ProviderException($"The video job returned an unusable URL: {output.Url}");
        }

        using var request = CreateVendorRequest(HttpMethod.Get, profile, artifact.Url!);
        var response = await HttpCapture.SendAsync(http, request, null, result.Exchanges, ct).ConfigureAwait(false);
        if (!response.IsSuccess)
        {
            throw new ProviderException($"Downloading the video failed: {ProviderSupport.ExtractError(response)}", response.Exchange.StatusCode);
        }

        if (response.MediaType is { } mt && (mt.StartsWith("video/", StringComparison.OrdinalIgnoreCase) || mt.Equals("application/x-mpegurl", StringComparison.OrdinalIgnoreCase)))
        {
            artifact.MimeType = mt;
        }
        else if (response.MediaType is { } other && other.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            throw new ProviderException("The video download returned JSON instead of a video file.");
        }

        artifact.Base64Data = Convert.ToBase64String(response.Body);
        return artifact;
    }

    /// <summary>
    /// Builds a request for an absolute URL. The API key and custom headers are only attached when the URL points at the
    /// vendor's own origin, so pre-signed CDN links never receive the key.
    /// </summary>
    private HttpRequestMessage CreateVendorRequest(HttpMethod method, VendorProfile profile, string url)
    {
        var request = new HttpRequestMessage(method, url);
        if (IsSameOrigin(url, profile.BaseUrl))
        {
            ProviderSupport.SetBearer(request, secrets.Resolve(profile.ApiKey));
            ProviderSupport.ApplyCustomHeaders(request, profile);
        }

        return request;
    }

    internal static bool IsSameOrigin(string url, string baseUrl) =>
        Uri.TryCreate(url, UriKind.Absolute, out var a) &&
        Uri.TryCreate(baseUrl, UriKind.Absolute, out var b) &&
        string.Equals(a.Scheme, b.Scheme, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase) &&
        a.Port == b.Port;

    private async Task TryCancelAsync(VendorProfile profile, string? cancelUrl, ExecutionResult result)
    {
        if (!UrlBuilder.IsValidHttpUrl(cancelUrl))
        {
            return;
        }

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var request = CreateVendorRequest(HttpMethod.Delete, profile, cancelUrl!);
            await HttpCapture.SendAsync(http, request, null, result.Exchanges, cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            // Best effort only.
        }
    }

    internal static string DescribeVideo(MediaArtifact video, int outputCount)
    {
        var parts = new List<string>();
        if (video.DurationSeconds is { } seconds)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{seconds:0.#} s"));
        }

        if (video.Width is { } w && video.Height is { } h)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{w}x{h}"));
        }

        parts.Add(video.MimeType);
        parts.Add(string.Create(CultureInfo.InvariantCulture, $"{video.ByteLength / 1024d / 1024d:0.0} MB"));
        var more = outputCount > 1 ? $" ({outputCount} files returned; the first is shown)" : string.Empty;
        return $"Generated video: {string.Join(", ", parts)}{more}.";
    }
}
