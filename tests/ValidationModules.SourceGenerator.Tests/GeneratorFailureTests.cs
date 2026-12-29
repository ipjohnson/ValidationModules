using Microsoft.CodeAnalysis;

namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// VM5002 — an unhandled exception in an emit stage must fail the build, not surface as the
/// CS8785 warning Roslyn converts it into.
/// </summary>
/// <remarks>
/// <para>
/// The failure mode this closes: in a class library holding only models, nothing references a
/// generated symbol, so a generator that throws produces "Build succeeded" with zero validators
/// and every model silently validates nothing. The rc1015 trial hit it through
/// <c>[ValidateNested]</c> on a <c>List&lt;List&lt;T&gt;&gt;</c>; that trigger is now VM1502, and
/// VM5002 is the backstop for the class.
/// </para>
/// <para>
/// A file that is not added must not be named by a file that is, or the build also fails with a
/// C# error inside generated code that points away from the cause. No input is known to reach
/// VM5002, so the tests make an emit throw through <see cref="GeneratorHarness.RunWithFailingEmit"/>.
/// </para>
/// </remarks>
public partial class GeneratorFailureTests
{
    private const string Pet = """
        using ValidationModules.Constraints;

        namespace Sample;

        public record Pet {
            [Required] public string? Name { get; init; }
        }
        """;

    [VerifyTest]
    public void AValidatorWhoseEmitThrows_IsNotRegistered()
    {
        var result = GeneratorHarness.RunWithFailingEmit(
            Pet
                + """

                public record Owner {
                    [Required] public string? Name { get; init; }
                }
                """,
            hint => hint == "Sample.PetValidator.g.cs"
        );

        var failure = Single(Errors(result));

        failure.Id.Should().Be("VM5002");
        failure.GetMessage().Should().Contain("the validator for");
        result.CompilationErrors.Should().BeEmpty();
        result.Sources.Keys.Should().NotContain("Sample.PetValidator.g.cs");
        result.Sources.Keys.Should().Contain("Sample.OwnerValidator.g.cs");

        var registration = result.Sources["GeneratedValidatorRegistration.g.cs"];

        registration.Should().NotContain("PetValidator");
        registration.Should().Contain("OwnerValidator");
    }

    /// <summary>
    /// A validator that nests another constructs it when no container supplies one, so it names
    /// the nested validator's class.
    /// </summary>
    [VerifyTest]
    public void ANestedValidatorWhoseEmitThrows_TakesTheValidatorThatNestsItWithIt()
    {
        var result = GeneratorHarness.RunWithFailingEmit(
            Pet
                + """

                public record Owner {
                    [Required] public string? Name { get; init; }
                    [ValidateNested(Polymorphism.DeclaredOnly)] public Pet? Pet { get; init; }
                }

                public record Tag {
                    [Required] public string? Label { get; init; }
                }
                """,
            hint => hint == "Sample.PetValidator.g.cs"
        );

        Single(Errors(result)).Id.Should().Be("VM5002");
        result.CompilationErrors.Should().BeEmpty();
        result.Sources.Keys.Should().NotContain("Sample.OwnerValidator.g.cs");
        result.Sources.Keys.Should().Contain("Sample.TagValidator.g.cs");

        var registration = result.Sources["GeneratedValidatorRegistration.g.cs"];

        registration.Should().NotContain("OwnerValidator");
        registration.Should().Contain("TagValidator");
    }

    [VerifyTest]
    public void ACompanionWhoseEmitThrows_TakesItsValidatorWithIt()
    {
        var result = GeneratorHarness.RunWithFailingEmit(
            Pet
                + """

                public sealed record Order { public string? Number { get; init; } }

                public sealed class OrderRules : ValidationModules.IValidationRulesFor<Order> {
                    public static void Describe(ValidationModules.ValidationRules<Order> rules, Order x) {
                        rules.Require(x.Number);
                    }
                }
                """,
            hint => hint == "Sample.OrderRules_Rules.g.cs"
        );

        var failure = Single(Errors(result));

        failure.Id.Should().Be("VM5002");
        failure.GetMessage().Should().Contain("Sample.OrderRules_Rules.g.cs");
        result.CompilationErrors.Should().BeEmpty();
        result.Sources.Keys.Should().NotContain("Sample.OrderValidator.g.cs");
        result.Sources.Keys.Should().Contain("Sample.PetValidator.g.cs");

        var registration = result.Sources["GeneratedValidatorRegistration.g.cs"];

        registration.Should().NotContain("OrderValidator");
        registration.Should().Contain("PetValidator");
    }

    [VerifyTest]
    public void AFragmentContainerWhoseEmitThrows_TakesItsCallersWithIt()
    {
        var result = GeneratorHarness.RunWithFailingEmit(
            Pet
                + """

                public sealed record Order { public string? Number { get; init; } }

                public static class Shared {
                    public static void Numbered(ValidationModules.ValidationRules<Order> rules, Order x) =>
                        rules.Require(x.Number);
                }

                public sealed class OrderRules : ValidationModules.IValidationRulesFor<Order> {
                    public static void Describe(ValidationModules.ValidationRules<Order> rules, Order x) =>
                        Shared.Numbered(rules, x);
                }
                """,
            hint => hint == "Sample.Shared_Fragments.g.cs"
        );

        Single(Errors(result)).Id.Should().Be("VM5002");
        result.CompilationErrors.Should().BeEmpty();
        result.Sources.Keys.Should().NotContain("Sample.OrderRules_Rules.g.cs");
        result.Sources.Keys.Should().NotContain("Sample.OrderValidator.g.cs");
        result.Sources.Keys.Should().Contain("Sample.PetValidator.g.cs");
    }

    [VerifyTest]
    public void ALanguagePackWhoseEmitThrows_IsNotRegistered()
    {
        var result = GeneratorHarness.RunWithFailingEmit(
            Pet,
            hint => hint.StartsWith("LanguagePack.", StringComparison.Ordinal),
            [
                (
                    "fr.validation-messages.json",
                    """{ "culture": "fr", "templates": { "required": "{field} est obligatoire." } }"""
                ),
            ]
        );

        var failure = Single(Errors(result));

        failure.Id.Should().Be("VM5002");
        failure.GetMessage().Should().Contain("fr.validation-messages.json");
        result.CompilationErrors.Should().BeEmpty();
        result
            .Sources["GeneratedValidatorRegistration.g.cs"]
            .Should()
            .NotContain("FrLanguagePack0");
    }

    [VerifyTest]
    public void AHealthyCompilation_ReportsNoVM5002()
    {
        var result = GeneratorHarness.Run(Pet);

        result.Diagnostics.Where(d => d.Id == "VM5002").Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
    }

    private static IEnumerable<Diagnostic> Errors(GeneratorHarness.Result result) =>
        result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error);
}
