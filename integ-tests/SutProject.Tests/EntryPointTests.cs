using ValidationModules;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace SutProject.Tests;

/// <summary>
/// The four ways to run a validator, against generated code rather than a hand-written stand-in.
/// </summary>
/// <remarks>
/// Each entry point exists because it makes a different trade — the full error list, a verdict, an
/// exception, or a caller-owned collector — and each is documented with a promise about what it
/// costs. What matters is that they never disagree about *whether* a value is valid, because a
/// caller who switches from one to another to save an allocation should not change behaviour.
/// </remarks>
public partial class EntryPointTests
{
    private static Pet Valid() =>
        new()
        {
            Name = "Rex",
            Sku = "ABC",
            Slug = "rex-the-dog",
            Age = 3,
            Status = "available",
            Home = new Address { PostalCode = "SW1" },
            Toys = [new Toy { Name = "ball" }],
        };

    public static IEnumerable<(Pet Pet, bool Expected)> Cases() =>
        [
            (Valid(), true),
            (Valid() with { Name = null }, false),
            (Valid() with { Name = "   " }, false),
            (Valid() with { Name = "a name that is far too long" }, false),
            (Valid() with { Age = 99 }, false),
            (Valid() with { Sku = "abc" }, false),
            (Valid() with { Status = "unknown" }, false),
            (Valid() with { Home = new Address { PostalCode = null } }, false),
            (Valid() with { Toys = [] }, false),
            (Valid() with { Toys = [new Toy { Name = null }] }, false),
        ];

    [VerifyTest]
    [RowSource(nameof(Cases), DeterministicReplay = true)]
    public void IsValid_AgreesWithValidate(Pet pet, bool expected)
    {
        // IsValid stops as soon as it knows, so it is the one entry point that does not build the
        // whole list. That is only safe if it reaches the same verdict.
        new PetValidator()
            .IsValid(pet)
            .Should()
            .Be(expected);
        new PetValidator().Validate(pet).IsValid.Should().Be(expected);
    }

    [VerifyTest]
    [RowSource(nameof(Cases), DeterministicReplay = true)]
    public void ValidateAndThrow_ThrowsExactlyWhenValidateSaysInvalid(Pet pet, bool expected)
    {
        Exception? exception = null;

        try
        {
            new PetValidator().ValidateAndThrow(pet);
        }
        catch (Exception caught)
        {
            exception = caught;
        }

        if (expected)
        {
            exception.Should().BeNull();
        }
        else
        {
            IsExactly<ValidationException>(exception);
        }
    }

    [VerifyTest]
    [RowSource(nameof(Cases), DeterministicReplay = true)]
    public void ValidateInto_ProducesTheSameErrorsAsValidate(Pet pet, bool expected)
    {
        var collector = new ValidationErrorCollector();

        new PetValidator().ValidateInto(collector, pet);

        collector.ToResult().IsValid.Should().Be(expected);
        collector.ToResult().Errors.Should().Equal(new PetValidator().Validate(pet).Errors);
    }

    [VerifyTest]
    public void ValidateAndThrow_CarriesTheFullResultOnTheException()
    {
        var pet = Valid() with { Name = null, Age = 99 };

        var exception = ThrowsExactly<ValidationException>(() =>
            new PetValidator().ValidateAndThrow(pet)
        );

        exception.Result.Errors.Should().Equal(new PetValidator().Validate(pet).Errors);
    }

    [VerifyTest]
    public void ValidateInto_AccumulatesAcrossValuesWhenTheCollectorIsReused()
    {
        // The pooling shape: one collector, several values. Errors accumulate rather than the
        // second pass clearing the first.
        var collector = new ValidationErrorCollector();

        new PetValidator().ValidateInto(collector, Valid() with { Name = null });
        new PetValidator().ValidateInto(collector, Valid() with { Age = 99 });

        collector.Count.Should().Be(2);
    }

    [VerifyTest]
    public void ValidateInto_ResetClearsForTheNextValue()
    {
        var collector = new ValidationErrorCollector();

        new PetValidator().ValidateInto(collector, Valid() with { Name = null });
        collector.Reset();
        new PetValidator().ValidateInto(collector, Valid());

        collector.ToResult().IsValid.Should().BeTrue();
        collector.Count.Should().Be(0);
    }

    [VerifyTest]
    public void Reset_ClearsTheRequiredSuppressionStateToo()
    {
        // Suppression is per-pass state living in the collector, so a reused collector that does
        // not clear it would silently drop a second value's non-required errors on the same field.
        var collector = new ValidationErrorCollector();

        new PetValidator().ValidateInto(collector, Valid() with { Name = null });
        collector.Reset();
        new PetValidator().ValidateInto(
            collector,
            Valid() with
            {
                Name = "a name that is far too long",
            }
        );

        Single(collector.ToResult().Errors).Code.Should().Be(ValidationCodes.StringLength);
    }

    [VerifyTest]
    public void Validate_ReturnsAnIndependentResultEachCall()
    {
        var pet = Valid() with { Name = null };

        var first = new PetValidator().Validate(pet);
        var second = new PetValidator().Validate(pet);

        second.Should().NotBeSameAs(first);
        second.Errors.Should().Equal(first.Errors);
    }

    [VerifyTest]
    public void Validate_OnACleanValue_ReturnsTheSharedValidResult()
    {
        // Safe only because ValidationResult is immutable — there is no AddError to poison it with.
        new PetValidator()
            .Validate(Valid())
            .Should()
            .BeSameAs(ValidationResult.Valid);
    }

    [VerifyTest]
    public void Merge_CombinesTwoResultsWithoutMutatingEither()
    {
        var first = new PetValidator().Validate(Valid() with { Name = null });
        var second = new PetValidator().Validate(Valid() with { Age = 99 });

        var merged = first.Merge(second);

        merged.Errors.Should().HaveCount(2);
        Single(first.Errors);
        Single(second.Errors);
    }

    [VerifyTest]
    public void Merge_WithAValidResult_KeepsTheFailures()
    {
        var failing = new PetValidator().Validate(Valid() with { Name = null });

        Single(failing.Merge(ValidationResult.Valid).Errors);
        Single(ValidationResult.Valid.Merge(failing).Errors);
    }
}
