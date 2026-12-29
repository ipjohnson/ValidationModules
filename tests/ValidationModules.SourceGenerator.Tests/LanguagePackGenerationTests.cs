using ValidationModules.SourceGenerator.Impl.FrontEnds;
using ValidationModules.SourceGenerator.Tests.Infrastructure;

namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// The language-pack pipeline: JSON in <c>AdditionalFiles</c>, a sealed
/// <c>IValidationLanguagePack</c> out, registration folded into the assembly extension - and the
/// diagnostic suite that is the reason packs compile instead of load.
/// </summary>
public partial class LanguagePackGenerationTests
{
    private const string Model = """
        using ValidationModules.Constraints;

        namespace Sample;

        public sealed record Pet {
            [Required]
            [StringLength(100, Min = 1)]
            public string? Name { get; init; }
        }
        """;

    private const string FullFrench = """
        {
            "culture": "fr",
            "templates": {
                "required": "{field} est obligatoire.",
                "string_length.between": "{field} doit contenir entre {0} et {1} caractères.",
                "date_order": "la date de fin doit suivre la date de début."
            }
        }
        """;

    [VerifyTest]
    public void APackFile_BecomesAClassAndARegistration()
    {
        var result = GeneratorHarness.RunWithFiles(
            Model,
            [("packs/fr.validation-messages.json", FullFrench)]
        );

        result.CompilationErrors.Should().BeEmpty();

        var pack = result.Sources["LanguagePack.fr.0.g.cs"];

        pack.Should()
            .Contain(
                "internal sealed class FrLanguagePack0 : global::ValidationModules.IValidationLanguagePack"
            );
        pack.Should()
            .Contain(
                "new(\"string_length.between\", \"{field} doit contenir entre {0} et {1} caractères.\")"
            );
        pack.Should().Contain("Templates => Entries;");

        var registration = result.Sources["GeneratedValidatorRegistration.g.cs"];

        registration
            .Should()
            .Contain(
                "AddSingleton<global::ValidationModules.IValidationLanguagePack, global::GeneratorTests.FrLanguagePack0>"
            );
        registration
            .Should()
            .Contain("TryAddSingleton<global::ValidationModules.ValidationMessageFormatter>");
        registration.Should().Contain("new global::ValidationModules.LanguagePackFormatter");
    }

    [VerifyTest]
    public void APackOnlyAssembly_StillGetsItsRegistration()
    {
        var result = GeneratorHarness.RunWithFiles(
            "namespace Sample { public class Nothing { } }",
            [("fr.validation-messages.json", FullFrench)]
        );

        result.CompilationErrors.Should().BeEmpty();
        result
            .Sources["GeneratedValidatorRegistration.g.cs"]
            .Should()
            .Contain("AddGeneratorTestsValidators");
    }

