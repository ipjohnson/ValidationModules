using SutProject.Polymorphic;
using ValidationModules;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace SutProject.Tests;

/// <summary>
/// Polymorphic descent against really-compiled generated code.
/// </summary>
public partial class PolymorphicDescentTests
{
    private static readonly CheckoutValidator Dispatching = new();
    private static readonly DeclaredOnlyCheckoutValidator Declared = new();

    /// <summary>
    /// The probe that found the defect: a card with a short PAN, reached through a property typed
    /// as the base. This used to report nothing at all.
    /// </summary>
    [VerifyTest]
    public void SubtypeRules_RunUnderCompileTimeDispatch()
    {
        var checkout = new Checkout
        {
            Payment = new Card { Currency = "GBP", Pan = "123" },
        };

        var error = Single(Dispatching.Validate(checkout).Errors);

        error.Field.Should().Be("payment.pan");
        error.Code.Should().Be(ValidationCodes.StringLength);
    }

    /// <summary>
    /// The same value under <c>DeclaredOnly</c>, which is today's behaviour chosen deliberately
    /// rather than fallen into.
    /// </summary>
    [VerifyTest]
    public void SubtypeRules_DoNotRunUnderDeclaredOnly()
    {
        var checkout = new DeclaredOnlyCheckout
        {
            Payment = new Card { Currency = "GBP", Pan = "123" },
        };

        Declared.Validate(checkout).IsValid.Should().BeTrue();
    }

    /// <summary>
    /// The base's own constraints still apply to a subtype, because the subtype's validator
    /// inherits them - which is also why the declared-type validator must not run as well.
    /// </summary>
    [VerifyTest]
    public void BaseConstraints_ApplyToASubtypeAndAreReportedOnce()
    {
        var checkout = new Checkout
        {
            Payment = new Card { Currency = null, Pan = "1234567890123456" },
        };

        Single(Dispatching.Validate(checkout).Errors).Code.Should().Be(ValidationCodes.Required);
    }

    /// <summary>
    /// Two levels down, which is the arm that a wrongly ordered switch would never reach.
    /// </summary>
    [VerifyTest]
    public void TheMostDerivedArmWins()
    {
        var checkout = new Checkout
        {
            Payment = new Premium
            {
                Currency = "GBP",
                Pan = "1234567890123456",
                Concierge = null,
            },
        };

        Single(Dispatching.Validate(checkout).Errors).Field.Should().Be("payment.concierge");
    }

    [VerifyTest]
    public void ASiblingSubtypeDispatchesToItsOwnValidator()
    {
        var checkout = new Checkout
        {
            Payment = new Bank { Currency = "GBP", Iban = null },
        };

        Single(Dispatching.Validate(checkout).Errors).Field.Should().Be("payment.iban");
    }

    [VerifyTest]
    public void AValidSubtypeValueReportsNothing()
    {
        var checkout = new Checkout
        {
            Payment = new Premium
            {
                Currency = "GBP",
                Pan = "1234567890123456",
                Concierge = "Ada",
            },
        };

        Dispatching.Validate(checkout).IsValid.Should().BeTrue();
        Dispatching.IsValid(checkout).Should().BeTrue();
    }

    [VerifyTest]
    public void IsValid_AgreesWithValidateOnADispatchedDescent()
    {
        var checkout = new Checkout
        {
            Payment = new Card { Currency = "GBP", Pan = "123" },
        };

        Dispatching.IsValid(checkout).Should().BeFalse();
    }

    [VerifyTest]
    public void CollectionElements_DispatchIndividually()
    {
        var basket = new Basketful
        {
            Payments =
            {
                new Card { Currency = "GBP", Pan = "123" },
                new Bank { Currency = "GBP", Iban = null },
            },
        };

        new BasketfulValidator()
            .Validate(basket)
            .Errors.Select(error => error.Field)
            .Should()
            .Equal(["payments[0].pan", "payments[1].iban"]);
    }
}
