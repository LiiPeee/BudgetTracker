using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BudgetTracker.WebApi.Controllers;

/// <summary>
/// Configuração pública que o app lê ao abrir. Uma versão abaixo da mínima pede atualização, para
/// a API poder mudar sem deixar aparelhos antigos quebrados.
/// </summary>
[Route("api/[controller]")]
[ApiController]
[AllowAnonymous]
public class AppConfigController(IConfiguration configuration) : ControllerBase
{
    public sealed record AppConfigResponse(string MinimumAppVersion);

    [HttpGet]
    public ActionResult<AppConfigResponse> Get() =>
        Ok(new AppConfigResponse(configuration["App:MinimumVersion"] ?? "1.0.0"));
}
