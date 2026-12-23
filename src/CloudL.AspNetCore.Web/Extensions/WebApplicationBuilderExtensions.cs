using CloudL.AspNetCore.HttpApi.Middlewares;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace CloudL.AspNetCore.Web.Extensions;

/// <summary>Web 拆分包提供的应用管道入口（异常处理中间件与请求体缓冲）。</summary>
public static class WebApplicationBuilderExtensions
{
    /// <summary>
    /// 启用框架的统一异常中间件；异常由 DI 中的 <c>IExceptionMapper</c> 映射，默认使用
    /// <see cref="CloudL.AspNetCore.HttpApi.Exceptions.DefaultExceptionMapper"/>。
    /// </summary>
    public static IApplicationBuilder UseCloudLExceptionHandling(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.UseMiddleware<ExceptionHandlingMiddleware>();
    }

    /// <summary>
    /// 只为"需要事后回读请求体"的请求启用请求体缓冲：<strong>非 multipart 且体积可控</strong>。
    /// </summary>
    /// <remarks>
    /// <para>为什么不能无条件调用 <c>Request.EnableBuffering()</c>：它会把请求体换成缓冲流
    /// （默认 30KB 以内驻留内存，超出则落<strong>临时文件</strong>）。对文件上传而言，MVC 读 multipart
    /// 时本来就会把文件写到自己的临时文件，缓冲流会再写一份 —— 双倍磁盘 I/O；
    /// 容器里 <c>/tmp</c> 挂 tmpfs 且容量小时，大文件上传甚至会把 <c>/tmp</c> 写满。</para>
    /// <para>被跳过的请求（multipart 或超大体积）在异常/验证失败日志里会显示空请求体 —— 这是刻意的取舍。</para>
    /// </remarks>
    public static IApplicationBuilder UseCloudLRequestBodyBuffering(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.Use(async (context, next) =>
        {
            var contentLength = context.Request.ContentLength;
            var isMultipart = context.Request.ContentType?.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase) == true;

            // 分块传输（ContentLength 为 null）无法预判大小，同样不缓冲 —— 否则收窄就落空了
            var isUnknownSize = contentLength is null;
            var isTooLarge = contentLength > 64 * 1024;

            if (!isMultipart && !isUnknownSize && !isTooLarge)
            {
                context.Request.EnableBuffering();
            }

            await next(context).ConfigureAwait(false);
        });
    }
}
