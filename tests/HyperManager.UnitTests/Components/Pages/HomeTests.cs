namespace HyperManager.Components.Pages;

using System.Security.Claims;

using Bunit;

using HyperManager.Host.Components.Pages;
using HyperManager.Infrastructure.Agents;
using HyperManager.Services;

using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using MudBlazor;

public sealed class HomeTests : MudBlazorTestBase
{
    [Theory]
    [InlineData("Administrator", true)]
    [InlineData("User", false)]
    public void OperationButtonsFollowTheCurrentRole(string role, bool expected)
    {
        var authorization = AddAuthorization();
        authorization.SetAuthorized("test");
        authorization.SetRoles(role);
        var agent = new Agent(new HyperManager.Contracts.HostSnapshot(
            new HyperManager.Contracts.HostInfo("test", true), null,
            [new HyperManager.Contracts.VmInfo("test-vm", "test-vm", HyperManager.Contracts.VmState.Off, 0, 0, TimeSpan.Zero, null)]));
        var option = new AgentClientOption
        {
            Hosts = [new AgentHostOption { Name = "test", Url = new Uri("http://localhost:5100"), ApiKey = "test" }]
        };
        using var monitor = new MonitorService(NullLogger<MonitorService>.Instance, TimeProvider.System, agent, option);
        Services.AddSingleton(monitor);
        Services.AddSingleton(new OperationService(NullLogger<OperationService>.Instance, null!, null!, agent, option, null!));
        Render<MudPopoverProvider>();
        var state = Task.FromResult(new AuthenticationState(new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(ClaimTypes.Name, "test"), new Claim(ClaimTypes.Role, role)], "test"))));

        var component = Render<Home>(parameters => parameters.AddCascadingValue(state));

        component.WaitForAssertion(() => Assert.Contains("test-vm", component.Markup, StringComparison.Ordinal));
        Assert.Equal(expected, component.FindAll("button[aria-label='開始']").Count > 0);
    }

    private sealed class Agent(HyperManager.Contracts.HostSnapshot snapshot) : IAgentClient
    {
        public ValueTask<HyperManager.Contracts.HostSnapshot> GetSnapshotAsync(AgentHostOption host, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(snapshot);

        public ValueTask ExecuteAsync(AgentHostOption host, string vmId, HyperManager.Contracts.VmOperation operation, CancellationToken cancellationToken = default) =>
            ValueTask.CompletedTask;
    }
}
