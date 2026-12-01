using NSubstitute;
using PayShield.Api.Contracts;
using PayShield.Api.Infrastructure;
using PayShield.Api.Repositories;
using PayShield.Api.Services;

namespace PayShield.Api.Tests;

public class TransactionServiceTests
{
    private readonly ITransactionRepository _transactions = Substitute.For<ITransactionRepository>();
    private readonly IFailedTransactionRepository _failed = Substitute.For<IFailedTransactionRepository>();
    private readonly TransactionService _sut;

    public TransactionServiceTests() =>
        _sut = new TransactionService(_transactions, _failed, Log.For<TransactionService>());

    private static TransactionListQuery Query(string? hash = null, string? masked = null, int page = 1, int size = 20) =>
        new(null, null, hash, masked, page, size);

    [Fact]
    public async Task ListAsync_NormalizaFiltrosYCalculaOffset()
    {
        var hash = new string('A', 64);
        _transactions.ListAsync(default!, 0, 0).ReturnsForAnyArgs(Array.Empty<TransactionDto>());
        _transactions.CountAsync(default!).ReturnsForAnyArgs(0L);

        var result = await _sut.ListAsync(Query(hash: $" {hash} ", masked: " 453201******8899 ", page: 3, size: 10));

        await _transactions.Received(1).ListAsync(
            Arg.Is<TransactionListQuery>(q => q.PanHash == new string('a', 64) && q.MaskedPan == "453201******8899"),
            20, 10, Arg.Any<CancellationToken>());
        Assert.Equal(3, result.Page);
        Assert.Equal(10, result.PageSize);
    }

