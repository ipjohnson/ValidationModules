using SutProject.Declared;
using ValidationModules;
using VerificationGlue.Fluent;

namespace SutProject.Tests;

/// <summary>
/// <c>rules.As&lt;IAudited&gt;(x)</c> with the facet generated in this compilation: the static
/// binding, run through real emitted code.
/// </summary>
public partial class FacetCompositionTests
{
    private static readonly IValidatorFor<Shipment> Validator = new ShipmentValidator();

    private static Shipment Valid() =>
        new()
        {
            CreatedBy = "ada",
            Version = 1,
            Carrier = "DHL",
        };

    [VerifyTest]
    public void AValueSatisfyingTheFacet_IsValid()
    {
        Validator.Validate(Valid()).IsValid.Should().BeTrue();
    }

    /// <summary>
    /// The path does not push: facet fields report at the current level - <c>createdBy</c>, not
    /// <c>audited.createdBy</c> - because the facet validates the subject itself.
    /// </summary>
    [VerifyTest]
    public void FacetErrors_ReportAtTheCurrentLevel()
    {
        var result = Validator.Validate(Valid() with { CreatedBy = null, Version = 0 });

        result
            .Errors.Select(error => (error.Field, error.Code))
            .Should()
            .Equal([("createdBy", ValidationCodes.Required), ("version", ValidationCodes.Range)]);
    }

    /// <summary>Body order holds: the rules class's own checks first, then the facet's.</summary>
    [VerifyTest]
    public void FacetErrors_LandWhereTheAsWasWritten()
    {
        var result = Validator.Validate(new Shipment());

        result
            .Errors.Select(error => error.Field)
            .Should()
            .Equal(["carrier", "createdBy", "version"]);
    }

    /// <summary>
    /// The facet's validator is its own - registering it separately composes on a facet descent
    /// exactly as any registered validator composes anywhere else.
    /// </summary>
    [VerifyTest]
    public void TheFacetValidator_StandsAlone()
    {
        var audited = new IAuditedValidator();

        audited.IsValid(new Shipment { Version = 1 }).Should().BeFalse();
        audited.IsValid(Valid()).Should().BeTrue();
    }

    /// <summary>
    /// A facet's constraint attributes are checked once. The implementer's validator leaves them
    /// to the facet's validator, which the <c>As</c> runs after the implementer's own rules.
    /// </summary>
    [VerifyTest]
    public void AnAttributedFacet_IsCheckedOnce()
    {
        var result = new ParcelValidator().Validate(new Parcel());

        result
            .Errors.Select(error => (error.Field, error.Code))
            .Should()
            .Equal([
                ("recipient", ValidationCodes.Required),
                ("trackingNumber", ValidationCodes.Required),
            ]);
    }

    /// <summary>The facet's attributes run where the <c>As</c> is, so an <c>if</c> guards them.</summary>
    [VerifyTest]
    public void AnAttributedFacet_RunsOnlyWhereTheAsRuns()
    {
        var result = new ParcelValidator().Validate(new Parcel { Recipient = "ada", Draft = true });

        result.IsValid.Should().BeTrue();
    }

    [VerifyTest]
    public void WithoutAnAs_AFacetsAttributesStillMerge()
    {
        var result = new LetterValidator().Validate(new Letter());

        result.Errors.Select(error => error.Field).Should().Equal(["trackingNumber"]);
    }
}
