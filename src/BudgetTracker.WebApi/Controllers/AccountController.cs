using System.Security.Claims;
using BudgetTracker.Application.Service;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BudgetTracker.WebApi.Controllers;

[Route("api/[controller]")]
[ApiController]
[Authorize(Roles = "User,Admin")]
public class AccountController(AccountDeletionService deletion) : ControllerBase
{
    public sealed record ConfirmDeletionRequest(string? Code);

    private long AccountId => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    /// <summary>Envia ao e-mail da conta um código que confirma a exclusão.</summary>
    [HttpPost("[action]")]
    public async Task<ActionResult> RequestDeletion()
    {
        await deletion.RequestAsync(AccountId);
        return Ok();
    }

    /// <summary>Apaga a conta e todos os dados dela. Não tem volta.</summary>
    [HttpPost("[action]")]
    public async Task<ActionResult> ConfirmDeletion([FromBody] ConfirmDeletionRequest request)
    {
        await deletion.ConfirmAsync(AccountId, request.Code);
        return Ok();
    }
}
