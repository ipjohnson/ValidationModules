using Microsoft.CodeAnalysis;

namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// Pins the gate on inline patterns.
/// </summary>
/// <remarks>
/// The inline form is correct and publishes AOT-clean; what it costs is size. Constructing a Regex
/// from a pattern string roots the regex parser and interpreter, measured at 356 KB on a
/// published AOT binary over the same pattern reached through a consumer-declared
/// [GeneratedRegex]. Options or a timeout add 486 KB more. So the diagnostic is about a binary
/// roughly 25% larger, or 60% with a timeout, not a broken build, and it only fires where that
/// matters.
/// </remarks>
public partial class PatternPolicyTests
{
    private const string InlinePattern = """
        using ValidationModules.Constraints;

        namespace Sample;

        public record Pet {
            [Pattern("^[A-Z]{3}$")]
            public string? Sku { get; init; }
        }
        """;

    private const string ReferencedPattern = """
        using System.Text.RegularExpressions;
        using ValidationModules.Constraints;

        namespace Sample;

        public static class PetPatterns {
            private static readonly Regex SkuValue = new Regex("^[A-Z]{3}$");
            public static Regex Sku() => SkuValue;
        }

        public record Pet {
            [Pattern(typeof(PetPatterns), nameof(PetPatterns.Sku))]
            public string? Sku { get; init; }
        }
        """;

    [VerifyTest]
    public void InlinePattern_NotAotFacing_IsAccepted()
    {
        var result = GeneratorHarness.Run(InlinePattern);

        result.Diagnostics.Where(d => d.Id == "VM1301").Should().BeEmpty();
        result
            .Sources["Sample.PetValidator.g.cs"]
            .Should()
            .Contain("new global::System.Text.RegularExpressions.Regex(");
    }

