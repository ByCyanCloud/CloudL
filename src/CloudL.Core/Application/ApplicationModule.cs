using System.Reflection;
using CloudL.Application.DomainEvents;
using CloudL.Application.Mapping;
using CloudL.Domain.DomainEvents;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CloudL.Application;

/// <summary>
/// CloudL.Core 的依赖注入入口。
/// </summary>
public static class ApplicationModule
{
    /// <summary>
    /// 注册核心服务：领域事件分发器与 Mapster 全局约定（兼容直接 <c>.Adapt&lt;T&gt;()</c> 的旧路径）。
    /// </summary>
    /// <param name="services">服务集合。</param>
    /// <param name="mappingAssemblies">包含 Mapster <c>IRegister</c> 实现的业务程序集（可选）。</param>
    /// <remarks>
    /// <c>AddCloudLCore</c> 会写入 Mapster 进程级 <c>TypeAdapterConfig.GlobalSettings</c>，同进程多宿主会互相影响。
    /// 新应用若要容器隔离映射，请使用 <see cref="AddCloudLApplication"/> 并注入
    /// <see cref="ICloudLMapper"/>，不要直接调用 <c>.Adapt&lt;T&gt;()</c>。
    /// </remarks>
    public static IServiceCollection AddCloudLCore(
        this IServiceCollection services,
        params Assembly[] mappingAssemblies)
    {
        ArgumentNullException.ThrowIfNull(services);

        MapsterFrameworkConfig.Configure(mappingAssemblies);

        services.TryAddSingleton(new DomainEventDispatchOptions());
        services.TryAddScoped<IDomainEventDispatcher, DomainEventDispatcher>();

        return services;
    }

    /// <summary>
    /// 注册应用层核心服务：领域事件分发器 + 容器隔离的 <see cref="ICloudLMapper"/>。
    /// 不调用 Mapster 全局配置，适合同进程多宿主/并行测试等需要隔离的场景。
    /// </summary>
    /// <param name="services">服务集合。</param>
    /// <param name="mappingAssemblies">包含 Mapster <c>IRegister</c> 实现的业务程序集；请一次传入全部程序集。</param>
    public static IServiceCollection AddCloudLApplication(
        this IServiceCollection services,
        params Assembly[] mappingAssemblies)
    {
        ArgumentNullException.ThrowIfNull(services);

        var mappingConfig = MapsterFrameworkConfig.CreateConfig(mappingAssemblies);
        services.TryAddSingleton<ICloudLMapper>(_ => new CloudLMapper(mappingConfig));
        services.TryAddSingleton(new DomainEventDispatchOptions());
        services.TryAddScoped<IDomainEventDispatcher, DomainEventDispatcher>();

        return services;
    }

    /// <summary>
    /// 注册一个领域事件处理器。
    /// </summary>
    /// <typeparam name="TDomainEvent">领域事件类型。</typeparam>
    /// <typeparam name="TDomainEventHandler">处理器实现类型。</typeparam>
    public static IServiceCollection AddDomainEventHandler<TDomainEvent, TDomainEventHandler>(
        this IServiceCollection services)
        where TDomainEvent : IDomainEvent
        where TDomainEventHandler : class, IDomainEventHandler<TDomainEvent>
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IDomainEventHandler<TDomainEvent>, TDomainEventHandler>();

        return services;
    }
}
