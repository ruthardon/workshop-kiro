using Microsoft.Extensions.Options;
using NSubstitute;
using PayShield.Api.Infrastructure;
using PayShield.Api.Models;
using PayShield.Api.Options;
using PayShield.Api.Repositories;
using PayShield.Api.Services;

namespace PayShield.Api.Tests;

public class DlqServiceTests
{
    private static readonly DateTimeOffset Now = new(2025, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTime DayStart = new(2025, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly IFailedTransactionRepository _failed = Substitute.For<IFailedTransactionRepository>();
    private readonly ITransactionRepository _transactions = Substitute.For<ITransactionRepository>();
    private readonly IBatchRepository _batches = Substitute.For<IBatchRepository>();
    private readonly IMerchantRulesRepository _merchants = Substitute.For<IMerchantRulesRepository>();
    private readonly IAuditRepository _audit = Substitute.For<IAuditRepository>();
    private readonly FakeDbSession _session = new();
    private readonly Guid _correlationId = Guid.NewGuid();

    private DlqService Create(DlqOptions? options = null) =>
        new(_failed, _transactions, _batches, _merchants, _audit, _session, new FakeUser("ana"),
            new FakeCorrelation(_correlationId), new FixedTimeProvider(Now),
            Microsoft.Extensions.Options.Options.Create(options ?? new DlqOptions { MaxRetries = 3, NonRetryableErrorCodes = ["CARD_STOLEN"] }),
            Log.For<DlqService>());

    private static FailedRow Failed(int retryCount = 0, bool resolved = false, string code = "TIMEOUT", decimal amount = 1000m) =>
        new(10, 4, 7, new string('a', 64), "453201******8899", amount, "DOP", code, retryCount, resolved);

    private void Arrange(FailedRow? failed, BatchLockRow? batch = null, MerchantRow? merchant = null, decimal volume = 0m)
    {
        _failed.LockByIdAsync(10).ReturnsForAnyArgs(failed);
        _batches.LockByIdAsync(4).ReturnsForAnyArgs(batch);
        _merchants.LockByIdAsync(7).ReturnsForAnyArgs(merchant);
        _merchants.GetVolumeAsync(7, default, default).ReturnsForAnyArgs(volume);
        _failed.RegisterRejectedRetryAsync(10, "", "").ReturnsForAnyArgs(callInfo => 1);
    }

    private static BatchLockRow OpenBatch(string status = "Pending") => new(4, status);
    private static MerchantRow ActiveMerchant(decimal rate = 0.025m, decimal limit = 5000m) => new(7, "Active", rate, limit);

    [Fact]
    public async Task RetryAsync_Exitoso_InsertaTransaccionActualizaTotalesYAudita()
    {
        Arrange(Failed(retryCount: 1), OpenBatch(), ActiveMerchant());
        _transactions.InsertAsync(default!, "").ReturnsForAnyArgs(99L);

        var result = await Create().RetryAsync(10);

        Assert.True(result.Succeeded);
        Assert.Equal(99, result.TransactionId);
        Assert.Equal(2, result.RetryCount);
        await _transactions.Received(1).InsertAsync(
            Arg.Is<NewTransaction>(t =>
                t.CommissionAmount == 25m && t.NetAmount == 975m && t.GrossAmount == 1000m &&
                t.IdempotencyKey == "DLQ-10" && t.MaskedPan == "453201******8899" && t.ProcessedAt == Now.UtcDateTime),
            "ana", Arg.Any<CancellationToken>());
        await _failed.Received(1).MarkResolvedAsync(10, "ana", Arg.Any<CancellationToken>());
        await _batches.Received(1).AddToTotalsAsync(4, 1000m, 25m, "ana", Arg.Any<CancellationToken>());
        await _audit.Received(1).AddAsync(
            Arg.Is<AuditEntry>(a => a.Action == "FailedTransactionRetried" && a.EntityId == "10"),
            _correlationId, "ana", Arg.Any<CancellationToken>());
        await _failed.DidNotReceiveWithAnyArgs().RegisterRejectedRetryAsync(0, "", "");
    }

    [Fact]
    public async Task RetryAsync_ComisionSeRedondeaA4DecimalesAlejandoseDeCero()
    {
        Arrange(Failed(amount: 10.01m), OpenBatch(), ActiveMerchant(rate: 0.00125m));
        _transactions.InsertAsync(default!, "").ReturnsForAnyArgs(1L);

        await Create().RetryAsync(10);

        // 10.01 * 0.00125 = 0.0125125 -> 0.0125
        await _transactions.Received(1).InsertAsync(
            Arg.Is<NewTransaction>(t => t.CommissionAmount == 0.0125m && t.NetAmount == 10.01m - 0.0125m),
            Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RetryAsync_RechazoInexistente_LanzaNotFound()
    {
        Arrange(null);
        await Assert.ThrowsAsync<NotFoundException>(() => Create().RetryAsync(10));
    }

    [Fact]
    public async Task RetryAsync_RechazoYaResuelto_LanzaConflict()
    {
        Arrange(Failed(resolved: true));
        await Assert.ThrowsAsync<ConflictException>(() => Create().RetryAsync(10));
    }

    [Fact]
    public async Task RetryAsync_LoteInexistente_LanzaNotFound()
    {
        Arrange(Failed(), batch: null);
        await Assert.ThrowsAsync<NotFoundException>(() => Create().RetryAsync(10));
    }

    [Fact]
    public async Task RetryAsync_InsertDuplicado_LanzaConflictSinMarcarResuelto()
    {
        Arrange(Failed(), OpenBatch(), ActiveMerchant());
        _transactions.InsertAsync(default!, "").ReturnsForAnyArgs((long?)null);

        await Assert.ThrowsAsync<ConflictException>(() => Create().RetryAsync(10));

        await _failed.DidNotReceiveWithAnyArgs().MarkResolvedAsync(0, "");
        await _batches.DidNotReceiveWithAnyArgs().AddToTotalsAsync(0, 0, 0, "");
    }

    private static (FailedRow Failed, BatchLockRow? Batch, MerchantRow? Merchant, decimal Volume) Case(string name) => name switch
    {
        "permanente" => (Failed(code: "CARD_STOLEN"), OpenBatch(), ActiveMerchant(), 0m),
        "maximo" => (Failed(retryCount: 3), OpenBatch(), ActiveMerchant(), 0m),
        "lote" => (Failed(), OpenBatch("Approved"), ActiveMerchant(), 0m),
        "sin-comercio" => (Failed(), OpenBatch(), null, 0m),
        "suspendido" => (Failed(), OpenBatch(), new MerchantRow(7, "Suspended", 0.02m, 5000m), 0m),
        "limite" => (Failed(amount: 1000m), OpenBatch(), ActiveMerchant(limit: 5000m), 4500m),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [Theory]
    [InlineData("permanente", "permanente")]
    [InlineData("maximo", "máximo de 3")]
    [InlineData("lote", "Approved")]
    [InlineData("sin-comercio", "no existe")]
    [InlineData("suspendido", "Suspended")]
    [InlineData("limite", "límite diario")]
    public async Task RetryAsync_ReglaIncumplida_RegistraReintentoRechazadoYAudita(string caseName, string reasonFragment)
    {
        var (failed, batch, merchant, volume) = Case(caseName);
        Arrange(failed, batch, merchant, volume);
        _failed.RegisterRejectedRetryAsync(10, "", "").ReturnsForAnyArgs(failed.RetryCount + 1);

        var result = await Create().RetryAsync(10);

        Assert.False(result.Succeeded);
        Assert.Null(result.TransactionId);
        Assert.Contains(reasonFragment, result.Message);
        Assert.Equal(failed.RetryCount + 1, result.RetryCount);
        await _transactions.DidNotReceiveWithAnyArgs().InsertAsync(default!, "");
        await _failed.Received(1).RegisterRejectedRetryAsync(
            10, Arg.Is<string>(d => d.StartsWith("Reintento rechazado:")), "ana", Arg.Any<CancellationToken>());
        await _audit.Received(1).AddAsync(
            Arg.Is<AuditEntry>(a => a.Action == "FailedTransactionRetryRejected"),
            _correlationId, "ana", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RetryAsync_MontoIgualAlLimiteDisponible_SeAcepta()
    {
        Arrange(Failed(amount: 500m), OpenBatch("Completed"), ActiveMerchant(limit: 5000m), volume: 4500m);
        _transactions.InsertAsync(default!, "").ReturnsForAnyArgs(5L);

        var result = await Create().RetryAsync(10);

        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task RetryAsync_ConsultaElVolumenDelDiaUtc()
    {
        Arrange(Failed(), OpenBatch(), ActiveMerchant());
        _transactions.InsertAsync(default!, "").ReturnsForAnyArgs(1L);

        await Create().RetryAsync(10);

        await _merchants.Received(1).GetVolumeAsync(7, DayStart, DayStart.AddDays(1), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RetryAsync_DetalleLargoSeTruncaA500Caracteres()
    {
        var options = new DlqOptions { MaxRetries = 3, NonRetryableErrorCodes = [new string('x', 600)] };
        Arrange(Failed(code: new string('x', 600)), OpenBatch(), ActiveMerchant());

        await Create(options).RetryAsync(10);

        await _failed.Received(1).RegisterRejectedRetryAsync(
            10, Arg.Is<string>(d => d.Length == 500), "ana", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RetryAsync_EjecutaTodoEnUnaSolaTransaccion()
    {
        Arrange(Failed(), OpenBatch(), ActiveMerchant());
        _transactions.InsertAsync(default!, "").ReturnsForAnyArgs(1L);

        await Create().RetryAsync(10);

        Assert.Equal(1, _session.TransactionsStarted);
    }
}
