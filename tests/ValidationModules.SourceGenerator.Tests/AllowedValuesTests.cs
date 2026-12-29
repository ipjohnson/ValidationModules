using Microsoft.CodeAnalysis;

namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// The allowed-values constraint from all three places it can be written: the native
/// <c>[AllowedValues]</c>, DataAnnotations' <c>[AllowedValues]</c> and <c>[DeniedValues]</c>, and a
/// rules class's <c>AllowedValues</c>. Each reads every value it was given, compares strings the
/// way the attribute says, and names enum values the way a reader would.
/// </summary>
public partial class AllowedValuesTests
{
    private const string Templates = "global::ValidationModules.ValidationMessageTemplates";

    private static string Validator(GeneratorHarness.Result result) =>
        result.Sources.Single(pair => pair.Key.EndsWith("Validator.g.cs")).Value;

    private static string Rules(string body) =>
        $$"""
            using ValidationModules;

            namespace Sample;

            public enum Tier { Free, Pro, Enterprise }

            public static class Modes {
                public const string Road = "road";
                public static readonly string Sea = "sea";
                public static readonly string[] All = { "road", "rail" };
            }

            public sealed record Shipment {
                public string? Kind { get; init; }
                public string? Mode { get; init; }
                public Tier Tier { get; init; }
                public System.Collections.Generic.IReadOnlyList<string>? Tags { get; init; }
            }

            public sealed class ShipmentRules : IValidationRulesFor<Shipment> {
                public static void Describe(ValidationRules<Shipment> rules, Shipment x) {
            {{body}}
                }
            }
            """;

    private static string Region(GeneratorHarness.Result result) =>
        result.Sources["Sample.ShipmentRules_Rules.g.cs"];

    [VerifyTest]
    public void Comparison_ComparesStringsTheWayItSays()
    {
        var result = GeneratorHarness.Run(
            """
            using System;
            using ValidationModules.Constraints;

            namespace Sample;

            public sealed record Account {
                [AllowedValues("active", "pending", Comparison = StringComparison.OrdinalIgnoreCase)]
                public string? Status { get; init; }
            }
            """
        );

        result.CompilationErrors.Should().BeEmpty();
        Validator(result)
            .Should()
            .Contain(
                "!string.Equals(value.Status, \"active\", global::System.StringComparison.OrdinalIgnoreCase)"
            );
    }

    /// <summary>
    /// Ordinal is the default, and what <c>==</c> on a string already is, so asking for it keeps the
    /// operator rather than paying for a call.
    /// </summary>
    [VerifyTest]
    [Row("")]
    [Row(", Comparison = StringComparison.Ordinal")]
    public void OrdinalComparison_KeepsTheOperator(string comparison)
    {
        var result = GeneratorHarness.Run(
            $$"""
            using System;
            using ValidationModules.Constraints;

            namespace Sample;

            public sealed record Account {
                [AllowedValues("active", "pending"{{comparison}})]
                public string? Status { get; init; }
            }
            """
        );

        var emitted = Validator(result);

        result.CompilationErrors.Should().BeEmpty();
        emitted.Should().Contain("value.Status != \"active\"");
        emitted.Should().NotContain("string.Equals");
    }

    [VerifyTest]
    public void ComparisonOnAMemberThatIsNotAString_IsVM1203()
    {
        var result = GeneratorHarness.Run(
            """
            using System;
            using ValidationModules.Constraints;

            namespace Sample;

            public enum Tier { Free, Pro }

            public sealed record Plan {
                [AllowedValues(Tier.Pro, Comparison = StringComparison.OrdinalIgnoreCase)]
                public Tier Tier { get; init; }
            }
            """
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM1203");

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Warning);
        diagnostic.GetMessage().Should().Contain("'Tier'");
        result.CompilationErrors.Should().BeEmpty();
        Validator(result).Should().NotContain("string.Equals");
    }

    [VerifyTest]
    [Row("AllowedValues", "AllowedValues")]
    [Row("DeniedValues", "DeniedValues")]
    public void DataAnnotationsEnumValues_ReadAsMemberNames(string attribute, string template)
    {
        var result = GeneratorHarness.Run(
            $$"""
            namespace Sample;

            public enum Tier { Free, Pro, Enterprise }

            public sealed record PlanChoice {
                [System.ComponentModel.DataAnnotations.{{attribute}}(Tier.Pro, Tier.Enterprise)]
                public Tier Tier { get; init; }
            }
            """
        );

        var emitted = Validator(result);

        result.CompilationErrors.Should().BeEmpty();
        emitted.Should().Contain($"{Templates}.{template}, \"Pro, Enterprise\"");
        emitted.Should().NotContain("\"global::");
    }

