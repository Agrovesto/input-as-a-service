using Agrovesto.Backend.API.Controllers;
using Agrovesto.Backend.API.Extensions;
using Agrovesto.Backend.API.HealthChecks;
using Agrovesto.Backend.Core.Interfaces.Services;
using Agrovesto.Backend.Infrastructure;
using Agrovesto.Backend.Infrastructure.DB;
using Agrovesto.Backend.Infrastructure.Entities.Common;
using Agrovesto.Backend.Infrastructure.ExternalServices.Outbox;
using Agrovesto.Backend.Infrastructure.ExternalServices.BGService;
using Agrovesto.Backend.Infrastructure.Logic.Services;
using Amazon.Extensions.NETCore.Setup;
using Amazon.Rekognition;
using Amazon.S3;
using Amazon.SimpleEmail;
using Amazon.SimpleNotificationService;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Microsoft.AspNetCore.Mvc.Controllers;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Json;
using System.IdentityModel.Tokens.Jwt;
using System.Reflection;
using System.Security.Claims;
using System.Text;

namespace Agrovesto.Backend.API.Hosting;

public static class NomaosMicroserviceHost
{
    private const string DatabaseMigrationArgument = "--migrate-database";

    public static bool TryGetDatabaseMigrationArguments(
        string[] args,
        out string[] applicationArgs)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (!args.Contains(DatabaseMigrationArgument, StringComparer.OrdinalIgnoreCase))
        {
            applicationArgs = args;
            return false;
        }

