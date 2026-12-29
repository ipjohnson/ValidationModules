using Microsoft.Extensions.DependencyInjection;
using ValidationModules.Naming;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace ValidationModules.Runtime.Tests;

/// <summary>
/// The non-DependencyModules registration path from plan §7.3.
/// </summary>
/// <remarks>
/// Everything here is about what does <i>not</i> happen: no open generics, no
/// <c>ActivatorUtilities</c>, no constructor reflection, and one instance per process rather than
/// one per request. Each of those is a §2 non-negotiable that MS.DI would happily violate if the
/// registration were written the obvious way, and none of them is visible from reading a passing
/// functional test — so they are asserted directly.
/// </remarks>
public partial class ServiceCollectionExtensionsTests
{
    private sealed record Widget
    {
        public string? Name { get; init; }
    }

    private sealed class SampleValidator : IValidatorFor<Widget>
    {
        public static readonly SampleValidator Instance = new();

        public ValidationFlow Validate(ref ValidationContext context, Widget value) =>
            string.IsNullOrWhiteSpace(value.Name)
                ? context.ReportRequired("name")
                : ValidationFlow.Continue;
    }

    private static ValidatorRegistration[] Table() =>
        [
            new ValidatorRegistration(
                typeof(IValidatorFor<Widget>),
                static _ => SampleValidator.Instance
            ),
        ];

    [VerifyTest]
    public void AddValidationModules_RegistersEachEntryUnderItsServiceType()
    {
        var provider = new ServiceCollection().AddValidationModules(Table()).BuildServiceProvider();

        provider
            .GetRequiredService<IValidatorFor<Widget>>()
            .Should()
            .BeSameAs(SampleValidator.Instance);
    }

    [VerifyTest]
    public void AddValidationModules_RegistersValidatorsAsSingletons()
    {
        // Rule graphs are built once, never per validation call. A scoped registration is how
        // FluentValidation ends up rebuilding its graph every request — measured at ~2,163 ns.
        var provider = new ServiceCollection().AddValidationModules(Table()).BuildServiceProvider();

        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        second
            .ServiceProvider.GetRequiredService<IValidatorFor<Widget>>()
            .Should()
            .BeSameAs(first.ServiceProvider.GetRequiredService<IValidatorFor<Widget>>());
    }

    [VerifyTest]
    public void AddValidationModules_UsesTheFactoryRatherThanConstructingTheType()
    {
        // The factory is what keeps ActivatorUtilities out of the path. Observed by registering a
        // factory that could not be reproduced by construction.
        var sentinel = new SampleValidator();
        var provider = new ServiceCollection()
            .AddValidationModules([
                new ValidatorRegistration(typeof(IValidatorFor<Widget>), _ => sentinel),
            ])
            .BuildServiceProvider();

        provider.GetRequiredService<IValidatorFor<Widget>>().Should().BeSameAs(sentinel);
    }

    [VerifyTest]
    public void AddValidationModules_PassesTheProviderToTheFactory()
    {
        IServiceProvider? seen = null;

        var provider = new ServiceCollection()
            .AddValidationModules([
                new ValidatorRegistration(
                    typeof(IValidatorFor<Widget>),
                    resolved =>
                    {
                        seen = resolved;
                        return SampleValidator.Instance;
                    }
                ),
            ])
            .BuildServiceProvider();

        _ = provider.GetRequiredService<IValidatorFor<Widget>>();

        seen.Should().NotBeNull();
    }

    [VerifyTest]
    public void AddValidationModules_RegistersTheDefaultFieldNamer()
    {
        var provider = new ServiceCollection().AddValidationModules(Table()).BuildServiceProvider();

        IsExactly<CamelCaseFieldNamer>(provider.GetRequiredService<IValidationFieldNamer>());
    }

