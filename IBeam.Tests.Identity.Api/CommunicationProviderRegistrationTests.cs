using IBeam.Api.Abstractions;
using IBeam.Communications.Abstractions;
using IBeam.Communications.Email.AzureCommunications;
using IBeam.Communications.Sms.AzureCommunications;
using IBeam.Identity.Api.Authentication;
using IBeam.Identity.Api.DependencyInjection;
using IBeam.Identity.Interfaces;
using IBeam.Identity.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace IBeam.Tests.Identity.Api;

[TestClass]
public sealed class CommunicationProviderRegistrationTests
{
    private static IConfiguration Configuration() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
    {
        ["IBeam:Identity:Jwt:Issuer"] = "https://generated.example.invalid",
        ["IBeam:Identity:Jwt:Audience"] = "generated-registration-tests",
        ["IBeam:Identity:Jwt:SigningKey"] = "generated-only-no-tokens-created-signing-key-1234567890",
        ["IBeam:Identity:AzureTable:StorageConnectionString"] = "UseDevelopmentStorage=true",
        ["IBeam:AccessControl:AzureTable:StorageConnectionString"] = "UseDevelopmentStorage=true",
        ["IBeam:Logging:AzureTable:StorageConnectionString"] = "UseDevelopmentStorage=true",
        ["IBeam:Repositories:AzureTables:ConnectionString"] = "UseDevelopmentStorage=true",
        ["IBeam:Communications:Email:FromAddress"] = "generated@example.invalid",
        ["IBeam:Communications:Sms:FromPhoneNumber"] = "+15555550123",
        ["IBeam:Communications:Email:Providers:AzureCommunications:ConnectionString"] = "<not-configured>",
        ["IBeam:Communications:Sms:Providers:AzureCommunications:ConnectionString"] = "<not-configured>"
    }).Build();
    private static ServiceCollection Services()
    {
        var services = new ServiceCollection(); services.AddLogging();
        services.AddSingleton<IApiErrorSink, NoOpApiErrorSink>();
        return services;
    }
    private static string[] Shape(IServiceCollection services) => services.Select(descriptor =>
        $"{descriptor.ServiceType.FullName}|{descriptor.Lifetime}|{descriptor.ImplementationType?.FullName}|{descriptor.ImplementationInstance?.GetType().FullName}|{descriptor.ImplementationFactory?.Method.Name}").ToArray();
    [TestMethod]
    public void ExistingTwoArgumentAbiAndDefaultTrueHaveIdenticalRegistrationShape()
    {
        var method = typeof(global::IBeam.Identity.Api.DependencyInjection.ServiceCollectionExtensions).GetMethod(
            nameof(global::IBeam.Identity.Api.DependencyInjection.ServiceCollectionExtensions.AddIBeamIdentityApi), [typeof(IServiceCollection), typeof(IConfiguration)]);
        Assert.IsNotNull(method);
        var existing = Services(); existing.AddIBeamIdentityApi(Configuration());
        var explicitTrue = Services(); explicitTrue.AddIBeamIdentityApi(Configuration(), registerCommunicationProviders: true);
        CollectionAssert.AreEqual(Shape(existing), Shape(explicitTrue));
    }
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void DefaultAndExplicitTrueKeepRealProvidersAndStartupCredentialValidation(bool explicitTrue)
    {
        var services = Services();
        if (explicitTrue) services.AddIBeamIdentityApi(Configuration(), registerCommunicationProviders: true);
        else services.AddIBeamIdentityApi(Configuration());
        Assert.IsTrue(services.Any(descriptor => descriptor.ServiceType == typeof(IEmailService) && descriptor.ImplementationType == typeof(AzureCommunicationsEmailService)));
        Assert.IsTrue(services.Any(descriptor => descriptor.ServiceType == typeof(ISmsService)));
        using var provider = services.BuildServiceProvider();
        var error = Assert.ThrowsExactly<AggregateException>(() => provider.GetRequiredService<IStartupValidator>().Validate());
        Assert.IsTrue(error.Flatten().InnerExceptions.OfType<OptionsValidationException>().Any(failure => failure.OptionsType == typeof(AzureCommunicationsEmailOptions)));
    }
    [TestMethod]
    public void OptOutOmitsOnlyConcreteProvidersAndValidatesWithoutTheirCredentials()
    {
        var services = Services(); services.AddIBeamIdentityApi(Configuration(), registerCommunicationProviders: false);
        Assert.IsFalse(services.Any(descriptor => descriptor.ServiceType == typeof(IEmailService) || descriptor.ServiceType == typeof(ISmsService)));
        using var provider = services.BuildServiceProvider(); provider.GetRequiredService<IStartupValidator>().Validate();
        Assert.IsNotNull(provider.GetRequiredService<IOptions<EmailOptions>>().Value);
        Assert.AreEqual(0, provider.GetServices<IValidateOptions<AzureCommunicationsEmailOptions>>().Count());
        using var scope = provider.CreateScope(); Assert.IsNotNull(scope.ServiceProvider.GetRequiredService<IIdentityCommunicationSender>());
    }
    [TestMethod]
    public void OptOutPreservesCanonicalAuthenticationAndAuthorizationOptions()
    {
        using var normal = Build(true); using var custom = Build(false);
        var oldJwt = normal.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);
        var newJwt = custom.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);
        Assert.AreEqual(oldJwt.TokenValidationParameters.ValidIssuer, newJwt.TokenValidationParameters.ValidIssuer);
        Assert.AreEqual(oldJwt.TokenValidationParameters.ValidAudience, newJwt.TokenValidationParameters.ValidAudience);
        Assert.IsTrue(newJwt.TokenValidationParameters.ValidateIssuerSigningKey); Assert.IsTrue(newJwt.TokenValidationParameters.ValidateLifetime);
        Assert.IsTrue(newJwt.TokenValidationParameters.ValidateIssuer); Assert.IsTrue(newJwt.TokenValidationParameters.ValidateAudience);
        Assert.AreEqual(oldJwt.TokenValidationParameters.ClockSkew, newJwt.TokenValidationParameters.ClockSkew);
        Assert.IsNotNull(newJwt.TokenValidationParameters.IssuerSigningKeyResolver);
        var auth = custom.GetRequiredService<IOptions<AuthenticationOptions>>().Value;
        Assert.AreEqual(JwtBearerDefaults.AuthenticationScheme, auth.DefaultScheme);
        CollectionAssert.AreEqual(normal.GetRequiredService<IOptions<AuthorizationOptions>>().Value.DefaultPolicy.AuthenticationSchemes.ToArray(), custom.GetRequiredService<IOptions<AuthorizationOptions>>().Value.DefaultPolicy.AuthenticationSchemes.ToArray());
    }
    private static ServiceProvider Build(bool providers)
    {
        var services = Services(); services.AddIBeamIdentityApi(Configuration(), providers); return services.BuildServiceProvider();
    }
    [TestMethod]
    public async Task OptOutKeepsCallerEmailServiceAndDoesNotSendThroughRealProviders()
    {
        var services = Services(); var email = new NoSendEmail(); services.AddSingleton<IEmailService>(email);
        services.AddIBeamIdentityApi(Configuration(), registerCommunicationProviders: false);
        using var provider = services.BuildServiceProvider(); provider.GetRequiredService<IStartupValidator>().Validate();
        using var scope = provider.CreateScope(); Assert.AreSame(email, scope.ServiceProvider.GetRequiredService<IEmailService>());
        var sender = scope.ServiceProvider.GetRequiredService<IIdentityCommunicationSender>();
        var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => sender.SendAsync(new IdentitySenderMessage { Channel = SenderChannel.Email, Destination = "generated@example.invalid", Body = "generated-only", Purpose = null }));
        Assert.AreEqual("host_delivery_suppressed", failure.Message); Assert.AreEqual(1, email.Attempts);
    }
    [TestMethod]
    public async Task OptOutWithMissingSmsFailsClosedAndDoesNotCreateAProvider()
    {
        var services = Services(); services.AddIBeamIdentityApi(Configuration(), registerCommunicationProviders: false);
        using var provider = services.BuildServiceProvider(); using var scope = provider.CreateScope();
        Assert.IsNull(scope.ServiceProvider.GetService<ISmsService>());
        var sender = scope.ServiceProvider.GetRequiredService<IIdentityCommunicationSender>();
        await Assert.ThrowsExactlyAsync<SmsConfigurationException>(() => sender.SendAsync(new IdentitySenderMessage { Channel = SenderChannel.Sms, Destination = "+15555550123", Body = "generated-only" }));
        Assert.IsNull(scope.ServiceProvider.GetService<ISmsService>());
    }
    [TestMethod]
    public void OptOutRetainsResolvablePasswordOtpOAuthAndSessionServicesWithoutCallingThem()
    {
        var services = Services(); services.AddIBeamIdentityApi(Configuration(), registerCommunicationProviders: false);
        using var provider = services.BuildServiceProvider(); using var scope = provider.CreateScope();
        Assert.IsNotNull(scope.ServiceProvider.GetRequiredService<IIdentityAuthService>());
        Assert.IsNotNull(scope.ServiceProvider.GetRequiredService<IIdentityOtpAuthService>());
        Assert.IsNotNull(scope.ServiceProvider.GetRequiredService<IIdentityOAuthAuthService>());
        Assert.IsNotNull(scope.ServiceProvider.GetRequiredService<IAuthSessionStore>());
    }
    private sealed class NoSendEmail : IEmailService
    {
        public int Attempts { get; private set; }
        public Task SendAsync(EmailMessage message, EmailOptions? options = null, CancellationToken ct = default)
        {
            Attempts++; return Task.FromException(new InvalidOperationException("host_delivery_suppressed"));
        }
    }
}