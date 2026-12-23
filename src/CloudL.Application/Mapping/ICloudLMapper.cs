namespace CloudL.Application.Mapping;

/// <summary>
/// 容器级对象映射入口（由 <c>AddCloudLApplication</c> 注册）。
/// 与静态 <c>.Adapt&lt;T&gt;()</c> 使用的 Mapster 全局配置隔离，同一进程内的多个宿主可以有各自的映射注册。
/// </summary>
public interface ICloudLMapper
{
    /// <summary>把源对象映射为目标类型。</summary>
    TDestination Map<TDestination>(object source);

    /// <summary>把源对象映射为目标类型（强类型源重载）。</summary>
    TDestination Map<TSource, TDestination>(TSource source);
}
