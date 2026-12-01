namespace BatchPagos.Models;

/// <param name="Status">"OK" | "CANCELADO" | "DETENIDO_POR_UMBRAL_ERRORES"</param>
public sealed record ExecutionSummary(
    Guid CorrelationId,
    string BatchDate,
    int Read,
    int Processed,
    int Rejected,
    int Failed,
    TimeSpan Elapsed,
    double ThroughputPerSecond,
    long PeakMemoryBytes,
    string Status);
