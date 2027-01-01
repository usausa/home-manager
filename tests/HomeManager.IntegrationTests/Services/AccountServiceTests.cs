namespace HomeManager.Services;

using HomeManager.Accessors;
using HomeManager.Domain;
using HomeManager.Infrastructure.Security;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

public sealed class AccountServiceTests : IClassFixture<TestApplicationFactory>
{
    private readonly TestApplicationFactory factory;

    public AccountServiceTests(TestApplicationFactory factory)
    {
        this.factory = factory;
    }

    // 初期ユーザーは初回セットアップでパスワードを変える。変えた後は今と同じパスワードには変えられない
    [Fact]
    public async Task InitialPasswordIsChanged()
    {
        // Arrange
        var service = factory.Services.GetRequiredService<IAccountService>();
        var cancel = TestContext.Current.CancellationToken;

        // Act
        var initial = await service.FindProfileAsync("admin", cancel);
        var wrong = await service.ChangePasswordAsync("admin", "wrong-password", "new-password", cancel);
        var success = await service.ChangePasswordAsync("admin", "admin", "new-password", cancel);
        var changed = await service.FindProfileAsync("admin", cancel);
        var same = await service.ChangePasswordAsync("admin", "new-password", "new-password", cancel);
        var authenticated = await service.AuthenticateAsync("admin", "new-password", cancel);
        var old = await service.AuthenticateAsync("admin", "admin", cancel);

        // Assert
        Assert.True(initial?.MustChangePassword);
        Assert.Equal(PasswordChangeStatus.WrongPassword, wrong);
        Assert.Equal(PasswordChangeStatus.Success, success);
        Assert.False(changed?.MustChangePassword);
        Assert.Equal(initial!.Version + 1, changed!.Version);
        Assert.Equal(PasswordChangeStatus.InvalidPassword, same);
        Assert.NotNull(authenticated);
        Assert.Null(old);
    }

    [Fact]
    public async Task SuccessfulLoginUpdatesLastLoginOnly()
    {
        var service = factory.Services.GetRequiredService<IAccountService>();
        var accessor = factory.Services.GetRequiredService<AccountAccessor>();
        var passwords = factory.Services.GetRequiredService<IPasswordProvider>();
        var cancel = TestContext.Current.CancellationToken;
        var name = $"test-login-{Guid.NewGuid():N}";
        await accessor.InsertAsync(name, name, passwords.Generate("password-1234"), "User", false, DateTime.UtcNow, cancel);
        Assert.Null(await service.AuthenticateAsync(name, "wrong-password", cancel));
        Assert.Null((await accessor.QueryByNameAsync(name, cancel))?.LastLoginAt);
        Assert.NotNull(await service.AuthenticateAsync(name, "password-1234", cancel));
        Assert.NotNull((await accessor.QueryByNameAsync(name, cancel))?.LastLoginAt);
    }

    [Fact]
    public async Task LoginSucceedsWhenLastLoginCannotBeUpdated()
    {
        var service = factory.Services.GetRequiredService<IAccountService>();
        var accessor = factory.Services.GetRequiredService<AccountAccessor>();
        var passwords = factory.Services.GetRequiredService<IPasswordProvider>();
        var cancel = TestContext.Current.CancellationToken;
        await accessor.InsertAsync("test-login-failure", "test-login-failure", passwords.Generate("password-1234"), "User", false, DateTime.UtcNow, cancel);
        await using var connection = new SqliteConnection(factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Default"));
        await connection.OpenAsync(cancel);
        await using var command = connection.CreateCommand();
        command.CommandText = "CREATE TRIGGER TestLastLoginFailure BEFORE UPDATE OF LastLoginAt ON Account WHEN OLD.Name = 'test-login-failure' BEGIN SELECT RAISE(ABORT, 'update failed'); END;";
        await command.ExecuteNonQueryAsync(cancel);
        try
        {
            Assert.NotNull(await service.AuthenticateAsync("test-login-failure", "password-1234", cancel));
            Assert.Null((await accessor.QueryByNameAsync("test-login-failure", cancel))?.LastLoginAt);
        }
        finally
        {
            command.CommandText = "DROP TRIGGER TestLastLoginFailure";
            await command.ExecuteNonQueryAsync(cancel);
        }
    }

    // 表示名とテーマは版が合うときだけ保存する (JSONの読み書きも確かめる)
    [Fact]
    public async Task ProfileUpdateUsesVersion()
    {
        // Arrange
        var service = factory.Services.GetRequiredService<IAccountService>();
        var accessor = factory.Services.GetRequiredService<AccountAccessor>();
        var passwordProvider = factory.Services.GetRequiredService<IPasswordProvider>();
        var cancel = TestContext.Current.CancellationToken;
        await accessor.InsertAsync("machi", "machi", passwordProvider.Generate("password-1234"), "User", false, TimeProvider.System.GetUtcNow().UtcDateTime, cancel);
        var profile = (await service.FindProfileAsync("machi", cancel))!;

        // Act
        var updated = await service.UpdateProfileAsync(profile with { DisplayName = " まち ", Preferences = new AccountPreferences { Theme = ThemeModes.Dark } }, cancel);
        var stale = await service.UpdateProfileAsync(profile with { DisplayName = "古い値" }, cancel);
        var saved = (await service.FindProfileAsync("machi", cancel))!;

        // Assert
        Assert.Equal(ThemeModes.Auto, profile.Preferences.Theme);
        Assert.Equal(DataWriteStatus.Success, updated);
        Assert.Equal(DataWriteStatus.Conflict, stale);
        Assert.Equal("まち", saved.DisplayName);
        Assert.Equal(ThemeModes.Dark, saved.Preferences.Theme);
        Assert.Equal(profile.Version + 1, saved.Version);
    }
}
