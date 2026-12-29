using SutProject.Inheritance;
using ValidationModules;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace SutProject.Tests;

/// <summary>
/// Constraints declared on a base type or an interface are enforced by the validator for the type
/// that inherits them, against really-compiled generated code.
/// </summary>
/// <remarks>
/// The counts are the point. Each of these used to report exactly one error - whatever the
/// most-derived type declared for itself - and pass everything the base said, on a clean build.
/// </remarks>
public partial class InheritedConstraintTests
{
    [VerifyTest]
    public void BaseClassConstraints_AreEnforcedOnTheDerivedType()
    {
        var errors = new CreateOrderValidator().Validate(new CreateOrder()).Errors;

        errors.Select(error => error.Field).Should().Equal(["correlationId", "tenantId", "sku"]);
    }

    [VerifyTest]
    public void InterfaceConstraints_AreEnforcedOnTheImplementingType()
    {
        var errors = new DocumentValidator().Validate(new Document()).Errors;

        errors.Select(error => error.Field).Should().Equal(["title", "modifiedBy"]);
    }

    [VerifyTest]
    public void PlainClassHierarchy_EnforcesBothLevels()
    {
        var errors = new DerivedDtoValidator().Validate(new DerivedDto()).Errors;

        errors.Select(error => error.Field).Should().Equal(["a", "b"]);
    }

    [VerifyTest]
    public void DerivedTypeAddingNothing_StillValidatesWhatItInherited()
    {
        var errors = new PingValidator().Validate(new Ping()).Errors;

        errors.Select(error => error.Field).Should().Equal(["correlationId", "tenantId"]);
    }

    /// <summary>
    /// An interface's constraint and the implementer's own both apply to the same field.
    /// </summary>
    [VerifyTest]
    public void InterfaceAndImplementerConstraints_BothApply()
    {
        var validator = new EnvelopeValidator();

        Single(validator.Validate(new Envelope()).Errors)
            .Code.Should()
            .Be(ValidationCodes.Required);

        Single(validator.Validate(new Envelope { Stamp = "ab" }).Errors)
            .Code.Should()
            .Be(ValidationCodes.StringLength);

        validator.Validate(new Envelope { Stamp = "abcd" }).IsValid.Should().BeTrue();
    }

    /// <summary>
    /// Inherited fields report before the type's own, which is the order the two declarations read
    /// in and what §4.2 guarantees.
    /// </summary>
    [VerifyTest]
    public void InheritedFields_ReportBeforeTheTypesOwn()
    {
        var errors = new CreateOrderValidator().Validate(new CreateOrder()).Errors;

        errors[0].Field.Should().Be("correlationId");
        errors[^1].Field.Should().Be("sku");
    }

    [VerifyTest]
    public void IsValid_AgreesWithValidateOnInheritedConstraints()
    {
        var validator = new CreateOrderValidator();

        validator.IsValid(new CreateOrder { Sku = "X" }).Should().BeFalse();
        validator
            .IsValid(
                new CreateOrder
                {
                    CorrelationId = "c",
                    TenantId = "t",
                    Sku = "X",
                }
            )
            .Should()
            .BeTrue();
    }
}
