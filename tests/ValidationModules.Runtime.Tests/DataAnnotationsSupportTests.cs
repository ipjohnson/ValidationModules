using System.ComponentModel.DataAnnotations;
using ValidationModules.Naming;
using VerificationGlue.Fluent;
using VerificationGlue.Mocks;
using static VerificationGlue.VerifySyntax;
using DataAnnotationsContext = System.ComponentModel.DataAnnotations.ValidationContext;
using DataAnnotationsResult = System.ComponentModel.DataAnnotations.ValidationResult;

namespace ValidationModules.Runtime.Tests;

/// <summary>
/// The bridge that runs custom DataAnnotations surfaces from generated code. The behaviour under
/// test is fidelity: what <c>Validator.TryValidateObject</c> would have done, minus the discovery,
/// so several tests run the same input through the real Validator and compare.
/// </summary>
public partial class DataAnnotationsSupportTests
{
    private sealed class EvenAttribute : ValidationAttribute
    {
        public override bool IsValid(object? value) =>
            value is null || (value is int n && n % 2 == 0);
    }

    /// <summary>
    /// Overrides only the protected, context-taking IsValid and does not override
    /// RequiresValidationContext - the wild-attribute shape that works under Validator because a
    /// context is always supplied, and the reason the bridge never skips building one.
    /// </summary>
    private sealed class NeedsServiceAttribute : ValidationAttribute
    {
        protected override DataAnnotationsResult? IsValid(
            object? value,
            DataAnnotationsContext validationContext
        ) =>
            validationContext.GetService(typeof(string)) is string
                ? DataAnnotationsResult.Success
                : new DataAnnotationsResult($"no service for {validationContext.DisplayName}");
    }

    private sealed class Payload
    {
        public int Count { get; set; }
    }

    [VerifyTest]
    public void Validate_PassingValue_ReportsNothing()
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        var flow = DataAnnotationsSupport.Validate(
            ref context,
            new EvenAttribute(),
            new Payload(),
            4,
            "count",
            "Count",
            "Count"
        );

