using CloudL.AspNetCore.Json;
using Microsoft.AspNetCore.Http;

namespace CloudL.AspNetCore.HttpApi.Extensions;

/// <summary>
/// 写出统一 JSON 响应体的唯一底层出口，避免异常中间件、JWT 与限流各自设置状态码 / Content-Type 时漂移。
/// </summary>
internal static class ApiResponseWriter
{
    public static Task WriteAsync<TResponse>(
        HttpContext context,
        int statusCode,
        TResponse response,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";

        return context.Response.WriteAsync(
            CloudLJson.Serialize(response),
            cancellationToken);
    }
}
