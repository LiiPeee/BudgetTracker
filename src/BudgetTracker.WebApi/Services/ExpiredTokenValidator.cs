using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using BudgetTracker.Application.Service;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace BudgetTracker.WebApi.Services;

public class ExpiredTokenValidator : IExpiredTokenValidator
{
    private const string BearerPrefix = "Bearer ";
    private readonly TokenValidationParameters _baseParameters;

    public ExpiredTokenValidator(IOptionsMonitor<JwtBearerOptions> options)
    {
        // As opções do JwtBearer são nomeadas pelo esquema; CurrentValue traria um objeto sem chave.
        _baseParameters = options.Get(JwtBearerDefaults.AuthenticationScheme).TokenValidationParameters;
    }

    public long? GetAccountIdFromExpiredToken(string? authorizationHeader) => ReadExpiredToken(authorizationHeader)?.AccountId;

    public (long AccountId, long? SessionId)? ReadExpiredToken(string? authorizationHeader)
    {
        if (string.IsNullOrWhiteSpace(authorizationHeader))
            return null;

        if (!authorizationHeader.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
            return null;

        var token = authorizationHeader[BearerPrefix.Length..].Trim();
        var handler = new JwtSecurityTokenHandler();

        if (!handler.CanReadToken(token))
            return null;

        var parameters = _baseParameters.Clone();
        parameters.ValidateLifetime = false;

        try
        {
            var principal = handler.ValidateToken(token, parameters, out _);
            if (!long.TryParse(principal.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var accountId))
                return null;

            long? sessionId = long.TryParse(principal.FindFirst(SessionService.SessionClaim)?.Value, out var id) ? id : null;
            return (accountId, sessionId);
        }
        catch
        {
            return null;
        }
    }
}
