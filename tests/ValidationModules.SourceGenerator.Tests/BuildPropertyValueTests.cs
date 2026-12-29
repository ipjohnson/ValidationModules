using Microsoft.CodeAnalysis;

namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// The <c>ValidationModules_*</c> properties that take one of a fixed set of values: matched
/// without regard to case, and VM5004 for a value that matches none of them.
/// </summary>
/// <remarks>
/// An unreadable value still has a default to fall back to, so the build succeeds either way.
/// Without VM5004, <c>snake_case</c> gives camelCase field names and nothing says why.
/// </remarks>
public partial class BuildPropertyValueTests
{
    private const string Source = """
        using ValidationModules.Constraints;

        namespace Sample;

        public sealed record Profile {
            [Required]
            public string? DisplayName { get; init; }
        }

        public sealed record Voucher {
            [Pattern("^[A-Z]+$")]
            public string? Code { get; init; }
        }
        """;

    [VerifyTest]
    [Row("snakecase")]
    [Row("SNAKECASE")]
    [Row(" SnakeCase ")]
    public void FieldNaming_IgnoresCase(string setting)
    {
        var result = GeneratorHarness.Run(Source, ("ValidationModules_FieldNaming", setting));

        result.Sources["Sample.ProfileValidator.g.cs"].Should().Contain("\"display_name\"");
        result.Diagnostics.Where(d => d.Id == "VM5004").Should().BeEmpty();
    }

    /// <summary>
    /// The registration gets the setting in its documented spelling, so the namer it registers is
    /// the policy the literals were named with.
    /// </summary>
    [VerifyTest]
    public void FieldNaming_InAnotherCase_RegistersTheMatchingNamer()
    {
        var result = GeneratorHarness.Run(Source, ("ValidationModules_FieldNaming", "snakecase"));

        result
            .Sources["GeneratedValidatorRegistration.g.cs"]
            .Should()
            .Contain("global::ValidationModules.Naming.SnakeCaseFieldNamer.Instance");
    }

