using SutProject.Declared;
using ValidationModules;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace SutProject.Tests;

/// <summary>
/// A rules class transcribed into real generated code, compiled against the real runtime and run.
/// </summary>
/// <remarks>
/// <c>ReservationRules</c> targets a type with no attributes and no way to take one - the case the
/// feature exists for. Its body is read by the generator, expanded into
/// <c>ReservationRules_Rules.Describe</c>, and called by <c>ReservationValidator</c>; nothing here
/// is a golden file, so what these assert is the emitted code's behaviour, ordering included.
/// </remarks>
public partial class RulesClassTests
{
    private static readonly IValidatorFor<Reservation> Validator = new ReservationValidator();

    private static Reservation Valid() =>
        new()
        {
            Guest = "Ada",
            Reference = "AB-123456",
            Nights = 3,
            Start = new DateOnly(2026, 1, 1),
            End = new DateOnly(2026, 1, 4),
            Notes = null,
            Guests = 2,
            Deposit = 1.50m,
            Rooms = ["101", "102"],
        };

    [VerifyTest]
    public void Validate_OnAValidValue_ReportsNothing()
    {
        Validator.Validate(Valid()).IsValid.Should().BeTrue();
    }

    /// <summary>
    /// The constraints only the rules surface declares here - one-sided range, multiple-of,
    /// uniqueness - expand through the same check writer the attributes use.
    /// </summary>
    [VerifyTest]
    public void Validate_EnforcesTheOneSidedRangeTheMultipleAndTheUniqueness()
    {
        Validator.Validate(Valid() with { Guests = 1 }).IsValid.Should().BeTrue();
        Validator.Validate(Valid() with { Guests = 0 }).IsValid.Should().BeFalse();

        Validator.Validate(Valid() with { Deposit = 0.05m }).IsValid.Should().BeTrue();
        Validator.Validate(Valid() with { Deposit = 0.03m }).IsValid.Should().BeFalse();

        Validator.Validate(Valid() with { Rooms = ["a", "b"] }).IsValid.Should().BeTrue();
        Validator.Validate(Valid() with { Rooms = ["a", "a"] }).IsValid.Should().BeFalse();
    }

    [VerifyTest]
    public void Validate_RendersAnEnsureAsItsOwnMessageAndCode()
    {
        var result = Validator.Validate(Valid() with { End = new DateOnly(2025, 1, 1) });

        var error = Single(result.Errors);
        error.Field.Should().Be("start");
        error.Code.Should().Be("start_less_than_end");
        error.Message.Should().Be("start < end.");
    }

    [VerifyTest]
    public void ADerivedCode_TranslatesOneRuleWithoutTouchingTheOthers()
    {
        // What deriving a code is for. Every Ensure used to report "predicate", so a catalogue
        // keyed by code could not translate one predicate without translating all of them.
        var french = new ValidationMessageMap().Map(
            "start_less_than_end",
            static (in ValidationError _) => "la date de début doit précéder la date de fin."
        );

        var derived = Single(
            Validator.Validate(Valid() with { End = new DateOnly(2025, 1, 1) }).Errors
        );
        var other = Single(Validator.Validate(Valid() with { Nights = 20, Notes = null }).Errors);

        derived.ToMessage(french).Should().Be("la date de début doit précéder la date de fin.");
        other.ToMessage(french).Should().Be(other.Message);
    }

    [VerifyTest]
    public void Validate_OnAnEnsureWithANamedCode_UsesIt()
    {
        var result = Validator.Validate(Valid() with { Nights = 20, Notes = null });

        var error = Single(result.Errors);
        error.Code.Should().Be("long_stay_needs_notes");
    }

    [VerifyTest]
    public void Validate_RunsAnEnsureEvenWhenAnotherRuleOnTheSameFieldFailed()
    {
        // Separate statements report independently: the Range on nights and the Ensure anchored to
        // nights are two statements, and an Ensure may read fields other than its anchor - so a
        // failure on the anchor says nothing about it.
        var result = Validator.Validate(Valid() with { Nights = 99, Notes = null });

        result
            .Errors.Select(error => error.Code)
            .Should()
            .Equal([ValidationCodes.Range, "long_stay_needs_notes"]);
    }

    [VerifyTest]
    public void Validate_AppliesAHandWrittenRuleLast()
    {
        var result = Validator.Validate(Valid() with { Guest = "Zed" });

        var error = Single(result.Errors);
        error.Code.Should().Be("guest_initial");
    }

    [VerifyTest]
    public void Validate_WhenRequireFails_SuppressesTheRestOfItsChain()
    {
        // Chain-scoped suppression: the Length chained after Require never reports on a missing
        // guest. The applied rule reports against `reference` and is meant to survive.
        var result = Validator.Validate(Valid() with { Guest = "  " });

        var error = Single(result.Errors, error => error.Field == "guest");
        error.Code.Should().Be(ValidationCodes.Required);
    }

