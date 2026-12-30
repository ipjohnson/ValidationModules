using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using VerificationGlue.Fluent;

namespace ValidationModules.AspNetCore.Tests;

/// <summary>
/// What <c>AddValidationProblemDetails()</c> puts in the container.
/// </summary>
/// <remarks>
/// The behaviour these registrations produce is covered end to end by <c>ApiDemo.Tests</c>, over real
/// HTTP. What is pinned here is the shape of the container itself, because both faults this guards
/// against are invisible from the outside: a missing fallback renderer only shows up as a 500 on an
/// exception nothing else handles, and a duplicated handler only shows up as work done twice.
/// </remarks>
public partial class RegistrationTests
{
    [VerifyTest]
    public void RegistersAProblemDetailsFallback_SoUseExceptionHandlerCanBuild()
    {
        var services = new ServiceCollection().AddValidationProblemDetails();

        services.ToArray().Should().Contain(d => d.ServiceType == typeof(IProblemDetailsService));
    }

    [VerifyTest]
    public void RegistersTheValidationHandler()
    {
        var services = new ServiceCollection().AddValidationProblemDetails();

        services
            .ToArray()
            .Should()
            .Contain(d =>
                d.ServiceType == typeof(IExceptionHandler)
                && d.ImplementationType == typeof(ValidationExceptionHandler)
            );
    }

    /// <summary>
    /// A library and its host can both call this. Before <c>TryAddEnumerable</c>, that put two of
    /// each handler in the chain - harmless until one of them does work that is not idempotent.
    /// </summary>
    [VerifyTest]
    public void CallingItTwice_AddsEachHandlerOnce()
    {
        var services = new ServiceCollection()
            .AddValidationProblemDetails()
            .AddValidationProblemDetails();

        var handlers = services
            .Where(d => d.ServiceType == typeof(IExceptionHandler))
            .Select(d => d.ImplementationType)
            .ToList();

        handlers.Distinct().Should().HaveCount(handlers.Count);
    }

    [VerifyTest]
    public void ConfigureIsApplied()
    {
        var provider = new ServiceCollection()
            .AddValidationProblemDetails(options =>
                options.StatusCode = StatusCodes.Status422UnprocessableEntity
            )
            .BuildServiceProvider();

        var options =
            provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<ValidationProblemOptions>>();

        options.Value.StatusCode.Should().Be(StatusCodes.Status422UnprocessableEntity);
    }
}