    [VerifyTest]
    public void AddValidationModules_KeepsAFieldNamerTheConsumerRegisteredFirst()
    {
        // TryAdd, so a consumer's own naming policy survives. Registering ours over theirs would
        // put the generated literals and the adapter's renaming out of step, which is the one thing
        // a single namer exists to prevent.
        var mine = PascalCaseFieldNamer.Instance;

        var provider = new ServiceCollection()
            .AddSingleton<IValidationFieldNamer>(mine)
            .AddValidationModules(Table())
            .BuildServiceProvider();

        provider.GetRequiredService<IValidationFieldNamer>().Should().BeSameAs(mine);
    }

    [VerifyTest]
    public void AddValidationModules_WithAnEmptyTable_IsANoOpThatStillRegistersTheNamer()
    {
        var provider = new ServiceCollection().AddValidationModules([]).BuildServiceProvider();

        provider.GetService<IValidationFieldNamer>().Should().NotBeNull();
        provider.GetService<IValidatorFor<Widget>>().Should().BeNull();
    }

    [VerifyTest]
    public void AddValidationModules_RegistersEveryEntryWhenTwoShareAServiceType()
    {
        // ValidationRunner<T> merges every registered IValidatorFor<T>, so Add rather than TryAdd
        // is deliberate: a structural validator and a hand-written one must both run.
        var provider = new ServiceCollection()
            .AddValidationModules([
                new ValidatorRegistration(
                    typeof(IValidatorFor<Widget>),
                    static _ => SampleValidator.Instance
                ),
                new ValidatorRegistration(
                    typeof(IValidatorFor<Widget>),
                    static _ => new SampleValidator()
                ),
            ])
            .BuildServiceProvider();

        provider.GetServices<IValidatorFor<Widget>>().Should().HaveCount(2);
    }

    [VerifyTest]
    [Row(true)]
    [Row(false)]
    public void AddValidationModules_NullArgument_Throws(bool nullServices)
    {
        if (nullServices)
        {
            ThrowsExactly<ArgumentNullException>(() =>
                ValidationModulesServiceCollectionExtensions.AddValidationModules(null!, Table())
            );
        }
        else
        {
            ThrowsExactly<ArgumentNullException>(() =>
                new ServiceCollection().AddValidationModules(null!)
            );
        }
    }

    [VerifyTest]
    public void AddValidationRunner_RegistersTheRunnerScoped()
    {
        var provider = new ServiceCollection()
            .AddValidationModules(Table())
            .AddValidationRunner<Widget>()
            .BuildServiceProvider();

        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<ValidationRunner<Widget>>().Should().NotBeNull();
    }

    [VerifyTest]
    public void AddValidationRunner_IsClosedSoNothingResolvesThroughAnOpenGeneric()
    {
        // AddScoped(typeof(ValidationRunner<>)) would have MS.DI construct it reflectively, which
        // is exactly what a Native AOT publish cannot do. The generator emits one call per type.
        var provider = new ServiceCollection()
            .AddValidationModules(Table())
            .AddValidationRunner<Widget>()
            .BuildServiceProvider();

        provider.GetService<ValidationRunner<string>>().Should().BeNull();
    }

    [VerifyTest]
    public void AddValidationRunner_CalledTwice_RegistersOne()
    {
        var services = new ServiceCollection()
            .AddValidationModules(Table())
            .AddValidationRunner<Widget>()
            .AddValidationRunner<Widget>();

        Single(services, descriptor => descriptor.ServiceType == typeof(ValidationRunner<Widget>));
    }

    [VerifyTest]
    public void AddValidationRunner_ResolvesARunnerThatActuallyValidates()
    {
        var provider = new ServiceCollection()
            .AddValidationModules(Table())
            .AddValidationRunner<Widget>()
            .BuildServiceProvider();

        using var scope = provider.CreateScope();
        var runner = scope.ServiceProvider.GetRequiredService<ValidationRunner<Widget>>();

        runner.Validate(new Widget { Name = null }).IsValid.Should().BeFalse();
        runner.Validate(new Widget { Name = "Rex" }).IsValid.Should().BeTrue();
    }
}
