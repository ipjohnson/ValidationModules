using Xunit;

namespace ValidationModules.Runtime.Tests;

public partial class ValidationResultTests
{
    [VerifyTest]
    public void Valid_HasNoErrorsAndIsValid()
    {
        Assert.True(ValidationResult.Valid.IsValid);
        Assert.False(ValidationResult.Valid.HasErrors);
        Assert.Empty(ValidationResult.Valid.Errors);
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

        Assert.Empty(mutators);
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

        Assert.True(warnings.IsValid);
        Assert.True(warnings.HasErrors);
    }

    [VerifyTest]
    public void Severity_DefaultsToError()
    {
        var error = new ValidationError("name", "required", "x");

        Assert.Equal(ValidationSeverity.Error, error.Severity);
        Assert.False(ValidationResult.FromErrors([error]).IsValid);
    }

    [VerifyTest]
    public void FromErrors_Empty_ReturnsTheSharedValidInstance()
    {
        Assert.Same(ValidationResult.Valid, ValidationResult.FromErrors([]));
    }

    [VerifyTest]
    public void Merge_PreservesOrderWithThisResultFirst()
    {
        var first = ValidationResult.FromErrors([new ValidationError("a", "required", "x")]);
        var second = ValidationResult.FromErrors([new ValidationError("b", "required", "x")]);

        Assert.Equal(["a", "b"], first.Merge(second).Errors.Select(error => error.Field));
    }

    [VerifyTest]
    public void Merge_DoesNotMutateEitherOperand()
    {
        var first = ValidationResult.FromErrors([new ValidationError("a", "required", "x")]);
        var second = ValidationResult.FromErrors([new ValidationError("b", "required", "x")]);

        first.Merge(second);

        Assert.Single(first.Errors);
        Assert.Single(second.Errors);
    }

    [VerifyTest]
    public void Merge_WithValid_ReturnsTheOtherOperandUnchanged()
    {
        var errors = ValidationResult.FromErrors([new ValidationError("a", "required", "x")]);

        Assert.Same(errors, errors.Merge(ValidationResult.Valid));
        Assert.Same(errors, ValidationResult.Valid.Merge(errors));
    }

    [VerifyTest]
    public void ValidationException_CarriesTheResult()
    {
        var result = ValidationResult.FromErrors([new ValidationError("name", "required", "x")]);

        var exception = new ValidationException(result);

        Assert.Same(result, exception.Result);
        Assert.Contains("name", exception.Message);
    }
}
