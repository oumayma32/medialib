using System.Text;
using System.Threading.RateLimiting;
using MediaLib.Api;
using MediaLib.Api.Agents;
using MediaLib.Api.Notifications;
using MediaLib.Api.Data;
using MediaLib.Api.Endpoints;
using MediaLib.Api.Models;
using MediaLib.Api.Services;
using MediaLib.Shared;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

var jwt = builder.Configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
if (string.IsNullOrWhiteSpace(jwt.Key) || Encoding.UTF8.GetByteCount(jwt.Key) < 32)
    throw new InvalidOperationException(
        "Jwt:Key manquante ou trop courte (32 octets minimum). En production : dotnet user-secrets set \"Jwt:Key\" \"...\" ou variable d'environnement Jwt__Key.");
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection("Jwt"));

builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Default") ?? "Data Source=medialib.db"));

builder.Services.AddIdentityCore<Utilisateur>(o =>
    {
        o.Password.RequiredLength = 8;
        o.Password.RequireUppercase = true;
        o.Password.RequireDigit = true;
        o.Password.RequireLowercase = false;
        o.Password.RequireNonAlphanumeric = false;
        o.Lockout.AllowedForNewUsers = true;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        o.User.RequireUniqueEmail = true;
    })
    .AddRoles<Microsoft.AspNetCore.Identity.IdentityRole>()
    .AddEntityFrameworkStores<AppDbContext>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true, ValidIssuer = jwt.Issuer,
        ValidateAudience = true, ValidAudience = jwt.Audience,
        ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
        ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = "name", RoleClaimType = "role",
    };
});
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Policies.PeutGererCatalogue, p => p.RequireRole(Roles.Bibliothecaire, Roles.Admin))
    .AddPolicy(Policies.PeutEmprunter, p => p.RequireRole(Roles.Membre, Roles.Bibliothecaire, Roles.Admin))
    .AddPolicy(Policies.PeutEmprunterLivre, p => p.RequireRole(Roles.Membre))
    .AddPolicy(Policies.EstAdmin, p => p.RequireRole(Roles.Admin));

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "inconnu",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy("upload", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.User.FindFirst("sub")?.Value ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "inconnu",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 12, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy("assistant", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.User.FindFirst("sub")?.Value ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "inconnu",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 15, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

var origines = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddPolicy("Blazor", p => p.WithOrigins(origines).AllowAnyHeader().AllowAnyMethod()));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<ILivreService, LivreService>();
builder.Services.AddScoped<IAuteurService, AuteurService>();
builder.Services.AddScoped<ICategorieService, CategorieService>();
builder.Services.AddScoped<IEmpruntService, EmpruntService>();
builder.Services.AddScoped<IAvisService, AvisService>();
builder.Services.AddScoped<IStatsService, StatsService>();
builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IAdminService, AdminService>();

builder.Services.Configure<AgentsOptions>(builder.Configuration.GetSection("Agents"));
builder.Services.Configure<WhatsAppOptions>(builder.Configuration.GetSection("WhatsApp"));
builder.Services.Configure<NotificationsOptions>(builder.Configuration.GetSection("Notifications"));
builder.Services.Configure<TarifsOptions>(builder.Configuration.GetSection("Tarifs"));
builder.Services.AddSingleton(sp => sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<TarifsOptions>>().Value);

builder.Services.AddHttpClient<OllamaClient>(c => c.Timeout = TimeSpan.FromSeconds(180));
builder.Services.AddScoped<ILocalLlm>(sp => sp.GetRequiredService<OllamaClient>());
builder.Services.AddScoped<ActionStore>();
builder.Services.AddScoped<AgentRunner>();
builder.Services.AddScoped<AgentCatalogue>();
builder.Services.AddScoped<AssistantLocal>();
builder.Services.AddScoped<IAgentsService, AgentsService>();

builder.Services.AddHttpClient<CloudApiSender>(c => c.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddScoped<SimulationSender>();
builder.Services.AddScoped<INotificationSender>(sp =>
    sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<WhatsAppOptions>>().Value.Mode.Equals("CloudApi", StringComparison.OrdinalIgnoreCase)
        ? sp.GetRequiredService<CloudApiSender>()
        : sp.GetRequiredService<SimulationSender>());
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<PlanificateurNotifications>();
builder.Services.AddScoped<DistributeurNotifications>();
builder.Services.AddHostedService<ServiceNotifications>();

builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();
builder.Services.AddOpenApi(o => o.AddDocumentTransformer<BearerSecurityTransformer>());

var app = builder.Build();

using (var scope = app.Services.CreateScope())
    await DbSeeder.InitialiserAsync(scope.ServiceProvider, donneesDeDemo: app.Environment.IsDevelopment());

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseHttpsRedirection();
app.UseCors("Blazor");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapOpenApi();
app.MapScalarApiReference(o => o.WithTitle("MediaLib API"));
app.MapHealthChecks("/health");

app.MapAuth();
app.MapCatalogue();
app.MapEmprunts();
app.MapAgents();
app.MapImages();

app.Run();
