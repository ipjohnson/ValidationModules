using DependencyModules.Runtime;
using Microsoft.Extensions.DependencyInjection;
using SutProject.Dm;
using ValidationModules;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace SutProject.DependencyModules.Tests;

/// <summary>
/// <c>rules.As&lt;IAudited&gt;(x)</c> with the facet shipped as IL from a referenced assembly: the
/// service binding, validated from a second module, exactly as the composition model intends.
/// </summary>
/// <remarks>
/// SutProject declares the facet and its rules, runs the generator itself, and its
/// <c>AddSutProjectValidators()</c> registers the generated <c>IAuditedValidator</c>. This
/// assembly's <c>DeploymentValidator</c> resolves the closed
/// <c>IValidatorFor&lt;IAudited&gt;</c> through the pass's services - no scanning, no naming
/// protocol - and a missing registration is a loud error naming the module to compose.
/// </remarks>
public partial class CrossAssemblyFacetTests
{
    private static ServiceProvider BuildProvider(bool composeSutProject)
    {
        var services = new ServiceCollection();

        // One module, and this assembly's generated validators arrive with it: the generator
        // emitted a partial of ApplicationModule that adds them to its registry.
        services.AddModule<ApplicationModule>();

        if (composeSutProject)
        {
            services.AddSutProjectValidators();
        }

        return services.BuildServiceProvider();
    }

    private static ValidationResult Validate(ServiceProvider provider, Deployment deployment)
    {
        using var scope = provider.CreateScope();

        return scope
            .ServiceProvider.GetRequiredService<ValidationRunner<Deployment>>()
            .Validate(deployment);
    }

    [VerifyTest]
    public void WithTheFacetModuleComposed_FacetErrorsReportAtTheCurrentLevel()
    {
        using var provider = BuildProvider(composeSutProject: true);

        var result = Validate(provider, new Deployment { Environment = "prod", Version = 0 });

        result
            .Errors.Select(error => (error.Field, error.Code))
            .Should()
            .Equal([("createdBy", ValidationCodes.Required), ("version", ValidationCodes.Range)]);
    }

    /// <summary>
    /// A second <c>IValidatorFor&lt;IAudited&gt;</c>, registered after the one SutProject generates.
    /// It reports under <c>nameof</c>, which the pass's field namer spells.
    /// </summary>
    private sealed class ReservedAuthorValidator : IValidatorFor<SutProject.Declared.IAudited>
    {
        public ValidationFlow Validate(
            ref ValidationContext context,
            SutProject.Declared.IAudited value
        ) =>
            value.CreatedBy == "system"
                ? context.Report(nameof(value.CreatedBy), "reserved", "createdBy is reserved.")
                : ValidationFlow.Continue;
    }

    private static ServiceProvider BuildProviderWithTwoFacetValidators()
    {
        var services = new ServiceCollection();

        services.AddModule<ApplicationModule>();
        services.AddSutProjectValidators();
        services.AddSingleton<IValidatorFor<SutProject.Declared.IAudited>>(
            new ReservedAuthorValidator()
        );

        return services.BuildServiceProvider();
    }

    private static Deployment BySystemAtVersionZero() =>
        new()
        {
            CreatedBy = "system",
            Version = 0,
            Environment = "prod",
        };

    /// <summary>
    /// Every registered facet validator runs, in registration order, as
    /// <see cref="ValidationRunner{T}"/> runs every validator registered for its type.
    /// </summary>
    [VerifyTest]
    public void WithTwoFacetValidatorsRegistered_BothRunInRegistrationOrder()
    {
        using var provider = BuildProviderWithTwoFacetValidators();

        var result = Validate(provider, BySystemAtVersionZero());

        result
            .Errors.Select(error => (error.Field, error.Code))
            .Should()
            .Equal([("version", ValidationCodes.Range), ("createdBy", "reserved")]);
    }

    /// <summary>
    /// A facet validator that asks to stop ends the pass, so the ones registered after it do not
    /// run.
    /// </summary>
    [VerifyTest]
    public void UnderStopOnFirstError_TheFacetValidatorsAfterTheFirstFailureDoNotRun()
    {
        using var provider = BuildProviderWithTwoFacetValidators();

        var collector = new ValidationErrorCollector(provider)
        {
            StopMode = ValidationStopMode.StopOnFirstError,
        };

        new DeploymentValidator().ValidateInto(collector, BySystemAtVersionZero());

        collector.ToResult().Errors.Select(error => error.Field).Should().Equal(["version"]);
    }

    [VerifyTest]
    public void WithTheFacetModuleComposed_AValidValuePasses()
    {
        using var provider = BuildProvider(composeSutProject: true);

        var result = Validate(
            provider,
            new Deployment
            {
                CreatedBy = "ada",
                Version = 1,
                Environment = "prod",
            }
        );

        result.IsValid.Should().BeTrue();
    }

    /// <summary>
    /// Failure is loud, never a silent skip: a collector whose services cannot supply the facet's
    /// validator throws naming the module to compose.
    /// </summary>
    [VerifyTest]
    public void WithoutTheFacetModule_TheThrowNamesIt()
    {
        using var provider = BuildProvider(composeSutProject: false);

        var thrown = ThrowsExactly<InvalidOperationException>(() =>
            Validate(
                provider,
                new Deployment
                {
                    CreatedBy = "ada",
                    Version = 1,
                    Environment = "prod",
                }
            )
        );

        thrown.Message.Should().Contain("AddSutProjectValidators()");
        thrown.Message.Should().Contain("IValidatorFor<IAudited>");
    }

    /// <summary>A collector started without services at all gets the same answer.</summary>
    [VerifyTest]
    public void WithoutServicesOnTheCollector_TheThrowNamesIt()
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);
        var validator = new DeploymentValidator();

        var deployment = new Deployment
        {
            CreatedBy = "ada",
            Version = 1,
            Environment = "prod",
        };

        var thrown = ThrowsExactly<InvalidOperationException>(() =>
            validator.Validate(ref context, deployment)
        );

        thrown.Message.Should().Contain("AddSutProjectValidators()");
    }
}
