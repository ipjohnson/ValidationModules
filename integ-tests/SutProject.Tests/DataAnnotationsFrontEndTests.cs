using SutProject.DataAnnotations;
using ValidationModules;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;
using DA = System.ComponentModel.DataAnnotations;

namespace SutProject.Tests;

/// <summary>
/// Exercises validators generated from <c>System.ComponentModel.DataAnnotations</c> attributes
/// alone, against a model that imports nothing from <c>ValidationModules.Constraints</c>.
/// </summary>
/// <remarks>
/// That is the on-ramp the DataAnnotations front end exists for. It also means no
/// <c>ValidationAttribute</c> is constructed and no <c>IsValid</c> is called anywhere in this
/// path - the arguments were read out of metadata at build time and compiled.
/// </remarks>
public partial class DataAnnotationsFrontEndTests
{
    [VerifyTest]
    public void Generator_ProducedAValidatorFromDataAnnotationsAlone()
    {
        NotNull(new CustomerValidator());
    }

    [VerifyTest]
    public void Validate_CleanValue_IsValid()
    {
        new CustomerValidator().IsValid(ValidCustomer()).Should().BeTrue();
    }

    [VerifyTest]
    public void Required_TreatsWhitespaceAsMissing()
    {
        // DataAnnotations trims before testing, and the compiled form matches it.
        var result = new CustomerValidator().Validate(
            ValidCustomer(customer => customer.Name = "   ")
        );

        Single(result.Errors).Code.Should().Be(ValidationCodes.Required);
    }

    [VerifyTest]
    public void StringLength_ReadsBothBoundsIncludingMinimumLength()
    {
        var tooShort = new CustomerValidator().Validate(ValidCustomer(c => c.Name = "a"));

        var error = Single(tooShort.Errors);
        error.Code.Should().Be(ValidationCodes.StringLength);
        error.Message.Should().Be("name must be between 2 and 20 characters.");
    }

    [VerifyTest]
    public void RegularExpression_IsAnchored()
    {
        // The divergence from the native [Pattern], and the reason they are two IR states rather
        // than one. DataAnnotations requires the whole value to match, so an embedded match fails.
        new CustomerValidator()
            .IsValid(ValidCustomer(c => c.Code = "ABC"))
            .Should()
            .BeTrue();
        new CustomerValidator().IsValid(ValidCustomer(c => c.Code = "xABCx")).Should().BeFalse();
    }

    [VerifyTest]
    public void RegularExpression_AnchoringRejectsATrailingNewline()
    {
        // \z rather than $, which would otherwise admit "ABC\n".
        new CustomerValidator()
            .IsValid(ValidCustomer(c => c.Code = "ABC\n"))
            .Should()
            .BeFalse();
    }

    [VerifyTest]
    public void RegularExpression_PassesAnEmptyStringAsDataAnnotationsDoes()
    {
        // RegularExpressionAttribute leaves emptiness to [Required]. An HTML form posts an optional
        // field left blank as "", and a model moved from DataAnnotations keeps accepting it.
        var customer = ValidCustomer(c => c.Code = "");

        DA.Validator.TryValidateObject(
                customer,
                new DA.ValidationContext(customer),
                null,
                validateAllProperties: true
            )
            .Should()
            .BeTrue();
        new CustomerValidator().IsValid(customer).Should().BeTrue();
        new CustomerValidator().Validate(customer).Errors.Should().BeEmpty();
    }

    [VerifyTest]
    public void Range_MapsToTheSameConstraintAsTheNativeAttribute()
    {
        var result = new CustomerValidator().Validate(ValidCustomer(c => c.Age = 0));

        Single(result.Errors).Message.Should().Be("age must be between 1 and 120.");
    }

    [VerifyTest]
    public void MaxLength_OnACollection_BecomesAnItemCountConstraint()
    {
        // [MaxLength] applies to strings and collections in DataAnnotations; the member's type is
        // what decides which constraint it compiles to.
        var result = new CustomerValidator().Validate(
            ValidCustomer(c => c.Tags = new List<string> { "a", "b", "c", "d" })
        );

        var error = Single(result.Errors);
        error.Code.Should().Be(ValidationCodes.ArrayBounds);
        error.Message.Should().Be("tags must be at most 3 items.");
    }

    [VerifyTest]
    public void AllowedValues_MapsAcross()
    {
        var result = new CustomerValidator().Validate(ValidCustomer(c => c.Tier = "bronze"));

        Single(result.Errors).Code.Should().Be(ValidationCodes.Enum);
    }

    [VerifyTest]
    public void FieldNames_UseTheSamePolicyAsNativeConstraints()
    {
        var result = new CustomerValidator().Validate(ValidCustomer(c => c.Name = null));

        Single(result.Errors).Field.Should().Be("name");
    }

    private static Customer ValidCustomer(Action<Customer>? mutate = null)
    {
        var customer = new Customer
        {
            Name = "Ada",
            Code = "ABC",
            Age = 40,
            Tags = new List<string> { "a" },
            Tier = "gold",
        };

        mutate?.Invoke(customer);

        return customer;
    }
}
