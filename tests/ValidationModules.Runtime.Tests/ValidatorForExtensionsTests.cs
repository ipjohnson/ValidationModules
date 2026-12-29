using Microsoft.Extensions.DependencyInjection;
using ValidationModules.Naming;
using ValidationModules.Runtime.Tests.Infrastructure;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace ValidationModules.Runtime.Tests;

public partial class ValidatorForExtensionsTests
{
    [VerifyTest]
    public void IsValid_CleanValue_IsTrue()
    {
        PetValidator.Instance.IsValid(ValidPet()).Should().BeTrue();
    }

    [VerifyTest]
    public void IsValid_FailingValue_IsFalse()
    {
        PetValidator.Instance.IsValid(new Pet()).Should().BeFalse();
    }

    /// <summary>
    /// A null value is rejected where it enters, as <c>Validator.TryValidateObject</c> rejects a
    /// null instance, rather than reaching the validator and failing wherever it first reads a
    /// member. <c>PetValidator</c> leaves <c>IsValid</c> to the interface's default, so the last
    /// call covers that path.
    /// </summary>
    [VerifyTest]
    public void EveryEntryPoint_RejectsANullValue()
    {
        IValidatorFor<Pet> validator = PetValidator.Instance;

        AssertRejectsNull(() => validator.Validate(null!));
        AssertRejectsNull(() => validator.Validate(null!, ValidationPathMode.Full));
        AssertRejectsNull(() => validator.ValidateFirst(null!));
        AssertRejectsNull(() => validator.ValidateAndThrow(null!));
        AssertRejectsNull(() => validator.ValidateInto(new ValidationErrorCollector(), null!));
        AssertRejectsNull(() => ValidatorForExtensions.IsValid(validator, null!));
        AssertRejectsNull(() => validator.IsValid(null!));
    }

    private static void AssertRejectsNull(Action call) =>
        ThrowsExactly<ArgumentNullException>(call).ParamName.Should().Be("value");

    [VerifyTest]
    [AllowNoChecks]
    public void ValidateAndThrow_CleanValue_DoesNotThrow()
    {
        PetValidator.Instance.ValidateAndThrow(ValidPet());
    }

    [VerifyTest]
    public void ValidateAndThrow_FailingValue_ThrowsCarryingTheResult()
    {
        var exception = ThrowsExactly<ValidationException>(() =>
            PetValidator.Instance.ValidateAndThrow(new Pet())
        );

        exception.Result.Errors.Should().Contain(error => error.Field == "name");
    }

    [VerifyTest]
    public void ValidateInto_UsesTheCallerSCollector()
    {
        var collector = new ValidationErrorCollector();

        PetValidator.Instance.ValidateInto(
            collector,
            new Pet { Toys = [new Toy { Name = "ball" }] }
        );

        Single(collector.ToResult().Errors).Field.Should().Be("name");
    }

    [VerifyTest]
    public void ValidateInto_DoesNotResetTheCollector()
    {
        // The caller owns the lifecycle; a filter validating a body and then a query string wants
        // both sets of errors in one result.
        var collector = new ValidationErrorCollector();
        collector.Add(new ValidationError("query.page", "range", "x"));

        PetValidator.Instance.ValidateInto(
            collector,
            new Pet { Toys = [new Toy { Name = "ball" }] }
        );

        collector.ToResult().Errors.Should().HaveCount(2);
    }

    [VerifyTest]
    public void Validate_NullValidator_Throws()
    {
        ThrowsExactly<ArgumentNullException>(() => ((IValidatorFor<Pet>)null!).Validate(new Pet()));
    }

    [VerifyTest]
    public void AddValidationModules_RegistersEachValidatorAndTheDefaultNamer()
    {
        var services = new ServiceCollection();

        services.AddValidationModules([
            new ValidatorRegistration(
                typeof(IValidatorFor<Pet>),
                static _ => PetValidator.Instance
            ),
            new ValidatorRegistration(
                typeof(IValidatorFor<Address>),
                static _ => AddressValidator.Instance
            ),
        ]);

        var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IValidatorFor<Pet>>().Should().BeSameAs(PetValidator.Instance);
        provider
            .GetRequiredService<IValidatorFor<Address>>()
            .Should()
            .BeSameAs(AddressValidator.Instance);
        IsExactly<CamelCaseFieldNamer>(provider.GetRequiredService<IValidationFieldNamer>());
    }

    [VerifyTest]
    public void AddValidationModules_KeepsANamerTheConsumerAlreadyRegistered()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IValidationFieldNamer>(SnakeCaseFieldNamer.Instance);

        services.AddValidationModules([]);

        IsExactly<SnakeCaseFieldNamer>(
            services.BuildServiceProvider().GetRequiredService<IValidationFieldNamer>()
        );
    }

    [VerifyTest]
    public void AddValidationRunner_ResolvesWithTheRegisteredValidators()
    {
        var services = new ServiceCollection();
        services.AddValidationModules([
            new ValidatorRegistration(
                typeof(IValidatorFor<Pet>),
                static _ => PetValidator.Instance
            ),
        ]);
        services.AddValidationRunner<Pet>();

        var runner = services
            .BuildServiceProvider()
            .CreateScope()
            .ServiceProvider.GetRequiredService<ValidationRunner<Pet>>();

        Single(runner.Validate(new Pet { Toys = [new Toy { Name = "b" }] }).Errors)
            .Field.Should()
            .Be("name");
    }

    private static Pet ValidPet() =>
        new()
        {
            Name = "Rex",
            Tag = "tag",
            Sku = "ABC",
            Toys = [new Toy { Name = "ball" }],
        };
}
