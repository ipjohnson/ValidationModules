using Microsoft.Extensions.DependencyInjection;
using ValidationModules;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace SutProject.Tests;

/// <summary>
/// Validators registered for a <i>nested</i> type compose with the generated one, the same way
/// validators for the top-level type always have.
/// </summary>
/// <remarks>
/// <para>
/// <b>What this fixes.</b> A generated validator descends by calling the nested type's generated
/// validator through its static <c>Instance</c> field, so a hand-written
/// <c>IValidatorFor&lt;Address&gt;</c> in the container used to be invisible from that path.
/// Validating an <c>Address</c> directly ran it; validating the same <c>Address</c> as a property of
/// a <c>Pet</c> did not, and nothing said so. A blocked postal code passed or failed depending on
/// which entry point the caller happened to use.
/// </para>
/// <para>
/// <b>Why it is AOT-safe.</b> The emitted lookup is
/// <c>GetServices&lt;IValidatorFor&lt;Address&gt;&gt;()</c> - a closed generic, written by the
/// generator, which knows the nested type at build time. The reflective spelling would be
/// <c>MakeGenericType</c>, which is the thing this library exists to avoid.
/// </para>
/// </remarks>
public partial class NestedCompositionTests
{
    /// <remarks>
    /// Note the field name. Address.PostalCode carries [JsonPropertyName("postal_code")], so the
    /// generated validator reports "postal_code" - and a hand-written validator that composes with
    /// it has to say the same thing, or one field arrives under two names depending on which rule
    /// failed. The runtime cannot check this: reading the attribute at run time is reflection.
    /// </remarks>
    private sealed class AddressBlocklistValidator : IValidatorFor<Address>
    {
        public ValidationFlow Validate(ref ValidationContext context, Address value) =>
            value.PostalCode == "BLOCKED"
                ? context.Report("postal_code", "blocked", "postal code is blocked.")
                : ValidationFlow.Continue;
    }

    private sealed class ToyRecallValidator : IValidatorFor<Toy>
    {
        public ValidationFlow Validate(ref ValidationContext context, Toy value) =>
            value.Name == "recalled"
                ? context.Report("name", "recalled", "toy is recalled.")
                : ValidationFlow.Continue;
    }

    private static ServiceProvider Provider()
    {
        var services = new ServiceCollection();

        services.AddSutProjectValidators();
        services.AddSingleton<IValidatorFor<Address>, AddressBlocklistValidator>();
        services.AddSingleton<IValidatorFor<Toy>, ToyRecallValidator>();
        services.AddValidationRunner<Pet>();

        return services.BuildServiceProvider();
    }

    private static ValidationRunner<Pet> Runner(ServiceProvider provider) =>
        provider.CreateScope().ServiceProvider.GetRequiredService<ValidationRunner<Pet>>();

    private static Pet Valid() =>
        new()
        {
            Name = "Rex",
            Sku = "ABC",
            Slug = "rex",
            Age = 3,
            Status = "available",
            Home = new Address { PostalCode = "SW1" },
            Toys = [new Toy { Name = "ball" }],
        };

    [VerifyTest]
    public void RegisteredValidatorForANestedObject_Runs()
    {
        using var provider = Provider();

        var result = Runner(provider)
            .Validate(Valid() with { Home = new Address { PostalCode = "BLOCKED" } });

        var error = Single(result.Errors);
        error.Field.Should().Be("home.postal_code");
        error.Code.Should().Be("blocked");
    }

    [VerifyTest]
    public void RegisteredValidatorForACollectionElement_RunsAndIsIndexed()
    {
        using var provider = Provider();

        var result = Runner(provider)
            .Validate(
                Valid() with
                {
                    Toys = [new Toy { Name = "ball" }, new Toy { Name = "recalled" }],
                }
            );

        var error = Single(result.Errors);
        error.Field.Should().Be("toys[1].name");
        error.Code.Should().Be("recalled");
    }

    [VerifyTest]
    public void GeneratedNestedValidatorDoesNotRunTwice()
    {
        // The generated validator is registered in the container as well as being reachable
        // statically, so without excluding it by reference every nested error would be duplicated.
        using var provider = Provider();

        var result = Runner(provider)
            .Validate(Valid() with { Home = new Address { PostalCode = null } });

        var error = Single(result.Errors);
        error.Field.Should().Be("home.postal_code");
        error.Code.Should().Be(ValidationCodes.Required);
    }

    [VerifyTest]
    public void GeneratedAndRegisteredNestedErrors_BothSurvive()
    {
        using var provider = Provider();

        var result = Runner(provider)
            .Validate(
                Valid() with
                {
                    Home = new Address { PostalCode = "BLOCKED" },
                    Toys = [new Toy { Name = null }, new Toy { Name = "recalled" }],
                }
            );

        result
            .Errors.Select(e => $"{e.Field}:{e.Code}")
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToArray()
            .Should()
            .Equal(["home.postal_code:blocked", "toys[0].name:required", "toys[1].name:recalled"]);
    }

    [VerifyTest]
    public void CleanValue_StaysCleanWithCompositionOn()
    {
        using var provider = Provider();

        Runner(provider).Validate(Valid()).IsValid.Should().BeTrue();
    }

    [VerifyTest]
    public void InstanceCall_IsUnaffectedBecauseItHasNoProvider()
    {
        // The no-container path must keep working exactly as before: Services is null, the resolve
        // short-circuits, and nothing is allocated for it.
        var pet = Valid() with
        {
            Home = new Address { PostalCode = "BLOCKED" },
        };

        new PetValidator().IsValid(pet).Should().BeTrue();
        new PetValidator().Validate(pet).Errors.Should().BeEmpty();
    }

    [VerifyTest]
    public void RunnerConstructedByHandWithoutAProvider_RunsGeneratedValidatorsOnly()
    {
        // What a unit test does. Composition is a property of having been resolved from a scope.
        var runner = new ValidationRunner<Pet>([new PetValidator()], []);

        runner
            .Validate(Valid() with { Home = new Address { PostalCode = "BLOCKED" } })
            .IsValid.Should()
            .BeTrue();
    }

    /// <summary>
    /// A container with no <c>IValidatorFor&lt;Item&gt;</c> registered injects an empty sequence,
    /// not a missing one. Storing that array left the fallback unreachable and the nested value
    /// went unvalidated in silence, while every other constraint still reported - so validation
    /// looked like it was working. The usual cause is models in a second assembly whose
    /// <c>AddXValidators()</c> was never called.
    /// </summary>
    [VerifyTest]
    public void NestedValidator_NotRegistered_FallsBackRatherThanSkipping()
    {
        var validator = new SutProject.Nesting.CatalogValidator(
            System.Array.Empty<IValidatorFor<SutProject.Nesting.Item>>()
        );

        var result = validator.Validate(
            new SutProject.Nesting.Catalog
            {
                Items = { ["a"] = new SutProject.Nesting.Item { Sku = null } },
            }
        );

        var error = Single(result.Errors);
        error.Code.Should().Be(ValidationCodes.Required);
    }

    /// <summary>The registered case is unaffected: an injected validator still wins.</summary>
    [VerifyTest]
    public void NestedValidator_Registered_StillComposes()
    {
        var services = new ServiceCollection();
        services.AddSutProjectValidators();

        using var provider = services.BuildServiceProvider();

        var result = provider
            .GetRequiredService<IValidatorFor<SutProject.Nesting.Catalog>>()
            .Validate(
                new SutProject.Nesting.Catalog
                {
                    Items = { ["a"] = new SutProject.Nesting.Item { Sku = null } },
                }
            );

        Single(result.Errors);
    }
}
