using Agrovesto.Backend.API.Hosting;
using Agrovesto.Backend.Infrastructure.Logic.Repositories.V2;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using System.IdentityModel.Tokens.Jwt;
using System.Reflection;
using System.Security.Claims;

namespace Agrovesto.Backend.InputFinancing.Tests;

public sealed class TokenRevocationValidationTests
{
    [Fact]
    public async Task ValidateTokenAsync_FailsWhenTheTokenHasNoJtiClaim()
    {
        var context = CreateContext(new ClaimsPrincipal(new ClaimsIdentity()));

        await InvokeValidatorAsync(context);

        Assert.NotNull(context.Result);
        Assert.Equal("Token missing jti claim.", context.Result!.Failure!.Message);
    }

    [Fact]
    public async Task ValidateTokenAsync_AllowsATokenThatHasNotBeenRevoked()
    {
        var repository = new Mock<IOnboardingRepository>();
        repository
            .Setup(x => x.IsRevokedAsync("token-123"))
            .ReturnsAsync(false);

        var context = CreateContext(CreatePrincipal("token-123"), repository.Object);

        await InvokeValidatorAsync(context);

        Assert.Null(context.Result);
        repository.Verify(x => x.IsRevokedAsync("token-123"), Times.Once);
    }

    [Fact]
    public async Task ValidateTokenAsync_FailsWhenTheTokenHasBeenRevoked()
    {
        var repository = new Mock<IOnboardingRepository>();
        repository
            .Setup(x => x.IsRevokedAsync("token-456"))
            .ReturnsAsync(true);

        var context = CreateContext(CreatePrincipal("token-456"), repository.Object);

        await InvokeValidatorAsync(context);

        Assert.NotNull(context.Result);
        Assert.Equal("Token has been revoked.", context.Result!.Failure!.Message);
        repository.Verify(x => x.IsRevokedAsync("token-456"), Times.Once);
    }

    private static ClaimsPrincipal CreatePrincipal(string jti) =>
        new(new ClaimsIdentity(
            [new Claim(JwtRegisteredClaimNames.Jti, jti)],
            JwtBearerDefaults.AuthenticationScheme));

    private static TokenValidatedContext CreateContext(
        ClaimsPrincipal principal,
        IOnboardingRepository? repository = null)
    {
        var services = new ServiceCollection();
        if (repository is not null)
        {
            services.AddSingleton(repository);
        }

        var httpContext = new DefaultHttpContext
        {
            RequestServices = services.BuildServiceProvider()
        };
        var scheme = new AuthenticationScheme(
            JwtBearerDefaults.AuthenticationScheme,
            JwtBearerDefaults.AuthenticationScheme,
            typeof(JwtBearerHandler));
        var context = new TokenValidatedContext(
            httpContext,
            scheme,
            new JwtBearerOptions())
        {
            Principal = principal
        };

        return context;
    }

    private static Task InvokeValidatorAsync(TokenValidatedContext context)
    {
        var validator = typeof(NomaosMicroserviceHost).GetMethod(
            "ValidateTokenAsync",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(validator);

        return (Task)validator!.Invoke(null, [context])!;
    }
}