    /// <summary>
    /// Full sequences over failing shapes: the body is the validator, so errors come out in body
    /// order, chains suppressed, null-guarded checks skipped, the applied rule last.
    /// </summary>
    [VerifyTest]
    public void Validate_ReportsInBodyOrder()
    {
        Validator
            .Validate(new Reservation())
            .Errors.Select(error => (error.Field, error.Code))
            .Should()
            .Equal([
                ("guest", ValidationCodes.Required),
                ("nights", ValidationCodes.Range),
                ("guests", ValidationCodes.Range),
                ("start", "start_less_than_end"),
            ]);

        Validator
            .Validate(Valid() with { Guest = "A", Reference = "nope", Nights = 99 })
            .Errors.Select(error => (error.Field, error.Code))
            .Should()
            .Equal([
                ("guest", ValidationCodes.StringLength),
                ("reference", ValidationCodes.Pattern),
                ("nights", ValidationCodes.Range),
                ("nights", "long_stay_needs_notes"),
                ("reference", "guest_initial"),
            ]);
    }

    /// <summary>
    /// <c>field:</c> renames the error. The rule is still anchored to the property it reads, but
    /// the name it reports under is its own - and a property carrying several rules must not
    /// collapse them onto the first one's name.
    /// </summary>
    [VerifyTest]
    public void Ensure_WithAnExplicitField_ReportsUnderThatField()
    {
        var filing = new Filing
        {
            Reference = "R-1",
            Attachment = null,
            DaysLate = 0,
        };

        var result = new FilingValidator().Validate(filing);

        var error = Single(result.Errors);
        error.Field.Should().Be("attachment");
        error.Code.Should().Be("attachment_required");
    }

    /// <summary>
    /// A warning is surfaced and the value stays valid - <c>severity:</c> flows through the
    /// transcribed Ensure.
    /// </summary>
    [VerifyTest]
    public void Ensure_WithAWarning_SurfacesWithoutFailingTheValue()
    {
        var filing = new Filing
        {
            Reference = "R-1",
            Attachment = "a.pdf",
            DaysLate = 45,
        };

        var result = new FilingValidator().Validate(filing);

        var error = Single(result.Errors);
        error.Severity.Should().Be(ValidationSeverity.Warning);
        error.Field.Should().Be("daysLate");

        result.IsValid.Should().BeTrue();
        result.HasErrors.Should().BeTrue();
    }

    /// <summary>
    /// A type with a region loses the straight-line <c>IsValid</c> and falls back to the interface
    /// default, which walks Validate - so it still agrees: a warning is not a failure.
    /// </summary>
    [VerifyTest]
    public void IsValid_IgnoresAWarning() =>
        new FilingValidator()
            .IsValid(
                new Filing
                {
                    Reference = "R-1",
                    Attachment = "a.pdf",
                    DaysLate = 45,
                }
            )
            .Should()
            .BeTrue();

    // ---- [EnumDefined] ----------------------------------------------------------------------

    /// <summary>
    /// The gap this closes: a deserialiser handed 99 produces (PaymentMethod)99, and a handler
    /// switching on it falls through every case it was written for. Nothing used to say so.
    /// </summary>
    [VerifyTest]
    public void EnumDefined_RejectsAValueTheEnumDoesNotDeclare()
    {
        var result = new SutProject.Nesting.PaymentValidator().Validate(
            new SutProject.Nesting.Payment { Method = (SutProject.Nesting.PaymentMethod)99 }
        );

        var error = Single(result.Errors);
        error.Field.Should().Be("method");
        error.Code.Should().Be(ValidationCodes.Enum);
        error.Message.Should().Contain("Card, Cash, Transfer");
    }

    [VerifyTest]
    public void EnumDefined_AcceptsEveryDeclaredMember()
    {
        foreach (var method in Enum.GetValues<SutProject.Nesting.PaymentMethod>())
        {
            new SutProject.Nesting.PaymentValidator()
                .IsValid(new SutProject.Nesting.Payment { Method = method })
                .Should()
                .BeTrue();
        }
    }

    /// <summary>
    /// A combination equals no declared member, so membership would reject what the type exists to
    /// express. The test is whether any bit outside the declared ones is set.
    /// </summary>
    [VerifyTest]
    public void EnumDefined_OnFlags_AcceptsACombinationAndRejectsAnUndeclaredBit()
    {
        var combination = new SutProject.Nesting.Payment
        {
            Rights = SutProject.Nesting.Access.Read | SutProject.Nesting.Access.Delete,
        };

        new SutProject.Nesting.PaymentValidator().IsValid(combination).Should().BeTrue();

        var undeclared = new SutProject.Nesting.Payment { Rights = (SutProject.Nesting.Access)64 };
        var error = Single(new SutProject.Nesting.PaymentValidator().Validate(undeclared).Errors);

        error.Field.Should().Be("rights");
        error.Message.Should().Contain("combination of");
    }

    /// <summary>Absent is not undefined: [EnumDefined] does not imply [Required].</summary>
    [VerifyTest]
    public void EnumDefined_OnANullable_AcceptsNullAndChecksAValue()
    {
        new SutProject.Nesting.PaymentValidator()
            .IsValid(new SutProject.Nesting.Payment { Fallback = null })
            .Should()
            .BeTrue();

        new SutProject.Nesting.PaymentValidator()
            .IsValid(
                new SutProject.Nesting.Payment { Fallback = (SutProject.Nesting.PaymentMethod)77 }
            )
            .Should()
            .BeFalse();
    }
}
