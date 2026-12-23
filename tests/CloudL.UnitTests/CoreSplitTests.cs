using CloudL.Application;
using CloudL.Application.Contracts.IServices;
using CloudL.Domain.Entities;
using CloudL.Domain.Shared.Time;
using Xunit;

namespace CloudL.UnitTests;

/// <summary>
/// Core 拆分与类型转发守卫：旧引用 CloudL.Core 的源码能编译，运行时类型则落在四个拆分包中，
/// 不会出现类型重复或仍留在 Core 元包里的情况。
/// </summary>
public class CoreSplitTests
{
    [Fact]
    public void PublicTypes_ShouldResolveToSplitAssemblies()
    {
        Assert.Equal("CloudL.Domain.Shared", typeof(CloudLClock).Assembly.GetName().Name);
        Assert.Equal("CloudL.Domain", typeof(Entity<>).Assembly.GetName().Name);
        Assert.Equal("CloudL.Application.Contracts", typeof(ICurrentUser).Assembly.GetName().Name);
        Assert.Equal("CloudL.Application", typeof(ApplicationModule).Assembly.GetName().Name);
    }

    [Fact]
    public void TimeRegistration_ShouldResolveToDedicatedAssembly()
    {
        Assert.Equal("CloudL.Time", typeof(CloudL.Time.TimeServiceCollectionExtensions).Assembly.GetName().Name);
    }
}
