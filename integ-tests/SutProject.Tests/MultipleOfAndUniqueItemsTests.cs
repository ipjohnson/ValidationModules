using SutProject.Declared;
using ValidationModules;
using Xunit;

namespace SutProject.Tests;

/// <summary>
/// <c>[MultipleOf]</c> and <c>[UniqueItems]</c>, run rather than inspected.
/// </summary>
/// <remarks>
/// The generator tests prove the emitted file compiles, which for these two proves very little. A
/// <c>[MultipleOf]</c> emitted as a binary <c>%</c> compiles perfectly and then rejects 1.05
/// against a divisor of 0.01; a <c>[UniqueItems]</c> over the wrong comparer compiles and then
/// calls two identical elements distinct. Only running the comparison shows either.
/// </remarks>
public partial class MultipleOfAndUniqueItemsTests
{
    private static Order Valid() =>
        new()
        {
            Quantity = 10,
            Cents = 500,
            Price = 4.95m,
            Ratio = 1.05,
            Optional = null,
            Codes = ["a", "b"],
            Sizes = [1, 2, 3],
        };

    [VerifyTest]
    public void CleanOrder_IsValid()
    {
        Assert.True(new OrderValidator().IsValid(Valid()));
    }

    [VerifyTest]
    [Row(0, true)]
    [Row(5, true)]
    [Row(10, true)]
    [Row(-5, true)]
    [Row(3, false)]
    [Row(-3, false)]
    public void Integral_AcceptsExactMultiples(int quantity, bool expected)
    {
        Assert.Equal(expected, new OrderValidator().IsValid(Valid() with { Quantity = quantity }));
    }

    [VerifyTest]
    [Row("4.95", true)]
    [Row("0.05", true)]
    [Row("0.00", true)]
    [Row("4.99", false)]
    [Row("0.01", false)]
    public void Decimal_AcceptsExactMultiples(string price, bool expected)
    {
        var order = Valid() with
        {
            Price = decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture),
        };

