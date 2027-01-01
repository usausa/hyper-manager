namespace HyperManager.HyperV;

using HyperManager.Agent.HyperV;
using HyperManager.Agent.Settings;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Management.Infrastructure;

public sealed class HyperVServiceTests
{
    private const string VmId = "6F1B0B9E-3A55-4B79-9C63-2B4E5B8A0C11";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingCpuOrMemoryIsNotReportedAsZero(bool missingMemory)
    {
        using var fake = new Session { MissingCpu = !missingMemory, MissingMemory = missingMemory };
        await Assert.ThrowsAsync<HyperVException>(() =>
            CreateService(fake).GetHostMetricsAsync(TestContext.Current.CancellationToken).AsTask()).ConfigureAwait(true);
        Assert.True(fake.Disposed);
    }

    [Fact]
    public async Task ZeroCpuUsageIsAValidMeasurement()
    {
        using var fake = new Session();
        var metrics = await CreateService(fake).GetHostMetricsAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        Assert.Equal(0, metrics.CpuUsagePercent);
        Assert.True(fake.Disposed);
    }

    [Theory]
    [InlineData(0u, false, false)]
    [InlineData(4096u, true, false)]
    [InlineData(4096u, false, true)]
    [InlineData(32769u, false, true)]
    public async Task HandlesMethodReturnValuesAndWaitsForJobs(uint code, bool hasJob, bool fails)
    {
        using var fake = new Session { ReturnValue = code, HasJob = hasJob };
        var service = CreateService(fake);
        if (fails)
        {
            await Assert.ThrowsAsync<HyperVException>(() => service.StartAsync(VmId, TestContext.Current.CancellationToken).AsTask()).ConfigureAwait(true);
        }
        else
        {
            await service.StartAsync(VmId, TestContext.Current.CancellationToken).ConfigureAwait(true);
        }

        Assert.Equal(hasJob ? 2 : 0, fake.JobReads);
        Assert.True(fake.Disposed);
    }

    [Fact]
    public async Task FailedJobIsNotReportedAsSuccess()
    {
        using var fake = new Session { ReturnValue = 4096, HasJob = true, FailedJob = true };
        await Assert.ThrowsAsync<HyperVException>(() =>
            CreateService(fake).StartAsync(VmId, TestContext.Current.CancellationToken).AsTask()).ConfigureAwait(true);
    }

    [Fact]
    public async Task StalledJobTimesOut()
    {
        using var fake = new Session { ReturnValue = 4096, HasJob = true, StalledJob = true };
        await Assert.ThrowsAsync<HyperVException>(() =>
            CreateService(fake).StartAsync(VmId, TestContext.Current.CancellationToken).AsTask()).ConfigureAwait(true);
        Assert.True(fake.Disposed);
    }

    [Fact]
    public async Task CallerCancellationStopsTheOperation()
    {
        using var fake = new Session();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync().ConfigureAwait(true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CreateService(fake).StartAsync(VmId, cancellation.Token).AsTask()).ConfigureAwait(true);
        Assert.True(fake.Disposed);
    }

    private static HyperVService CreateService(Session session) =>
        new(NullLogger<HyperVService>.Instance, TimeProvider.System,
            new HyperVSetting { JobTimeoutSeconds = 1, JobPollIntervalMilliseconds = 1 }, new Factory(session));

    private sealed class Factory(Session session) : ICimSessionFactory
    {
        public ICimSession Create() => session;
    }

    private sealed class Session : ICimSession
    {
        private readonly CimInstance job = Create("job");

        public bool MissingCpu { get; init; }

        public bool MissingMemory { get; init; }

        public uint ReturnValue { get; init; }

        public bool HasJob { get; init; }

        public bool FailedJob { get; init; }

        public bool StalledJob { get; init; }

        public int JobReads { get; private set; }

        public bool Disposed { get; private set; }

        public IEnumerable<CimInstance> QueryInstances(string namespaceName, string dialect, string query)
        {
            if (query.Contains("OperatingSystem", StringComparison.Ordinal))
            {
                if (!MissingMemory)
                {
                    yield return Create("memory", ("TotalVisibleMemorySize", 1048576ul, CimType.UInt64),
                        ("FreePhysicalMemory", 524288ul, CimType.UInt64));
                }
            }
            else if (query.Contains("Percent", StringComparison.Ordinal) || query.Contains("LoadPercentage", StringComparison.Ordinal))
            {
                if (!MissingCpu)
                {
                    yield return Create("cpu", ("PercentTotalRunTime", 0ul, CimType.UInt64),
                        ("PercentProcessorTime", 0ul, CimType.UInt64), ("LoadPercentage", (ushort)0, CimType.UInt16));
                }
            }
            else if (query.Contains("Msvm_ComputerSystem", StringComparison.Ordinal))
            {
                yield return Create("vm", ("Name", VmId, CimType.String));
            }
        }

        public CimInstance GetInstance(string namespaceName, CimInstance reference)
        {
            JobReads++;
            return Create("job", ("JobState", (ushort)(FailedJob ? 8 : StalledJob || (JobReads == 1) ? 4 : 7), CimType.UInt16));
        }

        public CimOperationResult InvokeMethod(string namespaceName, CimInstance instance, string method, CimMethodParametersCollection parameters)
        {
            return new CimOperationResult(ReturnValue, HasJob ? job : null);
        }

        public IEnumerable<CimInstance> EnumerateAssociatedInstances(string namespaceName, CimInstance instance,
            string associationClass, string resultClass, string? role, string? resultRole) => [];

        public void Dispose()
        {
            job.Dispose();
            Disposed = true;
        }

        private static CimInstance Create(string name, params (string Name, object Value, CimType Type)[] properties)
        {
            var instance = new CimInstance(name);
            foreach (var (property, value, type) in properties)
            {
                instance.CimInstanceProperties.Add(CimProperty.Create(property, value, type, CimFlags.None));
            }

            return instance;
        }
    }
}
