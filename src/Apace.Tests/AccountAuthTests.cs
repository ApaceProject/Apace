using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Apace.ApiServer;
using Apace.ApiServer.Controllers.Live;
using static Apace.Common.Constants.AccountConstants;

namespace Apace.Tests;

public sealed class AccountAuthTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<LiveDbContext> _options;

    static AccountAuthTests()
    {
        // LoginController signs tokens through Program.config, no config file is loaded in tests
        Program.config ??= Config.Default;
    }

    public AccountAuthTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        _options = new DbContextOptionsBuilder<LiveDbContext>()
            .UseSqlite(_connection)
            .Options;

        using var context = new LiveDbContext(_options);
        context.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _connection.Dispose();
    }

    // a fresh context per operation over the same open connection mirrors separate server requests
    private LiveDbContext CreateContext()
        => new(_options);

    private async Task RegisterAsync(string username, string password = "pass1234")
    {
        using LiveDbContext context = CreateContext();
        var controller = new LoginController(context);

        var result = await controller.Register(username, password, null, null, default);

        if (GetError(result) is { } error)
        {
            throw new InvalidOperationException($"registering '{username}' failed: {error}");
        }
    }

    private static string? GetError<T1, T2>(Results<T1, T2> result)
        where T1 : IResult
        where T2 : IResult
        => result.Result is BadRequest<string> badRequest ? badRequest.Value : null;

    private static string GetResponseJson<T1, T2>(Results<T1, T2> result)
        where T1 : IResult
        where T2 : IResult
        => result.Result is ContentHttpResult content ? content.ResponseContent!
            : throw new InvalidOperationException("the registration/login result carries no response content");

    // --- username validation (new registrations) ---

    [Fact]
    public void UsernameRegexAcceptsUppercase()
    {
        Assert.Matches(GetUsernameRegex(), "Player99");
        Assert.Matches(GetUsernameRegex(), "PLAYER99");
    }

    [Fact]
    public void UsernameRegexAcceptsSpacesDashesUnderscoresAndDigits()
    {
        Assert.Matches(GetUsernameRegex(), "Player 99");
        Assert.Matches(GetUsernameRegex(), "some_name");
        Assert.Matches(GetUsernameRegex(), "some-name");
        Assert.Matches(GetUsernameRegex(), "abc123");
    }

    [Fact]
    public void UsernameRegexRejectsNonAlphanumericCharacters()
    {
        Assert.DoesNotMatch(GetUsernameRegex(), "play$99");
        Assert.DoesNotMatch(GetUsernameRegex(), "play#99");
        Assert.DoesNotMatch(GetUsernameRegex(), "a:b"); // colon is no longer allowed for new accounts
        Assert.DoesNotMatch(GetUsernameRegex(), "");
    }

    [Fact]
    public async Task RegisterTrimsWhitespaceAndStoresTrimmedName()
    {
        await RegisterAsync("  Player99  ");

        using var context = CreateContext();
        var account = await context.Accounts.SingleAsync();

        Assert.Equal("Player99", account.Username);
    }

    [Fact]
    public async Task RegisterAcceptsUppercaseAndSpaces()
    {
        await RegisterAsync("Player 99");

        using var context = CreateContext();
        var account = await context.Accounts.SingleAsync();

        Assert.Equal("Player 99", account.Username);
    }

    [Fact]
    public async Task RegisterRejectsDisallowedCharacters()
    {
        using var context = CreateContext();
        var controller = new LoginController(context);

        var result = await controller.Register("play$99", "pass1234", null, null, default);

        Assert.Contains(UsernameAllowedCharacters, GetError(result));
    }

    [Fact]
    public async Task RegisterRejectsTooShortName()
    {
        using var context = CreateContext();
        var controller = new LoginController(context);

        var result = await controller.Register("ab", "pass1234", null, null, default);

        Assert.Contains("characters long", GetError(result));
    }

    [Fact]
    public async Task RegisterRejectsCaseInsensitiveDuplicate()
    {
        await RegisterAsync("Player99");

        using var context = CreateContext();
        var controller = new LoginController(context);
        var result = await controller.Register("PLAYER99", "pass1234", null, null, default);

        Assert.Contains("already exists", GetError(result));
    }

    // --- login ---

    [Fact]
    public async Task LoginResolvesNameCaseInsensitively()
    {
        await RegisterAsync("Player99");

        using var context = CreateContext();
        var controller = new LoginController(context);
        var result = await controller.Login("PLAYER99", "pass1234", default);

        JsonObject response = JsonNode.Parse(GetResponseJson(result))!.AsObject();
        Assert.Equal("Player99", (string?)response["username"]); // the stored casing is returned
    }

    [Fact]
    public async Task LoginTrimsWhitespace()
    {
        await RegisterAsync("Player 99");

        using var context = CreateContext();
        var controller = new LoginController(context);
        var result = await controller.Login("  Player 99  ", "pass1234", default);

        JsonObject response = JsonNode.Parse(GetResponseJson(result))!.AsObject();
        Assert.Equal("Player 99", (string?)response["username"]);
    }

    [Fact]
    public async Task LoginStillEnforcesPassword()
    {
        await RegisterAsync("Player99");

        using var context = CreateContext();
        var controller = new LoginController(context);
        var result = await controller.Login("player99", "wrong-password", default);

        Assert.Contains("Username or password is incorrect", GetError(result));
    }

    [Fact]
    public async Task ExistingLowercaseAccountStillLogsInWithAnyCasing()
    {
        await RegisterAsync("legacyuser");

        using var context = CreateContext();
        var controller = new LoginController(context);

        JsonObject exact = JsonNode.Parse(GetResponseJson(await controller.Login("legacyuser", "pass1234", default)))!.AsObject();
        Assert.Equal("legacyuser", (string?)exact["username"]);

        JsonObject upper = JsonNode.Parse(GetResponseJson(await controller.Login("LEGACYUSER", "pass1234", default)))!.AsObject();
        Assert.Equal("legacyuser", (string?)upper["username"]);

        JsonObject trimmed = JsonNode.Parse(GetResponseJson(await controller.Login("  legacyuser  ", "pass1234", default)))!.AsObject();
        Assert.Equal("legacyuser", (string?)trimmed["username"]);
    }
}
