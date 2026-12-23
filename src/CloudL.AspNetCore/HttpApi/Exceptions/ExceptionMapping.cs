using System.Net;

namespace CloudL.AspNetCore.HttpApi.Exceptions;

/// <summary>
/// 一次异常到 HTTP 响应语义的映射结果。
/// </summary>
/// <param name="StatusCode">HTTP 状态码。</param>
/// <param name="BusinessCode">统一响应体里的业务码。</param>
/// <param name="Message">返回给调用方的安全消息（由映射实现负责避免泄露内部细节）。</param>
public sealed record ExceptionMapping(HttpStatusCode StatusCode, int BusinessCode, string Message);
