using System.Security.Claims;
using System.Text.Json;
using IBeam.Ai;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IBeam.Tests.Ai;

[TestClass]
public sealed class AgentToolAccessPolicyCompositionTests
{
    private const string WorkTool = "demo.work.visible";
    private const string MoneyTool = "demo.money.hidden";
    private const string AppReason = "This key's content ceiling hides that tool.";

    private enum AppPolicyPlacement
    {
        None,
        BeforeAddIBeamAiMcp,
        AfterAddIBeamAiMcp
    }

    [TestMethod]
    public async Task AppPolicy_AddedWithPlainAddScoped_KeepsTheDefaultRequiredScopeCheck()
    {
        // The app policy allows everything; the money tool must still be hidden by the default
        // required-scope check, because the caller holds only api-scope:work.
        await using var services = CreateServices(AppPolicyPlacement.AfterAddIBeamAiMcp, _ => AgentToolAccessResult.Allow());

        var tools = await ListToolsAsync(services);

        CollectionAssert.Contains(tools, WorkTool);
        CollectionAssert.DoesNotContain(tools, MoneyTool);
    }

    [TestMethod]
    public async Task RegistrationOrderRelativeToAddIBeamAiMcp_DoesNotChangeTheOutcome()
    {
        await using var before = CreateServices(AppPolicyPlacement.BeforeAddIBeamAiMcp, DenyWorkTool);
        await using var after = CreateServices(AppPolicyPlacement.AfterAddIBeamAiMcp, DenyWorkTool);

        var listedBefore = await ListToolsAsync(before);
        var listedAfter = await ListToolsAsync(after);

        CollectionAssert.AreEqual(listedBefore, listedAfter);
        // Both the app rule (work hidden) and the default rule (money hidden) apply in either order.
        CollectionAssert.DoesNotContain(listedBefore, WorkTool);
        CollectionAssert.DoesNotContain(listedBefore, MoneyTool);
        CollectionAssert.Contains(listedBefore, "agentusers.me");
        Assert.AreEqual(await CallToolAsync(before, WorkTool), await CallToolAsync(after, WorkTool));
    }

    [TestMethod]
    public async Task AppPolicy_NarrowsToolsListAsWellAsToolsCall()
    {
        await using var services = CreateServices(AppPolicyPlacement.AfterAddIBeamAiMcp, DenyWorkTool);

        CollectionAssert.DoesNotContain(await ListToolsAsync(services), WorkTool);
        var call = await CallToolAsync(services, WorkTool);

        Assert.AreEqual(McpErrorCodes.Forbidden, call.Code);
        Assert.AreEqual(AppReason, call.Message, "The denying policy's reason is returned.");
    }

    [TestMethod]
    public async Task ExistingWrapTheDefaultPattern_KeepsWorking()
    {
        // The pattern Bindry ships: the concrete default registered on its own, and an app policy that
        // takes it as a constructor dependency, registered before AddIBeamAiMcp.
        var services = BaseServices();
        services.AddScoped<DefaultAgentToolAccessPolicy>();
        services.AddScoped<IAgentToolAccessPolicy, WrappingPolicy>();
        AddMcp(services);
        await using var provider = Build(services);

        var tools = await ListToolsAsync(provider);

        CollectionAssert.DoesNotContain(tools, WorkTool);
        CollectionAssert.DoesNotContain(tools, MoneyTool);
        Assert.AreEqual(AppReason, (await CallToolAsync(provider, WorkTool)).Message);
    }

    [TestMethod]
    public async Task DefaultPolicy_IsRegisteredOnceEvenWhenTheAppAlsoRegistersIt()
    {
        var services = BaseServices();
        services.AddScoped<IAgentToolAccessPolicy, DefaultAgentToolAccessPolicy>();
        AddMcp(services);
        await using var provider = Build(services);
        await using var scope = provider.CreateAsyncScope();

        var policies = scope.ServiceProvider.GetServices<IAgentToolAccessPolicy>().ToList();

        Assert.HasCount(1, policies);
        Assert.IsInstanceOfType<DefaultAgentToolAccessPolicy>(policies[0]);
    }

    [TestMethod]
    public async Task NoPolicyRegistered_DeniesEveryToolInsteadOfAllowing()
    {
        var services = BaseServices();
        AddMcp(services);
        services.RemoveAll<IAgentToolAccessPolicy>();
        await using var provider = Build(services);

        Assert.IsEmpty(await ListToolsAsync(provider));
        Assert.AreEqual(McpErrorCodes.Forbidden, (await CallToolAsync(provider, "agentusers.me")).Code);
    }

