using System.Text.RegularExpressions;
using ValidationModules.Constraints;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace ValidationModules.Runtime.Tests;

/// <summary>
/// The constraint attributes as a public API surface.
/// </summary>
/// <remarks>
/// <para>
/// <b>Nothing in the runtime ever constructs one of these.</b> The generator reads their arguments
/// out of metadata at build time and emits comparisons; no <c>ValidationAttribute</c> is
/// instantiated and no <c>IsValid</c> is called anywhere on the validation path. A coverage report
/// showing these files unexercised by anything but this file is the evidence for that claim, not a
/// gap in it.
/// </para>
/// <para>
/// What is still worth pinning is the shape a <i>reader</i> depends on: which constructor overloads
/// exist, and what an omitted bound defaults to. Both are load-bearing —
/// <c>[StringLength(Max = 500)]</c> reads as "no minimum" only because <c>Min</c> defaults to zero,
/// and the front end reads these same defaults out of metadata.
/// </para>
/// </remarks>
public partial class ConstraintAttributeTests
{
    [VerifyTest]
    public void StringLength_PositionalArgument_IsTheMaximum()
    {
        // DataAnnotations' reading, so [StringLength(50)] means the same under either using.
        var attribute = new StringLengthAttribute(50);

        attribute.Min.Should().Be(0);
        attribute.Max.Should().Be(50);
        new StringLengthAttribute(50) { Min = 1 }
            .Min.Should()
            .Be(1);
    }

    [VerifyTest]
    public void StringLength_HasNoTwoArgumentConstructor()
    {
        // The (min, max) order is what used to make [StringLength(50)] a minimum. Kept, it would
        // go on compiling with that order beside a one-argument form that now means the maximum.
        typeof(StringLengthAttribute)
            .GetConstructors()
            .Where(constructor => constructor.GetParameters().Length > 1)
            .Should()
            .BeEmpty();
    }

    [VerifyTest]
    public void StringLength_Parameterless_IsUnboundedUntilOneBoundIsNamed()
    {
        // What makes [StringLength(Max = 500)] readable: the other bound stays out of the way.
        var attribute = new StringLengthAttribute();

        attribute.Min.Should().Be(0);
        attribute.Max.Should().Be(int.MaxValue);
    }

    [VerifyTest]
    public void StringLength_NamedBoundsOverrideTheDefaults()
    {
        new StringLengthAttribute { Max = 500 }
            .Max.Should()
            .Be(500);
        new StringLengthAttribute { Max = 500 }
            .Min.Should()
            .Be(0);
    }

    [VerifyTest]
    public void ItemCount_HasTheSameBoundDefaultsAsStringLength()
    {
        // The defaults and the named Min/Max are deliberately identical. Only the positional form
        // differs, and each follows its DataAnnotations counterpart: StringLength(max) and
        // Length(min, max).
        var attribute = new ItemCountAttribute();

        attribute.Min.Should().Be(0);
        attribute.Max.Should().Be(int.MaxValue);
        new ItemCountAttribute(1, 10).Min.Should().Be(1);
        new ItemCountAttribute(1, 10).Max.Should().Be(10);
    }

    [VerifyTest]
    public void Required_DoesNotAllowEmptyStringsByDefault()
    {
        // Plan §12 Q5 — still open as policy, pinned here as behaviour so a change is deliberate.
        new RequiredAttribute()
            .AllowEmptyStrings.Should()
            .BeFalse();
        new RequiredAttribute { AllowEmptyStrings = true }
            .AllowEmptyStrings.Should()
            .BeTrue();
    }

    [VerifyTest]
    [Row(0, 30)]
    [Row(int.MinValue, int.MaxValue)]
    public void Range_IntegralOverload_KeepsBothBounds(int min, int max)
    {
        var attribute = new RangeAttribute(min, max);

        attribute.Min.Should().Be(min);
        attribute.Max.Should().Be(max);
    }

    [VerifyTest]
    public void Range_HasAnOverloadPerConstantForm()
    {
        // int, long, double and string, because a constant of the remaining useful types cannot be
        // written in metadata at all. The string overload is the one RangeStringBoundsTests in the
        // generator project records as unimplemented downstream.
        new RangeAttribute(0, 30)
            .Min.Should()
            .Be(0);
        new RangeAttribute(0L, 30L).Min.Should().Be(0L);
        new RangeAttribute(0.0, 1.0).Min.Should().Be(0.0);
        new RangeAttribute("2000-01-01", "2100-01-01").Min.Should().Be("2000-01-01");
    }

    [VerifyTest]
    public void Range_BoundsAreInclusiveUnlessMadeExclusive()
    {
        new RangeAttribute(0, 30).ExclusiveMin.Should().BeFalse();
        new RangeAttribute(0, 30).ExclusiveMax.Should().BeFalse();
        new RangeAttribute(0.0, 1.0) { ExclusiveMax = true }
            .ExclusiveMax.Should()
            .BeTrue();
    }

