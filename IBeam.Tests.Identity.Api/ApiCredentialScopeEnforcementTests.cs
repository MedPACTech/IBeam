using System.Security.Claims;
using System.Text.Encodings.Web;
using IBeam.Ai;
using IBeam.Identity.Api.Authorization;
using IBeam.Identity.Api.DependencyInjection;
using IBeam.Identity.Models;
using IBeam.Identity.Options;
using IBeam.Identity.Services.ApiCredentials;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IBeam.Tests.Identity.Api;

[TestClass]
public sealed class ApiCredentialScopeEnforcementTests
{
    private const string Scheme = "TestApiKey";
    private const string RolesHeader = "X-Test-Credential-Roles";

    [TestMethod]
    public async Task CredentialLackingRequiredModuleScope_Gets403()
    {
        await using var app = BuildApp();

        var status = await SendAsync(app, "/workspaces", "API,api-scope:library");

        Assert.AreEqual(StatusCodes.Status403Forbidden, status);
    }

    [TestMethod]
    public async Task CredentialHoldingRequiredModuleScope_GetsThrough()
    {
        await using var app = BuildApp();

        var status = await SendAsync(app, "/workspaces", "API,api-scope:workspaces");

        Assert.AreEqual(StatusCodes.Status200OK, status);
    }

    [TestMethod]
    public async Task NamedScopePolicy_EnforcesTheSameRule()
    {
        await using var app = BuildApp();

        Assert.AreEqual(StatusCodes.Status403Forbidden, await SendAsync(app, "/exports", "api-scope:workspaces"));
        Assert.AreEqual(StatusCodes.Status200OK, await SendAsync(app, "/exports", "module:exports"));
    }

    [TestMethod]
    public async Task UnauthenticatedCaller_Gets401NotScopeEvaluation()
    {
        await using var app = BuildApp();

        Assert.AreEqual(StatusCodes.Status401Unauthorized, await SendAsync(app, "/workspaces", roles: null));
    }

    [TestMethod]
    public async Task ChainedScopes_AreAllRequired()
    {
        await using var app = BuildApp();

        Assert.AreEqual(StatusCodes.Status403Forbidden, await SendAsync(app, "/both", "api-scope:workspaces"));
        Assert.AreEqual(StatusCodes.Status200OK, await SendAsync(app, "/both", "api-scope:workspaces,tool:mcp"));
    }

    [TestMethod]
    public void Requirement_RejectsEmptyScope()
    {
        Assert.ThrowsExactly<ArgumentException>(() => new ApiCredentialScopeRequirement(" "));
    }

    [TestMethod]
    public void GrantMatcher_IsCaseInsensitiveSplitsValuesAndDoesNotExpandWildcards()
    {
        var principal = Principal(new Claim("scope", "API-SCOPE:Workspaces tool:mcp"), new Claim("role", "module:*"));

        Assert.IsTrue(CredentialGrantClaims.HasGrant(principal, "api-scope:workspaces"));
        Assert.IsTrue(CredentialGrantClaims.HasGrant(principal, "tool:mcp"));
        Assert.IsFalse(CredentialGrantClaims.HasGrant(principal, "module:exports"));
    }

    [TestMethod]
    public void GrantMatcher_ReconciledListIncludesPermissionClaims()
    {
        // McpOAuthClaims used to omit permission/permissions while DefaultAgentToolAccessPolicy
        // included them. There is now one list, and both read permission claims as grants.
        CollectionAssert.AreEquivalent(
            new[] { ClaimTypes.Role, "role", "roles", "scope", "scopes", "scp", "permission", "permissions" },
            CredentialGrantClaims.ClaimTypes.ToArray());
        Assert.IsTrue(CredentialGrantClaims.HasGrant(Principal(new Claim("permissions", "tool:mcp")), "tool:mcp"));
    }

    [TestMethod]
    public void GrantMatcher_IgnoresClaimTypesOutsideTheGrantList()
    {
        var principal = Principal(new Claim("api_restriction", "tool:mcp"), new Claim("tool", "mcp"));

        Assert.IsFalse(CredentialGrantClaims.HasGrant(principal, "tool:mcp"));
    }