    [TestMethod]
    public async Task NoAppPolicy_BehavesExactlyAsBefore()
    {
        await using var services = CreateServices(AppPolicyPlacement.None, _ => AgentToolAccessResult.Allow());

        var tools = await ListToolsAsync(services);

        CollectionAssert.AreEquivalent(new[] { "agentusers.me", WorkTool }, tools);
    }

    private static AgentToolAccessResult DenyWorkTool(AgentToolDefinition tool)
        => tool.Name == WorkTool ? AgentToolAccessResult.Deny(AppReason) : AgentToolAccessResult.Allow();

    private static ServiceProvider CreateServices(
        AppPolicyPlacement placement,
        Func<AgentToolDefinition, AgentToolAccessResult> rule)
    {
        var services = BaseServices();
        services.AddSingleton(new AppRule(rule));
        if (placement == AppPolicyPlacement.BeforeAddIBeamAiMcp)
            services.AddScoped<IAgentToolAccessPolicy, AppPolicy>();
        AddMcp(services);
        if (placement == AppPolicyPlacement.AfterAddIBeamAiMcp)
            services.AddScoped<IAgentToolAccessPolicy, AppPolicy>();
        return Build(services);
    }

    private static ServiceCollection BaseServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        return services;
    }

    private static void AddMcp(IServiceCollection services)
        => services.AddIBeamAiMcp(tools =>
        {
            tools.AddTool(WorkTool, "Visible work tool.", AgentToolSchemas.EmptyObject(),
                (_, _, _) => ValueTask.FromResult<object?>(new { ok = true }),
                moduleKey: "work", requiredScopes: ["api-scope:work"]);
            tools.AddTool(MoneyTool, "Hidden money tool.", AgentToolSchemas.EmptyObject(),
                (_, _, _) => ValueTask.FromResult<object?>(new { ok = true }),
                moduleKey: "money", requiredScopes: ["api-scope:money"]);
        });

    private static ServiceProvider Build(IServiceCollection services)
    {
        var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(AgentClaimTypes.AgentKey, "codex"),
                    new Claim(AgentClaimTypes.TenantId, Guid.NewGuid().ToString("D")),
                    new Claim(AgentClaimTypes.ApiCredentialId, Guid.NewGuid().ToString("D")),
                    new Claim("role", "api-scope:work")
                ],
                "IBeamApiKey"))
        };
        return provider;
    }

    private static async Task<List<string>> ListToolsAsync(ServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        using var request = JsonDocument.Parse("""{ "jsonrpc": "2.0", "id": 1, "method": "tools/list", "params": {} }""");
        var result = await scope.ServiceProvider.GetRequiredService<IAgentMcpService>().HandleAsync(request.RootElement);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(result.Responses[0].Result));
        return json.RootElement.GetProperty("tools").EnumerateArray()
            .Select(tool => tool.GetProperty("name").GetString()!)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
    }

    private static async Task<(int? Code, string? Message)> CallToolAsync(ServiceProvider provider, string name)
    {
        await using var scope = provider.CreateAsyncScope();
        using var request = JsonDocument.Parse(
            $$"""{ "jsonrpc": "2.0", "id": 2, "method": "tools/call", "params": { "name": "{{name}}", "arguments": {} } }""");
        var result = await scope.ServiceProvider.GetRequiredService<IAgentMcpService>().HandleAsync(request.RootElement);
        var error = result.Responses[0].Error;
        return (error?.Code, error?.Message);
    }

    private sealed record AppRule(Func<AgentToolDefinition, AgentToolAccessResult> Evaluate);

    private sealed class AppPolicy(AppRule rule) : IAgentToolAccessPolicy
    {
        public ValueTask<AgentToolAccessResult> CanAccessAsync(
            AgentToolContext context, AgentToolDefinition tool, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(rule.Evaluate(tool));
    }

    private sealed class WrappingPolicy(DefaultAgentToolAccessPolicy inner) : IAgentToolAccessPolicy
    {
        public async ValueTask<AgentToolAccessResult> CanAccessAsync(
            AgentToolContext context, AgentToolDefinition tool, CancellationToken cancellationToken = default)
        {
            var baseline = await inner.CanAccessAsync(context, tool, cancellationToken);
            return baseline.Allowed ? DenyWorkTool(tool) : baseline;
        }
    }
}
