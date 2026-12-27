using System.Security.Cryptography;

using Hexalith.EventStore.Client.Gateway;
using Hexalith.EventStore.Client.Projections;
using Hexalith.EventStore.DomainService;
using Hexalith.EventStore.ServiceDefaults.Authentication;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;

using NSubstitute;

using Shouldly;

namespace Hexalith.Works.IntegrationTests;

public sealed class WorksSdkProofWorkloadAssertionIssuerTests
{
    [Fact]
    public async Task ProofAuthorityPassesSdkInventoryWithoutWideningWorkloadAudience()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:JwtBearer:Issuer"] = "hexalith-dev",
            ["Authentication:JwtBearer:Audience"] = "hexalith-eventstore",
            ["Authentication:JwtBearer:SigningKey"] = WorksAppHostSmokeHarness.DevSigningKey,
            ["Authentication:JwtBearer:AllowedAlgorithms:0"] = "HS256",
            ["Authentication:Workload:Audience"] = "works",
            ["Authentication:Workload:AllowedCallers:0"] = "eventstore",
        });
        using RSA rsa = RSA.Create(2048);
        var context = new WebHostBuilderContext { Configuration = builder.Configuration, HostingEnvironment = builder.Environment };
        WorksSdkProofHostingStartup.ConfigureProofServices(context, builder.Services, "operations",
            Convert.ToBase64String(rsa.ExportPkcs8PrivateKey()));
        builder.Services.AddEventStoreHumanBearer();
        builder.Services.AddAuthentication().AddEventStoreWorkloadScheme("Workload", "Authentication:Workload");
        await using WebApplication host = builder.Build();
        var inventory = host.Services.GetRequiredService<JwtHostInventory>();
        await inventory.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        inventory.Report.Count.ShouldBeGreaterThanOrEqualTo(2);
        var options = host.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>();
        var receiver = options.Get("Workload");
        ConfigureWorkloadJwtBearerOptions.IsConfigured(receiver).ShouldBeTrue();
        receiver.TokenValidationParameters.ValidAudiences.ShouldBe(["works"]);
        foreach (var scheme in new[] { receiver, options.Get(JwtBearerDefaults.AuthenticationScheme) })
        {
            scheme.TokenValidationParameters.ValidIssuer.ShouldBe(WorksSdkProofDelegationProvider.Issuer);
            scheme.TokenValidationParameters.ValidAlgorithms.ShouldBe(["RS256"]);
            scheme.TokenValidationParameters.IssuerSigningKey.ShouldBeNull();
        }
    }

    [Fact]
    public async Task ProofHostingIssuesBoundStreamReadAssertionsForTheGatewayAudience()
    {
        using RSA rsa = RSA.Create(2048);
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection().AddLogging().AddSingleton<IConfiguration>(configuration)
            .AddSingleton(Substitute.For<IReadModelStore>());
        var context = new WebHostBuilderContext { Configuration = configuration, HostingEnvironment = Substitute.For<IWebHostEnvironment>() };
        WorksSdkProofHostingStartup.ConfigureProofServices(context, services, "works", Convert.ToBase64String(rsa.ExportPkcs8PrivateKey()));
        using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        IWorkloadAssertionIssuer issuer = provider.GetRequiredService<IWorkloadAssertionIssuer>();
        issuer.CanBindResources.ShouldBeTrue();
        string? assertion = await issuer.IssueAsync(new WorkloadAssertionRequest(
            EventStoreTrustedEffectSubmissionExtensions.DefaultGatewayAudience,
            EventStoreGatewayWorkloadOperations.StreamRead,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [EventStoreWorkloadAuthenticationDefaults.TenantBindingClaimType] = "sdk415-tenant",
                [EventStoreWorkloadAuthenticationDefaults.DomainBindingClaimType] = "work",
            }), TestContext.Current.CancellationToken).ConfigureAwait(true);
        assertion.ShouldNotBeNullOrWhiteSpace();
        var token = new JsonWebToken(assertion);
        token.Issuer.ShouldBe(WorksSdkProofDelegationProvider.Issuer);
        token.Audiences.ShouldBe([EventStoreTrustedEffectSubmissionExtensions.DefaultGatewayAudience]);
        token.GetClaim(EventStoreWorkloadAuthenticationDefaults.CallerClaimType).Value.ShouldBe("works");
        token.GetClaim(EventStoreWorkloadAuthenticationDefaults.OperationClaimType).Value.ShouldBe(EventStoreGatewayWorkloadOperations.StreamRead);
        token.GetClaim(EventStoreWorkloadAuthenticationDefaults.TenantBindingClaimType).Value.ShouldBe("sdk415-tenant");
        token.GetClaim(EventStoreWorkloadAuthenticationDefaults.DomainBindingClaimType).Value.ShouldBe("work");
    }

    [Fact]
    public void BoundPlatformProofKeySignsHttpAssertionsWithTheProofIssuer()
    {
        using RSA rsa = RSA.Create(2048);
        WorksAppHostSmokeHarness.BindPlatformCommandSigningKey(Convert.ToBase64String(rsa.ExportPkcs8PrivateKey()));
        try
        {
            var token = new JsonWebToken(WorksPlatformProofRequests.Assertion(
                "eventstore", "works", [EventStoreWorkloadOperations.DomainServiceProject]));
            token.Issuer.ShouldBe(WorksSdkProofDelegationProvider.Issuer);
            token.Audiences.ShouldBe(["works"]);
            token.GetClaim(EventStoreWorkloadAuthenticationDefaults.CallerClaimType).Value.ShouldBe("eventstore");
        }
        finally
        {
            WorksAppHostSmokeHarness.BindPlatformCommandSigningKey(string.Empty);
        }
    }
}