    [TestMethod]
    public async Task Diagnostics_ReportOnlyCatalogEntriesNoEndpointRequires()
    {
        await using var app = BuildApp(catalog: options =>
        {
            options.Scopes.AddModule("workspaces", "Workspaces", "Workspace API");
            options.Scopes.AddModule("exports", "Exports", "Export API");
            options.Scopes.AddModule("library", "Library", "Library API");
            options.Scopes.AddTool("mcp", "MCP", "MCP tools");
            options.Scopes.AddTool("reports", "Reports", "Report tool");
        });

        var unenforced = await app.Services.GetRequiredService<ApiCredentialScopeEnforcementDiagnostics>()
            .FindUnenforcedEntriesAsync();

        CollectionAssert.AreEquivalent(new[] { "module:library", "tool:reports" }, unenforced.ToArray());
    }

    [TestMethod]
    public async Task Diagnostics_RecognizeExistingRequireApiScopeAndRequireToolPolicies()
    {
        await using var app = BuildApp(
            catalog: options =>
            {
                options.Scopes.AddModule("library", "Library", "Library API");
                options.Scopes.AddTool("reports", "Reports", "Report tool");
            },
            configure: app =>
            {
                app.MapGet("/library", () => "ok").RequireAuthorization("RequireApiScope:library");
                app.MapGet("/reports", () => "ok").RequireAuthorization("RequireTool:reports");
            });

        var unenforced = await app.Services.GetRequiredService<ApiCredentialScopeEnforcementDiagnostics>()
            .FindUnenforcedEntriesAsync();

        Assert.IsEmpty(unenforced);
    }

