using Microsoft.Extensions.DependencyInjection;
using ValidationModules;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace SutProject.Tests;

/// <summary>
/// Two faults where the generator emitted C# that did not compile, and said nothing about it.
/// </summary>
/// <remarks>
/// These are integration tests rather than golden-file tests on purpose. The emitted text was never
/// the problem - it was that the text did not build, which only a real compilation can catch. The
/// fact that this file compiles at all is half of each assertion; the other half is that the
/// comparison it compiled to is the right one.
/// </remarks>
public partial class EnumAndAccessibilityTests
{
    [VerifyTest]
    [Row(Tier.Pro, true)]
    [Row(Tier.Enterprise, true)]
    [Row(Tier.Free, false)]
    public void AllowedValues_OverEnumMembers_ComparesAgainstTheMembers(Tier plan, bool expected)
    {
        // Rendered from TypedConstant.Value this was `value.Plan != 1`, which is CS0019 against an
        // enum. Rendered from the member it is a comparison, and one that means what it says.
        var result = new AccountValidator().Validate(
            new Account { Plan = plan, Unnamed = Tier.Pro }
        );

        result.IsValid.Should().Be(expected);
    }

    [VerifyTest]
    public void AllowedValues_OverEnumMembers_NamesTheMembersInTheMessage()
    {
        // The other half of the same bug: even compiling, "must be one of: 1, 2" tells a caller
        // nothing they can act on.
        var result = new AccountValidator().Validate(
            new Account { Plan = Tier.Free, Unnamed = Tier.Pro }
        );

        var error = Single(result.Errors);

        error.Code.Should().Be(ValidationCodes.Enum);
        error.Message.Should().Be("plan must be one of: Pro, Enterprise.");
    }

    [VerifyTest]
    public void AllowedValues_WithAValueThatHasNoMember_SurvivesAsACast()
    {
        // (Tier)7 is legal C# and a legal attribute argument. It has no name to emit, so the
        // comparison casts and the message shows the number a caller would have sent.
        new AccountValidator()
            .Validate(new Account { Plan = Tier.Pro, Unnamed = (Tier)7 })
            .IsValid.Should()
            .BeTrue();

        var error = Single(
            new AccountValidator()
                .Validate(new Account { Plan = Tier.Pro, Unnamed = Tier.Free })
                .Errors
        );

        error.Message.Should().Be("unnamed must be one of: Pro, 7.");
    }

    [VerifyTest]
    public void InternalType_GetsAnInternalValidator()
    {
        // A public validator over an internal type is CS0051. This test compiling is the assertion;
        // the rest is checking it validates rather than merely binds.
        var result = new InternalReadingValidator().Validate(
            new InternalReading { Label = null, Level = 99 }
        );

        result.Errors.Select(error => error.Field).Should().Equal(["label", "level"]);
    }

    [VerifyTest]
    public void PublicTypeNestedInAnInternalOne_GetsAnInternalValidator()
    {
        // Effective accessibility is the minimum along the containing chain, so this is internal
        // despite the declaration saying public.
        var result = new Enclosing_NestedValidator().Validate(new Enclosing.Nested { Name = null });

        Single(result.Errors).Field.Should().Be("name");
    }

    [VerifyTest]
    public void InternalValidators_AreStillRegistered()
    {
        // The registration extension is public and its body names internal types. That is legal -
        // a generic argument in an invocation is not part of the method's signature - and worth
        // pinning, because making the emitted class internal could plausibly have broken it.
        var services = new ServiceCollection();

        services.AddSutProjectValidators();

        using var provider = services.BuildServiceProvider();

        provider.GetService<IValidatorFor<InternalReading>>().Should().NotBeNull();
    }
}
