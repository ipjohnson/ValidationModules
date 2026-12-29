using DependencyModules.Runtime;
using Microsoft.Extensions.DependencyInjection;
using SutProject.Dm;
using ValidationModules;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace SutProject.DependencyModules.Tests;

// The SutProject reference (the cross-assembly facet) declares its own Account in namespace
// SutProject, which the enclosing-namespace walk reaches before the compilation unit's usings.
// Inside the namespace, the alias wins, keeping this file on the type it has always meant.
using Account = SutProject.Dm.Account;
using AccountValidator = SutProject.Dm.AccountValidator;

/// <summary>
/// The DependencyModules branch: the generator found the entry point and registered this
/// assembly's validators into it, and hand-written validators registered through DM's own
/// attributes compose with the generated ones.
/// </summary>
/// <remarks>
/// <para>
/// Nothing here composes a validation module. That is the point of the branch: a module emitted
/// beside the entry point could only be loaded by a call the developer wrote, and every registered
/// validator below arrives from <c>AddModule&lt;ApplicationModule&gt;()</c> alone.
/// </para>
/// <para>
/// This is also the project that proves the two generators coexist. Ours deliberately does not host
/// DependencyModules' attribute stages - if it derived from BaseSourceGenerator, [DependencyModule]
/// would be processed twice here and the module would be emitted twice (plan §7.2).
/// </para>
/// </remarks>
public partial class CustomValidatorCompositionTests
{
    [VerifyTest]
    public void TheEntryPoint_RegistersTheGeneratedValidator()
    {
        using var provider = BuildProvider();

        provider
            .GetServices<IValidatorFor<Account>>()
            .Should()
            .Contain(validator => validator is AccountValidator);
    }

    [VerifyTest]
    public void CustomStructuralValidator_IsRegisteredAlongsideIt()
    {
        using var provider = BuildProvider();

        var validators = provider.GetServices<IValidatorFor<Account>>().ToArray();

        validators.Should().Contain(v => v is AccountValidator);
        validators.Should().Contain(v => v is AccountReservedHandleValidator);
    }

    [VerifyTest]
    public void Runner_MergesGeneratedAndHandWrittenStructuralErrors()
    {
        // "admin" satisfies every generated constraint and fails the hand-written one. Both
        // validators run and neither replaces the other.
        using var provider = BuildProvider();
        var runner = provider
            .CreateScope()
            .ServiceProvider.GetRequiredService<ValidationRunner<Account>>();

        var result = runner.Validate(new Account { Handle = "admin", Age = 30 });

        Single(result.Errors).Code.Should().Be("reserved");
    }

    [VerifyTest]
    public void Runner_KeepsStructuralErrorsWhenAHandWrittenValidatorAlsoFails()
    {
        using var provider = BuildProvider();
        var runner = provider
            .CreateScope()
            .ServiceProvider.GetRequiredService<ValidationRunner<Account>>();

        var result = runner.Validate(new Account { Handle = "ad", Age = 200 });

        // Generated string_length and range both survive; a hand-written validator cannot make a
        // structural constraint disappear.
        result.Errors.Select(error => error.Code).Should().Equal(["string_length", "range"]);
    }

    [VerifyTest]
    public async Task Runner_RunsTheAsyncValidatorWithItsInjectedDependency(
        CancellationToken cancellationToken
    )
    {
        using var provider = BuildProvider();
        var runner = provider
            .CreateScope()
            .ServiceProvider.GetRequiredService<ValidationRunner<Account>>();

        var result = await runner.ValidateAsync(
            new Account { Handle = "taken", Age = 30 },
            cancellationToken: cancellationToken
        );

        Single(result.Errors).Code.Should().Be("duplicate");
    }

    [VerifyTest]
    public async Task Runner_SkipsTheAsyncValidatorWhenStructuralValidationFailed(
        CancellationToken cancellationToken
    )
    {
        // The gate: a uniqueness lookup must not reach its dependency for a handle that is missing.
        using var provider = BuildProvider();
        var runner = provider
            .CreateScope()
            .ServiceProvider.GetRequiredService<ValidationRunner<Account>>();

        var result = await runner.ValidateAsync(
            new Account { Handle = null, Age = 30 },
            cancellationToken: cancellationToken
        );

        Single(result.Errors).Code.Should().Be("required");
    }

    [VerifyTest]
    public async Task Runner_CleanValue_PassesBothSides(CancellationToken cancellationToken)
    {
        using var provider = BuildProvider();
        var runner = provider
            .CreateScope()
            .ServiceProvider.GetRequiredService<ValidationRunner<Account>>();

        var result = await runner.ValidateAsync(
            new Account { Handle = "ada", Age = 36 },
            cancellationToken: cancellationToken
        );

        result.IsValid.Should().BeTrue();
    }

    private static ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();

        // One module and nothing else. The hand-written validators arrive through DM's own
        // attributes and the generated ones through the partial this generator wrote, and both
        // land in the same DependencyRegistry<ApplicationModule>.
        services.AddModule<ApplicationModule>();

        return services.BuildServiceProvider();
    }
}
