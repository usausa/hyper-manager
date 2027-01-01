namespace HyperManager.Services;

using HyperManager.Accessors;
using HyperManager.Infrastructure.Security;
using HyperManager.Models.Entity;

public sealed class AccountService
{
    private readonly AccountAccessor accountAccessor;

    private readonly IPasswordProvider passwordProvider;

    private readonly ServiceContextProvider contextProvider;

    private readonly byte[] dummyHash;

    public AccountService(
        AccountAccessor accountAccessor,
        IPasswordProvider passwordProvider,
        ServiceContextProvider contextProvider)
    {
        this.accountAccessor = accountAccessor;
        this.passwordProvider = passwordProvider;
        this.contextProvider = contextProvider;
        dummyHash = passwordProvider.Generate("missing-account");
    }

    // Seed initial account
    public async ValueTask InitializeAsync(InitialAccountOption option, string role)
    {
        var count = await accountAccessor.CountAsync();
        if (count == 0)
        {
            var context = contextProvider.Current;
            await accountAccessor.InsertAsync(option.Id, passwordProvider.Generate(option.Password), role, context.Now.DateTime);
        }
    }

    public async ValueTask<AccountEntity?> AuthenticateAsync(string name, string password)
    {
        var account = await accountAccessor.QueryByNameAsync(name);
        var matches = passwordProvider.Match(password, account?.Password ?? dummyHash);
        return matches ? account : null;
    }
}
