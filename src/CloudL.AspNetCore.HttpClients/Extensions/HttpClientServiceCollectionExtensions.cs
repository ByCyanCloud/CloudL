using System.Net.Http.Headers;
using CloudL.Application.Contracts.IServices;
using CloudL.AspNetCore.Configuration;
using CloudL.AspNetCore.Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace CloudL.AspNetCore.HttpClients;

/// <summary>
/// HttpClients 拆分包的最小注册入口。既有项目继续使用 <c>CloudL.AspNetCore.Extensions</c> 下的同名扩展即可；
/// 只需要 <c>IHttpClientService</c> 的宿主可只引用本包。
/// </summary>
public static class HttpClientServiceCollectionExtensions
{
    /// <summary>
    /// 注册具名 HTTP 客户端、配置绑定与 <see cref="IHttpClientService"/>。
    /// </summary>
    public static IServiceCollection AddCloudLHttpClients(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions();
        services.AddHttpContextAccessor();
        services.TryAddScoped<IHttpClientService, HttpClientService>();

        var sections = configuration.GetSection(HttpClientEntryOptions.SectionName).GetChildren().ToList();

        if (sections.All(section =>
                !string.Equals(section.Key, IHttpClientService.DefaultClientName, StringComparison.Ordinal)))
        {
            // 配置中未定义 Default 客户端时补一个，保证默认调用（省略 clientName）可用
            services.AddHttpClient(IHttpClientService.DefaultClientName, client =>
            {
                client.Timeout = TimeSpan.FromSeconds(30);
                client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            });
        }

        foreach (var section in sections)
        {
            var clientName = section.Key;
            services.Configure<HttpClientEntryOptions>(clientName, section);

            services.AddHttpClient(clientName, (serviceProvider, client) =>
            {
                var entry = serviceProvider
                    .GetRequiredService<IOptionsMonitor<HttpClientEntryOptions>>()
                    .Get(clientName);

                if (!string.IsNullOrWhiteSpace(entry.BaseUrl)
                    && Uri.TryCreate(entry.BaseUrl, UriKind.Absolute, out var baseAddress))
                {
                    client.BaseAddress = baseAddress;
                }

                client.Timeout = TimeSpan.FromSeconds(entry.TimeoutSeconds);
                client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            });
        }

        return services;
    }
}