        applicationArgs = args
            .Where(argument => !string.Equals(
                argument,
                DatabaseMigrationArgument,
                StringComparison.OrdinalIgnoreCase))
            .ToArray();
        return true;
    }

    public static WebApplication Build(
        string[] args,
        string serviceName,
        IEnumerable<string> controllerTypeNames,
        IReadOnlyDictionary<string, ISet<string>>? actionAllowLists = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        return Build(builder, serviceName, controllerTypeNames, actionAllowLists);
    }

    public static WebApplication Build(
        WebApplicationBuilder builder,
        string serviceName,
        IEnumerable<string> controllerTypeNames,
        IReadOnlyDictionary<string, ISet<string>>? actionAllowLists = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        ArgumentNullException.ThrowIfNull(controllerTypeNames);
        builder.Configuration.AddEnvironmentVariables(prefix: "NOMAOS_");
        var vaultSettings = VaultConfigurationSettings.AddTo(builder, serviceName);
        builder.Services.AddSingleton(new VaultEndpointHealthCheckOptions(
            vaultSettings.Enabled,
            vaultSettings.Address));

        var redisConnectionString = builder.Configuration["Redis:ConnectionString"];
        ConfigureDistributedCache(builder, redisConnectionString);

        builder.Services.AddSingleton(new OutboxSourceInterceptor(serviceName));
        builder.Services.AddDbContext<DataContext>((serviceProvider, options) =>
            options.UseSqlServer(
                    builder.Configuration.GetConnectionString("DefaultConnection"),
                    sqlOptions =>
                    {
                        sqlOptions.MigrationsAssembly(typeof(NomaosMicroserviceHost).Assembly.GetName().Name);
                        sqlOptions.UseNetTopologySuite();
                        sqlOptions.EnableRetryOnFailure(
                            maxRetryCount: 5,
                            maxRetryDelay: TimeSpan.FromSeconds(10),
                            errorNumbersToAdd: null);
                    })
                .AddInterceptors(serviceProvider.GetRequiredService<OutboxSourceInterceptor>()));

        builder.Services.AddIdentity<User, Role>()
            .AddEntityFrameworkStores<DataContext>()
            .AddDefaultTokenProviders();

        ConfigureAuthentication(builder);

        builder.Services.AddSingleton<IBackgroundTaskQueue, BackgroundTaskQueue>();
        builder.Services.AddAppServices(builder.Configuration);
        builder.Services.RemoveAll<ILogService>();
        builder.Services.AddSingleton<ILogService, StructuredApplicationLogService>();
        builder.Logging.ClearProviders();
        builder.Host.UseSerilog((context, _, loggerConfiguration) => loggerConfiguration
            .MinimumLevel.Information()
            .Enrich.FromLogContext()
            .Enrich.WithProperty("service_name", serviceName)
            .Enrich.WithProperty("service_environment", context.HostingEnvironment.EnvironmentName)
            .Enrich.With(new ActivityTraceEnricher())
            .WriteTo.Console(new JsonFormatter(renderMessage: true)));
        builder.Services.RemoveAll<IHostedService>();
        builder.Services.Configure<OutboxOptions>(builder.Configuration.GetSection("Outbox"));
        builder.Services.PostConfigure<OutboxOptions>(options => options.Source = serviceName);
        builder.Services.AddDefaultAWSOptions(AwsRoleBasedOptions.FromConfiguration(builder.Configuration));
        builder.Services.AddAWSService<IAmazonS3>();
        builder.Services.AddAWSService<IAmazonRekognition>();
        builder.Services.AddAWSService<IAmazonSimpleEmailService>();
        builder.Services.AddAWSService<IAmazonSimpleNotificationService>();
        builder.Services.AddHostedService<SnsOutboxDispatcher>();
        builder.Services.AddHttpClient("health", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(5);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Agrovesto-HealthCheck/1.0");
        });
        builder.Services.AddSingleton<ApplicationUptime>();
        builder.Services.AddSingleton<DistributedCacheHealthCheck>();
        builder.Services.AddSingleton<VaultEndpointHealthCheck>();
        builder.Services.AddSingleton<SnsTopicHealthCheck>();

        var cacheHealthCheckName = string.IsNullOrWhiteSpace(redisConnectionString)
            ? "distributed-cache"
            : "redis";
        builder.Services.AddHealthChecks()
            .AddDbContextCheck<DataContext>(
                "database",
                failureStatus: HealthStatus.Unhealthy,
                tags: [ReadyTag, CriticalTag, "database"])
            .AddCheck<DistributedCacheHealthCheck>(
                cacheHealthCheckName,
                failureStatus: HealthStatus.Unhealthy,
                tags: [ReadyTag, CriticalTag, "cache"],
                timeout: TimeSpan.FromSeconds(5))
            .AddCheck<VaultEndpointHealthCheck>(
                "vault",
                failureStatus: HealthStatus.Unhealthy,
                tags: [ReadyTag, CriticalTag, "vault"],
                timeout: TimeSpan.FromSeconds(5))
            .AddCheck<SnsTopicHealthCheck>(
                "sns",
                failureStatus: HealthStatus.Unhealthy,
                tags: [ReadyTag, CriticalTag, "messaging"],
                timeout: TimeSpan.FromSeconds(5));

        ConfigureOpenTelemetry(builder, serviceName);

        ConfigureControllers(builder, controllerTypeNames, actionAllowLists);
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(options =>
            options.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = $"Nomaos {serviceName} API",
                Version = "v1"
            }));

        ConfigureCors(builder);

        var app = builder.Build();
        _ = app.Services.GetRequiredService<ApplicationUptime>();
        app.Logger.LogInformation("Starting {ServiceName} in {EnvironmentName}", serviceName, app.Environment.EnvironmentName);

        ConfigureRequestLogging(app);
        app.UseMiddleware<GlobalExceptionMiddleware>();
        app.UseSwagger();
        app.UseSwaggerUI();
        app.UseHttpsRedirection();
        app.UseCors();
        app.UseAuthentication();
        app.UseAuthorization();

        // Liveness only answers whether this process can serve HTTP; readiness includes every
        // critical dependency registered above. The aggregate endpoint reports all checks.
        app.MapHealthChecks("/health/live", CreateHealthCheckOptions(_ => false)).AllowAnonymous();
        app.MapHealthChecks(
            "/health/ready",
            CreateHealthCheckOptions(check => check.Tags.Contains(ReadyTag))).AllowAnonymous();
        app.MapHealthChecks("/health", CreateHealthCheckOptions()).AllowAnonymous();
        app.MapGet("/health/uptime", HealthResponseWriter.WriteUptimeAsync).AllowAnonymous();

        app.MapGet("/", () => Results.Ok(new { service = serviceName, status = "healthy" }))
            .AllowAnonymous();
        app.MapControllers();

        return app;
    }

    /// <summary>
    /// Applies pending EF Core schema migrations using the same Vault-backed configuration
    /// and SQL Server connection as the running service. The deployment script invokes this
    /// in a one-shot container before starting the blue/green candidate.
    /// </summary>
    public static async Task ApplyDatabaseMigrationsAsync(
        string[] args,
        string serviceName,
        IEnumerable<string> controllerTypeNames,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        ArgumentNullException.ThrowIfNull(controllerTypeNames);

        await using var app = Build(args, serviceName, controllerTypeNames);
        await using var scope = app.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<DataContext>();

        await ApplyPendingDatabaseMigrationsAsync(
            cancellationToken => database.Database.GetPendingMigrationsAsync(cancellationToken),
            cancellationToken => database.Database.MigrateAsync(cancellationToken),
            app.Logger,
            serviceName,
            cancellationToken);
    }

    public static async Task ApplyPendingDatabaseMigrationsAsync(
        Func<CancellationToken, Task<IEnumerable<string>>> getPendingMigrationsAsync,
        Func<CancellationToken, Task> migrateAsync,
        Microsoft.Extensions.Logging.ILogger logger,
        string serviceName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(getPendingMigrationsAsync);
        ArgumentNullException.ThrowIfNull(migrateAsync);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        var pendingMigrations = (await getPendingMigrationsAsync(cancellationToken)).ToArray();
        if (pendingMigrations.Length == 0)
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation(
                    "No pending database migrations for {ServiceName}.",
                    serviceName);
            }

            return;
        }

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation(
                "Applying {MigrationCount} pending database migrations for {ServiceName}: {Migrations}",
                pendingMigrations.Length,
                serviceName,
                pendingMigrations);
        }

        await migrateAsync(cancellationToken);

        var remainingMigrations = (await getPendingMigrationsAsync(cancellationToken)).ToArray();
        if (remainingMigrations.Length > 0)
        {
            throw new InvalidOperationException(
                $"Database migration completed with {remainingMigrations.Length} pending migration(s): " +
                string.Join(", ", remainingMigrations));
        }

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation(
                "Database migrations completed successfully for {ServiceName}.",
                serviceName);
        }
    }

    private const string ReadyTag = "ready";
    private const string CriticalTag = "critical";

    private static void ConfigureDistributedCache(
        WebApplicationBuilder builder,
        string? redisConnectionString)
    {
        if (!string.IsNullOrWhiteSpace(redisConnectionString))
        {
            builder.Services.AddStackExchangeRedisCache(options =>
                options.Configuration = redisConnectionString);
            return;
        }

        if (builder.Environment.IsDevelopment())
        {
            builder.Services.AddDistributedMemoryCache();
            return;
        }

        throw new InvalidOperationException(
            "Redis:ConnectionString must be provided by Vault or environment configuration outside Development.");
    }

    private static void ConfigureAuthentication(WebApplicationBuilder builder)
    {
        builder.Services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidAudience = builder.Configuration["Jwt:Audience"],
                    ValidIssuer = builder.Configuration["Jwt:Issuer"],
                    IssuerSigningKey = new SymmetricSecurityKey(
                        Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Key"]
                            ?? throw new InvalidOperationException("Jwt:Key must be configured."))),
                    RoleClaimType = "Roles"
                };
                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = ValidateTokenAsync
                };
            });
    }

    private static async Task ValidateTokenAsync(TokenValidatedContext context)
    {
        var tokenId = context.Principal?.FindFirstValue(JwtRegisteredClaimNames.Jti);
        if (string.IsNullOrEmpty(tokenId))
        {
            context.Fail("Token missing jti claim.");
            return;
        }

        var onboardingRepository = context.HttpContext.RequestServices
            .GetRequiredService<Agrovesto.Backend.Infrastructure.Logic.Repositories.V2.IOnboardingRepository>();
        if (await onboardingRepository.IsRevokedAsync(tokenId))
        {
            context.Fail("Token has been revoked.");
        }
    }

    private static void ConfigureOpenTelemetry(WebApplicationBuilder builder, string serviceName)
    {
        var serviceVersion = Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "unknown";
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_PROTOCOL")))
        {
            Environment.SetEnvironmentVariable("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf");
        }

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(serviceName: serviceName, serviceNamespace: "agrovesto", serviceVersion: serviceVersion,
                    serviceInstanceId: $"{Environment.MachineName}:{Environment.ProcessId}")
                .AddAttributes(new Dictionary<string, object>
                {
                    ["deployment.environment.name"] = builder.Environment.EnvironmentName
                }))
            .WithTracing(tracing => tracing
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddSqlClientInstrumentation()
                .AddOtlpExporter())
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation()
                .AddMeter(ApplicationUptime.MeterName)
                .AddOtlpExporter());
    }

    private static void ConfigureControllers(
        WebApplicationBuilder builder,
        IEnumerable<string> controllerTypeNames,
        IReadOnlyDictionary<string, ISet<string>>? actionAllowLists)
    {
        var allowedControllers = controllerTypeNames.ToHashSet(StringComparer.Ordinal);
        builder.Services.AddControllers()
            .AddApplicationPart(typeof(BaseController).Assembly)
            .ConfigureApplicationPartManager(manager =>
            {
                manager.FeatureProviders.Add(new AllowedControllerFeatureProvider(allowedControllers));
            })
            .AddMvcOptions(options =>
            {
                if (actionAllowLists is not null)
                {
                    options.Conventions.Add(new AllowedActionConvention(actionAllowLists));
                }
            });

    }

    private static void ConfigureCors(WebApplicationBuilder builder)
    {
        var corsOrigins = builder.Configuration.GetValue<string>("CorsOrigins")?
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            ?? [];

        builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
        {
            if (corsOrigins.Length == 0)
            {
                policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader();
                return;
            }

            policy.WithOrigins(corsOrigins).AllowAnyMethod().AllowAnyHeader();
        }));
    }

    private static void ConfigureRequestLogging(WebApplication app)
    {
        app.UseSerilogRequestLogging(options =>
        {
            options.GetLevel = (context, _, exception) => GetRequestLogLevel(context, exception);
        });
    }

    private static LogEventLevel GetRequestLogLevel(HttpContext context, Exception? exception)
    {
        if (context.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase))
        {
            return LogEventLevel.Verbose;
        }

        if (exception is not null || context.Response.StatusCode >= StatusCodes.Status500InternalServerError)
        {
            return LogEventLevel.Error;
        }

        return context.Response.StatusCode >= StatusCodes.Status400BadRequest
            ? LogEventLevel.Warning
            : LogEventLevel.Information;
    }

    private static HealthCheckOptions CreateHealthCheckOptions(
        Func<HealthCheckRegistration, bool>? predicate = null)
    {
        var options = new HealthCheckOptions
        {
            ResponseWriter = HealthResponseWriter.WriteAsync
        };

        if (predicate is not null)
        {
            options.Predicate = predicate;
        }

        options.ResultStatusCodes[HealthStatus.Healthy] = StatusCodes.Status200OK;
        options.ResultStatusCodes[HealthStatus.Degraded] = StatusCodes.Status200OK;
        options.ResultStatusCodes[HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable;
        return options;
    }

    private sealed class AllowedControllerFeatureProvider(
        ISet<string> allowedControllers) : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            for (var index = feature.Controllers.Count - 1; index >= 0; index--)
            {
                if (!allowedControllers.Contains(feature.Controllers[index].FullName!))
                {
                    feature.Controllers.RemoveAt(index);
                }
            }
        }
    }

    private sealed class AllowedActionConvention(
        IReadOnlyDictionary<string, ISet<string>> actionAllowLists) : IApplicationModelConvention
    {
        public void Apply(ApplicationModel application)
        {
            foreach (var controller in application.Controllers)
            {
                if (!actionAllowLists.TryGetValue(controller.ControllerType.FullName!, out var allowedActions))
                {
                    continue;
                }

                for (var index = controller.Actions.Count - 1; index >= 0; index--)
                {
                    if (!allowedActions.Contains(controller.Actions[index].ActionMethod.Name))
                    {
                        controller.Actions.RemoveAt(index);
                    }
                }
            }
        }
    }
}

