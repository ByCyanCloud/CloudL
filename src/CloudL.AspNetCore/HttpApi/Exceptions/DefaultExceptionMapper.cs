using System.Net;
using CloudL.Domain.Shared.Constants;
using CloudL.Domain.Shared.Exceptions;

namespace CloudL.AspNetCore.HttpApi.Exceptions;

/// <summary>
/// 框架默认异常映射。只有框架定义的业务异常才透传消息，其余异常一律按 500 + 通用消息处理。
/// </summary>
public sealed class DefaultExceptionMapper : IExceptionMapper
{
    /// <summary>无依赖的共享实例，供保留的旧构造与手工装配使用。</summary>
    public static DefaultExceptionMapper Instance { get; } = new();

    /// <inheritdoc />
    public ExceptionMapping Map(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        // 注意：子类必须排在父类之前（Unauthorized / Forbidden / NotFound / TooManyRequests 都继承 BusinessException；
        // DownstreamTimeoutException 继承 DownstreamServiceException）。
        return exception switch
        {
            UnauthorizedBusinessException unauthorized =>
                new(HttpStatusCode.Unauthorized, unauthorized.BusinessCode, unauthorized.Message),
            ForbiddenBusinessException forbidden =>
                new(HttpStatusCode.Forbidden, forbidden.BusinessCode, forbidden.Message),
            NotFoundException notFound =>
                new(HttpStatusCode.NotFound, notFound.BusinessCode, notFound.Message),
            BusinessConflictException conflict =>
                new(HttpStatusCode.Conflict, ErrorCodes.Conflict, conflict.Message),
            ConcurrencyConflictException concurrency =>
                new(HttpStatusCode.Conflict, ErrorCodes.Conflict, concurrency.Message),
            DownstreamTimeoutException timeout =>
                new(HttpStatusCode.GatewayTimeout, timeout.BusinessCode, timeout.Message),
            DownstreamServiceException downstream =>
                new(HttpStatusCode.BadGateway, downstream.BusinessCode, downstream.Message),
            TooManyRequestsException tooManyRequests =>
                new(HttpStatusCode.TooManyRequests, tooManyRequests.BusinessCode, tooManyRequests.Message),
            BusinessException business =>
                new(HttpStatusCode.BadRequest, business.BusinessCode, business.Message),
            _ =>
                new(HttpStatusCode.InternalServerError, ErrorCodes.ServerError, "服务器内部错误")
        };
    }
}
