namespace HyperManager.Agent.HyperV;

using Microsoft.Management.Infrastructure;

internal interface ICimSessionFactory
{
    ICimSession Create();
}

internal interface ICimSession : IDisposable
{
    IEnumerable<CimInstance> QueryInstances(string namespaceName, string dialect, string query);

    CimInstance GetInstance(string namespaceName, CimInstance reference);

    CimOperationResult InvokeMethod(string namespaceName, CimInstance instance, string method, CimMethodParametersCollection parameters);

    IEnumerable<CimInstance> EnumerateAssociatedInstances(string namespaceName, CimInstance instance,
        string associationClass, string resultClass, string? role, string? resultRole);
}

internal sealed class CimOperationResult : IDisposable
{
    public uint ReturnValue { get; }

    public CimInstance? Job { get; }

    public CimOperationResult(uint returnValue, CimInstance? job = null)
    {
        ReturnValue = returnValue;
        Job = job;
    }

    public void Dispose() => Job?.Dispose();
}

internal sealed class CimSessionFactory : ICimSessionFactory
{
    public ICimSession Create() => new CimSessionAdapter();
}

internal sealed class CimSessionAdapter : ICimSession
{
    private readonly CimSession session = CimSession.Create(null);

    public IEnumerable<CimInstance> QueryInstances(string namespaceName, string dialect, string query) =>
        session.QueryInstances(namespaceName, dialect, query);

    public CimInstance GetInstance(string namespaceName, CimInstance reference) => session.GetInstance(namespaceName, reference);

    public CimOperationResult InvokeMethod(string namespaceName, CimInstance instance, string method, CimMethodParametersCollection parameters)
    {
        using var result = session.InvokeMethod(namespaceName, instance, method, parameters);
        return new CimOperationResult(
            Convert.ToUInt32(result.ReturnValue.Value, CultureInfo.InvariantCulture),
            result.OutParameters["Job"]?.Value as CimInstance);
    }

    public IEnumerable<CimInstance> EnumerateAssociatedInstances(string namespaceName, CimInstance instance,
        string associationClass, string resultClass, string? role, string? resultRole) =>
        session.EnumerateAssociatedInstances(namespaceName, instance, associationClass, resultClass, role, resultRole);

    public void Dispose() => session.Dispose();
}
