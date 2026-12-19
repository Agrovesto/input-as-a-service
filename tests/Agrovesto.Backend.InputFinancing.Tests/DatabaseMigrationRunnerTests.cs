using Agrovesto.Backend.API.Hosting;
using Microsoft.Extensions.Logging;
using Moq;

namespace Agrovesto.Backend.InputFinancing.Tests;

public sealed class DatabaseMigrationRunnerTests
{
    [Fact]
    public void TryGetDatabaseMigrationArguments_ReturnsFalseAndPreservesOrdinaryArgs()
    {
        string[] args = ["--environment=Staging", "--urls=http://0.0.0.0:5013"];

        var isMigrationCommand = NomaosMicroserviceHost.TryGetDatabaseMigrationArguments(
            args,
            out var applicationArgs);

        Assert.False(isMigrationCommand);
        Assert.Same(args, applicationArgs);
    }

    [Fact]
    public void TryGetDatabaseMigrationArguments_IsCaseInsensitiveAndRemovesTheMigrationSwitch()
    {
        string[] args =
        [
            "--environment=Staging",
            "--MIGRATE-DATABASE",
            "--urls=http://0.0.0.0:5013",
            "--migrate-database"
        ];

        var isMigrationCommand = NomaosMicroserviceHost.TryGetDatabaseMigrationArguments(
            args,
            out var applicationArgs);

        Assert.True(isMigrationCommand);
        Assert.Equal(
            ["--environment=Staging", "--urls=http://0.0.0.0:5013"],
            applicationArgs);
    }

    [Fact]
    public void TryGetDatabaseMigrationArguments_RejectsNullArgs()
    {
        Assert.Throws<ArgumentNullException>(() =>
            NomaosMicroserviceHost.TryGetDatabaseMigrationArguments(null!, out _));
    }

    [Fact]
    public async Task ApplyDatabaseMigrationsAsync_RejectsInvalidArgumentsBeforeBuildingTheHost()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            NomaosMicroserviceHost.ApplyDatabaseMigrationsAsync(
                null!,
                "input-financing",
                []));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            NomaosMicroserviceHost.ApplyDatabaseMigrationsAsync(
                [],
                " ",
                []));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            NomaosMicroserviceHost.ApplyDatabaseMigrationsAsync(
                [],
                "input-financing",
                null!));
    }

    [Fact]
    public async Task ApplyPendingDatabaseMigrationsAsync_DoesNotRunMigrationWhenNothingIsPending()
    {
        var pendingCalls = 0;
        var migrationCalls = 0;
        var logger = new Mock<ILogger>();
        logger.Setup(x => x.IsEnabled(LogLevel.Information)).Returns(false);

        Task<IEnumerable<string>> GetPending(CancellationToken _) 
        {
            pendingCalls++;
            return Task.FromResult<IEnumerable<string>>(Array.Empty<string>());
        }

        Task Migrate(CancellationToken _)
        {
            migrationCalls++;
            return Task.CompletedTask;
        }

        await NomaosMicroserviceHost.ApplyPendingDatabaseMigrationsAsync(
            GetPending,
            Migrate,
            logger.Object,
            "input-financing");

        Assert.Equal(1, pendingCalls);
        Assert.Equal(0, migrationCalls);
        logger.Verify(x => x.IsEnabled(LogLevel.Information), Times.Once);
    }

    [Fact]
    public async Task ApplyPendingDatabaseMigrationsAsync_AppliesPendingMigrationsAndVerifiesTheResult()
    {
        var pendingResults = new Queue<IEnumerable<string>>();
        pendingResults.Enqueue(["20260601140935_added_outbox_message"]);
        pendingResults.Enqueue(Array.Empty<string>());

        var pendingCalls = 0;
        var migrationCalls = 0;
        var logger = new Mock<ILogger>();
        logger.Setup(x => x.IsEnabled(LogLevel.Information)).Returns(true);

        Task<IEnumerable<string>> GetPending(CancellationToken _)
        {
            pendingCalls++;
            return Task.FromResult(pendingResults.Dequeue());
        }

        Task Migrate(CancellationToken _)
        {
            migrationCalls++;
            return Task.CompletedTask;
        }

        await NomaosMicroserviceHost.ApplyPendingDatabaseMigrationsAsync(
            GetPending,
            Migrate,
            logger.Object,
            "input-financing");

        Assert.Equal(2, pendingCalls);
        Assert.Equal(1, migrationCalls);
        logger.Verify(x => x.IsEnabled(LogLevel.Information), Times.Exactly(3));
    }

    [Fact]
    public async Task ApplyPendingDatabaseMigrationsAsync_FailsWhenMigrationsRemainAfterApply()
    {
        var pendingResults = new Queue<IEnumerable<string>>();
        pendingResults.Enqueue(["20260601140935_added_outbox_message"]);
        pendingResults.Enqueue(["20260601140935_added_outbox_message"]);

        var migrationCalls = 0;
        var logger = new Mock<ILogger>();
        logger.Setup(x => x.IsEnabled(LogLevel.Information)).Returns(false);

        Task<IEnumerable<string>> GetPending(CancellationToken _) =>
            Task.FromResult(pendingResults.Dequeue());

        Task Migrate(CancellationToken _)
        {
            migrationCalls++;
            return Task.CompletedTask;
        }

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            NomaosMicroserviceHost.ApplyPendingDatabaseMigrationsAsync(
                GetPending,
                Migrate,
                logger.Object,
                "input-financing"));

        Assert.Contains("1 pending database migration", exception.Message);
        Assert.Equal(1, migrationCalls);
    }

    [Fact]
    public async Task ApplyPendingDatabaseMigrationsAsync_RejectsNullDependenciesAndBlankServiceName()
    {
        var logger = new Mock<ILogger>().Object;
        Func<CancellationToken, Task<IEnumerable<string>>> getPending = _ =>
            Task.FromResult<IEnumerable<string>>(Array.Empty<string>());
        Func<CancellationToken, Task> migrate = _ => Task.CompletedTask;

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            NomaosMicroserviceHost.ApplyPendingDatabaseMigrationsAsync(
                null!, migrate, logger, "input-financing"));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            NomaosMicroserviceHost.ApplyPendingDatabaseMigrationsAsync(
                getPending, null!, logger, "input-financing"));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            NomaosMicroserviceHost.ApplyPendingDatabaseMigrationsAsync(
                getPending, migrate, null!, "input-financing"));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            NomaosMicroserviceHost.ApplyPendingDatabaseMigrationsAsync(
                getPending, migrate, logger, " "));
    }
}
