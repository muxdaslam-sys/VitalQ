using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.OpenApi.Models;
using VitalQ.API.BackgroundServices;
using VitalQ.API.Hubs;
using VitalQ.API.Services;
using VitalQ.BusinessLogic.Common;
using VitalQ.BusinessLogic.Interfaces;
using VitalQ.BusinessLogic.Services;
using VitalQ.DataAccess;

var builder = WebApplication.CreateBuilder(args);

// 1. Database Context (Pooled for high-concurrency 100k+ throughput with Azure SQL transient fault resilience)
builder.Services.AddDbContextPool<VitalQDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection"), sqlOptions =>
    {
        sqlOptions.EnableRetryOnFailure(
            maxRetryCount: 5,
            maxRetryDelay: TimeSpan.FromSeconds(10),
            errorNumbersToAdd: null);
    }));

// 1.1 Caching Architecture (L1 MemoryCache + L2 Redis Distributed Cache with In-Memory Fallback)
builder.Services.AddMemoryCache();

var redisConnection = builder.Configuration.GetConnectionString("RedisConnection");
if (!string.IsNullOrWhiteSpace(redisConnection))
{
    var redisConfig = StackExchange.Redis.ConfigurationOptions.Parse(redisConnection);
    redisConfig.AbortOnConnectFail = false;

    builder.Services.AddSingleton<StackExchange.Redis.IConnectionMultiplexer>(_ =>
        StackExchange.Redis.ConnectionMultiplexer.Connect(redisConfig));

    builder.Services.AddStackExchangeRedisCache(options =>
    {
        options.Configuration = redisConnection;
        options.InstanceName = "VitalQ:";
    });
}
else
{
    // Fallback to in-memory distributed cache when Redis connection is not specified (e.g. offline dev, tests)
    builder.Services.AddDistributedMemoryCache();
}

// 1.2 Enterprise Observability & Distributed Tracing (Azure Application Insights)
var appInsightsConnection = builder.Configuration["ApplicationInsights:ConnectionString"]
    ?? builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"];
if (!string.IsNullOrWhiteSpace(appInsightsConnection))
{
    builder.Services.AddApplicationInsightsTelemetry(options =>
    {
        options.ConnectionString = appInsightsConnection;
    });
}

// 2. DYNAMIC CORS (Production-Ready: configurable origins with localhost fallback)
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? new[] { "http://localhost:4200", "http://127.0.0.1:4200" };

builder.Services.AddCors(options =>
{
    options.AddPolicy("AngularApp", policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials() // REQUIRED for HttpOnly cookies and SignalR
              .WithExposedHeaders("X-Session-Replaced");
    });
});

// 2.1 NATIVE RATE LIMITING (Two-Tier DDoS & Brute-Force Shield)
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    // Tier 1: Global Sliding Window Rate Limiter (100 req/min/IP for general API endpoints)
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
    {
        // Bypass rate limiting for cloud health probes
        if (httpContext.Request.Path.StartsWithSegments("/health"))
        {
            return RateLimitPartition.GetNoLimiter("health");
        }

        var clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        return RateLimitPartition.GetSlidingWindowLimiter(
            partitionKey: clientIp,
            factory: _ => new SlidingWindowRateLimiterOptions
            {
                AutoReplenishment = true,
                PermitLimit = 100,
                Window = TimeSpan.FromMinutes(1),
                SegmentsPerWindow = 4,
                QueueLimit = 0
            });
    });

    // Tier 2: Strict Fixed Window Rate Limiter for Login (10 req/min/IP brute-force protection)
    options.AddPolicy("LoginLimiter", httpContext =>
    {
        var clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: clientIp,
            factory: _ => new FixedWindowRateLimiterOptions
            {
                AutoReplenishment = true,
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            });
    });

    // Tier 3: Fixed Window Rate Limiter for Public Slip Tracker (30 req/min/IP anti-scraping)
    options.AddPolicy("PublicTrackLimiter", httpContext =>
    {
        var clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: clientIp,
            factory: _ => new FixedWindowRateLimiterOptions
            {
                AutoReplenishment = true,
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            });
    });

    // Tier 4: Strict Fixed Window Rate Limiter for Patient Self-Registration (10 req/min/IP)
    options.AddPolicy("RegisterLimiter", httpContext =>
    {
        var clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: clientIp,
            factory: _ => new FixedWindowRateLimiterOptions
            {
                AutoReplenishment = true,
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            });
    });
});