        flow.Should().Be(ValidationFlow.Continue);
        collector.HasErrors.Should().BeFalse();
    }

    [VerifyTest]
    public void Validate_FailingValue_ReportsTheAttributesOwnMessageUnderCustom()
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);
        var attribute = new EvenAttribute();

        DataAnnotationsSupport.Validate(
            ref context,
            attribute,
            new Payload(),
            3,
            "count",
            "Count",
            "Count"
        );

        var error = Single(collector.ToResult().Errors);

        error.Field.Should().Be("count");
        error.Code.Should().Be(ValidationCodes.Custom);

        // The message is the one DataAnnotations itself would have produced, {0} filled with the
        // display name resolved at build time.
        error.Message.Should().Be(attribute.FormatErrorMessage("Count"));
    }

    [VerifyTest]
    public void Validate_MatchesWhatTryValidateObjectSays()
    {
        var model = new Payload { Count = 3 };
        var attribute = new EvenAttribute();

        var daResults = new List<DataAnnotationsResult>();
        var daContext = new DataAnnotationsContext(model)
        {
            MemberName = "Count",
            DisplayName = "Count",
        };

        Validator.TryValidateValue(3, daContext, daResults, [attribute]);

        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        DataAnnotationsSupport.Validate(
            ref context,
            attribute,
            model,
            3,
            "count",
            "Count",
            "Count"
        );

        Single(collector.ToResult().Errors).Message.Should().Be(Single(daResults).ErrorMessage);
    }

    [VerifyTest]
    public void Validate_ContextRequiringAttribute_ReachesThePassesServices()
    {
        var services = Mock.Of<IServiceProvider>();
        services.Setup().GetService(typeof(string)).Returns("here");
        var collector = new ValidationErrorCollector(services);
        var context = new ValidationContext(collector);

        var flow = DataAnnotationsSupport.Validate(
            ref context,
            new NeedsServiceAttribute(),
            new Payload(),
            1,
            "count",
            "Count",
            "Count"
        );

        flow.Should().Be(ValidationFlow.Continue);
        collector.HasErrors.Should().BeFalse();
    }

    [VerifyTest]
    public void Validate_ContextRequiringAttribute_SeesTheBuildTimeDisplayName()
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        DataAnnotationsSupport.Validate(
            ref context,
            new NeedsServiceAttribute(),
            new Payload(),
            1,
            "count",
            "Count",
            "The Count"
        );

        Single(collector.ToResult().Errors).Message.Should().Be("no service for The Count");
    }

    [VerifyTest]
    public void IsValid_AgreesWithValidateOnBothKindsOfAttribute()
    {
        var payload = new Payload();

        DataAnnotationsSupport
            .IsValid(new EvenAttribute(), payload, 4, "Count", "Count")
            .Should()
            .BeTrue();
        DataAnnotationsSupport
            .IsValid(new EvenAttribute(), payload, 3, "Count", "Count")
            .Should()
            .BeFalse();

        // The boolean pass has no services, which is what TryValidateObject hands attributes when
        // no provider was supplied - so a service-requiring attribute fails there.
        DataAnnotationsSupport
            .IsValid(new NeedsServiceAttribute(), payload, 1, "Count", "Count")
            .Should()
            .BeFalse();
    }

    [VerifyTest]
    public void Apply_Success_ReportsNothing()
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        var flow = DataAnnotationsSupport.Apply(
            ref context,
            DataAnnotationsResult.Success,
            "count",
            CamelCaseFieldNamer.Instance
        );

        flow.Should().Be(ValidationFlow.Continue);
        collector.HasErrors.Should().BeFalse();
    }

    [VerifyTest]
    public void Apply_MemberNames_AreNamedWithTheSamePolicyAsCompiledLiterals()
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        DataAnnotationsSupport.Apply(
            ref context,
            new DataAnnotationsResult("mismatch", ["PostalCode", "HouseNumber"]),
            "address",
            CamelCaseFieldNamer.Instance
        );

        var errors = collector.ToResult().Errors;

        errors.Select(error => error.Field).Should().Equal(["postalCode", "houseNumber"]);
        foreach (var error in errors)
        {
            error.Message.Should().Be("mismatch");
            error.Code.Should().Be(ValidationCodes.Custom);
        }
    }

    [VerifyTest]
    public void Apply_NoMemberNames_LandsOnTheDeclaringField()
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        DataAnnotationsSupport.Apply(
            ref context,
            new DataAnnotationsResult("bad"),
            "count",
            CamelCaseFieldNamer.Instance
        );

        Single(collector.ToResult().Errors).Field.Should().Be("count");
    }

    [VerifyTest]
    public void Apply_TypeLevelWithNoMembers_ReportsAgainstTheObjectItself()
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        DataAnnotationsSupport.Apply(
            ref context,
            new DataAnnotationsResult("bad"),
            field: null,
            CamelCaseFieldNamer.Instance
        );

        Single(collector.ToResult().Errors).Field.Should().Be(string.Empty);
    }

    [VerifyTest]
    public void Apply_NullMessage_ComposesAFallbackRatherThanAnEmptyError()
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        DataAnnotationsSupport.Apply(
            ref context,
            new DataAnnotationsResult(null),
            "count",
            CamelCaseFieldNamer.Instance
        );

        Single(collector.ToResult().Errors).Message.Should().Be("count is invalid.");
    }

    private sealed class SelfChecking : IValidatableObject
    {
        public int Start { get; set; }
        public int End { get; set; }

        public IEnumerable<DataAnnotationsResult> Validate(DataAnnotationsContext validationContext)
        {
            if (Start > End)
            {
                yield return new DataAnnotationsResult("start is after end", [nameof(Start)]);
            }
        }
    }

    [VerifyTest]
    public void ValidateObject_MapsEveryYieldedResult()
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        var flow = DataAnnotationsSupport.ValidateObject(
            ref context,
            new SelfChecking { Start = 5, End = 1 },
            CamelCaseFieldNamer.Instance
        );

        flow.Should().Be(ValidationFlow.Continue);

        var error = Single(collector.ToResult().Errors);

        error.Field.Should().Be("start");
        error.Message.Should().Be("start is after end");
    }

    [VerifyTest]
    public void ValidateObject_CleanObject_ReportsNothing()
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        DataAnnotationsSupport.ValidateObject(
            ref context,
            new SelfChecking { Start = 1, End = 5 },
            CamelCaseFieldNamer.Instance
        );

        collector.HasErrors.Should().BeFalse();
    }

    [VerifyTest]
    public void CreateContext_CarriesMemberDisplayAndServices()
    {
        var services = Mock.Of<IServiceProvider>();
        services.Setup().GetService(typeof(string)).Returns("here");
        var payload = new Payload();

        var context = DataAnnotationsSupport.CreateContext(services, payload, "Count", "The Count");

        context.ObjectInstance.Should().BeSameAs(payload);
        context.MemberName.Should().Be("Count");

        // Reading DisplayName must return the assigned value without entering the reflective
        // resolution - on net8.0 that is the whole justification for the suppression in the
        // factory, so this assertion is the suppression's evidence.
        context.DisplayName.Should().Be("The Count");
        context.GetService(typeof(string)).Should().Be("here");
    }
}
