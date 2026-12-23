using Mapster;

namespace CloudL.Application.Mapping;

/// <summary>基于容器专属 <see cref="TypeAdapterConfig"/> 的映射实现；不读取/写入 Mapster 全局配置。</summary>
internal sealed class CloudLMapper : ICloudLMapper
{
    private readonly TypeAdapterConfig _config;

    public CloudLMapper(TypeAdapterConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _config = config;
    }

    /// <inheritdoc />
    public TDestination Map<TDestination>(object source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.Adapt<TDestination>(_config)!;
    }

    /// <inheritdoc />
    public TDestination Map<TSource, TDestination>(TSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.Adapt<TDestination>(_config)!;
    }
}
