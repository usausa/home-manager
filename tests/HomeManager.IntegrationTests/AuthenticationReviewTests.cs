namespace HomeManager;

using System.Text.RegularExpressions;

using HomeManager.Accessors;
using HomeManager.Infrastructure.Security;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

public sealed class AuthenticationReviewTests : IClassFixture<TestApplicationFactory>
{
    private readonly TestApplicationFactory factory;

    public AuthenticationReviewTests(TestApplicationFactory factory)
    {
        this.factory = factory;
    }

    [Fact]
    public async Task InvalidLoginDoesNotIssueAnAuthenticationCookie()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var result = await LoginAsync(client, "admin", "invalid").ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.Redirect, result.StatusCode);
        Assert.Contains("error=1", result.Headers.Location?.OriginalString, StringComparison.Ordinal);
        Assert.False(result.Headers.TryGetValues("Set-Cookie", out var cookies) &&
                     cookies.Any(static cookie => cookie.StartsWith(".AspNetCore.Cookies=", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ProductionLoginIssuesASecureHttpOnlyCookie()
    {
        using var production = factory.WithWebHostBuilder(static builder => builder.UseEnvironment("Production"));
        using var client = production.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost")
        });
        using var result = await LoginAsync(client, "admin", "admin").ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.Redirect, result.StatusCode);
        var cookie = Assert.Single(result.Headers.GetValues("Set-Cookie"), static item =>
            item.StartsWith(".AspNetCore.Cookies=", StringComparison.Ordinal));
        Assert.Contains("; secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("; httponly", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task NonAdministratorCannotOpenDeveloperTools()
    {
        var cancel = TestContext.Current.CancellationToken;
        var name = "review-" + Guid.NewGuid().ToString("N");
        var accessor = factory.Services.GetRequiredService<AccountAccessor>();
        var passwords = factory.Services.GetRequiredService<IPasswordProvider>();
        await accessor.InsertAsync(name, name, passwords.Generate("password-1234"), "User", false, DateTime.UtcNow, cancel);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var login = await LoginAsync(client, name, "password-1234").ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        using var page = await client.GetAsync(new Uri("/developer-tools/state", UriKind.Relative), cancel);
        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
        Assert.Contains("AccessDenied", page.Headers.Location?.OriginalString, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<HttpResponseMessage> LoginAsync(HttpClient client, string name, string password)
    {
        var cancel = TestContext.Current.CancellationToken;
        var page = await client.GetStringAsync(new Uri("/login", UriKind.Relative), cancel);
        var token = Regex.Match(page, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(token);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["name"] = name, ["password"] = password, ["__RequestVerificationToken"] = token
        });
        return await client.PostAsync(new Uri("/auth/login", UriKind.Relative), form, cancel);
    }
}
