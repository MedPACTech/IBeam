using System.Security.Claims;

namespace IBeam.Ai;

/// <summary>
/// The one place IBeam decides whether a principal holds a granted scope, role or permission value.
/// Used by the MCP route requirement, <c>RequireApiCredentialScope</c> policies and
/// <c>DefaultAgentToolAccessPolicy</c>, so every check reads the same claims the same way.
/// </summary>
/// <remarks>
/// A value matches when any claim of a <see cref="ClaimTypes">grant claim type</see> contains it,
/// after splitting the claim value on commas and spaces, compared case-insensitively, or when
/// <see cref="ClaimsPrincipal.IsInRole"/> reports it. Matching is exact: <c>module:*</c> is not
/// expanded. Claim types outside this list, such as credential restrictions, never satisfy a grant.
/// </remarks>
public static class CredentialGrantClaims
{
    private static readonly string[] GrantClaimTypes =
    [
        System.Security.Claims.ClaimTypes.Role,
        "role",
        "roles",
        "scope",
        "scopes",
        "scp",
        "permission",
        "permissions"
    ];

    private static readonly char[] Separators = [',', ' '];

    /// <summary>Claim types whose values count as grants.</summary>
    public static IReadOnlyList<string> ClaimTypes { get; } = Array.AsReadOnly(GrantClaimTypes);

    /// <summary>Whether <paramref name="claimType"/> is one of the grant claim types.</summary>
    public static bool IsGrantClaimType(string? claimType)
        => claimType is not null && GrantClaimTypes.Contains(claimType, StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether the principal holds <paramref name="value"/> as a grant.</summary>
    public static bool HasGrant(ClaimsPrincipal? principal, string? value)
    {
        if (principal is null || string.IsNullOrWhiteSpace(value))
            return false;

        var expected = value.Trim();
        if (principal.IsInRole(expected))
            return true;

        return GetGrantValues(principal).Any(x => string.Equals(x, expected, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Whether the principal holds at least one of <paramref name="values"/> as a grant.</summary>
    public static bool HasAnyGrant(ClaimsPrincipal? principal, IEnumerable<string>? values)
        => values is not null && values.Any(value => HasGrant(principal, value));

    /// <summary>Every grant value on the principal, split and de-duplicated case-insensitively.</summary>
    public static IReadOnlyList<string> GetGrantValues(ClaimsPrincipal? principal)
    {
        if (principal is null)
            return [];

        return principal.Claims
            .Where(claim => IsGrantClaimType(claim.Type))
            .SelectMany(claim => SplitClaimValue(claim.Value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Splits a grant claim value the way IBeam reads it: on commas and spaces, trimmed, empties dropped.</summary>
    public static IReadOnlyList<string> SplitClaimValue(string? value)
        => string.IsNullOrWhiteSpace(value)
            ? []
            : value.Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
