namespace HyperManager.Workers;

using HyperManager.Host.Workers;
using HyperManager.Infrastructure.Agents;
using HyperManager.Services;

using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

public sealed class MonitorWorkerTests
{
    [Fact]
    public async Task ContinuesRefreshingAfterAnUpdateSubscriberThrows()
    {
        var agents = Substitute.For<IAgentClient>();
        using var service = new MonitorService(NullLogger<MonitorService>.Instance, TimeProvider.System, agents, new AgentClientOption());
        var recovered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var updates = 0;
        service.Updated += (_, _) =>
        {
            if (Interlocked.Increment(ref updates) == 1)
            {
                throw new InvalidOperationException("subscriber failed");
            }

            recovered.SetResult();
        };
        using var worker = new MonitorWorker(NullLogger<MonitorWorker>.Instance,
            new MonitorWorkerOption { Enable = true, IntervalSeconds = 1 }, service);
        await worker.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        try
        {
            await recovered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).ConfigureAwait(true);
            Assert.True(updates >= 2);
            Assert.NotNull(worker.ExecuteTask);
            Assert.False(worker.ExecuteTask.IsCompleted);
        }
        finally
        {
            await worker.StopAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        }
    }
}
