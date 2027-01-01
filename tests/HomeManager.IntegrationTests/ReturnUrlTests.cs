namespace HomeManager;

using System.Text.RegularExpressions;

using Microsoft.AspNetCore.Mvc.Testing;

public sealed class ReturnUrlTests : IClassFixture<TestApplicationFactory>
{
    private readonly TestApplicationFactory factory;

    public ReturnUrlTests(TestApplicationFactory factory)
    {
        this.factory = factory;
    }

    [Theory]
    [InlineData(null, "/")]
    [InlineData("", "/")]
    [InlineData("/operations", "/operations")]
    [InlineData("operations", "/operations")]
    [InlineData("~/operations", "/~/operations")]
    [InlineData("/operations?size=10", "/operations?size=10")]
    [InlineData("\\evil", "/")]
    [InlineData("/\\evil", "/")]
    [InlineData("https://evil.example", "/https://evil.example")]
    [InlineData("//evil.example", "/evil.example")]
    [InlineData("operations\r\n", "/")]
    [InlineData("javascript:alert(1)", "/javascript:alert(1)")]
    public async Task LoginReturnsOnlyValidatedLocalTarget(string? input, string expected)
    {
        var token = TestContext.Current.CancellationToken;
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var page = await client.GetStringAsync(new Uri("/login", UriKind.Relative), token);
        var fields = new Dictionary<string, string>
        {
            ["name"] = "admin",
            ["password"] = "admin",
            ["__RequestVerificationToken"] = Regex.Match(page, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value
        };
        if (input is not null)
        {
            fields["returnUrl"] = input;
        }
        using var form = new FormUrlEncodedContent(fields);

        using var response = await client.PostAsync(new Uri("/auth/login", UriKind.Relative), form, token);

        Assert.Equal(System.Net.HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(expected, response.Headers.Location?.OriginalString);
    }
}
