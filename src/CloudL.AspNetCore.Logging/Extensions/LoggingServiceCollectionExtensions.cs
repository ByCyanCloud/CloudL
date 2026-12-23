using CloudL.AspNetCore.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CloudL.AspNetCore.Logging.Extensions;

/// <summary>
/// Logging 拆分包的最小注册入口；只需要敏感日志策略/脱敏能力的宿主可只引用本包。
/// </summary>
public static class LoggingServiceCollectionExtensions
{
    /// <summary>
    /// 注册日志敏感信息策略（<c>Logging:RevealSensitiveDataInLogs</c> 与 <see cref="ISensitiveDataLogPolicy"/>）。
    /// </summary>
    public static IServiceCollection AddCloudLSensitiveDataLogging(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<SensitiveDataLoggingOptions>()
            .Bind(configuration.GetSection(SensitiveDataLoggingOptions.SectionName));

        services.TryAddSingleton<ISensitiveDataLogPolicy, SensitiveDataLogPolicy>();

        return services;
    }
}
