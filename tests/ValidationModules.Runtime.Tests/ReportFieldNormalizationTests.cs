using ValidationModules.Naming;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace ValidationModules.Runtime.Tests;

/// <summary>
/// <c>Report(field, …)</c> spells a bare identifier the way the pass's field namer would.
/// </summary>
/// <remarks>
/// The defect this pins: a generated <c>[Pattern]</c> reported <c>FIELD='deviceId'</c> while a
/// hand-written <c>IAsyncValidatorFor&lt;T&gt;</c> calling
/// <c>Report(nameof(value.DeviceId), …)</c> reported <c>FIELD='DeviceId'</c> - one property, one
/// runner, one result list, two wire names. The rules front end rewrites <c>nameof</c> at build
/// time; hand-written validators are runtime code the generator never sees, so the runtime is the
/// only place left to normalize.
/// </remarks>
public partial class ReportFieldNormalizationTests
{
    private sealed class NamerProvider(IValidationFieldNamer namer) : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            serviceType == typeof(IValidationFieldNamer) ? namer : null;
    }

    private static ValidationResult Report(string field, IValidationFieldNamer? namer = null)
    {
        var collector = namer is null
            ? new ValidationErrorCollector()
            : new ValidationErrorCollector(new NamerProvider(namer));
        var context = new ValidationContext(collector);

        context.Report(field, "code", "message");

        return collector.ToResult();
    }

    [VerifyTest]
    public void ABareIdentifier_GoesThroughThePassesNamer()
    {
        var result = Report("DeviceId", CamelCaseFieldNamer.Instance);

        Single(result.Errors).Field.Should().Be("deviceId");
    }

    [VerifyTest]
    public void TheNamerIsThePolicyTheProjectChose_NotAHardCodedCase()
    {
        var result = Report("DeviceId", SnakeCaseFieldNamer.Instance);

        Single(result.Errors).Field.Should().Be("device_id");
    }

    [VerifyTest]
    public void AnIndexedField_IsAlreadyShapedAndPassesVerbatim()
    {
        var result = Report("steps[0]", CamelCaseFieldNamer.Instance);

        Single(result.Errors).Field.Should().Be("steps[0]");
    }

    [VerifyTest]
    public void ADottedPath_IsAlreadyShapedAndPassesVerbatim()
    {
        var result = Report("Owner.Name", CamelCaseFieldNamer.Instance);

        Single(result.Errors).Field.Should().Be("Owner.Name");
    }

    [VerifyTest]
    public void APassWithoutServices_HasNoPolicyToConsultAndKeepsTheFieldVerbatim()
    {
        // A PascalCase project validating outside DI would otherwise have its correct CLR-name
        // fields rewritten by a guessed default.
        var result = Report("DeviceId");

        Single(result.Errors).Field.Should().Be("DeviceId");
    }

    [VerifyTest]
    public void TheStructuredOverload_NormalizesTheSameWay()
    {
        var collector = new ValidationErrorCollector(
            new NamerProvider(CamelCaseFieldNamer.Instance)
        );
        var context = new ValidationContext(collector);

        context.Report(
            "DeviceId",
            "code",
            value: null,
            new ValidationMessageInfo("{field} is wrong.")
        );

        Single(collector.ToResult().Errors).Field.Should().Be("deviceId");
    }

    [VerifyTest]
    public void AResolvedContext_ReportsTheFieldAsGiven()
    {
        // What generated validators report through. [JsonPropertyName("GivenName")] was resolved
        // at build time, and a second pass through the camelCase namer made it givenName.
        var collector = new ValidationErrorCollector(
            new NamerProvider(CamelCaseFieldNamer.Instance)
        );
        var context = new ValidationContext(collector).WithResolvedFieldNames();

        context.Report("GivenName", "code", "message");
        context.ReportAuthored("FamilyName", "code", "message");
        context.Report(
            "Nickname",
            "code",
            value: null,
            new ValidationMessageInfo("{field} is wrong.")
        );

        collector
            .ToResult()
            .Errors.Select(error => error.Field)
            .Should()
            .Equal(["GivenName", "FamilyName", "Nickname"]);
    }

    [VerifyTest]
    public void ADescentFromAResolvedContext_IsNormalizedAgain()
    {
        // A nested property may be validated by a hand-written validator, and its nameof(...) is
        // what the namer is there for.
        var collector = new ValidationErrorCollector(
            new NamerProvider(CamelCaseFieldNamer.Instance)
        );
        var context = new ValidationContext(collector).WithResolvedFieldNames();

        context.Push("order").Report("DeviceId", "code", "message");

        Single(collector.ToResult().Errors).Field.Should().Be("order.deviceId");
    }

    [VerifyTest]
    public void AResolvedContextTurnedBackOff_NormalizesAgain()
    {
        var collector = new ValidationErrorCollector(
            new NamerProvider(CamelCaseFieldNamer.Instance)
        );
        var context = new ValidationContext(collector)
            .WithResolvedFieldNames()
            .WithResolvedFieldNames(false);

        context.Report("DeviceId", "code", "message");

        Single(collector.ToResult().Errors).Field.Should().Be("deviceId");
    }

    [VerifyTest]
    public void ANestedReport_NormalizesTheFieldButNotThePathAbove()
    {
        var collector = new ValidationErrorCollector(
            new NamerProvider(CamelCaseFieldNamer.Instance)
        );
        var context = new ValidationContext(collector);
        var nested = context.Push("order");

        nested.Report("DeviceId", "code", "message");

        Single(collector.ToResult().Errors).Field.Should().Be("order.deviceId");
    }
}