// 3. JWT Authentication Setup
var jwtKey = builder.Configuration["Jwt:Key"]!;
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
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
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            ClockSkew = TimeSpan.Zero
        };

        // For SignalR WebSockets: reads access_token from query string
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(accessToken) && context.Request.Path.StartsWithSegments("/hubs/queue"))
                {
                    context.Token = accessToken;
                }
                return Task.CompletedTask;
            },
            OnTokenValidated = async context =>
            {
                var userIdStr = context.Principal?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
                var tokenSid = context.Principal?.FindFirst("sid")?.Value;
                if (string.IsNullOrEmpty(tokenSid) || !Guid.TryParse(userIdStr, out var userId))
                {
                    return;
                }

                var cache = context.HttpContext.RequestServices.GetService<IDistributedCache>();
                if (cache == null) return;

                try
                {
                    var activeSid = await cache.GetStringAsync(AuthService.GetActiveSessionCacheKey(userId));
                    if (!string.IsNullOrEmpty(activeSid) && !string.Equals(activeSid, tokenSid, StringComparison.Ordinal))
                    {
                        if (!string.Equals(activeSid, AuthService.RevokedSessionMarker, StringComparison.Ordinal))
                        {
                            context.Response.Headers["X-Session-Replaced"] = "true";
                            context.Fail("SessionReplaced");
                        }
                        else
                        {
                            context.Fail("SessionRevoked");
                        }
                    }
                }
                catch
                {
                    // Fail open if Redis is temporarily unavailable
                }
            }
        };
    });

builder.Services.AddAuthorization();

// 4. Core Infrastructure & SignalR Notifications
builder.Services.AddScoped<IQueueNotificationService, QueueNotificationService>();

// 5. Role-Based & Domain Services
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IPublicService, PublicService>();
builder.Services.AddScoped<IPatientService, PatientService>();
builder.Services.AddScoped<INurseService, NurseService>();
builder.Services.AddScoped<IDoctorService, DoctorService>();
builder.Services.AddScoped<IAdminService, AdminService>();

// 6. SignalR with Redis Scale-Out Backplane & Background Aging Worker
var signalRBuilder = builder.Services.AddSignalR();
if (!string.IsNullOrWhiteSpace(redisConnection))
{
    signalRBuilder.AddStackExchangeRedis(redisConnection, options =>
    {
        options.Configuration.ChannelPrefix = StackExchange.Redis.RedisChannel.Literal("VitalQ_SignalR");
    });
}
builder.Services.AddHostedService<AgingWorker>();

// 6.1 Native Health Checks (Database Readiness & Container Liveness)
builder.Services.AddHealthChecks()
    .AddCheck<VitalQ.API.Health.DatabaseHealthCheck>("sql_server", tags: new[] { "ready" });

// 7. Controllers, JSON cycle handling & UTC 'Z' DateTime normalization
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles;
        options.JsonSerializerOptions.Converters.Add(new UtcDateTimeJsonConverter());
        options.JsonSerializerOptions.Converters.Add(new NullableUtcDateTimeJsonConverter());
    });

// 8. Swagger with JWT Bearer Support
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "VitalQ API", Version = "v1" });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Description = "Enter JWT token like: Bearer {token}",
        Name = "Authorization",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.ApiKey,
        Scheme = "Bearer"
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
            Array.Empty<string>()
        }
    });
});

var app = builder.Build();

// 8.0 Automated Idempotent Database Migration & Baseline Initialization (Zero Data Loss)
try
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<VitalQDbContext>();
    await DbInitializer.InitializeAsync(db);
}
catch (Exception ex)
{
    Console.Error.WriteLine($"[Database Initialization Warning] {ex.Message}");
}

