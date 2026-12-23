using System.Net;
using System.Text.Json.Nodes;
using CloudL.Application.Contracts.IServices;
using CloudL.AspNetCore.Extensions;
using CloudL.Domain.Shared.Constants;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace CloudL.IntegrationTests;

/// <summary>
/// 按需装配入口的回归：只取一部分能力时，既不应被迫配置 JWT，也不应丢掉统一响应约定。
/// </summary>
public class WebRegistrationTests
{
    [Fact]
    public void AddCloudLTime_WithInvalidClock_ShouldFailDuringRegistration()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Time:Clock"] = "Mars/Phobos"
            })
            .Build();
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(
            () => services.AddCloudLTime(configuration));

        Assert.Contains("Time:Clock", exception.Message, StringComparison.Ordinal);
        Assert.Contains("无法识别", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddCloudLAccountSecurity_Standalone_ShouldResolveDefaultImplementations()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCloudLAccountSecurity(new ConfigurationBuilder().Build());

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IPasswordHasher>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IRefreshTokenStore>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ILoginAttemptGuard>());
    }

    [Fact]
    public void AddCloudLHttpClients_Standalone_ShouldResolveHttpClientService()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCloudLHttpClients(new ConfigurationBuilder().Build());

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IHttpClientService>());
    }

    [Fact]
    public void HttpClientSplitPackage_Standalone_ShouldResolveService()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        CloudL.AspNetCore.HttpClients.HttpClientServiceCollectionExtensions.AddCloudLHttpClients(
            services,
            new ConfigurationBuilder().Build());

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IHttpClientService>());
    }

    [Fact]
    public void LoggingSplitPackage_Standalone_ShouldRegisterPolicy()
    {
        var services = new ServiceCollection();
        CloudL.AspNetCore.Logging.Extensions.LoggingServiceCollectionExtensions.AddCloudLSensitiveDataLogging(
            services,
            new ConfigurationBuilder().Build());

        using var provider = services.BuildServiceProvider();

        Assert.NotNull(provider.GetRequiredService<CloudL.AspNetCore.Logging.ISensitiveDataLogPolicy>());
    }

    [Fact]
    public void SecuritySplitPackage_Standalone_ShouldRegisterAccountSecurity()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        CloudL.AspNetCore.Security.Extensions.SecurityServiceCollectionExtensions.AddCloudLAccountSecurity(
            services,
            new ConfigurationBuilder().Build());

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IPasswordHasher>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IRefreshTokenStore>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ILoginAttemptGuard>());
    }

    [Fact]
    public void TimeSplitPackage_Standalone_ShouldResolveConfiguredClock()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Time:Clock"] = "+08:00" })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(
            new ClockInjectionTests.FixedUtcTimeProvider(
                new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        CloudL.Time.TimeServiceCollectionExtensions.AddCloudLTime(services, configuration);

        using var provider = services.BuildServiceProvider();
        var clock = provider.GetRequiredService<CloudL.Domain.Shared.Time.ICloudLClock>();

        Assert.Equal(new DateTime(2026, 1, 1, 8, 0, 0), clock.Now());
    }

    [Fact]
    public void WebSplitPackage_Standalone_ShouldRegisterExceptionMapping()
    {
        var services = new ServiceCollection();
        CloudL.AspNetCore.Web.Extensions.WebServiceCollectionExtensions.AddCloudLExceptionHandling(services);

        using var provider = services.BuildServiceProvider();

        Assert.NotNull(provider.GetRequiredService<CloudL.AspNetCore.HttpApi.Exceptions.IExceptionMapper>());
    }

    [Fact]
    public void AddCloudLJwtAuthentication_Standalone_ShouldResolveTokenServiceWithItsOwnTimeProvider()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:SecretKey"] = new string('k', 48),
                ["Jwt:Issuer"] = "standalone-jwt-test",
                ["Jwt:Audience"] = "standalone-jwt-test"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCloudLJwtAuthentication(configuration);

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IJwtTokenService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ICurrentUser>());
    }

    [Fact]
    public void SecuritySplitPackage_Standalone_ShouldRegisterJwtAuthentication()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:SecretKey"] = new string('s', 48),
                ["Jwt:Issuer"] = "security-split-test",
                ["Jwt:Audience"] = "security-split-test"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        CloudL.AspNetCore.Security.Extensions.SecurityServiceCollectionExtensions
            .AddCloudLJwtAuthentication(services, configuration);

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IJwtTokenService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ICurrentUser>());
    }

    [Fact]
    public async Task AddCloudLControllers_WithoutJwtOrUmbrella_ShouldStillReturnUnifiedValidationResponse()
    {
        using var host = await new HostBuilder()
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder.UseTestServer();
                webBuilder.UseEnvironment("Production");
                webBuilder.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        ["Logging:RevealSensitiveDataInLogs"] = "false"
                    }));

                webBuilder.ConfigureServices((context, services) =>
                {
                    // 关键：故意不调用 AddCloudLAspNetCore，也没有任何 Jwt:* 配置。
                    services
                        .AddCloudLControllers(context.Configuration)
                        .AddApplicationPart(typeof(ValidatedQueryController).Assembly);
                });

                webBuilder.Configure(app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(endpoints => endpoints.MapControllers());
                });
            })
            .StartAsync();

        using var client = host.GetTestClient();

        var response = await client.GetAsync(
            "/api/validated-query?pageIndex=0&pageSize=0&access_token=should-not-leak");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;

        Assert.False(json["success"]!.GetValue<bool>());
        Assert.Equal(ErrorCodes.ValidationError, json["status_code"]!.GetValue<int>());
        Assert.NotNull(json["errors"]!["page_index"]);
    }
}
