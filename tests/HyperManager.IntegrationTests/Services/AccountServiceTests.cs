namespace HyperManager.Services;

using HyperManager.Accessors;
using HyperManager.Infrastructure.Security;

using Microsoft.Extensions.DependencyInjection;

public sealed class AccountServiceTests : IClassFixture<TestApplicationFactory>
{
    private readonly TestApplicationFactory factory;

    public AccountServiceTests(TestApplicationFactory factory)
    {
        this.factory = factory;
    }

    [Fact]
    public async Task MissingAccountStillChecksPassword()
    {
        var passwords = new ObservedPasswordProvider(factory.Services.GetRequiredService<IPasswordProvider>());
        var service = new AccountService(
            factory.Services.GetRequiredService<AccountAccessor>(),
            passwords,
            factory.Services.GetRequiredService<ServiceContextProvider>());
        Assert.Null(await service.AuthenticateAsync($"missing-{Guid.NewGuid():N}", "password").ConfigureAwait(true));
        Assert.Equal(1, passwords.Checks);
    }

    private sealed class ObservedPasswordProvider(IPasswordProvider inner) : IPasswordProvider
    {
        public int Checks { get; private set; }

        public bool Match(string password, byte[] hash)
        {
            Checks++;
            return inner.Match(password, hash);
        }

        public byte[] Generate(string password) => inner.Generate(password);
    }
}
