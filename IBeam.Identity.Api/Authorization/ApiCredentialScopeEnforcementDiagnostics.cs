using IBeam.Identity.Api.Authentication;
using IBeam.Identity.Options;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IBeam.Identity.Api.Authorization;

/// <summary>
/// At startup, finds app-registered API-credential scope-catalog entries that no endpoint policy
/// requires. Such an entry can be ticked on a key yet restricts nothing, so the key reads narrower
/// than it is. Handling follows <see cref="ApiCredentialOptions.UnenforcedScopeHandling"/>.
/// </summary>
/// <remarks>
/// Only <see cref="ApiCredentialOptions.ScopeCatalog"/> entries are checked; IBeam's built-in catalog
/// entries are not. An entry counts as enforced when some endpoint's effective policy requires one of
/// the scope strings a key can carry for it: <c>api-scope:key</c> or <c>module:key</c> for a module,
/// <c>tool:key</c> for a tool, otherwise <c>category:key</c>. Requirements are read from
/// <see cref="ApiCredentialScopeRequirement"/>, the <c>RequireApiScope:{key}</c> and
/// <c>RequireTool:{key}</c> policies and the MCP route requirement, through endpoint metadata and the
/// fallback policy. Checks an app performs in its own code (for example calling
/// <c>IApiCredentialAccessService.RequireApiScopeAsync</c>) cannot be seen here.
/// </remarks>
public sealed class ApiCredentialScopeEnforcementDiagnostics : IHostedLifecycleService
{
    private readonly IServiceProvider _services;
    private readonly IOptions<ApiCredentialOptions> _options;
    private readonly ILogger<ApiCredentialScopeEnforcementDiagnostics> _logger;

    public ApiCredentialScopeEnforcementDiagnostics(
        IServiceProvider services,
        IOptions<ApiCredentialOptions> options,
        ILogger<ApiCredentialScopeEnforcementDiagnostics> logger)
    {
        _services = services;
        _options = options;
        _logger = logger;
    }

    // Endpoints are only complete once the web host has built its pipeline, which happens in its own
    // StartAsync. StartedAsync runs after every hosted service has started, so the check happens there.
    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => CheckAsync(cancellationToken);

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Runs the check now and applies the configured handling.</summary>
    public async Task CheckAsync(CancellationToken cancellationToken = default)
    {
        var options = _options.Value;
        if (options.UnenforcedScopeHandling == UnenforcedScopeHandling.Ignore)
            return;

        var unenforced = await FindUnenforcedEntriesAsync(cancellationToken).ConfigureAwait(false);
        if (unenforced.Count == 0)
            return;

        var list = string.Join(", ", unenforced);
        if (options.UnenforcedScopeHandling == UnenforcedScopeHandling.Fail)
        {
            throw new InvalidOperationException(
                $"API-credential scope-catalog entries are not required by any endpoint policy: {list}. " +
                "Require each with RequireApiCredentialScope, remove it from the catalog, or set " +
                $"{ApiCredentialOptions.SectionName}:{nameof(ApiCredentialOptions.UnenforcedScopeHandling)} to Warn or Ignore.");
        }

        _logger.LogWarning(
            "API-credential scope-catalog entries are not required by any endpoint policy, so a key holding them is not narrowed by them: {UnenforcedScopes}. " +
            "Require each with RequireApiCredentialScope or remove it from the catalog.",
            list);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Catalog entries, as display strings, that no endpoint policy requires.</summary>
    public async Task<IReadOnlyList<string>> FindUnenforcedEntriesAsync(CancellationToken cancellationToken = default)
    {
        var catalog = _options.Value.ScopeCatalog
            .Where(x => !string.IsNullOrWhiteSpace(x.Key))
            .ToList();
        if (catalog.Count == 0)
            return [];

        var required = await CollectRequiredScopesAsync(cancellationToken).ConfigureAwait(false);
        return catalog
            .Where(entry => !CandidateScopes(entry).Any(required.Contains))
            .Select(entry => $"{Category(entry)}:{entry.Key.Trim()}")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    internal static IEnumerable<string> CandidateScopes(ApiScopeCatalogEntryOptions entry)
    {
        var key = entry.Key.Trim();
        return Category(entry).ToLowerInvariant() switch
        {
            "module" => [$"api-scope:{key}", $"module:{key}"],
            "tool" => [$"tool:{key}"],
            var other => [$"{other}:{key}"]
        };
    }

    private static string Category(ApiScopeCatalogEntryOptions entry)
        => string.IsNullOrWhiteSpace(entry.Category) ? "module" : entry.Category.Trim();

    private async Task<HashSet<string>> CollectRequiredScopesAsync(CancellationToken cancellationToken)
    {
        var required = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var policyProvider = _services.GetService<IAuthorizationPolicyProvider>();
        var endpoints = _services.GetService<EndpointDataSource>();
        if (policyProvider is null || endpoints is null)
            return required;

        var mcpScope = IBeamMcpScopeAuthorizationHandler.ResolveRequiredScope(
            _services.GetService<IOptions<IBeam.Ai.IBeamMcpOAuthOptions>>()?.Value ?? new IBeam.Ai.IBeamMcpOAuthOptions());

        void Collect(AuthorizationPolicy? policy)
        {
            if (policy is null)
                return;

            foreach (var requirement in policy.Requirements)
            {
                switch (requirement)
                {
                    case ApiCredentialScopeRequirement scoped:
                        required.Add(scoped.Scope);
                        break;
                    case IBeamMcpScopeRequirement:
                        required.Add(mcpScope);
                        break;
                    // The store-backed "RequireApiScope:{key}" / "RequireTool:{key}" policies.
                    case RequireApiScopeRequirement apiScope:
                        required.Add($"api-scope:{apiScope.ModuleKey.Trim()}");
                        break;
                    case RequireToolRequirement tool:
                        required.Add($"tool:{tool.ToolKey.Trim()}");
                        break;
                }
            }
        }

        Collect(await policyProvider.GetFallbackPolicyAsync().ConfigureAwait(false));

        foreach (var endpoint in endpoints.Endpoints)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var authorizeData = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
            var policies = endpoint.Metadata.GetOrderedMetadata<AuthorizationPolicy>();
            if (authorizeData.Count == 0 && policies.Count == 0)
                continue;

            try
            {
                Collect(await AuthorizationPolicy.CombineAsync(policyProvider, authorizeData, policies).ConfigureAwait(false));
            }
            catch (InvalidOperationException)
            {
                // A policy name that cannot be resolved fails at request time with its own error;
                // it requires nothing that this diagnostic can attribute.
            }
        }

        return required;
    }
}
