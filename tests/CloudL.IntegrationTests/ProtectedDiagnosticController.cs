using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CloudL.IntegrationTests;

/// <summary>需要认证的测试端点：用于覆盖 JWT Challenge 写统一响应与认证失败日志的路径。</summary>
[ApiController]
[Route("api/protected-diagnostic")]
[Authorize]
public sealed class ProtectedDiagnosticController : ControllerBase
{
    [HttpGet]
    public ActionResult<string> Get() => Ok("ok");
}
