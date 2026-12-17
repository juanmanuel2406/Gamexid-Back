using System.Security.Claims;
using Gamexid.Api.PcBuilder;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Gamexid.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Gamexid.Api.AI;

using Microsoft.AspNetCore.HttpOverrides;
using Gamexid.Api;
using Gamexid.Api.Controllers;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddUserSecrets(DatabaseConfiguration.SecretsId);
builder.Configuration.AddEnvironmentVariables();
var database = DatabaseConfiguration.Load(builder.Configuration);
builder.Services.AddSingleton(database);
builder.Services.AddDbContext<GamexidDbContext>(database.Configure);
builder.Services.AddSingleton<PdfInvoiceExtractor>();
builder.Services.AddMemoryCache();
builder.Services.AddProblemDetails();
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
});

builder.Services.ConfigureHttpClientDefaults(client => client
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
    .RemoveAllLoggers());

builder.Services.AddHttpClient<GamingCityApi>(client =>
{
    client.BaseAddress = new Uri("https://portal.gaming-city.com.ar/gcapi/");
    client.Timeout = TimeSpan.FromSeconds(20);
});
builder.Services.AddHttpClient<PcBuilderService>(client => ConfigureProductClient(client, 12));
builder.Services.AddHttpClient<ProductPageReader>(client => ConfigureProductClient(client, 8));
builder.Services.AddTransient<GeminiMetrics>();
builder.Services.AddSingleton<GeminiUsage>();
builder.Services.AddHttpClient<IGamexidAiService, GeminiGamexidAiService>(ConfigureGemini)
    .AddHttpMessageHandler<GeminiMetrics>();
builder.Services.AddHttpClient<ProductWebResearch>(ConfigureGemini).AddHttpMessageHandler<GeminiMetrics>();

builder.Services.AddCors(options => options.AddPolicy("Gamexid", policy => policy
    .WithOrigins(builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? ["http://localhost:4200"])
    .AllowAnyHeader().AllowAnyMethod().AllowCredentials()));
