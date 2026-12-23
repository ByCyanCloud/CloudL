using System.Net;
using CloudL.AspNetCore.HttpApi.Extensions;
using CloudL.AspNetCore.HttpApi.Exceptions;
using CloudL.AspNetCore.Logging;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CloudL.AspNetCore.HttpApi.Middlewares;

/// <summary>
/// 全局异常处理中间件：把异常转换为统一的 <see cref="ApiResponse{T}"/>。
/// 异常映射由注入的 <see cref="IExceptionMapper"/> 决定，默认使用 <see cref="DefaultExceptionMapper"/>。
/// <para><strong>安全约定</strong>：只有框架定义的业务异常才把消息透传给调用方；
/// 其余异常（含 BCL 的 <c>ArgumentException</c>/<c>InvalidOperationException</c>/<c>KeyNotFoundException</c>）
/// 一律返回通用消息 —— 它们几乎都是代码缺陷而不是调用方输入问题。</para>
/// <para>请求体与 Authorization 头写日志前交给 <see cref="ISensitiveDataLogPolicy"/>：默认明文
/// （<c>Logging:RevealSensitiveDataInLogs</c> 为 <c>true</c>），显式设为 <c>false</c> 时脱敏；堆栈仅在开发环境、且仅对 5xx 返回。</para>
/// </summary>
public class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;
    private readonly IHostEnvironment _environment;
    private readonly ISensitiveDataLogPolicy _sensitiveDataLogPolicy;
    private readonly IExceptionMapper _exceptionMapper;

    /// <summary>
    /// 为<strong>二进制兼容</strong>保留的旧构造：使用框架默认策略
    /// （明文，与 <c>Logging:RevealSensitiveDataInLogs</c> 不配置时的默认值一致）。
    /// </summary>
    public ExceptionHandlingMiddleware(
        RequestDelegate next,
        ILogger<ExceptionHandlingMiddleware> logger,
        IHostEnvironment environment)
        : this(next, logger, environment, SensitiveDataLogPolicy.Default, DefaultExceptionMapper.Instance)
    {
    }

    /// <summary>
    /// 为<strong>二进制兼容</strong>保留的旧构造：使用框架默认异常映射。
    /// </summary>
    public ExceptionHandlingMiddleware(
        RequestDelegate next,
        ILogger<ExceptionHandlingMiddleware> logger,
        IHostEnvironment environment,
        ISensitiveDataLogPolicy sensitiveDataLogPolicy)
        : this(next, logger, environment, sensitiveDataLogPolicy, DefaultExceptionMapper.Instance)
    {
    }

    /// <summary>
    /// DI 激活（<c>UseMiddleware&lt;T&gt;()</c>）使用的构造。<see cref="ActivatorUtilitiesConstructorAttribute"/>
    /// 用来在"保留旧构造"的前提下明确指定它，避免多个公开构造带来的歧义。
    /// </summary>
    [ActivatorUtilitiesConstructor]
    public ExceptionHandlingMiddleware(
        RequestDelegate next,
        ILogger<ExceptionHandlingMiddleware> logger,
        IHostEnvironment environment,
        ISensitiveDataLogPolicy sensitiveDataLogPolicy,
        IExceptionMapper exceptionMapper)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(sensitiveDataLogPolicy);
        ArgumentNullException.ThrowIfNull(exceptionMapper);

        _next = next;
        _logger = logger;
        _environment = environment;
        _sensitiveDataLogPolicy = sensitiveDataLogPolicy;
        _exceptionMapper = exceptionMapper;
    }

    /// <summary>处理请求。</summary>
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            await _next(context).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // 客户端主动断开：不是服务端错误，也不应再尝试写响应体
            _logger.LogInformation(
                "请求被客户端取消: {Method} {Path}",
                context.Request.Method, context.Request.Path);
        }
        catch (Exception exception)
        {
            await HandleExceptionAsync(context, exception).ConfigureAwait(false);
        }
    }

    private async Task HandleExceptionAsync(HttpContext context, Exception exception)
    {
        var errorId = Guid.NewGuid().ToString("N");
        var mapping = _exceptionMapper.Map(exception);
        var statusCode = mapping.StatusCode;

        var errorDetail = _environment.IsDevelopment() && statusCode >= HttpStatusCode.InternalServerError
            ? exception.ToString()
            : null;

        var response = ApiResponse<object>.Fail(
            mapping.BusinessCode,
            mapping.Message,
            errorDetail,
            errorId: errorId);

        if (context.Response.HasStarted)
        {
            _logger.LogError(
                exception,
                "响应已开始，无法写出统一错误响应\n[ErrorId={ErrorId}] {Method} {Path}",
                errorId, context.Request.Method, context.Request.Path);
            return;
        }

        var requestBody = _sensitiveDataLogPolicy.FormatBody(
            await context.Request.ReadBodyAsync().ConfigureAwait(false));

        await ApiResponseWriter.WriteAsync(context, (int)statusCode, response).ConfigureAwait(false);

        WriteLog(context, exception, response, requestBody, statusCode);
    }

    private void WriteLog(
        HttpContext context,
        Exception exception,
        ApiResponse<object> response,
        string requestBody,
        HttpStatusCode statusCode)
    {
        var authHeader = _sensitiveDataLogPolicy.FormatAuthorizationHeader(
            context.Request.Headers.Authorization.ToString());
        var queryString = _sensitiveDataLogPolicy.FormatQueryString(context.Request.QueryString.Value);

        // 日志级别直接由映射出的状态码决定：5xx 是服务端问题（Error），4xx 是预期内的业务问题（Warning）。
        // 用状态码判断，而不是再维护一份"预期异常清单"，避免两处规则随时间不一致。
        if (statusCode >= HttpStatusCode.InternalServerError)
        {
            _logger.LogError(
                exception,
                "未处理的异常\n[Response]\nstatusCode={StatusCode}, errorId={ErrorId}, message={Message}\n[Request]\n{Method} {Path}{QueryString}\n[Auth]\n{AuthHeader}\n[Body]\n{Body}",
                response.StatusCode, response.ErrorId, response.Message,
                context.Request.Method, context.Request.Path, queryString,
                authHeader, requestBody);
            return;
        }

        _logger.LogWarning(
            "业务异常\n[Response]\nstatusCode={StatusCode}, errorId={ErrorId}, message={Message}\n[Request]\n{Method} {Path}{QueryString}\n[Auth]\n{AuthHeader}\n[Body]\n{Body}",
            response.StatusCode, response.ErrorId, response.Message,
            context.Request.Method, context.Request.Path, queryString,
            authHeader, requestBody);
    }

}
