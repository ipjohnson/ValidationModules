using ValidationModules;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace SutProject.Tests;

/// <summary>
/// <c>IConstraintFor&lt;T&gt;</c> attributes compiled by the real generator and run against the
/// real runtime: the attribute's own reporting lands on the wire, one instance serves every pass,
/// <c>[PerValidationInstance]</c> constructs per check, and the constraint base's knobs are
/// honoured by the interface's default <c>Validate</c>.
/// </summary>
/// <remarks>
/// Every <c>BulletinValidator</c> pass constructs a <see cref="StampedAttribute"/>, so each test here
/// moves the counter that <c>PerValidationInstance_ConstructsAFreshInstanceAtEveryCheck</c> reads.
/// </remarks>
[Resource("StampedAttribute.Constructions")]
public partial class ConstraintInterfaceTests
{
    private static Bulletin Valid() =>
        new()
        {
            Channel = "email",
            Sequence = 1,
            Batch = 2,
        };

    [VerifyTest]
    public void Validate_CleanValue_IsValid()
    {
        new BulletinValidator().IsValid(Valid()).Should().BeTrue();
    }

    [VerifyTest]
    public void Validate_FailingValue_ReportsTheAttributesOwnError()
    {
        var collector = new ValidationErrorCollector();

        new BulletinValidator().ValidateInto(collector, Valid() with { Channel = "fax" });

        var error = Single(collector.ToResult().Errors);

        error.Field.Should().Be("channel");
        error.Code.Should().Be("channel");
        error.Message.Should().Be("channel must be one of: email, sms.");
    }

    [VerifyTest]
    public void Validate_NullMember_SkipsTheCheckAndFailsOnlyRequired()
    {
        var collector = new ValidationErrorCollector();

        new BulletinValidator().ValidateInto(collector, Valid() with { Channel = null });

        var error = Single(collector.ToResult().Errors);

        error.Code.Should().Be(ValidationCodes.Required);
    }

    [VerifyTest]
    public void Validate_DefaultValidate_HonoursTheDeclarationsKnobs()
    {
        var collector = new ValidationErrorCollector();

        new BulletinValidator().ValidateInto(collector, Valid() with { Batch = 3 });

        var error = Single(collector.ToResult().Errors);

        error.Field.Should().Be("batch");
        error.Code.Should().Be("pair");
        error.Message.Should().Be("batch must come in pairs");
    }

    [VerifyTest]
    public void SharedInstance_IsConstructedOnceForAnyNumberOfPasses()
    {
        var validator = new BulletinValidator();
        var value = Valid();

        // First pass triggers the static initializer that builds the shared instance.
        validator.IsValid(value).Should().BeTrue();

        var constructed = ChannelAttribute.Constructions;

        for (var i = 0; i < 25; i++)
        {
            validator.IsValid(value);
        }

        ChannelAttribute.Constructions.Should().Be(constructed);
        constructed.Should().Be(1);
    }

    [VerifyTest]
    public void PerValidationInstance_ConstructsAFreshInstanceAtEveryCheck()
    {
        var validator = new BulletinValidator();
        var value = Valid();
        var constructed = StampedAttribute.Constructions;

        validator.IsValid(value);
        validator.IsValid(value);
        validator.IsValid(value);

        StampedAttribute.Constructions.Should().Be(constructed + 3);
    }
}
