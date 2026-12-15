using System.Text;
using IBeam.Communications.Abstractions;
using IBeam.Communications.Email.AzureCommunications;
using IBeam.Communications.Sms.AzureCommunications;
using IBeam.Identity.Interfaces;
using IBeam.Identity.Options;
using IBeam.Identity.Api.Authentication;
using IBeam.Identity.Api.Authorization;
using IBeam.Identity.Api.Controllers;
using IBeam.Api.Abstractions;
using IBeam.Identity.Repositories.AzureTable.Extensions;
using IBeam.Identity.Services;
using IBeam.Identity.Services.Otp;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using IBeam.Identity.Services.Tokens;

namespace IBeam.Identity.Api.DependencyInjection;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddIBeamIdentityApi(this IServiceCollection services, IConfiguration configuration)
        => AddIdentityApiCore(services, configuration, true);

    /// <summary>Use a host-registered Identity sender without installing optional Azure communication providers.
    /// Authentication, JWT/session validation and API behavior are identical to AddIBeamIdentityApi.</summary>
    public static IServiceCollection AddIBeamIdentityApiWithCommunicationSender(this IServiceCollection services, IConfiguration configuration)
    {
        if (!services.Any(x => x.ServiceType == typeof(IIdentityCommunicationSender)))
            throw new InvalidOperationException("Register an IIdentityCommunicationSender before composing the Identity API.");
        return AddIdentityApiCore(services, configuration, false);
    }

    private static IServiceCollection AddIdentityApiCore(IServiceCollection services, IConfiguration configuration, bool registerCommunications)
    {
        if (registerCommunications) services.AddIBeamCommunications(configuration);
        services.AddIBeamIdentityAzureTable(configuration);
        services.AddIBeamIdentityServices(configuration);

        if (registerCommunications)
        {
            services.AddIBeamCommunicationsSmsAzure(configuration);
            services.AddIBeamAzureCommunicationsEmail(configuration);
            services.AddScoped<IIdentityCommunicationSender, IdentityCommunicationAdapter>();
        }

        services.AddIBeamIdentityAuthOtpService();
        services.AddIBeamIdentityAuthPasswordService();
        services.AddIBeamIdentityAuthOAuthService();
        services.TryAddScoped<IApiErrorSink, NoOpApiErrorSink>();
        services.TryAddScoped<ISystemLogSink, NoOpSystemLogSink>();
        services.TryAddScoped<IAuthAttemptContextProvider, HttpAuthAttemptContextProvider>();

        services.AddMemoryCache();
        services.AddHttpClient();
        services.AddHttpContextAccessor();
        services.AddDataProtection();

        var jwt = configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
        jwt.Validate();
        var signingKeys = new JwtSigningKeyProvider(Microsoft.Extensions.Options.Options.Create(jwt));

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        var raw = context.Request.Headers.Authorization.ToString();
                        if (string.IsNullOrWhiteSpace(raw))
                            return Task.CompletedTask;

                        if (!raw.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                            return Task.CompletedTask;

                        var token = raw["Bearer ".Length..].Trim();

                        // Some clients paste `"jwt"` or `Bearer jwt` into authorize UIs.
                        if (token.Length > 1 && token[0] == '"' && token[^1] == '"')
                            token = token[1..^1].Trim();

                        if (token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                            token = token["Bearer ".Length..].Trim();

                        context.Token = token;
                        return Task.CompletedTask;
                    },
                    OnAuthenticationFailed = async context =>
                    {
                        var raw = context.Request.Headers.Authorization.ToString();
                        if (string.IsNullOrWhiteSpace(raw) || !raw.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                            return;

                        var token = raw["Bearer ".Length..].Trim();
                        if (token.Length > 1 && token[0] == '"' && token[^1] == '"')
                            token = token[1..^1].Trim();
                        if (token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                            token = token["Bearer ".Length..].Trim();

                        if (token.Count(c => c == '.') != 2)
                        {
                            context.NoResult();

                            // The default JWT scheme runs on every request regardless of which policy the
                            // target endpoint actually needs. Endpoints whose resolved policy accepts a
                            // scheme other than JWT (e.g. a combined API-key/OAuth policy for machine
                            // clients) must get a real chance at that other scheme instead of having this
                            // scheme pre-empt the response with a diagnostic meant for JWT-only endpoints.
                            if (await AcceptsNonJwtSchemeAsync(context.HttpContext).ConfigureAwait(false))
                                return;

                            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                            context.Response.ContentType = "application/json";
                            await context.Response.WriteAsync(
                                """{"message":"Invalid bearer token format. Use token.accessToken (JWT), not OTP code or refresh token."}""")
                                .ConfigureAwait(false);
                        }
                    }
                };

                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    ValidateLifetime = true,
                    ValidIssuer = jwt.Issuer,
                    ValidAudience = jwt.Audience,
                    IssuerSigningKeyResolver = (_, _, keyId, _) => signingKeys
                        .GetValidationKeys()
                        .Where(key => string.IsNullOrWhiteSpace(keyId) || string.Equals(key.KeyId, keyId, StringComparison.Ordinal)),
                    RoleClaimType = "role",
                    ClockSkew = TimeSpan.FromSeconds(jwt.ClockSkewSeconds)
                };
            })
            .AddScheme<ApiKeyAuthenticationOptions, ApiKeyAuthenticationHandler>(
                ApiKeyAuthenticationDefaults.AuthenticationScheme,
                _ => { });

        services.AddAuthorization(options =>
        {
            options.DefaultPolicy = new AuthorizationPolicyBuilder(
                    JwtBearerDefaults.AuthenticationScheme,
                    ApiKeyAuthenticationDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .Build();
        });
        services.AddSingleton<IAuthorizationPolicyProvider, RoleIdsAuthorizationPolicyProvider>();
        services.AddScoped<IAuthorizationHandler, RequireRoleIdsAuthorizationHandler>();
        services.AddScoped<IAuthorizationHandler, AccessControlAuthorizationHandler>();
        services.TryAddScoped<IIBeamCurrentAccessControlService, IBeamCurrentAccessControlService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ApiCredentialScopeEnforcementDiagnostics>());

        return services;
    }

    // The default JWT scheme's OnAuthenticationFailed handler above runs on every request
    // regardless of which policy the target endpoint actually needs (UseAuthentication() always
    // evaluates the default scheme). This resolves the endpoint's real, effective policy the same
    // way AuthorizationMiddleware does, so the diagnostic only fires when JWT genuinely is the
    // sole scheme in play — a combined policy (e.g. one that also accepts an API-key scheme) gets
    // a real chance at that other scheme instead of having this scheme pre-empt the response.
    internal static async Task<bool> AcceptsNonJwtSchemeAsync(HttpContext httpContext)
    {
        var endpoint = httpContext.GetEndpoint();
        var authorizeData = endpoint?.Metadata.GetOrderedMetadata<IAuthorizeData>();
        if (authorizeData is null || authorizeData.Count == 0)
            return false;

        var policyProvider = httpContext.RequestServices.GetRequiredService<IAuthorizationPolicyProvider>();
        AuthorizationPolicy? policy;
        try
        {
            policy = await AuthorizationPolicy.CombineAsync(policyProvider, authorizeData).ConfigureAwait(false);
        }
        catch
        {
            // Unresolvable/malformed policy reference — fall back to the existing behavior rather
            // than risk silently swallowing a real authentication failure.
            return false;
        }

        return policy is not null
            && policy.AuthenticationSchemes.Count > 0
            && policy.AuthenticationSchemes.Any(scheme => !string.Equals(scheme, JwtBearerDefaults.AuthenticationScheme, StringComparison.Ordinal));
    }

    public static IMvcBuilder AddIBeamIdentityApiControllers(this IServiceCollection services)
    {
        return services
            .AddControllers(options => options.Filters.Add<IdentityMembershipEventActorFilter>())
            .ConfigureApplicationPartManager(manager =>
            {
                manager.ApplicationParts.Add(new AssemblyPart(typeof(AuthController).Assembly));
            });
    }
}
