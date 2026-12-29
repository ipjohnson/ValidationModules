using Microsoft.Extensions.DependencyInjection;
using SutProject.Polymorphic;
using ValidationModules;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace SutProject.Tests;

/// <summary>
/// <c>rules.Nested</c> and <c>rules.Each</c> passing a <c>Polymorphism</c>, against
/// really-compiled generated code. <see cref="PolymorphicDescentTests"/> and
/// <see cref="RuntimePolymorphismTests"/> cover the same modes on <c>[ValidateNested]</c>.
/// </summary>
public partial class RulesClassPolymorphismTests
{
    private static readonly HouseholdValidator Dispatching = new();

    // -- CompileTime ----------------------------------------------------------------------------

    [VerifyTest]
    public void ADogReachingAnAnimalMember_RunsTheDogRules()
    {
        var household = new Household
        {
            Pet = new Dog { Name = "Rex", Breed = null },
        };

        var error = Single(Dispatching.Validate(household).Errors);

        error.Field.Should().Be("pet.breed");
        error.Code.Should().Be(ValidationCodes.Required);
    }

    [VerifyTest]
    public void AnAnimalThatIsNotADog_RunsTheAnimalRules()
    {
        var household = new Household { Pet = new Animal { Name = null } };

        Single(Dispatching.Validate(household).Errors).Field.Should().Be("pet.name");
    }

    /// <summary>
    /// The Dog validator checks what a Dog inherits, so the Animal rules do not also run on it.
    /// </summary>
    [VerifyTest]
    public void TheAnimalRulesReachADogOnce()
    {
        var household = new Household
        {
            Pet = new Dog { Name = null, Breed = "Collie" },
        };

        Single(Dispatching.Validate(household).Errors).Field.Should().Be("pet.name");
    }

    [VerifyTest]
    public void EachElementOfAMixedList_RunsTheRulesForItsOwnType()
    {
        var household = new Household
        {
            Pets =
            {
                new Dog { Name = "Rex", Breed = null },
                new Animal { Name = null },
                new Dog { Name = "Fido", Breed = "Collie" },
            },
        };

        Dispatching
            .Validate(household)
            .Errors.Select(error => error.Field)
            .Should()
            .Equal(["pets[0].breed", "pets[1].name"]);
    }

    [VerifyTest]
    public void AValidHouseholdReportsNothing()
    {
        var household = new Household
        {
            Pet = new Dog { Name = "Rex", Breed = "Collie" },
            Pets =
            {
                new Animal { Name = "Tom" },
                new Dog { Name = "Fido", Breed = "Pug" },
            },
        };

        Dispatching.Validate(household).IsValid.Should().BeTrue();
        Dispatching.IsValid(household).Should().BeTrue();
    }

    // -- Runtime --------------------------------------------------------------------------------

    private static ServiceProvider Container(Action<IServiceCollection>? extra = null)
    {
        var services = new ServiceCollection();

        services.AddSutProjectValidators();
        extra?.Invoke(services);

        return services.BuildServiceProvider();
    }

    private static ValidationResult ValidateThroughTheContainer(
        DynamicHousehold household,
        Action<IServiceCollection>? extra = null
    )
    {
        using var provider = Container(extra);
        using var scope = provider.CreateScope();

        return scope
            .ServiceProvider.GetRequiredService<ValidationRunner<DynamicHousehold>>()
            .Validate(household);
    }

    [VerifyTest]
    public void Runtime_ADogReachingAnAnimalMember_RunsTheDogRules()
    {
        var result = ValidateThroughTheContainer(
            new DynamicHousehold
            {
                Pet = new Dog { Name = "Rex", Breed = null },
            }
        );

        Single(result.Errors).Field.Should().Be("pet.breed");
    }

    [VerifyTest]
    public void Runtime_EachElementOfAMixedList_RunsTheRulesForItsOwnType()
    {
        var result = ValidateThroughTheContainer(
            new DynamicHousehold
            {
                Pets =
                {
                    new Dog { Name = "Rex", Breed = null },
                    new Animal { Name = null },
                },
            }
        );

        result
            .Errors.Select(error => error.Field)
            .Should()
            .Equal(["pets[0].breed", "pets[1].name"]);
    }

    /// <summary>
    /// No fallback without a container, as on the attribute, and the message names the descent.
    /// </summary>
    [VerifyTest]
    public void Runtime_WithoutAProvider_ItThrowsRatherThanFallingBack()
    {
        var validator = new DynamicHouseholdValidator();
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);
        var household = new DynamicHousehold
        {
            Pet = new Dog { Name = "Rex", Breed = null },
        };

        var thrown = ThrowsExactly<InvalidOperationException>(() =>
            validator.Validate(ref context, household)
        );

        thrown
            .Message.Should()
            .Contain("'pet' on DynamicHousehold descends with Polymorphism.Runtime");
        thrown.Message.Should().Contain("Polymorphism.CompileTime");
    }

    /// <summary>
    /// The difference from CompileTime: a validator registered separately for the runtime type
    /// runs alongside the generated one.
    /// </summary>
    [VerifyTest]
    public void Runtime_ASeparatelyRegisteredValidatorForTheRuntimeType_Composes()
    {
        var result = ValidateThroughTheContainer(
            new DynamicHousehold
            {
                Pet = new Dog { Name = "Rex", Breed = "Collie" },
            },
            services => services.AddSingleton<IValidatorFor<Dog>, KnownBreeds>()
        );

        Single(result.Errors).Field.Should().Be("pet.breed");
    }

    private sealed class KnownBreeds : IValidatorFor<Dog>
    {
        public ValidationFlow Validate(ref ValidationContext context, Dog value) =>
            value.Breed is "Pug"
                ? ValidationFlow.Continue
                : context.Report("breed", "breed", "only pugs are registered.");
    }
}