    [VerifyTest]
    [Row("rules.For(x.Kind).AllowedValues(\"parcel\", \"pallet\");")]
    [Row("rules.For(x.Kind).AllowedValues(new[] { \"parcel\", \"pallet\" });")]
    [Row("rules.AllowedValues(x.Kind, [\"parcel\", \"pallet\"]);")]
    [Row("rules.AllowedValues(x.Kind, new[] { \"parcel\", \"pallet\" });")]
    [Row("rules.AllowedValues(x.Kind, new string[] { \"parcel\", \"pallet\" });")]
    [Row("rules.AllowedValues(x.Kind, allowed: [\"parcel\", \"pallet\"]);")]
    public void EveryFormOfTheSet_IsReadInFull(string statement)
    {
        var result = GeneratorHarness.Run(Rules($"        {statement}"));

        var region = Region(result);

        result.CompilationErrors.Should().BeEmpty();
        result.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning).Should().BeEmpty();
        region.Should().Contain("x.Kind != \"parcel\" && x.Kind != \"pallet\"");
        region.Should().Contain("\"parcel, pallet\"");
    }

    /// <summary>
    /// A constant reads in the message as what it holds, and an enum value as its member's name.
    /// </summary>
    [VerifyTest]
    public void Displays_AreReadFromTheConstants()
    {
        var result = GeneratorHarness.Run(
            Rules(
                """
                        rules.AllowedValues(x.Mode, [Modes.Road, "rail"]);
                        rules.AllowedValues(x.Tier, [Tier.Pro, Tier.Enterprise]);
                """
            )
        );

        var region = Region(result);

        result.CompilationErrors.Should().BeEmpty();
        region.Should().Contain("\"road, rail\"");
        region.Should().Contain("\"Pro, Enterprise\"");
    }

    [VerifyTest]
    [Row("rules.AllowedValues(x.Mode, [Modes.Sea, \"rail\"]);", "Modes.Sea")]
    [Row("rules.For(x.Mode).AllowedValues(Modes.Sea, \"rail\");", "Modes.Sea")]
    [Row("rules.AllowedValues(x.Mode, [.. Modes.All]);", ".. Modes.All")]
    public void AValueThatIsNotAConstant_IsVM3108(string statement, string value)
    {
        var result = GeneratorHarness.Run(Rules($"        {statement}"));

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM3108");

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Error);
        diagnostic.GetMessage().Should().Contain($"'{value}'");
        diagnostic.GetMessage().Should().Contain("Declare it const");
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void ASetHeldInAField_IsVM3108()
    {
        var result = GeneratorHarness.Run(Rules("        rules.AllowedValues(x.Mode, Modes.All);"));

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM3108");

        diagnostic.GetMessage().Should().Contain("'Modes.All'");
        diagnostic.GetMessage().Should().Contain("Write the values out as constants");
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    [Row("rules.AllowedValues(x.Mode, []);")]
    [Row("rules.For(x.Mode).AllowedValues();")]
    public void AnEmptySetInARulesClass_IsVM3109(string statement)
    {
        var result = GeneratorHarness.Run(Rules($"        {statement}"));

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM3109");

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Warning);
        diagnostic.GetMessage().Should().StartWith("AllowedValues on 'Mode' lists no values");
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    [Row("ValidationModules.Constraints")]
    [Row("System.ComponentModel.DataAnnotations")]
    public void AnEmptyAllowedValuesAttribute_IsVM3109(string vocabulary)
    {
        var result = GeneratorHarness.Run(
            $$"""
            namespace Sample;

            public sealed record Shipment {
                [{{vocabulary}}.AllowedValues]
                public string? Mode { get; init; }

                [{{vocabulary}}.Required]
                public string? Kind { get; init; }
            }
            """
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM3109");

        diagnostic.GetMessage().Should().StartWith("[AllowedValues] on 'Mode' lists no values");
        result.CompilationErrors.Should().BeEmpty();
    }

    /// <summary>
    /// Denying nothing is what an empty list of denied values says, so it is not reported.
    /// </summary>
    [VerifyTest]
    public void AnEmptyDeniedValuesAttribute_IsNotReported()
    {
        var result = GeneratorHarness.Run(
            """
            using ValidationModules.Constraints;

            namespace Sample;

            public sealed record Shipment {
                [DeniedValues]
                public string? Mode { get; init; }

                [Required]
                public string? Kind { get; init; }
            }
            """
        );

        result.Diagnostics.Where(d => d.Id == "VM3109").Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void AfterAStringEach_TheSetChecksEachElement()
    {
        var result = GeneratorHarness.Run(
            Rules("        rules.Each(x.Tags).AllowedValues(\"a\", \"b\");")
        );

        var region = Region(result);

        result.CompilationErrors.Should().BeEmpty();
        region.Should().Contain("!= \"a\" &&");
        region.Should().Contain("[{");
    }
}
