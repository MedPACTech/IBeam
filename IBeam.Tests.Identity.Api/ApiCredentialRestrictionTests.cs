using System.Security.Claims;
using IBeam.Ai;
using IBeam.Identity.Api.Authorization;
using IBeam.Identity.Models;
using IBeam.Identity.Options;
using IBeam.Identity.Services.ApiCredentials;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IBeam.Tests.Identity.Api;

[TestClass]
public sealed class ApiCredentialRestrictionTests
{
    // ---- Resolution semantics -------------------------------------------------------------

    [TestMethod]
    public void NoRestrictions_IsUnrestrictedInEveryDimension()
    {
        var ceiling = ApiCredentialRestrictions.Resolve([]);

        Assert.IsFalse(ceiling.HasRestrictions);
        Assert.IsFalse(ceiling.IsRestricted("library-read"));
        Assert.IsNull(ceiling.PermittedValues("library-read"));
        Assert.IsTrue(ceiling.Permits("library-read", "anything"));
    }

    [TestMethod]
    public void SingleRestriction_PermitsOnlyItsValues_CaseInsensitively()
    {
        var ceiling = ApiCredentialRestrictions.Resolve(["Library-Read:Private"]);

        Assert.IsTrue(ceiling.IsRestricted("LIBRARY-READ"));
        Assert.IsTrue(ceiling.Permits("library-read", "PRIVATE"));
        Assert.IsFalse(ceiling.Permits("library-read", "public"));
        Assert.IsTrue(ceiling.Permits("region", "eu"), "Other dimensions stay unrestricted.");
    }

    [TestMethod]
    public void RestrictionsOnOneDimension_CombineByIntersection()
    {
        var ceiling = ApiCredentialRestrictions.Resolve(["region:eu|us|ca", "region:us|eu"]);

        CollectionAssert.AreEquivalent(new[] { "eu", "us" }, ceiling.PermittedValues("region")!.ToArray());
        Assert.IsFalse(ceiling.Permits("region", "ca"));
        Assert.IsFalse(ceiling.IsContradictory("region"));
    }

    [TestMethod]
    public void ContradictoryRestrictions_PermitNothing_AndNeverThrowOrFallBackToEverything()
    {
        var ceiling = ApiCredentialRestrictions.Resolve(["library-read:private", "library-read:public"]);

        Assert.IsTrue(ceiling.IsRestricted("library-read"));
        Assert.IsTrue(ceiling.IsContradictory("library-read"));
        Assert.IsEmpty(ceiling.PermittedValues("library-read")!);
        Assert.IsFalse(ceiling.Permits("library-read", "private"));
        Assert.IsFalse(ceiling.Permits("library-read", "public"));
    }

    [TestMethod]
    public void AddingARestriction_NeverWidensAccess()
    {
        var baseValues = new[] { "region:eu|us" };
        var narrower = ApiCredentialRestrictions.Resolve(baseValues.Append("region:us").ToArray());
        var wider = ApiCredentialRestrictions.Resolve(baseValues);

        foreach (var value in new[] { "eu", "us", "ca" })
            Assert.IsTrue(!narrower.Permits("region", value) || wider.Permits("region", value), value);
    }

    [TestMethod]
    public void UnreadableRestriction_PermitsNothingAnywhere_WithoutThrowing()
    {
        var ceiling = ApiCredentialRestrictions.Resolve(["library-read:public", ApiCredentialRestrictions.UnreadableMarker]);

        Assert.IsTrue(ceiling.HasUnreadableRestrictions);
        Assert.IsFalse(ceiling.Permits("library-read", "public"));
        Assert.IsFalse(ceiling.Permits("a-dimension-the-app-never-heard-of", "x"));
        Assert.IsTrue(ceiling.IsRestricted("a-dimension-the-app-never-heard-of"));
    }

    [TestMethod]
    public void Resolve_NeverThrowsOnGarbage()
    {
        foreach (var garbage in new[] { ":", "x:", ":y", "a b:c", "dim:va lue", new string('a', 400) + ":b", "dim:a||b" })
            Assert.IsTrue(ApiCredentialRestrictions.Resolve([garbage]).HasUnreadableRestrictions, garbage);
    }

    [TestMethod]
    public void TryNormalizeAll_ValidatesAndCanonicalises()
    {
        Assert.IsTrue(ApiCredentialRestrictions.TryNormalizeAll([" Region:US|eu|us ", "region:eu|us"], out var normalized, out _));
        CollectionAssert.AreEqual(new[] { "region:eu|us" }, normalized.ToArray());

        Assert.IsFalse(ApiCredentialRestrictions.TryNormalizeAll(["no-separator"], out _, out var error));
        Assert.IsNotNull(error);
        Assert.IsFalse(ApiCredentialRestrictions.TryNormalizeAll(
            Enumerable.Range(0, ApiCredentialRestrictions.MaxRestrictions + 1).Select(i => $"d{i}:v"), out _, out _));
    }

    // ---- A restriction is never a grant ----------------------------------------------------

