namespace HyperManager;

using System.Net.Http.Json;
using System.Text.Json.Nodes;

using HyperManager.Contracts;
using HyperManager.Host.Application.Context;
using HyperManager.Infrastructure.Agents;
using HyperManager.Services;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

public sealed class OperationTests : IClassFixture<TestApplicationFactory>
{
    private const string HostName = "Local";

    private const string UserId = "tester";

    private readonly TestApplicationFactory factory;

    public OperationTests(TestApplicationFactory factory)
    {
        this.factory = factory;
    }

    [Fact]
    public async Task ExecutedOperationIsRecorded()
    {
        // Arrange
        var vm = CreateVm();

        // Act
        var result = await ExecuteAsync(HostName, vm, VmOperation.Start);
        var item = Assert.Single(await QueryHistoryAsync(vm.Name));

        // Assert
        Assert.True(result.Success);
        Assert.Contains(new ExecutedOperation(HostName, vm.Id, VmOperation.Start), factory.AgentClient.Executed);
        Assert.Equal(UserId, (string?)item!["userId"]);
        Assert.Equal(HostName, (string?)item["hostName"]);
        Assert.Equal(vm.Id, (string?)item["vmId"]);
        Assert.Equal("Start", (string?)item["operation"]);
        Assert.True((bool?)item["success"]);
        Assert.Null(item["message"]);
    }

    [Fact]
    public async Task FailedOperationIsRecordedWithMessage()
    {
        // Arrange
        var vm = CreateVm();
        factory.AgentClient.Failures[vm.Id] = new AgentException("invalid state");

        // Act
        var result = await ExecuteAsync(HostName, vm, VmOperation.Pause);
        var item = Assert.Single(await QueryHistoryAsync(vm.Name));

        // Assert
        Assert.False(result.Success);
        Assert.Equal("invalid state", result.Error);
        Assert.False((bool?)item!["success"]);
        Assert.Equal("invalid state", (string?)item["message"]);
    }

    [Fact]
    public async Task UnknownHostIsRecordedAsFailure()
    {
        // Arrange
        var vm = CreateVm();

        // Act
        var result = await ExecuteAsync("Unknown", vm, VmOperation.TurnOff);
        var item = Assert.Single(await QueryHistoryAsync(vm.Name));

        // Assert
        Assert.False(result.Success);
        Assert.DoesNotContain(factory.AgentClient.Executed, x => x.VmId == vm.Id);
        Assert.Equal("Unknown", (string?)item!["hostName"]);
        Assert.False((bool?)item["success"]);
    }

    [Theory]
    [InlineData(21474836, 100)]
    [InlineData(21474837, 100)]
    [InlineData(Int32.MaxValue, 20)]
    public async Task HistoryReturnsNoItemsForLargeOffset(int page, int size)
    {
        var token = TestContext.Current.CancellationToken;
        await ExecuteAsync(HostName, CreateVm(), VmOperation.Start);
        using var client = factory.CreateClient();
        await TestApplicationFactory.LoginAsync(client, token);
        var response = await client.GetFromJsonAsync<JsonObject>(new Uri($"/api/operations?page={page}&size={size}", UriKind.Relative), token);
        Assert.Empty(response!["items"]!.AsArray());
    }

