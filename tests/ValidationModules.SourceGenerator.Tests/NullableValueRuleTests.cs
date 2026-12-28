using Microsoft.CodeAnalysis;
using Xunit;

namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// VM3104: a rule value written as <c>x.Member.Value</c>. The builder's parameters are already
/// nullable, so the unwrap is never needed, and in the rc1013 trial it produced two majors from
/// one habit: unsuffixed bound literals inferring the wrong <c>TValue</c> (an opaque CS1503 plus
/// VM3001), and a compiling rule whose wire path was <c>batteryKwh.value</c>.
/// </summary>
public partial class NullableValueRuleTests
{
    private static string Rules(string body) =>
        $$"""
            using ValidationModules;

            namespace Sample;

            public sealed record Vehicle {
                public decimal? BatteryKwh { get; init; }
            }

            public sealed class VehicleRules : IValidationRulesFor<Vehicle> {
                public static void Describe(ValidationRules<Vehicle> rules, Vehicle x) {
            {{body}}
                }
            }
            """;

    [VerifyTest]
    public void ValueUnwrap_ReportsVM3104_NamingTheFix()
    {
        var result = GeneratorHarness.Run(
            Rules("        rules.Range(x.BatteryKwh.Value, 10m, 300m);")
        );

        var diagnostic = Assert.Single(result.Diagnostics, d => d.Id == "VM3104");
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Contains("x.BatteryKwh.Value", diagnostic.GetMessage());
        Assert.Contains("write 'x.BatteryKwh'", diagnostic.GetMessage());
    }

    /// <summary>
    /// The unwrap is corrected as well as reported: the rule compiles against the member itself,
    /// so the wire path is <c>batteryKwh</c> and the message leaf stops being <c>value</c>.
    /// </summary>
    [VerifyTest]
    public void ValueUnwrap_DerivesTheMemberPath_NotTheValueHop()
    {
        var result = GeneratorHarness.Run(
            Rules("        rules.Range(x.BatteryKwh.Value, 10m, 300m);")
        );

        Assert.Empty(result.CompilationErrors);

        var region = Assert.Single(result.Sources, pair => pair.Key.Contains("Rules")).Value;

        Assert.Contains("\"batteryKwh\"", region);
        Assert.DoesNotContain("batteryKwh.value", region);
    }

    /// <summary>
    /// A genuinely unresolvable call carrying the unwrap: VM3001 alone said only "unresolvable";
    /// VM3104 beside it names the habit. The unsuffixed-literal shape that used to live here now
    /// binds through the range pair's plain overload - RangeInferenceTests owns it.
    /// </summary>
    [VerifyTest]
    public void ValueUnwrap_OnAnUnresolvableCall_ReportsVM3104BesideVM3001()
    {
        var result = GeneratorHarness.Run(
            Rules("""        rules.Range(x.BatteryKwh.Value, "10", "300");""")
        );

        Assert.Contains(result.Diagnostics, d => d.Id == "VM3001");
        var unwrap = Assert.Single(result.Diagnostics, d => d.Id == "VM3104");
        Assert.Contains("x.BatteryKwh", unwrap.GetMessage());
    }

    [VerifyTest]
    public void NullableValue_WithoutTheUnwrap_IsClean()
    {
        var result = GeneratorHarness.Run(Rules("        rules.Range(x.BatteryKwh, 10m, 300m);"));

        Assert.Empty(result.CompilationErrors);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "VM3104");
    }

    /// <summary>
    /// <c>.Value</c> on something that is not a subject path - here a local - is not this
    /// diagnostic's business; VM3007 already owns "not a member path".
    /// </summary>
    [VerifyTest]
    public void ValueOnANonSubjectPath_IsNotVM3104()
    {
        var result = GeneratorHarness.Run(
            Rules(
                """
                        decimal? local = 5m;
                        rules.Range(local.Value, 10m, 300m);
                """
            )
        );

        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "VM3104");
    }
}