    [TestMethod]
    public async Task RestrictionIdenticalToAToolsRequiredScope_DoesNotSatisfyIt()
    {
        // The value "tool:mcp" is both a valid restriction and the scope a tool requires. Carried as
        // a restriction it must not unlock the tool; carried as a role (the control) it does.
        var restricted = Principal(roles: ["API"], restrictions: ["tool:mcp"]);
        var granted = Principal(roles: ["API", "tool:mcp"], restrictions: []);
        var tool = new AgentToolDefinition(
            "secure", "Secure tool.", AgentToolSchemas.EmptyObject(),
            (_, _, _) => ValueTask.FromResult<object?>(null), requiredScopes: ["tool:mcp"]);
        var policy = new DefaultAgentToolAccessPolicy();
        var services = new ServiceCollection().BuildServiceProvider();

        var denied = await policy.CanAccessAsync(new AgentToolContext(restricted, services, null, null, null), tool);
        var allowed = await policy.CanAccessAsync(new AgentToolContext(granted, services, null, null, null), tool);

        Assert.IsFalse(denied.Allowed);
        Assert.IsTrue(allowed.Allowed);
        Assert.IsFalse(CredentialGrantClaims.HasGrant(restricted, "tool:mcp"));
        Assert.IsFalse(restricted.IsInRole("tool:mcp"));
    }

    [TestMethod]
    public async Task RestrictionIdenticalToARouteScope_DoesNotSatisfyRequireApiCredentialScope()
    {
        var services = new ServiceCollection().AddLogging().AddAuthorization().BuildServiceProvider();
        var authorization = services.GetRequiredService<IAuthorizationService>();
        var policy = new AuthorizationPolicyBuilder().RequireApiCredentialScope("api-scope:library").Build();

        var result = await authorization.AuthorizeAsync(Principal(["API"], ["api-scope:library"]), policy);

        Assert.IsFalse(result.Succeeded);
    }

    [TestMethod]
    public void RestrictionClaimType_IsNotAGrantClaimType()
    {
        Assert.IsFalse(CredentialGrantClaims.IsGrantClaimType(ApiCredentialRestrictions.ClaimType));
    }

    // ---- Legacy role-name bridge -----------------------------------------------------------

    [TestMethod]
    public void LegacyRoleNamePrefix_AlsoEmitsARestriction_AndKeepsTheRoleClaims()
    {
        var principal = Principal(
            roles: ["API", "library-read:private"],
            restrictions: [],
            options => options.RestrictionRoleNamePrefixes = ["library-read:"]);

        Assert.IsTrue(principal.HasClaim("role", "library-read:private"), "Existing readers of the role keep working.");
        Assert.IsTrue(principal.HasClaim(ClaimTypes.Role, "library-read:private"));
        var ceiling = ApiCredentialRestrictions.FromPrincipal(principal);
        Assert.IsTrue(ceiling.Permits("library-read", "private"));
        Assert.IsFalse(ceiling.Permits("library-read", "public"));
    }

    [TestMethod]
    public void LegacyRoleNames_WithoutTheOptIn_AreNotRestrictions()
    {
        var principal = Principal(roles: ["library-read:private"], restrictions: []);

        Assert.IsFalse(ApiCredentialRestrictions.FromPrincipal(principal).HasRestrictions);
    }

    [TestMethod]
    public void LegacyRoleAndTypedRestriction_ThatContradict_PermitNothing()
    {
        var principal = Principal(
            roles: ["library-read:private"],
            restrictions: ["library-read:public"],
            options => options.RestrictionRoleNamePrefixes = ["library-read:"]);

        Assert.IsTrue(ApiCredentialRestrictions.FromPrincipal(principal).IsContradictory("library-read"));
    }

    [TestMethod]
    public void LegacyPrefix_MustEndWithColon()
    {
        var options = new ApiCredentialOptions { RestrictionRoleNamePrefixes = ["library-read"] };

        Assert.ThrowsExactly<InvalidOperationException>(options.Validate);
    }

    [TestMethod]
    public void StoredUnreadableRestriction_ReachesThePrincipalAndFailsClosed()
    {
        var principal = Principal(roles: ["API"], restrictions: ["not a restriction"]);

        var ceiling = ApiCredentialRestrictions.FromPrincipal(principal);
        Assert.IsTrue(ceiling.HasUnreadableRestrictions);
        Assert.IsFalse(ceiling.Permits("library-read", "public"));
    }

    private static ClaimsPrincipal Principal(
        IReadOnlyList<string> roles,
        IReadOnlyList<string> restrictions,
        Action<ApiCredentialOptions>? configure = null)
    {
        var options = new ApiCredentialOptions();
        configure?.Invoke(options);
        var factory = new ApiCredentialPrincipalFactory(Options.Create(options));
        var record = new ApiCredentialRecord(
            Guid.NewGuid(), Guid.NewGuid(), "Key", null, "ibk", "hash", roles, [],
            DateTimeOffset.UtcNow, null, null, null, null, null, null, null, null, false,
            Restrictions: restrictions);
        return factory.CreatePrincipal(record);
    }
}
