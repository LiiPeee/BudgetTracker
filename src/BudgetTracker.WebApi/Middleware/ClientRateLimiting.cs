using System.Security.Claims;
using System.Threading.RateLimiting;

/// <summary>
/// Cota por quem faz o pedido: a conta, quando há um token válido; senão o IP. Complementa o limite
/// por IP, que sozinho faria aparelhos atrás do mesmo IP (operadoras) bloquearem uns aos outros.
/// Precisa rodar depois da autenticação.
/// </summary>
public static class ClientRateLimiting
{
    public static IServiceCollection AddClientRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        return services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                var accountId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
                var client = accountId is null ? $"ip:{context.Connection.RemoteIpAddress}" : $"account:{accountId}";
                // Uma cota por rota, como o limite por IP.
                var route = $"{context.Request.Method}:{context.Request.Path.Value?.ToLowerInvariant()}";

                return RateLimitPartition.GetFixedWindowLimiter($"{client}|{route}", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = configuration.GetValue("RateLimit:GeneralPerMinute", 100),
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                });
            });
        });
    }
}
