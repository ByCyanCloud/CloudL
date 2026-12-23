using System.ComponentModel.DataAnnotations;
using CloudL.Domain.Shared.Time;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CloudL.Time;

/// <summary>CloudL.Time 包的时间口径注册入口（不依赖 ASP.NET Core）。</summary>
public static class TimeServiceCollectionExtensions
{
    /// <summary>
    /// 只注册并校验时间口径（<c>Time:Clock</c>），随后立即生效；不要求启用整套安全或 HTTP 服务。
    /// </summary>
    /// <remarks>
    /// 非法口径在<strong>服务注册阶段</strong>就失败（早于宿主启动与第一次写入实体）。
    /// 时钟以 <see cref="ICloudLClock"/> 注册到当前容器的 DI，不写进程级 <c>CloudLTime</c> 静态，
    /// 因此同进程多个宿主可以拥有不同口径。需要自定义时钟请在调用本方法<strong>之后</strong>覆盖注册。
    /// </remarks>
    public static IServiceCollection AddCloudLTime(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // 时间口径：本框架不存储时区，库里就是墙上钟时间。
        // Clock = Utc（默认）/ 固定偏移（如 +08:00，与服务器时区无关）/ Local（跟随服务器时区）。
        // ⚠️ 选 Local 时必须把运行环境时区钉死（容器 TZ=Asia/Shanghai），否则不同环境会写出不同的墙上钟。
        services.AddOptions<TimeOptions>()
            .Bind(configuration.GetSection(TimeOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        var timeOptions = configuration.GetSection(TimeOptions.SectionName).Get<TimeOptions>() ?? new TimeOptions();
        var validationResults = new List<ValidationResult>();

        if (!Validator.TryValidateObject(
                timeOptions,
                new ValidationContext(timeOptions),
                validationResults,
                validateAllProperties: true))
        {
            var detail = string.Join(
                "；",
                validationResults
                    .Select(result => result.ErrorMessage)
                    .Where(message => !string.IsNullOrWhiteSpace(message)));

            throw new InvalidOperationException($"{TimeOptions.SectionName} 配置无效：{detail}");
        }

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<ICloudLClock>(serviceProvider =>
            new CloudLClock(timeOptions, serviceProvider.GetRequiredService<TimeProvider>()));

        return services;
    }
}
