using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ValidationModules.AspNetCore;
using VerificationGlue.Fluent;

namespace ValidationModules.AspNetCore.Tests;

/// <summary>
/// The two handlers <c>AddValidationProblemDetails</c> registers, driven directly rather than
/// through a pipeline.
/// </summary>
/// <remarks>
/// Both are reached in the wild only through <c>UseExceptionHandler</c>, which is why
/// <c>integ-tests/ApiDemo</c> covers them over real HTTP. These pin the decisions each one makes on
/// its own: which exceptions it claims, what status it leaves behind, and what it declines.
/// </remarks>
public partial class ExceptionHandlerTests
{
    private static DefaultHttpContext Context()
    {
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().BuildServiceProvider(),
        };

        context.Response.Body = new MemoryStream();

        return context;
    }

    private static string BodyOf(HttpContext context)
    {
        context.Response.Body.Position = 0;

        return new StreamReader(context.Response.Body).ReadToEnd();
    }

    private static ValidationResult OneFailure()
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        context.ReportRequired("name", value: null);

        return collector.ToResult();
    }

    // -- ValidationExceptionHandler -----------------------------------------------------------

    [VerifyTest]
    public async Task ValidationException_IsAnsweredAsProblemDetails()
    {
        var handler = new ValidationExceptionHandler(
            Options.Create(new ValidationProblemOptions())
        );
        var context = Context();

        var handled = await handler.TryHandleAsync(
            context,
            new ValidationException(OneFailure()),
            CancellationToken.None
        );

        handled.Should().BeTrue();
        context.Response.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        context.Response.ContentType.Should().Be("application/problem+json");

        using var document = JsonDocument.Parse(BodyOf(context));

        document
            .RootElement.GetProperty("errors")
            .GetProperty("name")[0]
            .GetString()
            .Should()
            .Be("name is required.");
    }

    [VerifyTest]
    public async Task AnythingElse_IsDeclined()
    {
        // Declining is what lets the application's own handler answer. Claiming every exception
        // would turn an unrelated fault into a validation response.
        var handler = new ValidationExceptionHandler(
            Options.Create(new ValidationProblemOptions())
        );
        var context = Context();

        var handled = await handler.TryHandleAsync(
            context,
            new InvalidOperationException("unrelated"),
            CancellationToken.None
        );

        handled.Should().BeFalse();
        BodyOf(context).Should().BeEmpty();
    }

    [VerifyTest]
    public async Task TheConfiguredStatusCode_IsUsed()
    {
        var options = Options.Create(
            new ValidationProblemOptions { StatusCode = StatusCodes.Status422UnprocessableEntity }
        );

        var context = Context();

        await new ValidationExceptionHandler(options).TryHandleAsync(
            context,
            new ValidationException(OneFailure()),
            CancellationToken.None
        );

        context.Response.StatusCode.Should().Be(StatusCodes.Status422UnprocessableEntity);
    }

    // -- BadRequestStatusHandler --------------------------------------------------------------

    [VerifyTest]
    public async Task ABadRequest_KeepsTheStatusItAlreadyCarried()
    {
        // The middleware sets 500 before any handler runs and never reads the exception's own
        // status, so without this a body that never parsed comes back as a server fault.
        var handler = new BadRequestStatusHandler();
        var context = Context();

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;

        var handled = await handler.TryHandleAsync(
            context,
            new BadHttpRequestException("malformed", StatusCodes.Status400BadRequest),
            CancellationToken.None
        );

        context.Response.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

#if NET9_0_OR_GREATER
        // From .NET 9 the middleware renders from the status the response now holds, so setting it
        // and declining leaves the application's own problem-details customisation in charge.
        handled.Should().BeFalse();
        BodyOf(context).Should().BeEmpty();
#else
        // On .NET 8 the middleware would overwrite the status again, so the body is written here.
        handled.Should().BeTrue();
        using var document = JsonDocument.Parse(BodyOf(context));
        document.RootElement.GetProperty("title").GetString().Should().Be("Bad Request");
        document.RootElement.GetProperty("status").GetInt32().Should().Be(400);
#endif
    }

    [VerifyTest]
    [Row(StatusCodes.Status413PayloadTooLarge)]
    [Row(StatusCodes.Status415UnsupportedMediaType)]
    [Row(StatusCodes.Status431RequestHeaderFieldsTooLarge)]
    public async Task EveryStatusABadRequestCarries_Survives(int statusCode)
    {
        var context = Context();

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;

        await new BadRequestStatusHandler().TryHandleAsync(
            context,
            new BadHttpRequestException("rejected", statusCode),
            CancellationToken.None
        );

        context.Response.StatusCode.Should().Be(statusCode);
    }

    [VerifyTest]
    public async Task AnExceptionThatIsNotABadRequest_IsDeclinedAndChangesNothing()
    {
        var context = Context();

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;

        var handled = await new BadRequestStatusHandler().TryHandleAsync(
            context,
            new InvalidOperationException("unrelated"),
            CancellationToken.None
        );

        handled.Should().BeFalse();
        context.Response.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
    }

    // -- ValidationProblemOptions.WithFormatterFrom -------------------------------------------

    [VerifyTest]
    public void AFormatterOnTheOptions_WinsOverOneInTheContainer()
    {
        // The explicit one was configured for this boundary; a registered formatter is the default
        // for everything that did not say.
        var mine = new ValidationMessageMap();
        var options = new ValidationProblemOptions { MessageFormatter = mine };

        var services = new ServiceCollection()
            .AddSingleton<ValidationMessageFormatter>(new ValidationMessageMap())
            .BuildServiceProvider();

        options.WithFormatterFrom(services).Should().BeSameAs(options);
        options.WithFormatterFrom(services).MessageFormatter.Should().BeSameAs(mine);
    }

    [VerifyTest]
    public void AFormatterInTheContainer_IsPickedUpWithoutLosingTheOtherOptions()
    {
        var registered = new ValidationMessageMap();

        var services = new ServiceCollection()
            .AddSingleton<ValidationMessageFormatter>(registered)
            .BuildServiceProvider();

        var options = new ValidationProblemOptions
        {
            Title = "Nope.",
            Type = "https://example.test/errors",
            StatusCode = StatusCodes.Status422UnprocessableEntity,
            IncludeCodes = false,
            IncludeNonErrors = true,
        };

        var resolved = options.WithFormatterFrom(services);

        resolved.Should().NotBeSameAs(options);
        resolved.MessageFormatter.Should().BeSameAs(registered);
        resolved.Title.Should().Be("Nope.");
        resolved.Type.Should().Be("https://example.test/errors");
        resolved.StatusCode.Should().Be(StatusCodes.Status422UnprocessableEntity);
        resolved.IncludeCodes.Should().BeFalse();
        resolved.IncludeNonErrors.Should().BeTrue();
    }

    [VerifyTest]
    public void NoFormatterAnywhere_LeavesTheOptionsAlone()
    {
        var options = new ValidationProblemOptions();

        options
            .WithFormatterFrom(new ServiceCollection().BuildServiceProvider())
            .Should()
            .BeSameAs(options);
    }
}