    [Fact]
    public async Task ExportReturnsCsv()
    {
        // Arrange
        var vm = CreateVm();
        await ExecuteAsync(HostName, vm, VmOperation.Save);
        var client = factory.CreateClient();
        await TestApplicationFactory.LoginAsync(client, TestContext.Current.CancellationToken);

        // Act
        var response = await client.GetAsync(new Uri("/api/operations/csv", UriKind.Relative), TestContext.Current.CancellationToken);
        var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        // Assert
        response.EnsureSuccessStatusCode();
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("ExecutedAt", content, StringComparison.Ordinal);
        Assert.Contains(vm.Name, content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AuditFailurePreservesOperationResult()
    {
        var vm = new VmInfo("test-audit-id", "test-audit-vm", VmState.Off, null, null, null, "10.0");
        await using var connection = new SqliteConnection(factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Default"));
        await connection.OpenAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        await using var command = connection.CreateCommand();
        command.CommandText = "CREATE TRIGGER TestAuditFailure BEFORE INSERT ON OperationLog WHEN NEW.VmId = 'test-audit-id' BEGIN SELECT RAISE(ABORT, 'audit failed'); END;";
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        try
        {
            var result = await ExecuteAsync(HostName, vm, VmOperation.Start).ConfigureAwait(true);
            Assert.True(result.Success);
            Assert.NotNull(result.Warning);
            Assert.Contains(new ExecutedOperation(HostName, vm.Id, VmOperation.Start), factory.AgentClient.Executed);
        }
        finally
        {
            command.CommandText = "DROP TRIGGER TestAuditFailure";
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ReaderAndOperationWriterCanOverlap()
    {
        var vm = CreateVm();
        await using var reader = new SqliteConnection(factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Default"));
        await reader.OpenAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        await using var begin = reader.CreateCommand();
        begin.CommandText = "BEGIN DEFERRED";
        await begin.ExecuteNonQueryAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        await using var command = reader.CreateCommand();
        command.CommandText = "SELECT Id FROM OperationLog";
        await using var rows = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        await rows.ReadAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        var writer = Task.Run(() => ExecuteAsync(HostName, vm, VmOperation.Start), TestContext.Current.CancellationToken);
        while (!writer.IsCompleted && !factory.AgentClient.Executed.Contains(new ExecutedOperation(HostName, vm.Id, VmOperation.Start)))
        {
            await Task.Delay(10, TestContext.Current.CancellationToken).ConfigureAwait(true);
        }
        await Task.Delay(250, TestContext.Current.CancellationToken).ConfigureAwait(true);
        await rows.CloseAsync().ConfigureAwait(true);
        begin.CommandText = "COMMIT";
        await begin.ExecuteNonQueryAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        var result = await writer.ConfigureAwait(true);
        Assert.True(result.Success);
        Assert.Null(result.Warning);
    }

    [Fact]
    public async Task OperationTimestampKeepsOffset()
    {
        var vm = CreateVm();
        var service = factory.Services.GetRequiredService<OperationService>();
        var provider = factory.Services.GetRequiredService<ApplicationServiceContextProvider>();
        var timestamp = new DateTimeOffset(2030, 1, 2, 12, 34, 56, TimeSpan.FromHours(9));
        using (provider.Begin(() => new ServiceContext(timestamp, UserId)))
        {
            Assert.True((await service.ExecuteAsync(HostName, vm, VmOperation.Start, TestContext.Current.CancellationToken).ConfigureAwait(true)).Success);
        }
        var item = Assert.Single(await QueryHistoryAsync(vm.Name).ConfigureAwait(true));
        Assert.NotNull(item);
        Assert.Equal("2030-01-02T12:34:56+09:00", (string?)item["executedAt"]);
        var client = factory.CreateClient();
        await TestApplicationFactory.LoginAsync(client, TestContext.Current.CancellationToken).ConfigureAwait(true);
        var csv = await client.GetStringAsync(new Uri("/api/operations/csv", UriKind.Relative), TestContext.Current.CancellationToken).ConfigureAwait(true);
        Assert.Contains("2030/01/02 12:34:56", csv, StringComparison.Ordinal);
    }

    //--------------------------------------------------------------------------------
    // Helper
    //--------------------------------------------------------------------------------

    private static VmInfo CreateVm() =>
        new(Guid.NewGuid().ToString(), $"vm-{Guid.NewGuid():N}", VmState.Off, null, null, null, "10.0");

    private async Task<OperationResult> ExecuteAsync(string hostName, VmInfo vm, VmOperation operation)
    {
        var service = factory.Services.GetRequiredService<OperationService>();
        var provider = factory.Services.GetRequiredService<ApplicationServiceContextProvider>();
        using (provider.Begin(static () => new ServiceContext(DateTimeOffset.Now, UserId)))
        {
            return await service.ExecuteAsync(hostName, vm, operation, TestContext.Current.CancellationToken);
        }
    }

    private async Task<JsonArray> QueryHistoryAsync(string keyword)
    {
        var client = factory.CreateClient();
        await TestApplicationFactory.LoginAsync(client, TestContext.Current.CancellationToken);
        var response = await client.GetFromJsonAsync<JsonObject>(new Uri($"/api/operations?keyword={Uri.EscapeDataString(keyword)}", UriKind.Relative), TestContext.Current.CancellationToken);
        return response!["items"]!.AsArray();
    }
}