    [VerifyTest]
    public void InlinePattern_PublishAot_IsAnError()
    {
        var result = GeneratorHarness.Run(InlinePattern, ("PublishAot", "true"));

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM1301");
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Error);
    }

    [VerifyTest]
    public void InlinePattern_IsAotCompatible_IsAlsoAnError()
    {
        // PublishAot is only ever true in the executable. A class library holding the models would
        // never see it, so gating on that alone would push the failure onto somebody else's publish.
        var result = GeneratorHarness.Run(InlinePattern, ("IsAotCompatible", "true"));

        Single(result.Diagnostics, d => d.Id == "VM1301");
    }

    [VerifyTest]
    public void InlinePattern_RejectedUnderAot_IsDroppedWhileTheRestOfTheTypeIsStillEmitted()
    {
        var source = """
            using ValidationModules.Constraints;

            namespace Sample;

            public record Pet {
                [Required]
                public string? Name { get; init; }

                [Pattern("^[A-Z]{3}$")]
                public string? Sku { get; init; }
            }
            """;

        var result = GeneratorHarness.Run(source, ("PublishAot", "true"));

        // The rejected constraint is dropped rather than emitted anyway, so the build fails with
        // VM1301 and not also with a second, less useful error out of the generated file. Every
        // other constraint on the type still compiles.
        var emitted = result.Sources["Sample.PetValidator.g.cs"];
        emitted.Should().NotContain("new global::System.Text.RegularExpressions.Regex(");
        emitted
            .Should()
            .Contain(
                "global::ValidationModules.ValidationContextExtensions.ReportRequired(ctx, \"name\", value: value.Name)"
            );
    }

    [VerifyTest]
    public void InlinePattern_PolicyWarn_ReportsButStillEmits()
    {
        var result = GeneratorHarness.Run(
            InlinePattern,
            ("PublishAot", "true"),
            ("ValidationModules_PatternPolicy", "Warn")
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM1301");
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Warning);
        result
            .Sources["Sample.PetValidator.g.cs"]
            .Should()
            .Contain("new global::System.Text.RegularExpressions.Regex(");
    }

    [VerifyTest]
    public void InlinePattern_PolicyAllow_IsSilentEvenUnderAot()
    {
        var result = GeneratorHarness.Run(
            InlinePattern,
            ("PublishAot", "true"),
            ("ValidationModules_PatternPolicy", "Allow")
        );

        result.Diagnostics.Where(d => d.Id == "VM1301").Should().BeEmpty();
    }

    [VerifyTest]
    public void InlinePattern_PolicyError_FiresWithoutAnyAotSignal()
    {
        // What a library shipping to AOT consumers sets, so the failure lands on its own build.
        var result = GeneratorHarness.Run(
            InlinePattern,
            ("ValidationModules_PatternPolicy", "Error")
        );

        Single(result.Diagnostics, d => d.Id == "VM1301");
    }

    [VerifyTest]
    public void ReferencedPattern_UnderAot_IsAcceptedAndCallsTheMember()
    {
        var result = GeneratorHarness.Run(ReferencedPattern, ("PublishAot", "true"));

        result.Diagnostics.Where(d => d.Id == "VM1301").Should().BeEmpty();

        var emitted = result.Sources["Sample.PetValidator.g.cs"];
        emitted
            .Should()
            .Contain(
                "global::ValidationModules.ConstraintChecks.IsMatch(global::Sample.PetPatterns.Sku(), value.Sku)"
            );
        emitted.Should().NotContain("new global::System.Text.RegularExpressions.Regex(");
    }

    // [RegularExpression] - the same inline Regex field, so the same policy.

    private const string RegularExpressionModel = """
        namespace Sample;

        public record Form {
            [System.ComponentModel.DataAnnotations.Required]
            public string? Name { get; init; }

            [System.ComponentModel.DataAnnotations.RegularExpression("[A-Z]{3}")]
            public string? Code { get; init; }
        }
        """;

    [VerifyTest]
    public void RegularExpression_PublishAot_IsAnErrorAndIsDropped()
    {
        // It compiles to the inline form's field and roots the same parser and interpreter, so an
        // AOT-facing project pays the same 356 KB for it, and 486 KB more for its default timeout.
        // Dropped like the inline [Pattern], with the rest of the type still emitted.
        var result = GeneratorHarness.Run(RegularExpressionModel, ("PublishAot", "true"));

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM1301");
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Error);

        var emitted = result.Sources["Sample.FormValidator.g.cs"];
        emitted.Should().NotContain("new global::System.Text.RegularExpressions.Regex(");
        emitted.Should().Contain("ReportRequired(ctx, \"name\"");
    }

    [VerifyTest]
    public void RegularExpression_PolicyWarn_ReportsButStillEmits()
    {
        var result = GeneratorHarness.Run(
            RegularExpressionModel,
            ("PublishAot", "true"),
            ("ValidationModules_PatternPolicy", "Warn")
        );

        Single(result.Diagnostics, d => d.Id == "VM1301")
            .Severity.Should()
            .Be(DiagnosticSeverity.Warning);
        result
            .Sources["Sample.FormValidator.g.cs"]
            .Should()
            .Contain("new global::System.Text.RegularExpressions.Regex(");
    }

    [VerifyTest]
    public void RegularExpression_NotAotFacing_IsAccepted()
    {
        var result = GeneratorHarness.Run(RegularExpressionModel);

        result.Diagnostics.Where(d => d.Id == "VM1301").Should().BeEmpty();
    }

    [VerifyTest]
    public void RegularExpression_VM1301_PrintsTheReplacementWithTheSameMeaning()
    {
        // Replacing the attribute is the fix, and the expression changes on the way: anchored,
        // because [RegularExpression] matches the whole value, and optional, because it passes an
        // empty one. It keeps the attribute's timeout, which is 2000 milliseconds when unset.
        // Printing it is what saves the reader from working that out.
        var result = GeneratorHarness.Run(RegularExpressionModel, ("PublishAot", "true"));

        var message = Single(result.Diagnostics, d => d.Id == "VM1301").GetMessage();

        message
            .Should()
            .Contain(
                """[GeneratedRegex(@"\A(?:[A-Z]{3})?\z", RegexOptions.None, matchTimeoutMilliseconds: 2000)]"""
            );
        message
            .Should()
            .Contain(
                "replace [RegularExpression] with [Pattern(typeof(FormPatterns), nameof(FormPatterns.Code))]"
            );
    }

    [VerifyTest]
    public void InlinePattern_VM1301_PointsAtTheReferencedForm()
    {
        var result = GeneratorHarness.Run(InlinePattern, ("PublishAot", "true"));

        Single(result.Diagnostics, d => d.Id == "VM1301")
            .GetMessage()
            .Should()
            .Contain("point at it: [Pattern(typeof(PetPatterns), nameof(PetPatterns.Sku))]");
    }

    [VerifyTest]
    public void RegularExpression_VM1301_GivesTheTimeoutItsCost()
    {
        // A timeout needs a Regex constructor that takes RegexOptions, and every one of those keeps
        // the NonBacktracking engine in an AOT binary. [RegularExpression] has a timeout unless it
        // sets -1, so a model moved from DataAnnotations pays for one it never wrote.
        var result = GeneratorHarness.Run(RegularExpressionModel, ("PublishAot", "true"));

        Single(result.Diagnostics, d => d.Id == "VM1301")
            .GetMessage()
            .Should()
            .Contain(
                "Its match timeout of 2000 milliseconds adds about 490 KB more, also once. "
                    + "MatchTimeoutInMilliseconds = -1 removes the timeout and that cost. "
                    + "Declare it as"
            );
    }

    [VerifyTest]
    public void RegularExpression_MinusOneTimeout_VM1301_GivesNoTimeoutCost()
    {
        var result = GeneratorHarness.Run(
            RegularExpressionWith("MatchTimeoutInMilliseconds = -1"),
            ("PublishAot", "true")
        );

        var message = Single(result.Diagnostics, d => d.Id == "VM1301").GetMessage();

        message.Should().Contain("That costs about 360 KB");
        message.Should().NotContain("490 KB");
    }

    [VerifyTest]
    [Row("MatchTimeoutMilliseconds = 100")]
    [Row("Options = RegexOptions.IgnoreCase")]
    public void InlinePattern_WithOptionsOrATimeout_VM1301_GivesTheirCost(string setting)
    {
        var result = GeneratorHarness.Run(InlinePatternWith(setting), ("PublishAot", "true"));

        Single(result.Diagnostics, d => d.Id == "VM1301")
            .GetMessage()
            .Should()
            .Contain(
                "Setting Options or MatchTimeoutMilliseconds adds about 490 KB more, also once. "
                    + "Declare it as"
            );
    }

    [VerifyTest]
    [Row("Options = RegexOptions.Compiled")]
    [Row("MatchTimeoutMilliseconds = -1")]
    public void InlinePattern_PassingNoOptions_VM1301_GivesNoOptionsCost(string setting)
    {
        // Compiled is removed and reported as VM1302, and -1 is no timeout, so both leave the
        // single-argument constructor.
        var result = GeneratorHarness.Run(InlinePatternWith(setting), ("PublishAot", "true"));

        Single(result.Diagnostics, d => d.Id == "VM1301")
            .GetMessage()
            .Should()
            .NotContain("490 KB");
    }

    [VerifyTest]
    public void RegularExpression_UnderIgnore_IsNotReported()
    {
        // Nothing is compiled from it, so there is no inline field to object to. VM2001 is the
        // news there.
        var result = GeneratorHarness.Run(
            RegularExpressionModel,
            ("PublishAot", "true"),
            ("ValidationModules_DataAnnotations", "Ignore")
        );

        result.Diagnostics.Where(d => d.Id == "VM1301").Should().BeEmpty();
    }

    // Options and MatchTimeoutMilliseconds on the reference form - VM1303.

    [VerifyTest]
    [Row("Options = RegexOptions.IgnoreCase")]
    [Row("MatchTimeoutMilliseconds = 50")]
    public void ReferencedPattern_SettingItCannotRead_IsVM1303(string setting)
    {
        // The referenced regex was built with its own options and timeout, so the setting does
        // nothing. IgnoreCase in particular reads as a case-insensitive rule over a case-sensitive
        // check.
        var result = GeneratorHarness.Run(ReferencedPatternWith(setting));

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM1303");
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Warning);
        diagnostic.GetMessage().Should().Contain($"'{setting}'");
        diagnostic.GetMessage().Should().Contain("'Sample.PetPatterns.Sku'");
    }

    [VerifyTest]
    public void ReferencedPattern_VM1303_PrintsTheGeneratedRegexToWrite()
    {
        var result = GeneratorHarness.Run(
            """
            using System.Text.RegularExpressions;
            using ValidationModules.Constraints;

            namespace Sample;

            public static class VoucherPatterns {
                [GeneratedRegex("^[A-Z]+$", RegexOptions.CultureInvariant)]
                public static Regex Code() => new("^[A-Z]+$");
            }

            public record Voucher {
                [Pattern(typeof(VoucherPatterns), nameof(VoucherPatterns.Code), Options = RegexOptions.IgnoreCase, MatchTimeoutMilliseconds = 50)]
                public string? Code { get; init; }
            }
            """
        );

        // Read off the member's own declaration and merged with what [Pattern] asked for.
        Single(result.Diagnostics, d => d.Id == "VM1303")
            .GetMessage()
            .Should()
            .Contain(
                """Declare it on the regex instead: [GeneratedRegex(@"^[A-Z]+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 50)]"""
            );
    }

    [VerifyTest]
    public void ReferencedPattern_VM1303_WithNoDeclarationToRead_PrintsAPlaceholder()
    {
        // A field holding a regex built elsewhere has no [GeneratedRegex] to merge into.
        var result = GeneratorHarness.Run(
            ReferencedPatternWith("Options = RegexOptions.IgnoreCase")
        );

        Single(result.Diagnostics, d => d.Id == "VM1303")
            .GetMessage()
            .Should()
            .Contain("""[GeneratedRegex("...", RegexOptions.IgnoreCase)]""");
    }

    [VerifyTest]
    public void ReferencedPattern_Compiled_IsVM1303AndNotVM1302()
    {
        // There is no Regex constructor on this form to take the flag, so VM1302's news does not
        // apply, and a [GeneratedRegex] is compiled at build time already.
        var result = GeneratorHarness.Run(ReferencedPatternWith("Options = RegexOptions.Compiled"));

        result.Diagnostics.Where(d => d.Id == "VM1302").Should().BeEmpty();
        Single(result.Diagnostics, d => d.Id == "VM1303")
            .GetMessage()
            .Should()
            .Contain("Remove it");
    }

    [VerifyTest]
    public void ReferencedPattern_WithoutSettings_IsSilent()
    {
        var result = GeneratorHarness.Run(ReferencedPattern);

        result.Diagnostics.Where(d => d.Id == "VM1303").Should().BeEmpty();
    }

    private static string ReferencedPatternWith(string setting) =>
        $$"""
            using System.Text.RegularExpressions;
            using ValidationModules.Constraints;

            namespace Sample;

            public static class PetPatterns {
                private static readonly Regex SkuValue = new Regex("^[A-Z]{3}$");
                public static Regex Sku() => SkuValue;
            }

            public record Pet {
                [Pattern(typeof(PetPatterns), nameof(PetPatterns.Sku), {{setting}})]
                public string? Sku { get; init; }
            }
            """;

    // A match timeout fails the pattern rather than throwing out of Validate.

    [VerifyTest]
    public void EveryPatternForm_MatchesThroughTheTimeoutSafeCheck()
    {
        // The input that exhausts a timeout is the hostile input the timeout exists for, so it has
        // to become a validation failure. The regex's own IsMatch throws instead, and an endpoint
        // answers 500. Both paths of both forms go through the check: Validate and IsValid.
        foreach (var source in new[] { InlinePattern, ReferencedPattern })
        {
            var emitted = GeneratorHarness.Run(source).Sources["Sample.PetValidator.g.cs"];
            var calls =
                emitted.Split("global::ValidationModules.ConstraintChecks.IsMatch(").Length - 1;

            calls.Should().Be(2);
            emitted.Should().NotContain(".IsMatch(value.Sku)");
        }
    }

    [VerifyTest]
    public void RulesClassPattern_MatchesThroughTheTimeoutSafeCheck()
    {
        var result = GeneratorHarness.Run(
            """
            using System.Text.RegularExpressions;
            using ValidationModules;

            namespace Sample;

            public sealed class Product {
                public string? Sku { get; init; }
            }

            public static class ProductPatterns {
                private static readonly Regex SkuValue = new("^[A-Z]{3}$");
                public static Regex Sku() => SkuValue;
            }

            public sealed class ProductRules : IValidationRulesFor<Product> {
                public static void Describe(ValidationRules<Product> rules, Product x) {
                    rules.Pattern(x.Sku, ProductPatterns.Sku);
                }
            }
            """
        );

        result
            .Sources["Sample.ProductRules_Rules.g.cs"]
            .Should()
            .Contain(
                "global::ValidationModules.ConstraintChecks.IsMatch(global::Sample.ProductPatterns.Sku(), x.Sku)"
            );
    }

    // An empty string passes [RegularExpression] untested, as it does in DataAnnotations.

    [VerifyTest]
    public void RegularExpression_PassesAnEmptyStringWithoutMatching()
    {
        // RegularExpressionAttribute.IsValid returns true for null and "", and leaves emptiness to
        // [Required]. An HTML form posts an optional field left blank as "".
        var emitted = GeneratorHarness.Run(RegularExpressionModel).Sources[
            "Sample.FormValidator.g.cs"
        ];

        emitted.Should().Contain("!string.IsNullOrEmpty(value.Code) && !global::ValidationModules");
    }

    [VerifyTest]
    public void NativePattern_StillMatchesAnEmptyString()
    {
        // The native attribute follows JSON Schema, where "" is a string like any other.
        var emitted = GeneratorHarness.Run(InlinePattern).Sources["Sample.PetValidator.g.cs"];

        emitted.Should().NotContain("IsNullOrEmpty");
        emitted.Should().Contain("value.Sku is not null && !global::ValidationModules");
    }

    [VerifyTest]
    [Row("public static int Sku() => 0;", "does not return Regex")]
    [Row("public Regex Sku() => null!;", "is not static")]
    [Row("public static Regex Sku(int x) => null!;", "takes parameters")]
    public void ReferencedPattern_UnusableMember_IsAnError(string member, string reason)
    {
        var source = $$"""
            using System.Text.RegularExpressions;
            using ValidationModules.Constraints;

            namespace Sample;

            public class PetPatterns { {{member}} }

            public record Pet {
                [Pattern(typeof(PetPatterns), "Sku")]
                public string? Sku { get; init; }
            }
            """;

        var result = GeneratorHarness.Run(source, ("PublishAot", "true"));

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM1107");
        diagnostic.GetMessage().Should().Contain(reason);
    }

    [VerifyTest]
    public void ReferencedPattern_MissingMember_IsAnError()
    {
        var source = """
            using ValidationModules.Constraints;

            namespace Sample;

            public class PetPatterns { }

            public record Pet {
                [Pattern(typeof(PetPatterns), "Nope")]
                public string? Sku { get; init; }
            }
            """;

        var result = GeneratorHarness.Run(source, ("PublishAot", "true"));

        Single(result.Diagnostics, d => d.Id == "VM1107")
            .GetMessage()
            .Should()
            .Contain("does not exist");
    }

    // A pattern on a base property is reported where it is declared, not once per derived type.

    private static string SpanText(Diagnostic diagnostic) =>
        diagnostic
            .Location.SourceTree!.GetText(
                TestContext.Current?.CancellationToken ?? CancellationToken.None
            )
            .ToString(diagnostic.Location.SourceSpan);

    [VerifyTest]
    public void InlinePattern_OnABaseProperty_IsReportedOnceWhereItIsDeclared()
    {
        var result = GeneratorHarness.Run(
            """
            using ValidationModules.Constraints;

            namespace Sample;

            public class Base { [Pattern("^[a-z]+$")] public string? Code { get; init; } }
            public class A : Base { [Required] public string? X { get; init; } }
            public class B : Base { [Required] public string? Y { get; init; } }
            """,
            ("ValidationModules_PatternPolicy", "Warn")
        );

        SpanText(Single(result.Diagnostics, d => d.Id == "VM1301")).Should().Be("Code");

        // Warn keeps the constraint in the validators that read it quietly.
        result
            .Sources["Sample.AValidator.g.cs"]
            .Should()
            .Contain("new global::System.Text.RegularExpressions.Regex(");
        result
            .Sources["Sample.BValidator.g.cs"]
            .Should()
            .Contain("new global::System.Text.RegularExpressions.Regex(");
    }

    [VerifyTest]
    public void InlinePattern_OnAHiddenBaseProperty_IsReportedOnceWhereItIsDeclared()
    {
        var result = GeneratorHarness.Run(
            """
            using ValidationModules.Constraints;

            namespace Sample;

            public class Base { [Pattern("^[a-z]+$")] public string? Code { get; init; } }
            public class A : Base { public new string? Code { get; init; } }
            """,
            ("ValidationModules_PatternPolicy", "Warn")
        );

        Single(result.Diagnostics, d => d.Id == "VM1301");
        Single(result.Diagnostics, d => d.Id == "VM1009");
    }

    /// <summary>
    /// A base from a referenced assembly is the exception. Its own build may have allowed the inline
    /// form, and nothing else in this compilation reports it. Under Error its check is dropped, so
    /// staying quiet would drop it without a word.
    /// </summary>
    [VerifyTest]
    public void InlinePattern_OnABaseFromAReferencedAssembly_IsStillReported()
    {
        var result = GeneratorHarness.RunWithReference(
            """
            using ValidationModules.Constraints;

            namespace Shared;

            public class Base { [Pattern("^[a-z]+$")] public string? Code { get; init; } }
            """,
            """
            using ValidationModules.Constraints;

            namespace Sample;

            public class A : Shared.Base { [Required] public string? X { get; init; } }
            """,
            buildProperties: ("PublishAot", "true")
        );

        Single(result.Diagnostics, d => d.Id == "VM1301")
            .Severity.Should()
            .Be(DiagnosticSeverity.Error);
    }

    /// <summary>
    /// The same exception for VM1107. An internal regex member is usable in its own assembly and is
    /// not visible here, so the check is dropped, and a quiet read would drop it without a word.
    /// </summary>
    [VerifyTest]
    public void UnusableReferencedPattern_OnABaseFromAReferencedAssembly_IsStillReported()
    {
        var result = GeneratorHarness.RunWithReference(
            """
            using System.Text.RegularExpressions;
            using ValidationModules.Constraints;

            namespace Shared;

            public static class Patterns { internal static Regex Code() => new Regex("^[a-z]+$"); }

            public class Base { [Pattern(typeof(Patterns), nameof(Patterns.Code))] public string? Code { get; init; } }
            """,
            """
            using ValidationModules.Constraints;

            namespace Sample;

            public class A : Shared.Base { [Required] public string? X { get; init; } }
            """
        );

        Single(result.Diagnostics, d => d.Id == "VM1107")
            .Severity.Should()
            .Be(DiagnosticSeverity.Error);
    }

    [VerifyTest]
    public void UnusableReferencedPattern_OnABaseProperty_IsReportedOnceWhereItIsDeclared()
    {
        var result = GeneratorHarness.Run(
            """
            using System.Text.RegularExpressions;
            using ValidationModules.Constraints;

            namespace Sample;

            public static class Patterns { private static Regex Hidden() => null!; }

            public class Base { [Pattern(typeof(Patterns), "Hidden")] public string? Code { get; init; } }
            public class A : Base { [Required] public string? X { get; init; } }
            public class B : Base { [Required] public string? Y { get; init; } }
            """
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM1107");

        diagnostic
            .GetMessage()
            .Should()
            .Be(
                "'Sample.Patterns.Hidden' is not accessible, so the pattern on 'Code' cannot be emitted"
            );
        SpanText(diagnostic).Should().Be("Code");
    }

    // MatchTimeoutMilliseconds - the attribute's only ReDoS mitigation.

    [VerifyTest]
    public void MatchTimeout_IsPassedToTheEmittedRegex()
    {
        // The property was public, documented, and had exactly one occurrence in src/ - its own
        // declaration. A catastrophic pattern ran to completion however it was set.
        var result = GeneratorHarness.Run(
            """
            using ValidationModules.Constraints;

            namespace Sample;

            public record Pet {
                [Pattern("^(a+)+$", MatchTimeoutMilliseconds = 250)]
                public string? Sku { get; init; }
            }
            """
        );

        var emitted = result.Sources["Sample.PetValidator.g.cs"];

        emitted.Should().Contain("TimeSpan.FromMilliseconds(250)");
    }

    [VerifyTest]
    public void NoMatchTimeout_KeepsTheSingleArgumentConstructor()
    {
        // An unset timeout means none, and the single-argument form is load-bearing: it is the only
        // constructor that lets ILC remove the RegexOptions.NonBacktracking engine, measured at
        // 486 KB. Honouring the timeout must not cost that where nobody asked for one.
        var result = GeneratorHarness.Run(InlinePattern);

        var emitted = result.Sources["Sample.PetValidator.g.cs"];

        emitted.Should().Contain("new global::System.Text.RegularExpressions.Regex(");
        emitted.Should().NotContain("TimeSpan");
    }

    [VerifyTest]
    [Row("0")]
    [Row("-2")]
    [Row("-2147483648")]
    [Row("2147483647")]
    public void MatchTimeout_TheRegexConstructorRejects_IsVM1304AndIgnored(string timeout)
    {
        // Passed on, the value would throw from the validator's static Regex field when the type
        // initializes, and every validation of the type would fail with it. Zero counts, because
        // leaving the property unset is how to ask for no timeout.
        var result = GeneratorHarness.Run(InlinePatternWithTimeout(timeout));

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM1304");
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Warning);
        diagnostic
            .GetMessage()
            .Should()
            .Contain($"[Pattern] on 'Sku' sets 'MatchTimeoutMilliseconds = {timeout}'");
        diagnostic.GetMessage().Should().Contain("or remove it for no timeout");
        result.Sources["Sample.PetValidator.g.cs"].Should().NotContain("TimeSpan");
    }

    [VerifyTest]
    [Row("-1")]
    [Row("1")]
    [Row("2147483646")]
    public void MatchTimeout_TheRegexConstructorAccepts_IsNotReported(string timeout)
    {
        // -1 is Regex.InfiniteMatchTimeout in milliseconds, and 2147483646 is the longest timeout
        // the constructor takes.
        var result = GeneratorHarness.Run(InlinePatternWithTimeout(timeout));

        result.Diagnostics.Where(d => d.Id == "VM1304").Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void RegularExpression_WithoutATimeout_UsesTheDataAnnotationsDefault()
    {
        // RegularExpressionAttribute's constructor sets MatchTimeoutInMilliseconds to 2000, so a
        // model moved from DataAnnotations keeps that protection.
        var emitted = GeneratorHarness.Run(RegularExpressionModel).Sources[
            "Sample.FormValidator.g.cs"
        ];

        emitted.Should().Contain("TimeSpan.FromMilliseconds(2000)");
    }

    [VerifyTest]
    public void RegularExpression_MatchTimeout_IsPassedToTheEmittedRegex()
    {
        var emitted = GeneratorHarness
            .Run(RegularExpressionWith("MatchTimeoutInMilliseconds = 150"))
            .Sources["Sample.FormValidator.g.cs"];

        emitted.Should().Contain("TimeSpan.FromMilliseconds(150)");
    }

    [VerifyTest]
    public void RegularExpression_MinusOneTimeout_KeepsTheSingleArgumentConstructor()
    {
        // DataAnnotations builds the Regex from the pattern alone when the timeout is -1.
        var result = GeneratorHarness.Run(RegularExpressionWith("MatchTimeoutInMilliseconds = -1"));

        result.Diagnostics.Where(d => d.Id == "VM1304").Should().BeEmpty();
        result.Sources["Sample.FormValidator.g.cs"].Should().NotContain("TimeSpan");
    }

    [VerifyTest]
    [Row("0")]
    [Row("-5")]
    public void RegularExpression_TimeoutTheRegexConstructorRejects_IsVM1304AndKeepsTheDefault(
        string timeout
    )
    {
        // RegularExpressionAttribute.IsValid throws on these values, so the model never validated
        // under DataAnnotations either.
        var result = GeneratorHarness.Run(
            RegularExpressionWith($"MatchTimeoutInMilliseconds = {timeout}")
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM1304");
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Warning);
        diagnostic
            .GetMessage()
            .Should()
            .Contain(
                $"[RegularExpression] on 'Code' sets 'MatchTimeoutInMilliseconds = {timeout}'"
            );
        diagnostic.GetMessage().Should().Contain("or -1 for no timeout");
        result
            .Sources["Sample.FormValidator.g.cs"]
            .Should()
            .Contain("TimeSpan.FromMilliseconds(2000)");
    }

    private static string InlinePatternWithTimeout(string timeout) =>
        $$"""
            using ValidationModules.Constraints;

            namespace Sample;

            public record Pet {
                [Pattern("^[A-Z]{3}$", MatchTimeoutMilliseconds = {{timeout}})]
                public string? Sku { get; init; }
            }
            """;

    private static string InlinePatternWith(string setting) =>
        $$"""
            using System.Text.RegularExpressions;
            using ValidationModules.Constraints;

            namespace Sample;

            public record Pet {
                [Pattern("^[A-Z]{3}$", {{setting}})]
                public string? Sku { get; init; }
            }
            """;

    private static string RegularExpressionWith(string setting) =>
        $$"""
            namespace Sample;

            public record Form {
                [System.ComponentModel.DataAnnotations.RegularExpression("[A-Z]{3}", {{setting}})]
                public string? Code { get; init; }
            }
            """;
}
