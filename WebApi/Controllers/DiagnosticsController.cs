
using Business.Services.Logging.Middleware;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace WebApi.Controllers
{
    [Authorize]
    [Route("api/[controller]")]
    [ApiController]
    public class DiagnosticsController : ControllerBase
    {
        private readonly ILogger<DiagnosticsController> _logger;

        public DiagnosticsController(ILogger<DiagnosticsController> logger)
        {
            _logger = logger;
        }

        // GET api/diagnostics/whoami
        [HttpGet("whoami")]
        public IActionResult WhoAmI()
        {
            //_logger.LogInformation(
            //    "=== [8] CONTROLLER whoami is running | Items[CorrelationId]={CorrelationId} | enricher ClientIp={ClientIp} | enricher UserId={EnricherUserId} | real user id={RealUserId}",
            //    HttpContext.Items["CorrelationId"],
                //HttpContextEnricher.GetClientIp(HttpContext),
                //HttpContextEnricher.GetUserId(HttpContext) ?? "null",
                //User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "none");

            return Ok(new
            {
                Authenticated = User?.Identity?.IsAuthenticated ?? false,
                AuthenticationType = User?.Identity?.AuthenticationType,
                Name = User?.Identity?.Name,
                Claims = User?.Claims.Select(c => new { c.Type, c.Value }).ToArray()
            });
        }
    }
}
















//using Microsoft.AspNetCore.Authorization;
//using Microsoft.AspNetCore.Mvc;
//using WebApi.Logging.Middleware;

//// For more information on enabling Web API for empty projects, visit https://go.microsoft.com/fwlink/?LinkID=397860

//namespace WebApi.Controllers
//{
//    [Authorize]
//    [Route("api/[controller]")]
//    [ApiController]


//    public class DiagnosticsController : ControllerBase
//    {
//        private readonly ILogger<DiagnosticsController> _logger;

//        public DiagnosticsController(RequestDelegate next,
//            ILogger<DiagnosticsController> logger)
//        {

//            _logger = logger;
//        }


//        // GET api/diagnostics/whoami
//        [HttpGet("whoami")]
//        public IActionResult WhoAmI()
//        {
//            _logger.LogInformation("=== 5 CONTROLLER whoami is running ===");
//            return Ok(new
//            {

//                Authenticated = User?.Identity?.IsAuthenticated ?? false,
//                AuthenticationType = User?.Identity?.AuthenticationType,
//                Name = User?.Identity?.Name,
//                Claims = User?.Claims.Select(c => new { c.Type, c.Value }).ToArray()

//            });
//        }

//    }
//}
