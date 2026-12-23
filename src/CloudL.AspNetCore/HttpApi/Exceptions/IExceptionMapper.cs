namespace CloudL.AspNetCore.HttpApi.Exceptions;

/// <summary>
/// 异常到 HTTP 状态码 / 业务码 / 响应消息的映射策略。
/// 替换为自定义实现即可让业务异常类型拥有自己的映射，无需修改框架中间件。
/// </summary>
/// <remarks>
/// 映射实现返回的 <see cref="ExceptionMapping.Message"/> 会直接返回给调用方；
/// 对未知异常应使用通用消息，避免把异常详情或实现细节泄露出去。
/// </remarks>
public interface IExceptionMapper
{
    /// <summary>把异常映射为响应语义。</summary>
    ExceptionMapping Map(Exception exception);
}
