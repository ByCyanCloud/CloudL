using CloudL.Application;
using CloudL.Application.Mapping;
using Mapster;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CloudL.UnitTests;

/// <summary>
/// 容器级映射必须与 Mapster 进程级 GlobalSettings 隔离：同进程多个宿主/测试并行时互不污染。
/// </summary>
public class CloudLMapperTests
{
    [Fact]
    public void AddCloudLApplication_MapperShouldIgnoreGlobalOverride()
    {
        // 先给全局配置写一个完全不同的映射，模拟同进程另一宿主/旧代码的静态配置。
        TypeAdapterConfig.GlobalSettings
            .NewConfig<MapperSource, MapperDestination>()
            .Map(destination => destination.Label, source => "global:" + source.Name);

        var services = new ServiceCollection();
        services.AddCloudLApplication(typeof(CloudLMapperTests).Assembly);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var mapper = scope.ServiceProvider.GetRequiredService<ICloudLMapper>();
        var source = new MapperSource { Name = "x" };

        // 容器中的 mapper 使用 AddCloudLApplication 扫描出的独立 TypeAdapterConfig。
        Assert.Equal("container:x", mapper.Map<MapperDestination>(source).Label);
        Assert.Equal("container:x", mapper.Map<MapperSource, MapperDestination>(source).Label);

        // 直接 .Adapt 的旧路径仍然使用全局配置（保持源码兼容，但不受容器隔离保护）。
        Assert.Equal("global:x", source.Adapt<MapperDestination>().Label);
    }
}

public sealed class MapperSource
{
    public string Name { get; set; } = string.Empty;
}

public sealed class MapperDestination
{
    public string Label { get; set; } = string.Empty;
}

public sealed class IsolatedMapperRegister : IRegister
{
    public void Register(TypeAdapterConfig config)
    {
        config.NewConfig<MapperSource, MapperDestination>()
            .Map(destination => destination.Label, source => "container:" + source.Name);
    }
}
