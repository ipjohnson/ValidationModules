using SutProject.Declared;
using ValidationModules;
using VerificationGlue.Fluent;

namespace SutProject.Tests;

/// <summary>
/// One rules class describing two targets, run through the real emitted code: two validators, one
/// shared companion of <c>Describe</c> overloads, one shared constant.
/// </summary>
public partial class MultiTargetRulesTests
{
    [VerifyTest]
    public void EachTarget_GetsItsOwnValidator()
    {
        new InvoiceValidator()
            .Validate(new Invoice { Number = "1234567890" })
            .IsValid.Should()
            .BeTrue();
        new CreditNoteValidator()
            .Validate(new CreditNote { Number = "1234567890", Amount = 5m })
            .IsValid.Should()
            .BeTrue();
    }

    [VerifyTest]
    public void EachRegion_CarriesItsOwnRules()
    {
        var invoice = new InvoiceValidator().Validate(new Invoice { Number = "short" });

        invoice
            .Errors.Select(error => (error.Field, error.Code))
            .Should()
            .Equal([("number", ValidationCodes.StringLength)]);

        var creditNote = new CreditNoteValidator().Validate(
            new CreditNote { Number = "short", Amount = 0m }
        );

        creditNote
            .Errors.Select(error => (error.Field, error.Code))
            .Should()
            .Equal([("number", ValidationCodes.StringLength), ("amount", "positive")]);
    }

    /// <summary>
    /// The shared constant is one declaration serving both regions - baked by value into each,
    /// exactly as in a single-target class.
    /// </summary>
    [VerifyTest]
    public void TheSharedConstant_GovernsBothTargets()
    {
        new InvoiceValidator().IsValid(new Invoice { Number = "123456789" }).Should().BeFalse();
        new CreditNoteValidator()
            .IsValid(new CreditNote { Number = "123456789", Amount = 5m })
            .Should()
            .BeFalse();
    }
}
