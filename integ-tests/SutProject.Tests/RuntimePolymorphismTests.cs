using Microsoft.Extensions.DependencyInjection;
using SutProject.Polymorphic;
using ValidationModules;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace SutProject.Tests;

/// <summary>
/// <c>Polymorphism.Runtime</c>: a descent that resolves a validator for the value's runtime type
/// from the container.
/// </summary>
/// <remarks>
/// The whole path is <c>GetType()</c> and a dictionary lookup - no <c>MakeGenericType</c>, no
/// <c>Activator</c>, no scanning - because the assembly declaring each type registers an adapter it
/// knows statically.
/// </remarks>
public partial class RuntimePolymorphismTests
{
    private static ServiceProvider Container()
    {
        var services = new ServiceCollection();
        services.AddSutProjectValidators();

        return services.BuildServiceProvider();
    }

    [VerifyTest]
    public void SubtypeRules_RunWhenResolvedThroughTheContainer()
    {
        using var provider = Container();
        using var scope = provider.CreateScope();

        var runner = scope.ServiceProvider.GetRequiredService<ValidationRunner<DynamicCheckout>>();

        var result = runner.Validate(
            new DynamicCheckout
            {
                Payment = new Card { Currency = "GBP", Pan = "123" },
            }
        );

        var error = Single(result.Errors);

        error.Field.Should().Be("payment.pan");
        error.Code.Should().Be(ValidationCodes.StringLength);
    }

    /// <summary>
    /// Two levels down, reached by runtime type rather than by a switch arm.
    /// </summary>
    [VerifyTest]
    public void TheMostDerivedValidatorIsTheOneResolved()
    {
        using var provider = Container();
        using var scope = provider.CreateScope();

        var runner = scope.ServiceProvider.GetRequiredService<ValidationRunner<DynamicCheckout>>();

        var result = runner.Validate(
            new DynamicCheckout
            {
                Payment = new Premium
                {
                    Currency = "GBP",
                    Pan = "1234567890123456",
                    Concierge = null,
                },
            }
        );

        Single(result.Errors).Field.Should().Be("payment.concierge");
    }

    [VerifyTest]
    public void AValidValueReportsNothing()
    {
        using var provider = Container();
        using var scope = provider.CreateScope();

        var runner = scope.ServiceProvider.GetRequiredService<ValidationRunner<DynamicCheckout>>();

        runner
            .Validate(
                new DynamicCheckout
                {
                    Payment = new Bank { Currency = "GBP", Iban = "GB00" },
                }
            )
            .IsValid.Should()
            .BeTrue();
    }

    /// <summary>
    /// No fallback, deliberately - not to the compile-time switch, not to the declared type. A
    /// validator that behaved one way with a container and another way without one would be exactly
    /// the sort of context-dependent silent change this design exists to avoid.
    /// </summary>
    [VerifyTest]
    public void WithoutAProvider_ItThrowsRatherThanFallingBack()
    {
        var validator = new DynamicCheckoutValidator();
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);
        var checkout = new DynamicCheckout
        {
            Payment = new Card { Currency = "GBP", Pan = "123" },
        };

        var thrown = ThrowsExactly<InvalidOperationException>(() =>
            validator.Validate(ref context, checkout)
        );

        thrown.Message.Should().Contain("payment");
        thrown.Message.Should().Contain("Polymorphism.CompileTime");
    }

    /// <summary>
    /// The registry is what the descent looks the runtime type up in, and every validated type in a
    /// dispatching assembly has an adapter in it - which is what makes a miss mean "that assembly
    /// never registered" rather than "that type had no rules".
    /// </summary>
    [VerifyTest]
    public void EveryValidatedTypeHasAnAdapter()
    {
        using var provider = Container();

        var registry = provider.GetRequiredService<DynamicValidatorRegistry>();

        registry.Find(typeof(Card)).Should().NotBeNull();
        registry.Find(typeof(Premium)).Should().NotBeNull();
        registry.Find(typeof(Bank)).Should().NotBeNull();
        registry.Find(typeof(string)).Should().BeNull();
    }

    /// <summary>
    /// The difference from CompileTime: dispatch goes through the container, so a second registered
    /// validator for the runtime type composes with the generated one.
    /// </summary>
    [VerifyTest]
    public void ASeparatelyRegisteredValidatorForTheRuntimeType_Composes()
    {
        var services = new ServiceCollection();
        services.AddSutProjectValidators();
        services.AddSingleton<IValidatorFor<Card>, ExtraCardRule>();

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var runner = scope.ServiceProvider.GetRequiredService<ValidationRunner<DynamicCheckout>>();

        var result = runner.Validate(
            new DynamicCheckout
            {
                Payment = new Card { Currency = "GBP", Pan = "1234567890123456" },
            }
        );

        Single(result.Errors).Field.Should().Be("payment.pan");
    }

    private sealed class ExtraCardRule : IValidatorFor<Card>
    {
        public ValidationFlow Validate(ref ValidationContext context, Card value) =>
            value.Pan?.StartsWith('9') == false
                ? context.Report("pan", "issuer", "cards must be issued in the 9 range.")
                : ValidationFlow.Continue;
    }
}
