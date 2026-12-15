using IBeam.Ai;
using Microsoft.AspNetCore.Authorization;

namespace IBeam.Identity.Api.Authorization;

/// <summary>
/// Requires the caller to hold one exact scope from the API-credential scope catalog, such as
/// <c>module:workspaces</c>, <c>api-scope:work</c> or <c>tool:mcp</c>. Matching uses
/// <see cref="CredentialGrantClaims"/>, the same rules as the MCP route and agent-tool checks.
/// </summary>
/// <remarks>
/// The requirement handles itself, so no handler registration is needed. A caller without the
/// scope does not satisfy it and receives 403 once authenticated.
/// </remarks>
public sealed class ApiCredentialScopeRequirement : AuthorizationHandler<ApiCredentialScopeRequirement>, IAuthorizationRequirement
{
    public ApiCredentialScopeRequirement(string scope)
    {
        if (string.IsNullOrWhiteSpace(scope))
            throw new ArgumentException("A required API-credential scope must not be empty.", nameof(scope));

        Scope = scope.Trim();
    }

    /// <summary>The scope a caller must hold.</summary>
    public string Scope { get; }

    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        ApiCredentialScopeRequirement requirement)
    {
        if (CredentialGrantClaims.HasGrant(context.User, requirement.Scope))
            context.Succeed(requirement);

        return Task.CompletedTask;
    }

    public override string ToString() => $"ApiCredentialScopeRequirement: requires scope '{Scope}'.";
}

public static class ApiCredentialScopeAuthorizationExtensions
{
    /// <summary>
    /// Requires the caller to hold <paramref name="scope"/>. Chain the call to require several scopes;
    /// every one is then required.
    /// </summary>
    public static AuthorizationPolicyBuilder RequireApiCredentialScope(
        this AuthorizationPolicyBuilder builder,
        string scope)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddRequirements(new ApiCredentialScopeRequirement(scope));
    }

    /// <summary>
    /// Adds a named policy that requires an authenticated caller holding <paramref name="scope"/>,
    /// so a route can demand a catalog entry with <c>[Authorize(Policy = name)]</c> or
    /// <c>.RequireAuthorization(name)</c>.
    /// </summary>
    public static AuthorizationOptions AddApiCredentialScopePolicy(
        this AuthorizationOptions options,
        string policyName,
        string scope,
        params string[] authenticationSchemes)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(policyName))
            throw new ArgumentException("A policy name is required.", nameof(policyName));

        options.AddPolicy(policyName, policy =>
        {
            if (authenticationSchemes is { Length: > 0 })
                policy.AddAuthenticationSchemes(authenticationSchemes);
            policy.RequireAuthenticatedUser();
            policy.RequireApiCredentialScope(scope);
        });
        return options;
    }
}