    [VerifyTest]
    public void MalformedJson_IsVM4001_AndTheFileIsSkipped()
    {
        var result = GeneratorHarness.RunWithFiles(
            Model,
            [("fr.validation-messages.json", "{ not json")]
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM4001");

        diagnostic.GetMessage().Should().Contain("fr.validation-messages.json");
        result.Sources.Keys.Where(name => name.StartsWith("LanguagePack.")).Should().BeEmpty();
    }

    [VerifyTest]
    public void MissingCulture_IsVM4001()
    {
        var result = GeneratorHarness.RunWithFiles(
            Model,
            [("fr.validation-messages.json", """{ "templates": { "required": "x" } }""")]
        );

        result
            .Diagnostics.Should()
            .Contain(d => d.Id == "VM4001" && d.GetMessage().Contains("culture"));
    }

    /// <summary>
    /// The culture is part of the pack's file name, and a ':' in it failed the build as VM5002 in
    /// the generator rather than as a diagnostic about the pack. The runtime chooses a pack by
    /// <c>CultureInfo.Name</c>, so a culture that is not a name could never be chosen anyway.
    /// </summary>
    [VerifyTest]
    [Row("fr:CA")]
    [Row("fr CA")]
    [Row("fr/CA")]
    [Row(" fr")]
    [Row("fr-")]
    [Row("fr--CA")]
    [Row("français")]
    public void ACultureThatIsNotACultureName_IsVM4001_AndThePackIsSkipped(string culture)
    {
        var result = GeneratorHarness.RunWithFiles(
            Model,
            [
                (
                    "messages.validation-messages.json",
                    $$"""{ "culture": "{{culture}}", "templates": { "required": "{field} est obligatoire." } }"""
                ),
            ]
        );

        var diagnostic = Single(
            result.Diagnostics,
            d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error
        );

        diagnostic.Id.Should().Be("VM4001");
        diagnostic.GetMessage().Should().Contain($"\"{culture}\"");
        diagnostic.GetMessage().Should().Contain("\"fr-CA\"");
        result.CompilationErrors.Should().BeEmpty();
        result.Sources.Keys.Where(name => name.StartsWith("LanguagePack.")).Should().BeEmpty();
    }

    [VerifyTest]
    [Row("zh-Hans", "ZhHansLanguagePack0")]
    [Row("sr-Latn-RS", "SrLatnRSLanguagePack0")]
    [Row("de-DE_phoneb", "DeDEPhonebLanguagePack0")]
    public void ACultureNameWithSeveralParts_IsAccepted(string culture, string className)
    {
        var result = GeneratorHarness.RunWithFiles(
            Model,
            [
                (
                    "messages.validation-messages.json",
                    $$"""{ "culture": "{{culture}}", "templates": { "required": "{field} est obligatoire." } }"""
                ),
            ]
        );

        result.Diagnostics.Where(d => d.Id is "VM4001" or "VM5002").Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
        result.Sources["GeneratedValidatorRegistration.g.cs"].Should().Contain(className);
    }

    [VerifyTest]
    public void AMisspelledShapeKey_IsVM4002_WithTheNearestMatch()
    {
        var result = GeneratorHarness.RunWithFiles(
            Model,
            [
                (
                    "fr.validation-messages.json",
                    """
                    { "culture": "fr", "templates": { "string_length.atmost": "{field} : {0} max." } }
                    """
                ),
            ]
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM4002");

        diagnostic.GetMessage().Should().Contain("string_length.at_most");
        result.Sources["LanguagePack.fr.0.g.cs"].Should().NotContain("atmost");
    }

    [VerifyTest]
    public void AHoleBeyondTheShapesArguments_IsVM4003_AndTheEntryIsSkipped()
    {
        var result = GeneratorHarness.RunWithFiles(
            Model,
            [
                (
                    "fr.validation-messages.json",
                    """
                    { "culture": "fr", "templates": { "string_length.at_most": "{field} doit … {1}." } }
                    """
                ),
            ]
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM4003");

        diagnostic.GetMessage().Should().Contain("{1}");
        diagnostic.GetMessage().Should().Contain("1 argument");
    }

    [VerifyTest]
    public void ADuplicateKey_IsVM4004()
    {
        var result = GeneratorHarness.RunWithFiles(
            Model,
            [
                (
                    "fr.validation-messages.json",
                    """
                    { "culture": "fr", "templates": { "required": "a", "required": "b" } }
                    """
                ),
            ]
        );

        Single(result.Diagnostics, d => d.Id == "VM4004");
        result.Sources["LanguagePack.fr.0.g.cs"].Should().Contain("new(\"required\", \"a\")");
        result.Sources["LanguagePack.fr.0.g.cs"].Should().NotContain(", \"b\")");
    }

    [VerifyTest]
    public void AFileNamedForOneCulture_DeclaringAnother_IsVM4005_AndTheBodyWins()
    {
        var result = GeneratorHarness.RunWithFiles(
            Model,
            [("packs/de.validation-messages.json", FullFrench)]
        );

        Single(result.Diagnostics, d => d.Id == "VM4005");
        result.Sources["LanguagePack.fr.0.g.cs"].Should().Contain("Culture => \"fr\";");
    }

    [VerifyTest]
    public void PartialCoverage_IsAnInfo_NamingWhatIsMissing()
    {
        var result = GeneratorHarness.RunWithFiles(
            Model,
            [("fr.validation-messages.json", FullFrench)]
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM4006");

        diagnostic.GetMessage().Should().Contain("2 of 34");
        diagnostic.GetMessage().Should().Contain("array_bounds.at_least");
    }

    [VerifyTest]
    public void UserCodes_CompileSilently_TypoHeuristicUntouched()
    {
        var result = GeneratorHarness.RunWithFiles(
            Model,
            [
                (
                    "fr.validation-messages.json",
                    """
                    { "culture": "fr", "templates": { "date_order": "la date de fin doit suivre la date de début." } }
                    """
                ),
            ]
        );

        result.Diagnostics.Where(d => d.Id == "VM4002").Should().BeEmpty();
        result.Sources["LanguagePack.fr.0.g.cs"].Should().Contain("date_order");
    }

    [VerifyTest]
    public void TheImplInventory_MatchesTheRuntimeVocabulary_KeysAndArities()
    {
        // The generator validates against its own mirror of the runtime's key inventory; this is
        // the pin that stops the two drifting. Arity ground truth is the runtime template itself -
        // the highest hole each one carries.
        var runtime = global::ValidationModules.ValidationMessageTemplates.TemplatesByKey;

        LanguagePackReader
            .ShapeInventory.Keys.OrderBy(k => k, StringComparer.Ordinal)
            .Should()
            .Equal(runtime.Keys.OrderBy(k => k, StringComparer.Ordinal));

        foreach (var pair in runtime)
        {
            var arity = 0;

            for (var hole = 0; hole <= 9; hole++)
            {
                if (pair.Value.Contains($"{{{hole}}}", StringComparison.Ordinal))
                {
                    arity = hole + 1;
                }
            }

            LanguagePackReader.ShapeInventory[pair.Key].Should().Be(arity);
        }
    }
}