        Assert.Equal(expected, new OrderValidator().IsValid(order));
    }

    /// <summary>
    /// The evidence for accepting <c>double</c> at all. Every value here fails a binary-domain
    /// <c>value % 0.01</c>, and every one is a value a specification author would call valid.
    /// </summary>
    [VerifyTest]
    [Row(0.3)]
    [Row(1.05)]
    [Row(99.99)]
    [Row(1234.56)]
    [Row(0.07)]
    public void Double_AcceptsWhatTheNaiveModuloWouldReject(double ratio)
    {
        Assert.NotEqual(0, ratio % 0.01);
        Assert.True(new OrderValidator().IsValid(Valid() with { Ratio = ratio }));
    }

    [VerifyTest]
    [Row(0.125)]
    [Row(1.0050001)]
    public void Double_StillRejectsWhatIsNotAMultiple(double ratio)
    {
        Assert.False(new OrderValidator().IsValid(Valid() with { Ratio = ratio }));
    }

    /// <summary>
    /// The rules-class double overload decides the same values the attribute does, including the
    /// ones a binary-domain check would get wrong.
    /// </summary>
    [VerifyTest]
    [Row(0.3, true)]
    [Row(1.05, true)]
    [Row(99.99, true)]
    [Row(0.125, false)]
    public void RulesClassDouble_AgreesWithTheAttribute(double ratio, bool expected)
    {
        IValidatorFor<Mixture> rules = new MixtureValidator();

        Assert.Equal(expected, rules.IsValid(new Mixture { Ratio = ratio }));
        Assert.Equal(expected, new OrderValidator().IsValid(Valid() with { Ratio = ratio }));
    }

    [VerifyTest]
    public void RulesClassDouble_NamesTheDivisorItWasGiven()
    {
        IValidatorFor<Mixture> rules = new MixtureValidator();

        var error = Assert.Single(rules.Validate(new Mixture { Ratio = 0.125 }).Errors);

        Assert.Equal(ValidationCodes.MultipleOf, error.Code);
        Assert.Equal("ratio must be a multiple of 0.01.", error.Message);
    }

    [VerifyTest]
    public void ChainsForStartsOnNonNullableNumbers_CheckTheRangeAndTheMultiple()
    {
        IValidatorFor<Freight> rules = new FreightValidator();

        Assert.True(
            rules.IsValid(
                new Freight
                {
                    Weight = 2.5,
                    Pieces = 4,
                    Price = 9.95m,
                }
            )
        );
        Assert.Equal(
            [
                ("weight", ValidationCodes.MultipleOf),
                ("pieces", ValidationCodes.MultipleOf),
                ("price", ValidationCodes.MultipleOf),
            ],
            rules
                .Validate(
                    new Freight
                    {
                        Weight = 2.25,
                        Pieces = 3,
                        Price = 9.99m,
                    }
                )
                .Errors.Select(e => (e.Field, e.Code))
        );
        Assert.Equal(
            [
                ("weight", ValidationCodes.Range),
                ("pieces", ValidationCodes.Range),
                ("price", ValidationCodes.Range),
            ],
            rules
                .Validate(
                    new Freight
                    {
                        Weight = 40,
                        Pieces = 0,
                        Price = 150m,
                    }
                )
                .Errors.Select(e => (e.Field, e.Code))
        );
    }

    [VerifyTest]
    public void NullableMember_IsSkippedWhenAbsentAndCheckedWhenPresent()
    {
        Assert.True(new OrderValidator().IsValid(Valid() with { Optional = null }));
        Assert.True(new OrderValidator().IsValid(Valid() with { Optional = 50 }));
        Assert.False(new OrderValidator().IsValid(Valid() with { Optional = 51 }));
    }

    [VerifyTest]
    public void MultipleOf_ReportsItsOwnCodeAndNamesTheDivisor()
    {
        var result = new OrderValidator().Validate(Valid() with { Quantity = 3 });

        var error = Assert.Single(result.Errors);
        Assert.Equal(ValidationCodes.MultipleOf, error.Code);
        Assert.Equal("quantity", error.Field);
        Assert.Equal("quantity must be a multiple of 5.", error.Message);
    }

    [VerifyTest]
    [Row(new[] { "a", "b", "c" }, true)]
    [Row(new[] { "a", "b", "a" }, false)]
    [Row(new string[0], true)]
    [Row(new[] { "a" }, true)]
    public void UniqueItems_ChecksAList(string[] codes, bool expected)
    {
        Assert.Equal(expected, new OrderValidator().IsValid(Valid() with { Codes = [.. codes] }));
    }

    [VerifyTest]
    [Row(new[] { 1, 2, 3 }, true)]
    [Row(new[] { 1, 2, 1 }, false)]
    public void UniqueItems_ChecksAnArray(int[] sizes, bool expected)
    {
        Assert.Equal(expected, new OrderValidator().IsValid(Valid() with { Sizes = sizes }));
    }

    /// <summary>
    /// Both sides of the pairwise/set threshold in <c>ConstraintChecks.AllUnique</c>, through the
    /// emitted call rather than directly.
    /// </summary>
    [VerifyTest]
    [Row(8)]
    [Row(40)]
    public void UniqueItems_AgreesAcrossTheAllocationThreshold(int count)
    {
        var distinct = Enumerable.Range(0, count).ToArray();
        Assert.True(new OrderValidator().IsValid(Valid() with { Sizes = distinct }));

        var repeated = distinct.Append(0).ToArray();
        Assert.False(new OrderValidator().IsValid(Valid() with { Sizes = repeated }));
    }

    [VerifyTest]
    public void UniqueItems_ReportsItsOwnCodeAndDoesNotEchoTheDuplicate()
    {
        var result = new OrderValidator().Validate(Valid() with { Codes = ["a", "a"] });

        var error = Assert.Single(result.Errors);
        Assert.Equal(ValidationCodes.UniqueItems, error.Code);
        Assert.Equal("codes", error.Field);
        Assert.Equal("codes must not contain duplicate items.", error.Message);
    }
}