    [Fact]
    public async Task ListAsync_FiltrosEnBlanco_SeTratanComoNulos()
    {
        _transactions.ListAsync(default!, 0, 0).ReturnsForAnyArgs(Array.Empty<TransactionDto>());

        await _sut.ListAsync(Query(hash: "  ", masked: ""));

        await _transactions.Received(1).ListAsync(
            Arg.Is<TransactionListQuery>(q => q.PanHash == null && q.MaskedPan == null),
            0, 20, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ListAsync_DevuelveItemsYTotal()
    {
        var items = new[] { new TransactionDto(1, 1, 1, "Comercio", "453201******8899", 10m, 1m, 9m, "DOP", DateTime.UtcNow) };
        _transactions.ListAsync(default!, 0, 0).ReturnsForAnyArgs(items);
        _transactions.CountAsync(default!).ReturnsForAnyArgs(42L);

        var result = await _sut.ListAsync(Query());

        Assert.Same(items, result.Items);
        Assert.Equal(42, result.TotalCount);
    }

    [Fact]
    public async Task ListAsync_FiltrosInvalidos_LanzaValidacionSinConsultarBd()
    {
        var ex = await Assert.ThrowsAsync<RequestValidationException>(
            () => _sut.ListAsync(Query(hash: "xyz", masked: "4532010000008899", page: 0)));

        Assert.Contains("panHash", ex.Errors.Keys);
        Assert.Contains("maskedPan", ex.Errors.Keys);
        Assert.Contains("page", ex.Errors.Keys);
        await _transactions.DidNotReceiveWithAnyArgs().ListAsync(default!, 0, 0);
    }

    [Fact]
    public async Task ListFailedAsync_UsaPaginacionYFiltroDeLote()
    {
        _failed.ListPendingAsync(null, 0, 0).ReturnsForAnyArgs(Array.Empty<FailedTransactionDto>());
        _failed.CountPendingAsync(null).ReturnsForAnyArgs(7L);

        var result = await _sut.ListFailedAsync(new FailedListQuery(4, 2, 50));

        await _failed.Received(1).ListPendingAsync(4, 50, 50, Arg.Any<CancellationToken>());
        Assert.Equal(7, result.TotalCount);
    }

    [Fact]
    public async Task ListFailedAsync_PaginaInvalida_Lanza() =>
        await Assert.ThrowsAsync<RequestValidationException>(
            () => _sut.ListFailedAsync(new FailedListQuery(null, 1, 500)));
}

public class BatchListTests
{
    private readonly IBatchRepository _batches = Substitute.For<IBatchRepository>();
    private readonly BatchService _sut;

    public BatchListTests() =>
        _sut = new BatchService(
            _batches, Substitute.For<IAuditRepository>(), new FakeDbSession(), new FakeUser(),
            new FakeCorrelation(Guid.NewGuid()), Log.For<BatchService>());

    [Fact]
    public async Task ListAsync_ConvierteFechasARangoUtcSemiabierto()
    {
        _batches.ListAsync(null, null, null, 0, 0).ReturnsForAnyArgs(Array.Empty<BatchDto>());

        await _sut.ListAsync(new BatchListQuery(new DateOnly(2025, 3, 1), new DateOnly(2025, 3, 31), "Pending"));

        await _batches.Received(1).ListAsync(
            new DateTime(2025, 3, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2025, 4, 1, 0, 0, 0, DateTimeKind.Utc),
            "Pending", 0, 20, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ListAsync_EstadoDesconocido_Lanza()
    {
        var ex = await Assert.ThrowsAsync<RequestValidationException>(
            () => _sut.ListAsync(new BatchListQuery(null, null, "Foo")));
        Assert.Contains("status", ex.Errors.Keys);
    }

    [Fact]
    public async Task ListAsync_FechaInicialPosteriorALaFinal_Lanza()
    {
        var ex = await Assert.ThrowsAsync<RequestValidationException>(
            () => _sut.ListAsync(new BatchListQuery(new DateOnly(2025, 3, 2), new DateOnly(2025, 3, 1), null)));
        Assert.Contains("from", ex.Errors.Keys);
    }
}

public class BatchApproveTests
{
    private readonly IBatchRepository _batches = Substitute.For<IBatchRepository>();
    private readonly IAuditRepository _audit = Substitute.For<IAuditRepository>();
    private readonly FakeDbSession _session = new();
    private readonly Guid _correlationId = Guid.NewGuid();
    private readonly BatchService _sut;

    public BatchApproveTests() =>
        _sut = new BatchService(
            _batches, _audit, _session, new FakeUser("ana"), new FakeCorrelation(_correlationId), Log.For<BatchService>());

    private static BatchDto Dto(string status) => new(4, DateTime.UtcNow, 1, 1m, 0m, status);

    [Fact]
    public async Task ApproveAsync_LotePending_CambiaEstadoYAudita()
    {
        _batches.LockByIdAsync(4).ReturnsForAnyArgs(new Models.BatchLockRow(4, "Pending"));
        _batches.SetStatusAsync(4, "Approved", "ana").ReturnsForAnyArgs(Dto("Approved"));

        var result = await _sut.ApproveAsync(4);

        Assert.Equal("Approved", result.Status);
        Assert.Equal(1, _session.TransactionsStarted);
        await _audit.Received(1).AddAsync(
            Arg.Is<Models.AuditEntry>(a => a.EntityName == "SettlementBatch" && a.EntityId == "4" && a.Action == "BatchApproved"),
            _correlationId, "ana", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ApproveAsync_LoteInexistente_LanzaNotFound()
    {
        _batches.LockByIdAsync(9).ReturnsForAnyArgs((Models.BatchLockRow?)null);

        await Assert.ThrowsAsync<NotFoundException>(() => _sut.ApproveAsync(9));
        await _audit.DidNotReceiveWithAnyArgs().AddAsync(default!, default, default!);
    }

    [Theory]
    [InlineData("Approved")]
    [InlineData("Completed")]
    [InlineData("Failed")]
    public async Task ApproveAsync_LoteNoPending_LanzaConflict(string status)
    {
        _batches.LockByIdAsync(4).ReturnsForAnyArgs(new Models.BatchLockRow(4, status));

        var ex = await Assert.ThrowsAsync<ConflictException>(() => _sut.ApproveAsync(4));

        Assert.Contains(status, ex.Message);
        await _batches.DidNotReceiveWithAnyArgs().SetStatusAsync(0, default!, default!);
        await _audit.DidNotReceiveWithAnyArgs().AddAsync(default!, default, default!);
    }
}

public class DashboardAndMerchantServiceTests
{
    [Fact]
    public async Task GetKpisAsync_DevuelveLoQueEntregaElRepositorio()
    {
        var kpis = new DashboardKpisDto(100m, 5m, 0.1m, 3);
        var repo = Substitute.For<IDashboardRepository>();
        repo.GetKpisAsync(default).ReturnsForAnyArgs(kpis);

        var result = await new DashboardService(repo, Log.For<DashboardService>()).GetKpisAsync();

        Assert.Same(kpis, result);
    }

    [Fact]
    public async Task ListActiveAsync_ConsultaElDiaUtcActualCompleto()
    {
        var repo = Substitute.For<IMerchantRepository>();
        repo.ListActiveWithVolumeAsync(default, default).ReturnsForAnyArgs(Array.Empty<MerchantDto>());
        var clock = new FixedTimeProvider(new DateTimeOffset(2025, 3, 1, 15, 30, 0, TimeSpan.Zero));

        await new MerchantService(repo, clock, Log.For<MerchantService>()).ListActiveAsync();

        await repo.Received(1).ListActiveWithVolumeAsync(
            new DateTime(2025, 3, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2025, 3, 2, 0, 0, 0, DateTimeKind.Utc),
            Arg.Any<CancellationToken>());
    }
}
