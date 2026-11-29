using AspNetCoreRateLimit;
using BudgetTracker.Application;
using BudgetTracker.Core.Domain.Options;
using BudgetTracker.Infrastructure;
using DotNetEnv;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using System.Text;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("appsettings.json", optional: true, reloadOnChange: true)
    .AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.json", optional: true)
    .AddEnvironmentVariables();

Env.Load();

builder.Services.ConfigureApplicationServicesWebApi(builder.Configuration);
builder.Services.AddInfrastructureWebApi(builder.Configuration);
builder.Services.AddScoped<BudgetTracker.WebApi.Services.IExpiredTokenValidator, BudgetTracker.WebApi.Services.ExpiredTokenValidator>();

// API stateless: o JWT é o esquema padrão de autenticação E de challenge, para que
// endpoints [Authorize] validem o Bearer token e retornem 401 em falha. Cookie/Google
// ficam registrados (para um eventual fluxo de login Google), mas NÃO como padrão —
// senão o challenge cairia num redirect 302 para o Google em vez de 401.
var jwtToken = builder.Configuration["Jwt:Token"];
// Os tokens são assinados com HMAC-SHA512, que exige chave de pelo menos 64 bytes.
if (string.IsNullOrWhiteSpace(jwtToken) || Encoding.UTF8.GetByteCount(jwtToken) < 64)
    throw new InvalidOperationException("Jwt:Token must be configured with at least 64 bytes.");

builder.Services.AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwtToken)),
            ClockSkew = TimeSpan.Zero
        };
    })
    .AddCookie();

var googleClientId = builder.Configuration["Google:ClientId"];
var googleClientSecret = builder.Configuration["Google:ClientSecret"];
if (!string.IsNullOrEmpty(googleClientId) && !string.IsNullOrEmpty(googleClientSecret))
{
    builder.Services.AddAuthentication()
        .AddGoogle(options =>
        {
            options.ClientId = googleClientId;
            options.ClientSecret = googleClientSecret;
        });
}


builder.Services.AddControllers()
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
        {
            var errors = context.ModelState
                .Where(e => e.Value?.Errors.Count > 0)
                .SelectMany(e => e.Value!.Errors.Select(x => x.ErrorMessage))
                .ToArray();

            var response = new
            {
                error = new
                {
                    message = errors.FirstOrDefault() ?? "Validation failed",
                    details = errors
                }
            };

            return new BadRequestObjectResult(response);
        };
    });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme()
    {
        Name = "Authorization",
        Type = SecuritySchemeType.ApiKey,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "JWT Authorization header using the Bearer scheme.\r\n\r\n Enter 'Bearer [space]  and then your token in the text input below.\r\n\r\nExample: \"Bearer 12345abcdef\"",
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
                {
                    {
                          new OpenApiSecurityScheme
                          {
                              Reference = new OpenApiReference
                              {
                                  Type = ReferenceType.SecurityScheme,
                                  Id = "Bearer"
                              }
                          },
                         new string[] {}
                    }
                });
});
builder.Services.AddMemoryCache();

builder.Services.Configure<IpRateLimitPolicies>(builder.Configuration.GetSection("IpRateLimitPolicies"));
builder.Services.AddInMemoryRateLimiting();
builder.Services.AddClientRateLimiting(builder.Configuration);
builder.Services.Configure<EncryptionOptions>(builder.Configuration);
builder.Services.AddSingleton<IRateLimitConfiguration, RateLimitConfiguration>();
builder.Services.Configure<IpRateLimitOptions>(options =>
{
    options.EnableEndpointRateLimiting = true;
    options.StackBlockedRequests = false;
    options.HttpStatusCode = 429;
    // O IP do cliente vem do UseForwardedHeaders (Connection.RemoteIpAddress). Ler um header
    // como X-Real-IP direto da requisição permitiria forjá-lo para escapar do limite.
    options.RealIpHeader = null;
    options.ClientIdHeader = "X-ClientId";
    // Configuráveis para o ambiente e2e, que cria muitas contas seguidas; sem configuração valem os padrões.
    options.GeneralRules =
    [
        // Teto por IP, folgado porque vários usuários podem dividir um; a cota de cada um está
        // em ClientRateLimiting.
        new RateLimitRule
        {
            Endpoint = "*", Period = "1m",
            Limit = builder.Configuration.GetValue("RateLimit:IpPerMinute",
                builder.Configuration.GetValue("RateLimit:GeneralPerMinute", 100) * 6)
        },
        // Limite rígido contra força bruta nas rotas de autenticação.
        new RateLimitRule { Endpoint = "*:/api/auth/*", Period = "10s", Limit = builder.Configuration.GetValue("RateLimit:AuthPer10Seconds", 5) }
    ];
});

// Atrás do proxy (Render) a conexão chega por loopback; sem isto todos os usuários
// compartilham a mesma cota de rate limit.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
});

builder.Services.AddHsts(options =>
{
    options.Preload = true;
    options.IncludeSubDomains = true;
    options.MaxAge = TimeSpan.FromDays(365);
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("FrontendDev", policy =>
    {
        policy.WithOrigins(builder.Configuration["FrontEndUrlDev"] ?? "http://localhost:8081")
              .AllowAnyHeader()
              .AllowAnyMethod();
    });

    options.AddPolicy("FrontendProd", policy =>
    {
        var backendUrl = builder.Configuration["BackEndUrl"] ?? string.Empty;
        var frontendUrl = builder.Configuration["FrontEndUrl"] ?? string.Empty;

        // Origens das telas do app: Android (https://localhost) e iOS (capacitor://localhost).
        var appOrigins = builder.Configuration.GetSection("AppOrigins").Get<string[]>()
            ?? ["https://localhost", "capacitor://localhost"];

        var allowedOrigins = new[] { backendUrl, frontendUrl }
            .Concat(appOrigins)
            .Where(o => !string.IsNullOrWhiteSpace(o))
            .ToArray();

        if (allowedOrigins.Length > 0)
        {
            policy.WithOrigins(allowedOrigins)
                  .AllowAnyHeader()
                  .AllowAnyMethod();
        }
        else
        {
            policy.WithOrigins("__none__");
        }
    });
});

var app = builder.Build();

if (!app.Environment.IsDevelopment()
    && string.IsNullOrWhiteSpace(builder.Configuration["FrontEndUrl"])
    && string.IsNullOrWhiteSpace(builder.Configuration["BackEndUrl"]))
{
    app.Logger.LogWarning("CORS: FrontEndUrl/BackEndUrl não configurados — a política FrontendProd não permitirá nenhuma origem.");
}

app.UseForwardedHeaders();
app.UseMiddleware<GlobalExceptionMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();

var enableSwagger = app.Environment.IsDevelopment()
    || builder.Configuration.GetValue<bool>("Swagger:Enabled");

if (enableSwagger)
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseHttpsRedirection();

if (app.Environment.IsDevelopment())
{
    app.UseCors("FrontendDev");
}
else
{
    app.UseCors("FrontendProd");
}

app.UseIpRateLimiting();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapControllers();
app.Run();

// Visível para os testes de contrato (WebApplicationFactory).
public partial class Program;
