using Microsoft.Extensions.Options;

namespace BatchPagos.Options;

public sealed class BatchOptions
{
    public const string SectionName = "Batch";
    public const int MinChunkSize = 25;
    public const int MaxChunkSize = 500;

    public int ChunkSize { get; init; } = 100;
    public int? MaxDegreeOfParallelism { get; init; }
    public int ChannelCapacity { get; init; } = 1000;
    public required string CsvPath { get; init; }
    public required string BatchDate { get; init; }
    public int MaxRetryAttempts { get; init; } = 3;
    public int HttpTimeoutSeconds { get; init; } = 30;
    public double MaxErrorPercent { get; init; } = 10.0;

    /// <summary>Paralelismo efectivo: el configurado, o <c>Environment.ProcessorCount * 2</c> si no se especificó.</summary>
    public int EffectiveMaxDegreeOfParallelism =>
        MaxDegreeOfParallelism ?? Environment.ProcessorCount * 2;
}

public sealed class BatchOptionsValidator : IValidateOptions<BatchOptions>
{
    public ValidateOptionsResult Validate(string? name, BatchOptions options)
    {
        var errors = new List<string>();

        if (options.ChunkSize is < BatchOptions.MinChunkSize or > BatchOptions.MaxChunkSize)
            errors.Add($"ChunkSize debe estar entre {BatchOptions.MinChunkSize} y {BatchOptions.MaxChunkSize}.");

        if (options.MaxDegreeOfParallelism is < 1)
            errors.Add("MaxDegreeOfParallelism debe ser mayor o igual a 1.");

        if (options.ChannelCapacity < 1)
            errors.Add("ChannelCapacity debe ser mayor o igual a 1.");

        if (string.IsNullOrWhiteSpace(options.CsvPath))
            errors.Add("CsvPath es obligatorio.");

        if (string.IsNullOrWhiteSpace(options.BatchDate))
            errors.Add("BatchDate es obligatorio.");

        if (options.MaxRetryAttempts < 0)
            errors.Add("MaxRetryAttempts no puede ser negativo.");

        if (options.HttpTimeoutSeconds < 1)
            errors.Add("HttpTimeoutSeconds debe ser mayor o igual a 1.");

        if (options.MaxErrorPercent is < 0 or > 100)
            errors.Add("MaxErrorPercent debe estar entre 0 y 100.");

        return errors.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(errors);
    }
}
