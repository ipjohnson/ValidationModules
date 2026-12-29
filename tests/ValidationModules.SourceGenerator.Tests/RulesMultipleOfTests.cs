using Microsoft.CodeAnalysis;

namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// <c>rules.MultipleOf</c> emits the check <c>[MultipleOf]</c> emits for the same member, whichever
/// overload the call bound to.
/// </summary>
/// <remarks>
/// The long and decimal overloads divide with <c>%</c>, so their divisor can be transcribed as
/// written. The double overload's check runs in the decimal domain and takes a decimal divisor, and
/// transcribing <c>0.25</c> as written failed with CS1503 inside generated code.
/// </remarks>
public partial class RulesMultipleOfTests
{
    private static string Rules(string body) =>
        $$"""
            using ValidationModules;

            namespace Sample;

            public static class Steps {
                public static readonly double Quarter = 0.25;
            }

            public sealed record Mix {
                public double Ratio { get; init; }
                public double? Share { get; init; }
                public float Scale { get; init; }
                public int Quantity { get; init; }
                public long? Units { get; init; }
                public decimal Price { get; init; }
                public ushort Crates { get; init; }
                public nint Handle { get; init; }
            }

            public sealed class MixRules : IValidationRulesFor<Mix> {
                public static void Describe(ValidationRules<Mix> rules, Mix x) {
            {{body}}
                }
            }
            """;

    [VerifyTest]
    [Row("rules.MultipleOf(x.Ratio, 0.25);")]
    [Row("rules.For(x.Share).MultipleOf(0.25);")]
    [Row("rules.MultipleOf(x.Scale, 0.5);")]
    [Row("rules.MultipleOf(x.Quantity, 0.5);")]
    [Row("rules.MultipleOf(x.Ratio, Steps.Quarter);")]
    [Row("rules.MultipleOf(x.Quantity, 5);")]
    [Row("rules.MultipleOf(x.Units, 5);")]
    [Row("rules.MultipleOf(x.Price, 0.05m);")]
    public void EveryOverload_BindsAndTranscribesClean(string statement)
    {
        var result = GeneratorHarness.Run(Rules($"        {statement}"));

        result.CompilationErrors.Should().BeEmpty();
        result.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning).Should().BeEmpty();
    }

    /// <summary>
    /// <c>For</c> anchors a chain on the member's own type, so the chain takes a non-nullable
    /// receiver as well as the nullable one a <c>Range</c> returns, for every numeric type rather
    /// than only the three the entry overloads name.
    /// </summary>
    [VerifyTest]
    [Row("rules.For(x.Ratio).MultipleOf(0.5);", "IsMultipleOf(x.Ratio, 0.5m)")]
    [Row("rules.For(x.Scale).MultipleOf(0.5f);", "IsMultipleOf(x.Scale, 0.5m)")]
    [Row("rules.For(x.Quantity).MultipleOf(5);", "x.Quantity % 5 != 0")]
    [Row("rules.For(x.Price).MultipleOf(0.05m);", "x.Price % 0.05m != 0")]
    [Row("rules.For(x.Crates).MultipleOf((ushort)6);", "x.Crates % 6 != 0")]
    [Row("rules.Range(x.Quantity, 1, 100).MultipleOf(5);", "x.Quantity % 5 != 0")]
    [Row("rules.For(x.Units).MultipleOf(5);", "x.Units.Value % 5L != 0")]
    [Row("rules.For(x.Share).MultipleOf(0.25);", "IsMultipleOf(x.Share.Value, 0.25m)")]
    public void AChainOnAnyNumericType_TakesMultipleOf(string statement, string expected)
    {
        var result = GeneratorHarness.Run(Rules($"        {statement}"));

        result.CompilationErrors.Should().BeEmpty();
        result.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning).Should().BeEmpty();
        result.Sources["Sample.MixRules_Rules.g.cs"].Should().Contain(expected);
    }

    /// <summary>
    /// The chain accepts any <c>INumber&lt;T&gt;</c>, which admits types the check has no divisor
    /// form for, such as <c>nint</c>.
    /// </summary>
    [VerifyTest]
    public void AChainOnANumberTheCheckCannotDivide_IsVM1004()
    {
        var result = GeneratorHarness.Run(Rules("        rules.For(x.Handle).MultipleOf(4);"));

        Single(result.Diagnostics, d => d.Id == "VM1004")
            .GetMessage()
            .Should()
            .Contain("'Handle' is 'nint'");
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void DoubleDivisor_IsTheDecimalLiteralTheAttributeWouldEmit()
    {
        var result = GeneratorHarness.Run(Rules("        rules.MultipleOf(x.Ratio, 0.1);"));

        var region = result.Sources["Sample.MixRules_Rules.g.cs"];

        region.Should().Contain("IsMultipleOf(x.Ratio, 0.1m)");
    }

    [VerifyTest]
    public void NonConstantDoubleDivisor_IsConvertedWhereTheCheckReadsIt()
    {
        var result = GeneratorHarness.Run(
            Rules("        rules.MultipleOf(x.Ratio, Steps.Quarter);")
        );

        var region = result.Sources["Sample.MixRules_Rules.g.cs"];

        region.Should().Contain("IsMultipleOf(x.Ratio, (decimal)(Steps.Quarter))");
    }

    [VerifyTest]
    public void IntegralDivisor_KeepsTheModuloForm()
    {
        var result = GeneratorHarness.Run(Rules("        rules.MultipleOf(x.Quantity, 5);"));

        var region = result.Sources["Sample.MixRules_Rules.g.cs"];

        region.Should().Contain("x.Quantity % 5L != 0");
    }

    /// <summary>
    /// A constant divisor gets the attribute path's check as well as its literal. Zero reached the
    /// emitter as <c>% 0</c>, which is CS0020 inside generated code for an integral member.
    /// </summary>
    [VerifyTest]
    [Row("rules.MultipleOf(x.Quantity, 0);")]
    [Row("rules.MultipleOf(x.Ratio, -0.5);")]
    [Row("rules.MultipleOf(x.Price, 0m);")]
    public void ZeroOrNegativeDivisor_IsVM1104(string statement)
    {
        var result = GeneratorHarness.Run(Rules($"        {statement}"));

        result.Diagnostics.Should().Contain(d => d.Id == "VM1104");
        result.CompilationErrors.Should().BeEmpty();
    }
}
