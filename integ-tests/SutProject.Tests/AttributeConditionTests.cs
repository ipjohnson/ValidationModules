using SutProject.Conditions;
using ValidationModules;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace SutProject.Tests;

/// <summary>
/// <c>When</c> and <c>Unless</c> on constraint attributes, against really-compiled generated code.
/// </summary>
public partial class AttributeConditionTests
{
    private static readonly ClaimValidator Validator = new();

    /// <summary>Everything the conditions guard is satisfied or switched off.</summary>
    private static Claim Quiet() => new() { Reference = "R-1" };

    [VerifyTest]
    public void ConditionFalse_SkipsTheConstraint()
    {
        Validator.Validate(Quiet()).IsValid.Should().BeTrue();
    }

    [VerifyTest]
    public void ConditionTrue_EnforcesTheConstraint()
    {
        var errors = Validator.Validate(Quiet() with { IsAuto = true }).Errors;

        errors.Should().Contain(error => error.Field == "plateNumber");
        errors.Should().Contain(error => error.Field == "policyNumber");
    }

    [VerifyTest]
    public void Unless_IsTheNegation()
    {
        Validator
            .Validate(new Claim())
            .Errors.Should()
            .Contain(error => error.Field == "reference");

        Validator
            .Validate(new Claim { IsDraft = true })
            .Errors.Select(error => error.Field)
            .Should()
            .NotContain("reference");
    }

    /// <summary>
    /// A guarded <c>Required</c> suppresses only when it runs. With the condition false it records
    /// nothing, so the unguarded length check on the same field still reports.
    /// </summary>
    [VerifyTest]
    public void GuardedRequiredThatDoesNotRun_SuppressesNothing()
    {
        var errors = Validator.Validate(Quiet() with { PolicyNumber = "X" }).Errors;

        Single(errors, error => error.Field == "policyNumber")
            .Code.Should()
            .Be(ValidationCodes.StringLength);
    }

    /// <summary>
    /// And when it does run and fails, it suppresses the rest of its field as always.
    /// </summary>
    [VerifyTest]
    public void GuardedRequiredThatRunsAndFails_SuppressesItsField()
    {
        var errors = Validator.Validate(Quiet() with { IsAuto = true, PolicyNumber = null }).Errors;

        Single(errors, error => error.Field == "policyNumber")
            .Code.Should()
            .Be(ValidationCodes.Required);
    }

    [VerifyTest]
    public void GuardedDescent_DoesNotRecurseWhenTheConditionIsFalse()
    {
        // A nested value that is invalid on its own terms, reached only when the discriminator says
        // this half of the model is the meaningful one.
        var claim = Quiet() with
        {
            Auto = new AutoDetail(),
        };

        Validator.Validate(claim).IsValid.Should().BeTrue();

        // Switching the discriminator on satisfies the other two conditions as well, so those are
        // supplied rather than left to report alongside the descent.
        var auto = claim with
        {
            IsAuto = true,
            PlateNumber = "AB-123",
            PolicyNumber = "P-1234",
        };

        Single(Validator.Validate(auto).Errors).Field.Should().Be("auto.vin");
    }

    [VerifyTest]
    public void IsValid_AgreesWithValidateUnderConditions()
    {
        Validator.IsValid(Quiet()).Should().BeTrue();
        Validator.IsValid(Quiet() with { IsAuto = true }).Should().BeFalse();
    }

    /// <summary>
    /// The test hoisting exists for. A condition may read live static state, so evaluating it once
    /// per pass and once per naming constraint are different answers - and this fails against the
    /// naive design that tests the condition at each guarded site.
    /// </summary>
    [VerifyTest]
    [Resource("Counted.Evaluations")]
    [Row(false)]
    [Row(true)]
    public void ConditionIsEvaluatedExactlyOncePerPass(bool gate)
    {
        var validator = new CountedValidator();

        Counted.Evaluations = 0;
        validator.Validate(new Counted { Gate = gate });

        Counted.Evaluations.Should().Be(1);
    }

    [VerifyTest]
    [Resource("Counted.Evaluations")]
    public void ConditionIsEvaluatedExactlyOncePerPass_OnTheBooleanPathToo()
    {
        var validator = new CountedValidator();

        Counted.Evaluations = 0;
        validator.IsValid(new Counted { Gate = false });

        Counted.Evaluations.Should().Be(1);
    }
}