var protection = builder.Services.AddDataProtection().SetApplicationName("Gamexid.Api.v2");
if (builder.Configuration["Access:KeysPath"] is { Length: > 0 } keys)
    protection.PersistKeysToFileSystem(new DirectoryInfo(keys));
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name = builder.Environment.IsDevelopment() ? "Gamexid.Dev" : "__Host-Gamexid";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.Path = "/";
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = false;
    options.Events.OnValidatePrincipal = async context =>
    {
        var db = context.HttpContext.RequestServices.GetRequiredService<GamexidDbContext>();
        var user = await context.Principal!.ActiveUserAsync(db, context.HttpContext.RequestAborted);
        if (user is not { Confirmed: true } || user.SessionVersion.ToString() != context.Principal!.FindFirstValue("version")
            || !context.Principal!.IsInRole(user.Role.ToString())) context.RejectPrincipal();
    };
    options.Events.OnRedirectToLogin = context => { context.Response.StatusCode = 401; return Task.CompletedTask; };
    options.Events.OnRedirectToAccessDenied = context => { context.Response.StatusCode = 403; return Task.CompletedTask; };
});
builder.Services.AddAuthorization(options => options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
    options.AddConcurrencyLimiter("pdf", opt => { opt.PermitLimit = 2; opt.QueueLimit = 0; });
    options.AddConcurrencyLimiter("photos", opt => { opt.PermitLimit = 4; opt.QueueLimit = 12; });
    options.AddFixedWindowLimiter("gc", opt => { opt.PermitLimit = 20; opt.Window = TimeSpan.FromMinutes(1); opt.QueueLimit = 0; });
    options.AddPolicy("pc-builder", context => LimitPerUser(context, 40));
    options.AddPolicy("client-errors", context => LimitPerUser(context, 5));
    options.AddPolicy("chat", context => LimitPerUser(context, 8));
});
builder.Services.AddControllers().AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();
var app = builder.Build();
if (args.Contains("--check-gc"))
{
    try {
        var gc = app.Services.GetRequiredService<GamingCityApi>();
        var amd = await gc.Query("products", "PROCESADOR AMD", CancellationToken.None);
        await Task.Delay(TimeSpan.FromSeconds(2));
        var intel = await gc.Query("products", "PROCESADOR INTEL", CancellationToken.None);
        if (amd.Products.Length == 0 || intel.Products.Length == 0) Environment.ExitCode = 2;
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { connected = true, amd = amd.Products.Length, intel = intel.Products.Length }));
    } catch {
        Console.WriteLine("No se pudo verificar Gaming City; credencial y respuesta omitidas.");
        Environment.ExitCode = 2;
    }
    return;
}
if (args.Contains("--check-db"))
{
    Environment.ExitCode = await DatabaseDiagnostics.CheckAsync(database);
    return;
}
if (args.Contains("--migrate"))
{
    if (database.ConnectionString is null) throw new InvalidOperationException("Configurá primero la conexión privada de Aiven y el certificado CA.");
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<GamexidDbContext>();
    await db.Database.MigrateAsync();
    await BranchCatalog.SeedAsync(db);
    return;
}
if (args.Contains("--create-admin"))
{
    using var scope = app.Services.CreateScope();
    await AdminProvisioning.CreateAsync(scope.ServiceProvider.GetRequiredService<GamexidDbContext>());
    return;
}
if (app.Environment.IsDevelopment()) app.MapOpenApi().AllowAnonymous();
app.UseForwardedHeaders();
app.UseExceptionHandler();
app.Use(async (context, next) =>
{
    if (HttpMethods.IsGet(context.Request.Method) &&
        context.Request.Path.Value is "/api/access/health" or "/api/health" or "/api/health/live")
    {
        await context.Response.WriteAsJsonAsync(new { status = "ok" });
        return;
    }
    await next();
});
app.UseCors("Gamexid");
app.Use(async (context, next) =>
{
    context.Response.Headers.CacheControl = "no-store";
    if (context.Request.Method is "POST" or "PUT" or "PATCH" or "DELETE" && context.Request.Headers["X-Gamexid"] != "1")
    {
        context.Response.StatusCode = 403;
        await context.Response.WriteAsJsonAsync(new { mensaje = "Falta la cabecera de seguridad de Gamexid." });
        return;
    }
    await next();
});

app.Use(async (context, next) =>
{
    if (database.ConnectionString is null && context.Request.Path.StartsWithSegments("/api") &&
        !context.Request.Path.StartsWithSegments("/api/health"))
    {
        await Results.Problem(statusCode: 503, title: "Servicio temporalmente no disponible").ExecuteAsync(context);
        return;
    }
    try { await next(); }
    catch (DbUpdateConcurrencyException)
    {
        context.Response.StatusCode = 409;
        await context.Response.WriteAsJsonAsync(new { mensaje = "Los datos cambiaron. Volvé a intentarlo." });
    }
    catch (Exception e) when (e is MySqlConnector.MySqlException or Microsoft.EntityFrameworkCore.DbUpdateException)
    {
        if (context.Response.HasStarted) throw;
        app.Logger.LogError("Error de persistencia {ErrorType}", e.GetType().Name);
        await Results.Problem(statusCode: 503, title: "No se pudo completar la operación.").ExecuteAsync(context);
    }
});
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.MapControllers();
GamingCityApi.Map(app);
app.Run();

static void ConfigureGemini(HttpClient client)
{
    client.BaseAddress = new Uri("https://generativelanguage.googleapis.com/v1beta/");
    client.Timeout = TimeSpan.FromSeconds(25);
}

static void ConfigureProductClient(HttpClient client, int seconds)
{
    client.Timeout = TimeSpan.FromSeconds(seconds);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Gamexid/1.0");
}

static RateLimitPartition<string> LimitPerUser(HttpContext context, int limit)
{
    var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous";
    return RateLimitPartition.GetFixedWindowLimiter(userId, _ => new FixedWindowRateLimiterOptions
    {
        PermitLimit = limit,
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0
    });
}

public partial class Program { }