// 8.1 Asynchronous Database Connection Pool Priming & EF Core Query Compilation Warmup
_ = Task.Run(async () =>
{
    try
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VitalQDbContext>();
        _ = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Username == "__warmup__");
    }
    catch
    {
        // Non-blocking opportunistic startup warmup
    }
});

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// 8.1 Global Production Exception Shield (logs internally and prevents raw SQL/stack trace leakage to clients)
app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        var exceptionFeature = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>();
        if (exceptionFeature?.Error != null)
        {
            var logger = context.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("VitalQ.GlobalExceptionHandler");
            logger?.LogError(exceptionFeature.Error, "Unhandled exception on {Method} {Path}", context.Request.Method, context.Request.Path);
        }

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsJsonAsync(new
        {
            message = "An unexpected server error occurred. Please contact Clinical IT Support (Ext: 4400)."
        });
    });
});

// 9. Middleware Pipeline Order
// Trust Azure Container Apps reverse-proxy HTTPS headers so Request.IsHttps is accurate for Secure cookies
var forwardedHeadersOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
    // Account for Azure Ingress -> Nginx -> Azure Ingress -> API proxy hops
    ForwardLimit = 3
};
forwardedHeadersOptions.KnownNetworks.Clear();
forwardedHeadersOptions.KnownProxies.Clear();
app.UseForwardedHeaders(forwardedHeadersOptions);

app.UseCors("AngularApp");
app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHub<QueueHub>("/hubs/queue");

// 10. Health Check Probes (Docker / Kubernetes / Hospital IT Monitoring)
app.MapHealthChecks("/health/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = _ => false // Instant ping (proves .NET process is alive and responsive)
});

app.MapHealthChecks("/health", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready"),
    ResponseWriter = async (httpContext, report) =>
    {
        httpContext.Response.ContentType = "application/json";
        var response = new
        {
            status = report.Status.ToString(),
            totalDurationMs = Math.Round(report.TotalDuration.TotalMilliseconds, 2),
            timestampUtc = DateTime.UtcNow,
            checks = report.Entries.Select(e => new
            {
                component = e.Key,
                status = e.Value.Status.ToString(),
                durationMs = Math.Round(e.Value.Duration.TotalMilliseconds, 2),
                description = e.Value.Description,
                data = e.Value.Data
            })
        };
        await httpContext.Response.WriteAsJsonAsync(response);
    }
});

app.Run();

public partial class Program { }

/// <summary>
/// Ensures SQL Server datetime2 values (materialized with DateTimeKind.Unspecified)
/// always serialize as UTC ISO-8601 strings ending with 'Z' so browsers apply local timezone offsets accurately.
/// </summary>
file sealed class UtcDateTimeJsonConverter : System.Text.Json.Serialization.JsonConverter<DateTime>
{
    public override DateTime Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options)
    {
        var parsed = reader.GetDateTime();
        return parsed.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(parsed, DateTimeKind.Utc)
            : parsed.ToUniversalTime();
    }

    public override void Write(System.Text.Json.Utf8JsonWriter writer, DateTime value, System.Text.Json.JsonSerializerOptions options)
    {
        var utc = value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : value.ToUniversalTime();
        writer.WriteStringValue(utc.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", System.Globalization.CultureInfo.InvariantCulture));
    }
}

file sealed class NullableUtcDateTimeJsonConverter : System.Text.Json.Serialization.JsonConverter<DateTime?>
{
    public override DateTime? Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options)
    {
        if (reader.TokenType == System.Text.Json.JsonTokenType.Null) return null;
        var parsed = reader.GetDateTime();
        return parsed.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(parsed, DateTimeKind.Utc)
            : parsed.ToUniversalTime();
    }

    public override void Write(System.Text.Json.Utf8JsonWriter writer, DateTime? value, System.Text.Json.JsonSerializerOptions options)
    {
        if (!value.HasValue)
        {
            writer.WriteNullValue();
            return;
        }
        var utc = value.Value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc)
            : value.Value.ToUniversalTime();
        writer.WriteStringValue(utc.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", System.Globalization.CultureInfo.InvariantCulture));
    }
}
