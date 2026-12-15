using System.Security.Claims;
using IBeam.Ai;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace IBeam.Identity.Api.Authentication;

internal sealed class IBeamMcpScopeRequirement : IAuthorizationRequirement;

internal sealed class IBeamMcpScopeAuthorizationHandler(
    IOptions<IBeamMcpOAuthOptions> options) : AuthorizationHandler<IBeamMcpScopeRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        IBeamMcpScopeRequirement requirement)
    {
        if (CredentialGrantClaims.HasGrant(context.User, ResolveRequiredScope(options.Value)))
            context.Succeed(requirement);

        return Task.CompletedTask;
    }

    internal static string ResolveRequiredScope(IBeamMcpOAuthOptions options)
        => string.IsNullOrWhiteSpace(options.RequiredScope)
            ? IBeamMcpAuthenticationDefaults.DefaultRequiredScope
            : options.RequiredScope.Trim();
}

internal static class McpOAuthClaims
{
    // Canonicalisation only: copies prefixed scope values from OAuth role/scope claims onto "role"
    // and "scope" so routes see one shape. Matching is CredentialGrantClaims' job. Permission claims
    // are deliberately not copied here, so a permission is never promoted into a role claim.
    private static readonly string[] CanonicalizedClaimTypes =
    [
        ClaimTypes.Role,
        "role",
        "roles",
        "scope",
        "scopes",
        "scp"
    ];

    public static void Normalize(ClaimsIdentity identity)
    {
        var canonical = identity.Claims
            .Where(claim => CanonicalizedClaimTypes.Contains(claim.Type, StringComparer.OrdinalIgnoreCase))
            .SelectMany(claim => CredentialGrantClaims.SplitClaimValue(claim.Value))
            .Concat(identity.FindAll("tool").Select(claim => $"tool:{claim.Value}"))
            .Where(value => value.Contains(':', StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        foreach (var value in canonical)
        {
            if (!identity.HasClaim("role", value))
                identity.AddClaim(new Claim("role", value));
            if (!identity.HasClaim("scope", value))
                identity.AddClaim(new Claim("scope", value));
        }
    }
}
