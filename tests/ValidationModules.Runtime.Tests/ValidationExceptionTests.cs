using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace ValidationModules.Runtime.Tests;

/// <summary>
/// The throwing route, which exists so a framework needs one mapper rather than two shapes.
/// </summary>
/// <remarks>
/// Plan §12 Q4 resolved to throw, and Hardened's <c>IExceptionToModelConverter</c> is the consumer.
/// Both routes — a hand-written <c>ValidateAndThrow</c> and the request filter — end at the same
/// <see cref="ValidationResult"/>, so what matters here is that the result survives the throw
/// intact and that the message is usable in a log without unpacking it.
/// </remarks>
public partial class ValidationExceptionTests
{
    private static ValidationResult Failing(params (string Field, string Code)[] errors)
    {
        var collector = new ValidationErrorCollector();

        foreach (var (field, code) in errors)
        {
            collector.Add(new ValidationError(field, code, $"{field} is not acceptable."));
        }

        return collector.ToResult();
    }

    [VerifyTest]
    public void Result_IsTheResultItWasGiven()
    {
        var result = Failing(("name", ValidationCodes.Required));

        new ValidationException(result).Result.Should().BeSameAs(result);
    }

    [VerifyTest]
    public void Message_NamesTheFirstFailure()
    {
        var exception = new ValidationException(Failing(("name", ValidationCodes.Required)));

        exception.Message.Should().Contain("name");
        exception.Message.Should().Contain(ValidationCodes.Required);
    }

    [VerifyTest]
    public void Message_CountsTheRemainderRatherThanListingEveryFailure()
    {
        // A message is for a log line. The full set is on Result for anything that wants it.
        var exception = new ValidationException(
            Failing(
                ("name", ValidationCodes.Required),
                ("age", ValidationCodes.Range),
                ("sku", ValidationCodes.Pattern)
            )
        );

        exception.Message.Should().Contain("name");
        exception.Message.Should().Contain("2 more");
        exception.Message.Should().NotContain("sku");
    }

    [VerifyTest]
    public void Message_ForOneFailure_DoesNotSayAndZeroMore()
    {
        new ValidationException(Failing(("name", ValidationCodes.Required)))
            .Message.Should()
            .NotContain("more");
    }

    [VerifyTest]
    public void EmptyResult_StillProducesAMessage()
    {
        // Not a shape anything produces, but the constructor must not index into an empty list.
        var exception = new ValidationException(new ValidationErrorCollector().ToResult());

        exception.Message.Should().NotBeNullOrWhiteSpace();
    }

    [VerifyTest]
    public void NullResult_Throws()
    {
        ThrowsExactly<ArgumentNullException>(() => new ValidationException(null!));
    }

    [VerifyTest]
    public void IsAnException_SoOrdinaryCatchClausesWork()
    {
        Exception? caught = null;

        try
        {
            throw new ValidationException(Failing(("name", ValidationCodes.Required)));
        }
        catch (Exception exception)
        {
            caught = exception;
        }

        IsExactly<ValidationException>(caught);
    }
}
