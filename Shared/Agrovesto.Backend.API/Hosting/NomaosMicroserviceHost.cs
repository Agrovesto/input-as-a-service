using Agrovesto.Backend.API.Controllers;
using Agrovesto.Backend.API.Extensions;
using Agrovesto.Backend.API.HealthChecks;
using Agrovesto.Backend.Core.Interfaces.Services;
using Agrovesto.Backend.Infrastructure;
using Agrovesto.Backend.Infrastructure.DB;
using Agrovesto.Backend.Infrastructure.Entities.Common;
using Agrovesto.Backend.Infrastructure.ExternalServices.Outbox;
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
using OpenTelemetry.Exporter;
using OpenTelemetry.Context.Propagation;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Events;
using System.Diagnostics;
using OpenTelemetry;
using Serilog.Formatting.Json;
using Serilog.Sinks.OpenTelemetry;
using System.IdentityModel.Tokens.Jwt;
using System.Reflection;
using System.Security.Claims;
using System.Text;

namespace Agrovesto.Backend.API.Hosting;

public static class NomaosMicroserviceHost
{
    public static WebApplication Build(
        string[] args,
        string serviceName,
        IEnumerable<string> controllerTypeNames,
        IReadOnlyDictionary<string, ISet<string>>? actionAllowLists = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        var builder = WebApplication.CreateBuilder(args);
        builder.Configuration.AddEnvironmentVariables(prefix: "NOMAOS_");
        Activity.DefaultIdFormat = ActivityIdFormat.W3C;
        Activity.ForceDefaultIdFormat = true;
        Sdk.SetDefaultTextMapPropagator(new TraceContextPropagator());
        var vaultSettings = VaultConfigurationSettings.AddTo(builder, serviceName);
        builder.Services.AddSingleton(new VaultEndpointHealthCheckOptions(
            vaultSettings.Enabled,
            vaultSettings.Address));

        var redisConnectionString = builder.Configuration["Redis:ConnectionString"];
        if (!string.IsNullOrWhiteSpace(redisConnectionString))
        {
            builder.Services.AddStackExchangeRedisCache(options =>
                options.Configuration = redisConnectionString);
        }
        else if (builder.Environment.IsDevelopment())
        {
            // Development can run without infrastructure; production/staging must use shared cache.
            builder.Services.AddDistributedMemoryCache();
        }
        else
        {
            throw new InvalidOperationException(
                "Redis:ConnectionString must be provided by Vault or environment configuration outside Development.");
        }

        var allowedControllers = controllerTypeNames.ToHashSet(StringComparer.Ordinal);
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
                    OnTokenValidated = async context =>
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
                };
            });

        builder.Services.AddAppServices(builder.Configuration);
        builder.Services.RemoveAll<ILogService>();
        builder.Services.AddSingleton<ILogService, StructuredApplicationLogService>();
        builder.Logging.ClearProviders();
        var telemetryServiceName = builder.Configuration["OTEL_SERVICE_NAME"] ?? serviceName;
        builder.Host.UseSerilog((context, _, loggerConfiguration) =>
        {
            loggerConfiguration
                .MinimumLevel.Information()
                .Enrich.FromLogContext()
                .Enrich.WithProperty("service_name", telemetryServiceName)
                .Enrich.WithProperty("service_environment", context.HostingEnvironment.EnvironmentName)
                .Enrich.With(new ActivityTraceEnricher())
                .WriteTo.Console(new JsonFormatter(renderMessage: true));

            // Dev keeps a single stdout -> Alloy path. Production ECS tasks use
            // OTLP logs because the production service task has no awslogs driver.
            if (string.Equals(context.Configuration["OTEL_LOGS_EXPORTER"], "otlp", StringComparison.OrdinalIgnoreCase))
            {
                var endpoint = context.Configuration["OTEL_EXPORTER_OTLP_LOGS_ENDPOINT"]
                    ?? context.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"];
                if (string.IsNullOrWhiteSpace(endpoint))
                    throw new InvalidOperationException("OTEL_LOGS_EXPORTER=otlp requires an OTLP endpoint.");

                var protocol = context.Configuration["OTEL_EXPORTER_OTLP_PROTOCOL"] ?? "grpc";
                var otlpProtocol = protocol.Equals("http/protobuf", StringComparison.OrdinalIgnoreCase)
                    ? OtlpProtocol.HttpProtobuf
                    : protocol.Equals("grpc", StringComparison.OrdinalIgnoreCase)
                        ? OtlpProtocol.Grpc
                        : throw new InvalidOperationException("Unsupported OTEL_EXPORTER_OTLP_PROTOCOL.");

                if (otlpProtocol == OtlpProtocol.HttpProtobuf &&
                    !endpoint.TrimEnd('/').EndsWith("/v1/logs", StringComparison.OrdinalIgnoreCase))
                    endpoint = $"{endpoint.TrimEnd('/')}/v1/logs";

                loggerConfiguration.WriteTo.OpenTelemetry(options =>
                {
                    options.Endpoint = endpoint;
                    options.Protocol = otlpProtocol;
                    options.OnBeginSuppressInstrumentation = OpenTelemetry.SuppressInstrumentationScope.Begin;
                    options.ResourceAttributes = new Dictionary<string, object>
                    {
                        ["service.name"] = telemetryServiceName,
                        ["service.namespace"] = "agrovesto",
                        ["deployment.environment.name"] = context.HostingEnvironment.EnvironmentName
                    };
                });
            }
        });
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
                tags: ["ready", "critical", "database"])
            .AddCheck<DistributedCacheHealthCheck>(
                cacheHealthCheckName,
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "critical", "cache"],
                timeout: TimeSpan.FromSeconds(5))
            .AddCheck<VaultEndpointHealthCheck>(
                "vault",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "critical", "vault"],
                timeout: TimeSpan.FromSeconds(5))
            .AddCheck<SnsTopicHealthCheck>(
                "sns",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "critical", "messaging"],
                timeout: TimeSpan.FromSeconds(5));

        var serviceVersion = Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "unknown";
        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddEnvironmentVariableDetector()
                .AddService(
                    serviceName: telemetryServiceName,
                    serviceNamespace: "agrovesto",
                    serviceVersion: serviceVersion,
                    serviceInstanceId: $"{Environment.MachineName}:{Environment.ProcessId}")
                .AddAttributes(new Dictionary<string, object>
                {
                    ["deployment.environment"] = builder.Environment.EnvironmentName,
                    ["deployment.environment.name"] = builder.Environment.EnvironmentName,
                    ["host.name"] = Environment.MachineName
                }))
            .WithTracing(tracing =>
            {
                tracing
                    // Remove SQL text attributes before any exporter observes the span.
                    .AddProcessor(new SensitiveTelemetryProcessor())
                    .AddAspNetCoreInstrumentation(options =>
                    {
                        options.RecordException = false;
                        options.Filter = context => !IsTelemetryExcludedPath(context.Request.Path);
                    })
                    .AddHttpClientInstrumentation(options =>
                    {
                        options.RecordException = false;
                        options.FilterHttpRequestMessage = request =>
                            !IsTelemetryExcludedPath(request.RequestUri?.AbsolutePath);
                    })
                    .AddSqlClientInstrumentation(options => options.RecordException = false);

                if (string.Equals(builder.Configuration["OTEL_TRACES_EXPORTER"], "otlp", StringComparison.OrdinalIgnoreCase))
                    tracing.AddOtlpExporter();
            })
            .WithMetrics(metrics =>
            {
                metrics
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddMeter(ApplicationUptime.MeterName);

                if (string.Equals(builder.Configuration["OTEL_METRICS_EXPORTER"], "otlp", StringComparison.OrdinalIgnoreCase))
                    metrics.AddOtlpExporter();
            });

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
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(options =>
            options.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = $"Nomaos {serviceName} API",
                Version = "v1"
            }));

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

        var app = builder.Build();
        _ = app.Services.GetRequiredService<ApplicationUptime>();
        app.Logger.LogInformation("Starting {ServiceName} in {EnvironmentName}", serviceName, app.Environment.EnvironmentName);

        app.UseSerilogRequestLogging(options =>
        {
            // Do not put raw URL paths (which can contain identifiers) into request logs.
            options.MessageTemplate = "HTTP {RequestMethod} responded {StatusCode} in {Elapsed:0.0000} ms";
            options.GetLevel = (context, _, exception) =>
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
            };
        });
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
            CreateHealthCheckOptions(check => check.Tags.Contains("ready"))).AllowAnonymous();
        app.MapHealthChecks("/health", CreateHealthCheckOptions()).AllowAnonymous();
        app.MapGet("/health/uptime", HealthResponseWriter.WriteUptimeAsync).AllowAnonymous();

        app.MapGet("/", () => Results.Ok(new { service = serviceName, status = "healthy" }))
            .AllowAnonymous();
        app.MapControllers();

        return app;
    }

    private sealed class SensitiveTelemetryProcessor : BaseProcessor<Activity>
    {
        public override void OnEnd(Activity activity)
        {
            foreach (var tag in activity.TagObjects.ToArray())
            {
                if (tag.Key is "url.full" or "url.query" or "url.path" or "http.url" or "http.target"
                    or "db.statement" or "db.query.text" or "db.query.summary"
                    || tag.Key.StartsWith("http.request.header.", StringComparison.OrdinalIgnoreCase)
                    || tag.Key.StartsWith("http.response.header.", StringComparison.OrdinalIgnoreCase))
                {
                    activity.SetTag(tag.Key, null);
                }
            }

            base.OnEnd(activity);
        }
    }

    private static bool IsTelemetryExcludedPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        return path.Equals("/health", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/health/", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/swagger", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/swagger/", StringComparison.OrdinalIgnoreCase);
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