    [TestMethod]
    public async Task Diagnostics_WarnByDefaultAndStillStart()
    {
        var logs = new ListLoggerProvider();
        await using var app = BuildApp(
            catalog: options =>
            {
                options.Scopes.AddModule("library", "Library", "Library API");
                options.UnenforcedScopeHandling = UnenforcedScopeHandling.Warn;
            },
            logs: logs);

        Assert.AreEqual(UnenforcedScopeHandling.Warn, new ApiCredentialOptions().UnenforcedScopeHandling, "Warn must be the default.");

        await app.Services.GetRequiredService<ApiCredentialScopeEnforcementDiagnostics>().CheckAsync(CancellationToken.None);

        Assert.IsTrue(logs.Messages.Any(m => m.Contains("module:library", StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task Diagnostics_StrictModeFailsStartup()
    {
        await using var app = BuildApp(catalog: options =>
        {
            options.Scopes.AddModule("library", "Library", "Library API");
            options.UnenforcedScopeHandling = UnenforcedScopeHandling.Fail;
        });

        var error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            app.Services.GetRequiredService<ApiCredentialScopeEnforcementDiagnostics>().CheckAsync(CancellationToken.None));
        StringAssert.Contains(error.Message, "module:library");
    }

    [TestMethod]
    public async Task Diagnostics_StrictModePassesWhenEveryEntryIsRequired()
    {
        await using var app = BuildApp(catalog: options =>
        {
            options.Scopes.AddModule("workspaces", "Workspaces", "Workspace API");
            options.UnenforcedScopeHandling = UnenforcedScopeHandling.Fail;
        });

        await app.Services.GetRequiredService<ApiCredentialScopeEnforcementDiagnostics>().CheckAsync(CancellationToken.None);
    }

    [TestMethod]
    public async Task Diagnostics_RunAsAHostedServiceSeeEndpointsOfAStartedHost()
    {
        // No explicit UseRouting: this is the shape of a real app, where the host wires routing
        // before hosted services start. Strict mode must see the mapped requirement and pass,
        // and must fail for an entry nothing requires.
        await using var enforced = BuildStartableHost(enforce: true);
        await enforced.StartAsync();
        await enforced.StopAsync();

        await using var unenforced = BuildStartableHost(enforce: false);
        var error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => unenforced.StartAsync());
        StringAssert.Contains(error.Message, "module:workspaces");
    }

    private static WebApplication BuildStartableHost(bool enforce)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.Configure<ApiCredentialOptions>(options =>
        {
            options.UnenforcedScopeHandling = UnenforcedScopeHandling.Fail;
            new ApiCredentialOptionsBuilder(options).Scopes.AddModule("workspaces", "Workspaces", "Workspace API");
        });
        builder.Services.AddHostedService<ApiCredentialScopeEnforcementDiagnostics>();
        builder.Services.AddAuthentication(Scheme)
            .AddScheme<AuthenticationSchemeOptions, TestCredentialHandler>(Scheme, _ => { });
        builder.Services.AddSingleton<ApiCredentialPrincipalFactory>();
        builder.Services.AddAuthorization();

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        var route = app.MapGet("/workspaces", () => "ok");
        if (enforce)
            route.RequireAuthorization(policy => policy.RequireAuthenticatedUser().RequireApiCredentialScope("api-scope:workspaces"));
        else
            route.RequireAuthorization();
        return app;
    }

    private static WebApplication BuildApp(
        Action<ApiCredentialOptionsBuilder>? catalog = null,
        ListLoggerProvider? logs = null,
        Action<WebApplication>? configure = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        if (logs is not null)
            builder.Logging.AddProvider(logs);

        builder.Services.Configure<ApiCredentialOptions>(options =>
        {
            options.UnenforcedScopeHandling = UnenforcedScopeHandling.Ignore;
            catalog?.Invoke(new ApiCredentialOptionsBuilder(options));
        });
        builder.Services.AddSingleton<ApiCredentialPrincipalFactory>();
        builder.Services.AddSingleton<ApiCredentialScopeEnforcementDiagnostics>();
        builder.Services.AddAuthentication(Scheme)
            .AddScheme<AuthenticationSchemeOptions, TestCredentialHandler>(Scheme, _ => { });
        builder.Services.AddAuthorization(options =>
            options.AddApiCredentialScopePolicy("exports", "module:exports", Scheme));
        builder.Services.AddSingleton<IAuthorizationPolicyProvider, RoleIdsAuthorizationPolicyProvider>();

        var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/workspaces", () => "ok")
            .RequireAuthorization(policy => policy.RequireAuthenticatedUser().RequireApiCredentialScope("api-scope:workspaces"));
        app.MapGet("/exports", () => "ok").RequireAuthorization("exports");
        app.MapGet("/both", () => "ok")
            .RequireAuthorization(policy => policy
                .RequireAuthenticatedUser()
                .RequireApiCredentialScope("api-scope:workspaces")
                .RequireApiCredentialScope("tool:mcp"));
        configure?.Invoke(app);
#pragma warning disable ASP0014 // Explicit endpoint middleware: the test invokes the pipeline without starting the host.
        app.UseEndpoints(_ => { });
#pragma warning restore ASP0014
        return app;
    }

    private static async Task<int> SendAsync(WebApplication app, string path, string? roles)
    {
        var pipeline = ((IApplicationBuilder)app).Build();
        await using var scope = app.Services.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = path;
        context.Response.Body = new MemoryStream();
        if (roles is not null)
            context.Request.Headers[RolesHeader] = roles;

        await pipeline(context);
        return context.Response.StatusCode;
    }

    private static ClaimsPrincipal Principal(params Claim[] claims)
        => new(new ClaimsIdentity(claims, "test", "name", "role"));

    private sealed class TestCredentialHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        ApiCredentialPrincipalFactory principals)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(RolesHeader, out var header))
                return Task.FromResult(AuthenticateResult.NoResult());

            var record = new ApiCredentialRecord(
                Guid.NewGuid(), Guid.NewGuid(), "Test key", null, "ibk", "hash",
                header.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                [], DateTimeOffset.UtcNow, null, null, null, null, null, null, null, null, false);
            var principal = principals.CreatePrincipal(record);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }

    private sealed class ListLoggerProvider : ILoggerProvider
    {
        public List<string> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => new ListLogger(Messages);

        public void Dispose()
        {
        }

        private sealed class ListLogger(List<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (messages)
                    messages.Add(formatter(state, exception));
            }
        }
    }
}
