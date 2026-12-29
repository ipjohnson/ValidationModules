using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace ValidationModules.Runtime.Tests;

public partial class ValidationResultTests
{
    [VerifyTest]
    public void Valid_HasNoErrorsAndIsValid()
    {
        ValidationResult.Valid.IsValid.Should().BeTrue();
        ValidationResult.Valid.HasErrors.Should().BeFalse();
        ValidationResult.Valid.Errors.Should().BeEmpty();
    }

    [VerifyTest]
    public void Valid_ExposesNoMutator()
    {
        // Hardened's equivalent exposes AddError on a process-wide static, so the natural way to
        // write a custom validator poisons every other caller's success result. Nothing on this
        // type can mutate it, which is what makes sharing the instance safe.
        var mutators = typeof(ValidationResult)
            .GetMethods()
            .Where(method => method.Name is "AddError" or "Add" or "Clear")
            .ToArray();

        mutators.Should().BeEmpty();
    }

    [VerifyTest]
    public void IsValid_OnlyErrorSeverityInvalidates()
    {
        var warnings = ValidationResult.FromErrors([
            new ValidationError("name", "deprecated", "x")
            {
                Severity = ValidationSeverity.Warning,
            },
            new ValidationError("tag", "note", "x") { Severity = ValidationSeverity.Info },
        ]);

        warnings.IsValid.Should().BeTrue();
        warnings.HasErrors.Should().BeTrue();
    }

    [VerifyTest]
    public void Severity_DefaultsToError()
    {
        var error = new ValidationError("name", "required", "x");

        error.Severity.Should().Be(ValidationSeverity.Error);
        ValidationResult.FromErrors([error]).IsValid.Should().BeFalse();
    }

    [VerifyTest]
    public void FromErrors_Empty_ReturnsTheSharedValidInstance()
    {
        ValidationResult.FromErrors([]).Should().BeSameAs(ValidationResult.Valid);
    }

    [VerifyTest]
    public void Merge_PreservesOrderWithThisResultFirst()
    {
        var first = ValidationResult.FromErrors([new ValidationError("a", "required", "x")]);
        var second = ValidationResult.FromErrors([new ValidationError("b", "required", "x")]);

        first.Merge(second).Errors.Select(error => error.Field).Should().Equal(["a", "b"]);
    }

    [VerifyTest]
    public void Merge_DoesNotMutateEitherOperand()
    {
        var first = ValidationResult.FromErrors([new ValidationError("a", "required", "x")]);
        var second = ValidationResult.FromErrors([new ValidationError("b", "required", "x")]);

        first.Merge(second);

        Single(first.Errors);
        Single(second.Errors);
    }

    [VerifyTest]
    public void Merge_WithValid_ReturnsTheOtherOperandUnchanged()
    {
        var errors = ValidationResult.FromErrors([new ValidationError("a", "required", "x")]);

        errors.Merge(ValidationResult.Valid).Should().BeSameAs(errors);
        ValidationResult.Valid.Merge(errors).Should().BeSameAs(errors);
    }

    [VerifyTest]
    public void ValidationException_CarriesTheResult()
    {
        var result = ValidationResult.FromErrors([new ValidationError("name", "required", "x")]);

        var exception = new ValidationException(result);

        exception.Result.Should().BeSameAs(result);
        exception.Message.Should().Contain("name");
    }
}
