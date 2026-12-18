using InferScope.Core.Models;

namespace InferScope.Core.Execution;

/// <summary>Estimates the cost of an execution.</summary>
public static class CostEstimator
{
    /// <summary>Vendor-reported cost wins; otherwise catalog price × tokens; null when unknown.</summary>
    public static decimal? Estimate(ModelInfo? model, ExecutionResult result)
    {
        if (result.ReportedCostUsd is { } reported)
        {
            return reported;
        }

        if (model is null || (model.InputPricePerMTok is null && model.OutputPricePerMTok is null))
        {
            return null;
        }

        var input = result.Usage.InputTokens;
        var output = result.Usage.OutputTokens;
        if (input is null && output is null)
        {
            return null;
        }

        var cost = ((input ?? 0) * (model.InputPricePerMTok ?? 0m) / 1_000_000m) +
                   ((output ?? 0) * (model.OutputPricePerMTok ?? 0m) / 1_000_000m);
        return decimal.Round(cost, 8);
    }
}
