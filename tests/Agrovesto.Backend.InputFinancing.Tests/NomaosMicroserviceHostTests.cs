using Agrovesto.Backend.API.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Http;
using Serilog.Events;
using System.Reflection;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;

namespace Agrovesto.Backend.InputFinancing.Tests;

public sealed class NomaosMicroserviceHostTests
{
    private const string ControllerName =
        "Agrovesto.Backend.API.Controllers.V2.Internal.InputFinancingController";

    [Fact]
    public void Build_RegistersHealthAndUptimeEndpointsWithDevelopmentCache()
    {
        var builder = CreateBuilder("Development");

        using var app = NomaosMicroserviceHost.Build(
            builder,
            "input-financing",
            []);

        var cache = app.Services.GetRequiredService<IDistributedCache>();
        var routes = GetRoutePatterns(app);

        Assert.Contains("MemoryDistributedCache", cache.GetType().Name);
        Assert.Contains("health/live", routes);
        Assert.Contains("health/ready", routes);
        Assert.Contains("health", routes);
        Assert.Contains("health/uptime", routes);
    }

    [Fact]
    public void Build_FromCommandLineArguments_RegistersTheHost()
    {
        var args = new[]
        {
            "--environment=Development",
            "--Jwt:Key=" + new string('k', 64),
            "--Jwt:Issuer=input-financing-tests",
            "--Jwt:Audience=input-financing-tests"
        };

        using var app = NomaosMicroserviceHost.Build(
            args,
            "input-financing",
            []);

        Assert.Contains("health/live", GetRoutePatterns(app));
        Assert.Contains("health/ready", GetRoutePatterns(app));
    }

    [Fact]
    public void Build_ConfiguresJwtIssuerAudienceLifetimeAndSigningKeyValidation()
    {
        var builder = CreateBuilder("Development");

        using var app = NomaosMicroserviceHost.Build(
            builder,
            "input-financing",
            []);

        var options = app.Services
            .GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        Assert.True(options.TokenValidationParameters.ValidateIssuer);
        Assert.True(options.TokenValidationParameters.ValidateAudience);
        Assert.True(options.TokenValidationParameters.ValidateLifetime);
        Assert.True(options.TokenValidationParameters.ValidateIssuerSigningKey);
        Assert.Equal("input-financing-tests", options.TokenValidationParameters.ValidIssuer);
        Assert.Equal("input-financing-tests", options.TokenValidationParameters.ValidAudience);
        Assert.Equal("Roles", options.TokenValidationParameters.RoleClaimType);
        Assert.NotNull(options.TokenValidationParameters.IssuerSigningKey);
        Assert.NotNull(options.Events.OnTokenValidated);
    }

    [Fact]
    public void Build_UsesConfiguredRedisAndControllerActionAllowListOutsideDevelopment()
    {
        var builder = CreateBuilder(
            "Staging",
            new Dictionary<string, string?>
            {
                ["Vault:Enabled"] = "false",
                ["Redis:ConnectionString"] = "localhost:6379,abortConnect=false",
                ["CorsOrigins"] = "https://console.example.test,https://admin.example.test"
            });

        var actionAllowLists = new Dictionary<string, ISet<string>>(StringComparer.Ordinal)
        {
            [ControllerName] = new HashSet<string>(StringComparer.Ordinal)
            {
                "GetEopByIdAsync"
            }
        };

        using var app = NomaosMicroserviceHost.Build(
            builder,
            "input-financing",
            [ControllerName],
            actionAllowLists);

        var cache = app.Services.GetRequiredService<IDistributedCache>();
        var routes = GetRoutePatterns(app);

        Assert.Contains("RedisCache", cache.GetType().Name);
        Assert.Contains(routes, route => route.Contains("input-financing/eop", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(routes, route => route.Contains("health/uptime", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Build_RequiresRedisOutsideDevelopment()
    {
        var builder = CreateBuilder(
            "Staging",
            new Dictionary<string, string?>
            {
                ["Vault:Enabled"] = "false"
            });

        var exception = Assert.Throws<InvalidOperationException>(() =>
            NomaosMicroserviceHost.Build(builder, "input-financing", []));

        Assert.Contains("Redis:ConnectionString", exception.Message);
    }

    [Fact]
    public void Build_RejectsMissingBuilderAndServiceName()
    {
        Assert.Throws<ArgumentNullException>(() =>
            NomaosMicroserviceHost.Build((WebApplicationBuilder)null!, "input-financing", []));

        var builder = CreateBuilder("Development");
        Assert.Throws<ArgumentException>(() =>
            NomaosMicroserviceHost.Build(builder, " ", []));
    }

    [Theory]
    [InlineData("/health/live", 200, false, LogEventLevel.Verbose)]
    [InlineData("/api/resource", 500, false, LogEventLevel.Error)]
    [InlineData("/api/resource", 404, false, LogEventLevel.Warning)]
    [InlineData("/api/resource", 200, false, LogEventLevel.Information)]
    [InlineData("/api/resource", 200, true, LogEventLevel.Error)]
    public void RequestLogging_UsesTheExpectedLevel(
        string requestPath,
        int responseStatusCode,
        bool hasException,
        LogEventLevel expectedLevel)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = requestPath;
        context.Response.StatusCode = responseStatusCode;
        var exception = hasException ? new InvalidOperationException("request failed") : null;

        var method = typeof(NomaosMicroserviceHost).GetMethod(
            "GetRequestLogLevel",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);

        var actual = (LogEventLevel)method!.Invoke(null, [context, exception])!;

        Assert.Equal(expectedLevel, actual);
    }

    private static WebApplicationBuilder CreateBuilder(
        string environmentName,
        Dictionary<string, string?>? overrides = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = environmentName
        });

        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] =
                "Server=localhost;Database=InputFinancingTests;User Id=sa;Password=LocalOnly123!;TrustServerCertificate=True",
            ["Jwt:Key"] = new string('k', 64),
            ["Jwt:Issuer"] = "input-financing-tests",
            ["Jwt:Audience"] = "input-financing-tests"
        };

        if (overrides is not null)
        {
            foreach (var item in overrides)
            {
                settings[item.Key] = item.Value;
            }
        }

        builder.Configuration.AddInMemoryCollection(settings);
        return builder;
    }

    private static HashSet<string> GetRoutePatterns(WebApplication app) =>
        ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(endpoint => endpoint.RoutePattern.RawText?.TrimStart('/') ?? string.Empty)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
}
