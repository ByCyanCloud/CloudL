using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Serilog.Events;

namespace CloudL.AspNetCore.Logging.Extensions;

/// <summary>Logging 拆分包提供的请求日志管道入口。</summary>
public static class RequestLoggingApplicationBuilderExtensions
{
    /// <summary>这些路径的请求日志降级为 Verbose，避免健康检查与接口文档淹没业务日志。</summary>
    private static readonly string[] NoisePaths = ["/health", "/swagger", "/favicon.ico"];

    /// <summary>
    /// 启用请求日志：每个请求输出一条结构化摘要
    /// （方法、路径、经 <see cref="ISensitiveDataLogPolicy"/> 处理的 query、状态码、耗时、TraceId、客户端 IP、用户名）。
    /// </summary>
    public static IApplicationBuilder UseCloudLRequestLogging(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var sensitiveDataLogPolicy = app.ApplicationServices.GetRequiredService<ISensitiveDataLogPolicy>();

        return app.UseSerilogRequestLogging(options =>
        {
            options.MessageTemplate =
                "{RequestMethod} {RequestPath}{RedactedQuery} -> {StatusCode} in {Elapsed:0.0} ms";

            options.GetLevel = ResolveLevel;

            options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
            {
                diagnosticContext.Set("TraceId", httpContext.TraceIdentifier);
                diagnosticContext.Set(
                    "RedactedQuery",
                    sensitiveDataLogPolicy.FormatQueryString(httpContext.Request.QueryString.Value));

                var clientIp = httpContext.Connection.RemoteIpAddress?.ToString();
                if (!string.IsNullOrEmpty(clientIp))
                    diagnosticContext.Set("ClientIp", clientIp);

                var userName = httpContext.User?.Identity?.Name;
                if (!string.IsNullOrEmpty(userName))
                    diagnosticContext.Set("UserName", userName);
            };
        });
    }

    private static LogEventLevel ResolveLevel(
        HttpContext httpContext,
        double elapsedMilliseconds,
        Exception? exception)
    {
        if (exception is not null || httpContext.Response.StatusCode >= StatusCodes.Status500InternalServerError)
            return LogEventLevel.Error;

        if (httpContext.Response.StatusCode >= StatusCodes.Status400BadRequest)
            return LogEventLevel.Warning;

        foreach (var noisePath in NoisePaths)
        {
            if (httpContext.Request.Path.StartsWithSegments(noisePath, StringComparison.OrdinalIgnoreCase))
                return LogEventLevel.Verbose;
        }

        return LogEventLevel.Information;
    }
}