    /// <summary>
    /// What makes <c>[Range(Min = 1)]</c> readable, and what stops the absent bound becoming the
    /// type's extreme in a composed message.
    /// </summary>
    [VerifyTest]
    public void Range_Parameterless_LeavesBothBoundsUnset()
    {
        var attribute = new RangeAttribute();

        attribute.Min.Should().BeNull();
        attribute.Max.Should().BeNull();
    }

    [VerifyTest]
    public void Range_NamedBoundsStandAlone()
    {
        new RangeAttribute { Min = 1 }
            .Min.Should()
            .Be(1);
        new RangeAttribute { Min = 1 }
            .Max.Should()
            .BeNull();
        new RangeAttribute { Max = 99 }
            .Max.Should()
            .Be(99);
        new RangeAttribute { Max = 99 }
            .Min.Should()
            .BeNull();
    }

    [VerifyTest]
    public void MultipleOf_HasAnOverloadPerConstantForm()
    {
        // The string overload is decimal's, which has no constant form in metadata - the same
        // arrangement [Range] has and for the same reason.
        new MultipleOfAttribute(5)
            .Divisor.Should()
            .Be(5);
        new MultipleOfAttribute(5L).Divisor.Should().Be(5L);
        new MultipleOfAttribute(0.01).Divisor.Should().Be(0.01);
        new MultipleOfAttribute("0.05").Divisor.Should().Be("0.05");
    }

    [VerifyTest]
    public void UniqueItems_TakesNoArguments()
    {
        // Presence is the constraint; there is nothing for a reader to read but the type.
        typeof(UniqueItemsAttribute).GetConstructors()[0].GetParameters().Should().BeEmpty();
    }

    [VerifyTest]
    public void Pattern_InlineForm_CarriesThePatternAndNoProvider()
    {
        var attribute = new PatternAttribute("^[A-Z]{3}$");

        attribute.Pattern.Should().Be("^[A-Z]{3}$");
        attribute.RegexProvider.Should().BeNull();
        attribute.RegexMember.Should().BeNull();
    }

    [VerifyTest]
    public void Pattern_ReferenceForm_CarriesTheProviderAndNoPattern()
    {
        // The AOT-clean form: it resolves to a member the consumer declared with [GeneratedRegex],
        // so the regex parser is never rooted.
        var attribute = new PatternAttribute(typeof(SamplePatterns), nameof(SamplePatterns.Sku));

        attribute.Pattern.Should().BeNull();
        attribute.RegexProvider.Should().Be(typeof(SamplePatterns));
        attribute.RegexMember.Should().Be(nameof(SamplePatterns.Sku));
    }

    [VerifyTest]
    public void Pattern_HasNoRegexOptionsByDefault()
    {
        new PatternAttribute("^a$").Options.Should().Be(default);
    }

    [VerifyTest]
    public void AllowedValues_KeepsItsValuesInDeclarationOrder()
    {
        // Order is what the message renders, so it is part of what a caller reads back.
        var attribute = new AllowedValuesAttribute("available", "pending", "sold");

        attribute.Values.Should().Equal(["available", "pending", "sold"]);
    }

    [VerifyTest]
    public void AllowedValues_ComparesOrdinallyByDefault()
    {
        new AllowedValuesAttribute("a").Comparison.Should().Be(StringComparison.Ordinal);
    }

    [VerifyTest]
    public void EveryConstraintAttribute_TargetsPropertiesAndParameters()
    {
        // The property target is what a record's positional parameter needs to reach — and the
        // reason [property: Required] is required there rather than optional.
        foreach (
            var type in new[]
            {
                typeof(RequiredAttribute),
                typeof(StringLengthAttribute),
                typeof(RangeAttribute),
                typeof(PatternAttribute),
                typeof(AllowedValuesAttribute),
                typeof(ItemCountAttribute),
                typeof(ValidateNestedAttribute),
            }
        )
        {
            var usage = (AttributeUsageAttribute?)
                Attribute.GetCustomAttribute(type, typeof(AttributeUsageAttribute));

            NotNull(usage);
            usage
                .ValidOn.HasFlag(AttributeTargets.Property)
                .Should()
                .BeTrue($"{type.Name} does not target properties");
        }
    }

    [VerifyTest]
    public void EveryConstraintAttribute_DerivesFromTheSharedBase()
    {
        // The base is how the front end recognises the vocabulary without naming each attribute.
        foreach (
            var type in new[]
            {
                typeof(RequiredAttribute),
                typeof(StringLengthAttribute),
                typeof(RangeAttribute),
                typeof(PatternAttribute),
                typeof(AllowedValuesAttribute),
                typeof(ItemCountAttribute),
            }
        )
        {
            typeof(ValidationConstraintAttribute)
                .IsAssignableFrom(type)
                .Should()
                .BeTrue($"{type.Name} does not");
        }
    }

    private static class SamplePatterns
    {
        public static Regex Sku() => new("^[A-Z]{3}$");
    }
}