    [VerifyTest]
    [Row("error")]
    [Row("ERROR")]
    public void PatternPolicy_IgnoresCase(string setting)
    {
        var result = GeneratorHarness.Run(Source, ("ValidationModules_PatternPolicy", setting));

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM1301");
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Error);
    }

    [VerifyTest]
    public void Registration_IgnoresCase()
    {
        var none = GeneratorHarness.Run(Source, ("ValidationModules_Registration", "none"));
        var modules = GeneratorHarness.Run(
            Source,
            ("ValidationModules_Registration", "dependencymodules")
        );

        none.Sources.Keys.Should().NotContain("GeneratedValidatorRegistration.g.cs");
        modules
            .Sources["GeneratedValidatorRegistration.g.cs"]
            .Should()
            .Contain("IDependencyModule");
    }

    [VerifyTest]
    [Row(
        "ValidationModules_Registration",
        "Services",
        "Auto",
        "Auto, DependencyModules, ServiceCollection or None"
    )]
    [Row(
        "ValidationModules_FieldNaming",
        "snake_case",
        "CamelCase",
        "CamelCase, PascalCase, AsDeclared or SnakeCase"
    )]
    [Row("ValidationModules_PatternPolicy", "Strict", "Auto", "Auto, Error, Warn or Allow")]
    [Row("ValidationModules_DataAnnotations", "Skip", "Compile", "Compile or Ignore")]
    [Row("ValidationModules_FailFast", "Off", "Enabled", "Enabled, Disabled, true or false")]
    [Row("ValidationModules_CaptureValues", "No", "Enabled", "Enabled, Disabled, true or false")]
    public void AnUnrecognisedValue_IsVM5004(
        string property,
        string setting,
        string fallback,
        string accepted
    )
    {
        var result = GeneratorHarness.Run(Source, (property, setting));

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM5004");
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Warning);
        diagnostic.Location.Should().Be(Location.None);
        diagnostic
            .GetMessage()
            .Should()
            .Be(
                $"{property} is '{setting}', which is not a value it accepts, so the generator uses "
                    + $"the default, {fallback}. Set it to {accepted}"
            );
    }

    [VerifyTest]
    public void AnUnrecognisedFieldNaming_MeansCamelCase()
    {
        var result = GeneratorHarness.Run(Source, ("ValidationModules_FieldNaming", "snake_case"));

        result.Sources["Sample.ProfileValidator.g.cs"].Should().Contain("\"displayName\"");
        result
            .Sources["GeneratedValidatorRegistration.g.cs"]
            .Should()
            .Contain("global::ValidationModules.Naming.CamelCaseFieldNamer.Instance");
    }

    [VerifyTest]
    public void AnUnrecognisedPatternPolicy_MeansAuto()
    {
        var result = GeneratorHarness.Run(
            Source,
            ("PublishAot", "true"),
            ("ValidationModules_PatternPolicy", "Strict")
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM1301");
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Error);
    }

    /// <summary>
    /// Reported from the options alone, so a project with nothing to validate still hears about a
    /// setting that would change what it generates once it has.
    /// </summary>
    [VerifyTest]
    public void AnUnrecognisedValue_IsReportedWithNothingToValidate()
    {
        var result = GeneratorHarness.Run(
            """
            namespace Sample;

            public sealed record Profile {
                public string? DisplayName { get; init; }
            }
            """,
            ("ValidationModules_Registration", "Services")
        );

        result.Sources.Keys.Should().NotContain("GeneratedValidatorRegistration.g.cs");
        Single(result.Diagnostics, d => d.Id == "VM5004");
    }

    [VerifyTest]
    public void EachUnrecognisedProperty_IsReportedOnce()
    {
        var result = GeneratorHarness.Run(
            Source,
            ("ValidationModules_FieldNaming", "snake_case"),
            ("ValidationModules_FailFast", "Off")
        );

        var messages = result
            .Diagnostics.Where(d => d.Id == "VM5004")
            .Select(d => d.GetMessage())
            .ToList();

        messages.Count.Should().Be(2);
        messages
            .Should()
            .Contain(m =>
                m.StartsWith(
                    "ValidationModules_FieldNaming is 'snake_case'",
                    StringComparison.Ordinal
                )
            );
        messages
            .Should()
            .Contain(m =>
                m.StartsWith("ValidationModules_FailFast is 'Off'", StringComparison.Ordinal)
            );
    }

    /// <summary>
    /// MSBuild hands an unset <c>CompilerVisibleProperty</c> over as an empty string, so empty has
    /// to read as unset.
    /// </summary>
    [VerifyTest]
    [Row("ValidationModules_Registration", "AUTO")]
    [Row("ValidationModules_Registration", "servicecollection")]
    [Row("ValidationModules_Registration", "")]
    [Row("ValidationModules_FieldNaming", "camelcase")]
    [Row("ValidationModules_FieldNaming", "asdeclared")]
    [Row("ValidationModules_FieldNaming", "   ")]
    [Row("ValidationModules_PatternPolicy", "auto")]
    [Row("ValidationModules_PatternPolicy", "Allow")]
    [Row("ValidationModules_DataAnnotations", "compile")]
    [Row("ValidationModules_DataAnnotations", "IGNORE")]
    [Row("ValidationModules_FailFast", "Enabled")]
    [Row("ValidationModules_FailFast", "TRUE")]
    [Row("ValidationModules_CaptureValues", "disabled")]
    [Row("ValidationModules_CaptureValues", "False")]
    public void AnAcceptedOrEmptyValue_IsNotReported(string property, string setting)
    {
        var result = GeneratorHarness.Run(Source, (property, setting));

        result.Diagnostics.Where(d => d.Id == "VM5004").Should().BeEmpty();
    }
}
