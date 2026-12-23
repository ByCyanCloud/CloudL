using CloudL.AspNetCore.Configuration;
using CloudL.AspNetCore.Infrastructure.Services;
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
}
