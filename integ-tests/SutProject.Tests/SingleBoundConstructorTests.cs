using ValidationModules;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace SutProject.Tests;

/// <summary>
/// One bound at a time: <c>[StringLength(20)]</c> through the constructor,
/// <c>[StringLength(Min = 12)]</c> by name, and <c>[ItemCount(max: 2)]</c>. Each emits exactly the
/// one comparison it names.
/// </summary>
public partial class SingleBoundConstructorTests
{
    [VerifyTest]
    public void MinOnly_TooShort_FailsWithTheAtLeastShape()
    {
        var result = new PassphraseValidator().Validate(new Passphrase { Value = "short" });

        var error = Single(result.Errors);

        error.Field.Should().Be("value");
        error.Code.Should().Be(ValidationCodes.StringLength);
        error.Message.Should().Contain("at least 12");
    }

    [VerifyTest]
    public void MinOnly_HasNoUpperBoundToTripOver()
    {
        // The omitted bound must be genuinely absent, not int.MaxValue leaking into a message.
        var result = new PassphraseValidator().Validate(
            new Passphrase { Value = new string('x', 10_000) }
        );

        result.IsValid.Should().BeTrue();
    }

    [VerifyTest]
    public void PositionalStringLength_IsAMaximum_SoAShortValuePasses()
    {
        // [StringLength(20)] read as a minimum rejected this, where DataAnnotations accepts it.
        var result = new PassphraseValidator().Validate(new Passphrase { Label = "work" });

        result.IsValid.Should().BeTrue();
    }

    [VerifyTest]
    public void PositionalStringLength_TooLong_FailsWithTheAtMostShape()
    {
        var result = new PassphraseValidator().Validate(
            new Passphrase { Label = new string('x', 21) }
        );

        var error = Single(result.Errors);

        error.Field.Should().Be("label");
        error.Code.Should().Be(ValidationCodes.StringLength);
        error.Message.Should().Contain("at most 20");
    }

    [VerifyTest]
    public void MaxOnly_TooMany_FailsWithTheAtMostShape()
    {
        var result = new PassphraseValidator().Validate(
            new Passphrase { Value = "a long enough passphrase", Hints = ["one", "two", "three"] }
        );

        var error = Single(result.Errors);

        error.Field.Should().Be("hints");
        error.Message.Should().Contain("at most 2");
    }
}
