using CloudL.AspNetCore.Configuration;
using CloudL.AspNetCore.HttpApi.Base;
using CloudL.AspNetCore.HttpApi.Extensions;
using CloudL.AspNetCore.HttpApi.Filters;
using CloudL.AspNetCore.Infrastructure.Services;
using CloudL.AspNetCore.Json;
using CloudL.AspNetCore.Logging;
using Xunit;

namespace CloudL.UnitTests;

/// <summary>从 CloudL.AspNetCore 拆出的 HTTP 客户端类型应真实位于新程序集（旧类型经转发仍可用）。</summary>
public class AspNetCoreSplitTests
{
    [Fact]
    public void HttpClientsTypes_ShouldResolveToDedicatedAssembly()
    {
        Assert.Equal("CloudL.AspNetCore.HttpClients", typeof(HttpClientEntryOptions).Assembly.GetName().Name);
        Assert.Equal("CloudL.AspNetCore.HttpClients", typeof(HttpClientService).Assembly.GetName().Name);
    }

    [Fact]
    public void LoggingTypes_ShouldResolveToDedicatedAssembly()
    {
        Assert.Equal("CloudL.AspNetCore.Logging", typeof(SensitiveDataLoggingOptions).Assembly.GetName().Name);
        Assert.Equal("CloudL.AspNetCore.Logging", typeof(ISensitiveDataLogPolicy).Assembly.GetName().Name);
        Assert.Equal("CloudL.AspNetCore.Logging", typeof(SensitiveDataLogPolicy).Assembly.GetName().Name);
        Assert.Equal("CloudL.AspNetCore.Logging", typeof(SensitiveDataRedactor).Assembly.GetName().Name);
    }

    [Fact]
    public void SecurityTypes_ShouldResolveToDedicatedAssembly()
    {
        Assert.Equal("CloudL.AspNetCore.Security", typeof(JwtOptions).Assembly.GetName().Name);
        Assert.Equal("CloudL.AspNetCore.Security", typeof(LoginProtectionOptions).Assembly.GetName().Name);
        Assert.Equal("CloudL.AspNetCore.Security", typeof(PasswordHasherOptions).Assembly.GetName().Name);
        Assert.Equal("CloudL.AspNetCore.Security", typeof(CurrentUser).Assembly.GetName().Name);
        Assert.Equal("CloudL.AspNetCore.Security", typeof(JwtTokenService).Assembly.GetName().Name);
        Assert.Equal("CloudL.AspNetCore.Security", typeof(Pbkdf2PasswordHasher).Assembly.GetName().Name);
        Assert.Equal("CloudL.AspNetCore.Security", typeof(InMemoryLoginAttemptGuard).Assembly.GetName().Name);
        Assert.Equal("CloudL.AspNetCore.Security", typeof(InMemoryRefreshTokenStore).Assembly.GetName().Name);
    }

    [Fact]
    public void WebTypes_ShouldResolveToDedicatedAssembly()
    {
        Assert.Equal("CloudL.AspNetCore.Web", typeof(CorsOptions).Assembly.GetName().Name);
        Assert.Equal("CloudL.AspNetCore.Web", typeof(CloudL.AspNetCore.Extensions.RateLimitingExtensions).Assembly.GetName().Name);
        Assert.Equal("CloudL.AspNetCore.Web", typeof(BaseApiController).Assembly.GetName().Name);
        Assert.Equal("CloudL.AspNetCore.Web", typeof(ApiResponse).Assembly.GetName().Name);
        Assert.Equal("CloudL.AspNetCore.Web", typeof(ValidationFilter).Assembly.GetName().Name);
        Assert.Equal("CloudL.AspNetCore.Web", typeof(CloudLJson).Assembly.GetName().Name);
        Assert.Equal("CloudL.AspNetCore.Web", typeof(CloudL.AspNetCore.Web.Extensions.WebApplicationBuilderExtensions).Assembly.GetName().Name);
    }
}
