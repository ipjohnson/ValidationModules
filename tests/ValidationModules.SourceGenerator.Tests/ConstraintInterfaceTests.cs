using Microsoft.CodeAnalysis;

namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// <c>IConstraintFor&lt;T&gt;</c>: the instance shape of a custom constraint. The claims under test
/// are the feature: one instance hoisted into a static field and called directly, the interface
/// only in the way when the class left a member to it, <c>[PerValidationInstance]</c> trading the
/// field for a per-check construction that VM1603 prices, and every wrong shape caught at build
/// time as VM1602.
/// </summary>
public partial class ConstraintInterfaceTests
{
    private const string SkuCheckAttribute = """
        using System;
        using ValidationModules;

        namespace Sample;

        public sealed class SkuCheckAttribute : Attribute, IConstraintFor<string> {
            public bool IsValid(string value) => value.StartsWith("SKU-", StringComparison.Ordinal);

            public ValidationFlow Validate(ref ValidationContext context, string value, string field) =>
                IsValid(value) ? ValidationFlow.Continue : context.Report(field, "sku", "not a sku");
        }
        """;

    [VerifyTest]
    public void InterfaceConstraint_HoistsOneInstanceAndCallsItDirectly()
    {
        var result = GeneratorHarness.Run(
            SkuCheckAttribute
                + """

                public record Product {
                    [SkuCheck]
                    public string? Code { get; init; }
                }
                """
        );

        result.Diagnostics.Should().BeEmpty();

        var emitted = result.Sources["Sample.ProductValidator.g.cs"];

        // The field is typed as the attribute class, so both calls bind on it directly - no
        // interface dispatch anywhere the author implemented implicitly.
        emitted
            .Should()
            .Contain(
                "private static readonly global::Sample.SkuCheckAttribute CodeConstraint0 = new global::Sample.SkuCheckAttribute();"
            );

        // Null skips, like every structural constraint - the interface's contract says null
        // never arrives.
        emitted
            .Should()
            .Contain(
                "value.Code is not null && CodeConstraint0.Validate(ref ctx, value.Code, \"code\").ShouldStop"
            );
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void InterfaceConstraint_DefaultValidate_GoesThroughTheInterface()
    {
        // Only IsValid is implemented; Validate is the interface's default implementation, which
        // no method on the class can bind - so that one call casts, and IsValid stays direct.
        var result = GeneratorHarness.Run(
            """
            using System;
            using ValidationModules;

            namespace Sample;

            public sealed class BareSkuAttribute : Attribute, IConstraintFor<string> {
                public bool IsValid(string value) => value.StartsWith("SKU-", StringComparison.Ordinal);
            }

            public record Product {
                [BareSku]
                public string? Code { get; init; }
            }
            """
        );

        result.Diagnostics.Should().BeEmpty();

        var emitted = result.Sources["Sample.ProductValidator.g.cs"];

        emitted
            .Should()
            .Contain(
                "((global::ValidationModules.IConstraintFor<string>)CodeConstraint0).Validate(ref ctx, value.Code, \"code\")"
            );
        emitted.Should().Contain("!CodeConstraint0.IsValid(value.Code)");
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void InterfaceConstraint_ConstructorArgumentsRideIntoTheConstruction()
    {
        var result = GeneratorHarness.Run(
            """
            using System;
            using ValidationModules;

            namespace Sample;

            public sealed class OneOfAttribute : Attribute, IConstraintFor<string> {
                private readonly string[] _allowed;

                public OneOfAttribute(params string[] allowed) { _allowed = allowed; }

                public bool IsValid(string value) => Array.IndexOf(_allowed, value) >= 0;

                public ValidationFlow Validate(ref ValidationContext context, string value, string field) =>
                    IsValid(value) ? ValidationFlow.Continue : context.ReportCustom(field);
            }

            public record Product {
                [OneOf("email", "sms")]
                public string? Channel { get; init; }
            }
            """
        );

        result.Diagnostics.Should().BeEmpty();

        // Built once from the declaration's constants - the state the constructor computes from
        // them is the reason to choose this shape over a static check.
        result
            .Sources["Sample.ProductValidator.g.cs"]
            .Should()
            .Contain("= new global::Sample.OneOfAttribute(new string[] { \"email\", \"sms\" });");
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void InterfaceConstraint_NullableValueTypeMember_IsGuardedAndUnwrapped()
    {
        var result = GeneratorHarness.Run(
            """
            using System;
            using ValidationModules;

            namespace Sample;

            public sealed class EvenAttribute : Attribute, IConstraintFor<int> {
                public bool IsValid(int value) => value % 2 == 0;

                public ValidationFlow Validate(ref ValidationContext context, int value, string field) =>
                    IsValid(value) ? ValidationFlow.Continue : context.ReportCustom(field);
            }

            public record Product {
                [Even]
                public int? Count { get; init; }
            }
            """
        );

        result.Diagnostics.Should().BeEmpty();

        // An int? member matches IConstraintFor<int>: the guard skips null and the call unwraps,
        // so the author's check reads the value type it declared, unboxed.
        result
            .Sources["Sample.ProductValidator.g.cs"]
            .Should()
            .Contain(
                "value.Count is not null && CountConstraint0.Validate(ref ctx, value.Count.Value, \"count\").ShouldStop"
            );
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    [Row("ImmutableArray<string>", "!value.Tags.IsDefault", "value.Tags")]
    [Row("ImmutableArray<string>?", "value.Tags is { IsDefault: false }", "value.Tags.Value")]
    public void InterfaceConstraint_ImmutableArrayMember_SkipsADefaultValue(
        string type,
        string present,
        string value
    )
    {
        var result = GeneratorHarness.Run(
            $$"""
            using System;
            using System.Collections.Immutable;
            using ValidationModules;

            namespace Sample;

            public sealed class NonEmptyAttribute : Attribute, IConstraintFor<ImmutableArray<string>> {
                public bool IsValid(ImmutableArray<string> value) => value.Length > 0;

                public ValidationFlow Validate(ref ValidationContext context, ImmutableArray<string> value, string field) =>
                    IsValid(value) ? ValidationFlow.Continue : context.ReportCustom(field);
            }

            public record Product {
                [NonEmpty]
                public {{type}} Tags { get; init; }
            }
            """
        );

        var emitted = result.Sources["Sample.ProductValidator.g.cs"];
        var fastPath = emitted.Substring(emitted.IndexOf("public bool IsValid"));

        // A default ImmutableArray is missing, as null is, so it never reaches the author's check,
        // whether or not a nullable holds it.
        result.CompilationErrors.Should().BeEmpty();
        emitted
            .Should()
            .Contain(
                $"{present} && TagsConstraint0.Validate(ref ctx, {value}, \"tags\").ShouldStop"
            );
        fastPath.Should().Contain($"{present} && !TagsConstraint0.IsValid({value})");
    }

    [VerifyTest]
    public void InterfaceConstraint_ParticipatesInTheBooleanFastPath()
    {
        var result = GeneratorHarness.Run(
            SkuCheckAttribute
                + """

                public record Product {
                    [SkuCheck]
                    public string? Code { get; init; }
                }
                """
        );

        var emitted = result.Sources["Sample.ProductValidator.g.cs"];
        var fastPath = emitted.Substring(emitted.IndexOf("public bool IsValid"));

        // IsValid exists on the interface precisely so this path survives: the verdict without a
        // collector, through the same hoisted instance.
        fastPath
            .Should()
            .Contain("value.Code is not null && !CodeConstraint0.IsValid(value.Code)");
    }

    [VerifyTest]
    public void InterfaceConstraint_PerValidationInstance_ConstructsAtTheCheckAndSaysSo()
    {
        var result = GeneratorHarness.Run(
            """
            using System;
            using ValidationModules;
            using ValidationModules.Constraints;

            namespace Sample;

            [PerValidationInstance]
            public sealed class StampAttribute : Attribute, IConstraintFor<string> {
                public bool IsValid(string value) => value.Length > 0;

                public ValidationFlow Validate(ref ValidationContext context, string value, string field) =>
                    IsValid(value) ? ValidationFlow.Continue : context.ReportCustom(field);
            }

            public record Product {
                [Stamp]
                public string? Code { get; init; }
            }
            """
        );

        var emitted = result.Sources["Sample.ProductValidator.g.cs"];

        // No shared field; the construction happens where the check does, on both paths - and the
        // cost is stated as an Info at the site that pays it.
        emitted.Should().NotContain("private static readonly global::Sample.StampAttribute");
        emitted
            .Should()
            .Contain("new global::Sample.StampAttribute().Validate(ref ctx, value.Code, \"code\")");
        emitted.Should().Contain("!new global::Sample.StampAttribute().IsValid(value.Code)");

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM1603");

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Info);
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void InterfaceConstraint_TheConstraintBaseKnobsWork()
    {
        // Deriving from ValidationConstraintAttribute is optional; when the author does, When and
        // Unless weave as generator-enforced conditions, and Code and Message ride into the
        // instance for the default Validate to honour.
        var result = GeneratorHarness.Run(
            """
            using System;
            using ValidationModules;
            using ValidationModules.Constraints;

            namespace Sample;

            public sealed class TierAttribute : ValidationConstraintAttribute, IConstraintFor<string> {
                public bool IsValid(string value) => value is "basic" or "pro";
            }

            public record Product {
                public bool IsCatalogued { get; init; }

                [Tier(Code = "tier", Message = "{field} is not a tier", When = nameof(IsCatalogued))]
                public string? Tier { get; init; }
            }
            """
        );

        result.Diagnostics.Should().BeEmpty();

        var emitted = result.Sources["Sample.ProductValidator.g.cs"];

        // The condition hoists into a local exactly as it does for a built-in; the knobs land in
        // the construction, where the instance - not the emitter - reads them.
        emitted.Should().Contain("var c0 = value.IsCatalogued;");
        emitted.Should().Contain("c0 && value.Tier is not null &&");
        emitted.Should().Contain("Code = \"tier\", Message = \"{field} is not a tier\"");
        result.CompilationErrors.Should().BeEmpty();
    }

    /// <summary>
    /// ValidationModules_CodeNamespace reaches a Code declared on an IConstraintFor&lt;T&gt;
    /// attribute, as it reaches every other attribute shape's. The instance reports its own Code,
    /// so the prefix is written into the construction.
    /// </summary>
    [VerifyTest]
    public void InterfaceConstraint_TheCodeNamespacePrefixesTheDeclaredCode()
    {
        var result = GeneratorHarness.Run(
            """
            using ValidationModules;
            using ValidationModules.Constraints;

            namespace Sample;

            public sealed class EvenAttribute : ValidationConstraintAttribute, IConstraintFor<int> {
                public bool IsValid(int value) => value % 2 == 0;
            }

            public record Batch {
                [Even(Code = "pair", Message = "{field} must come in pairs.")]
                public int Size { get; init; }
            }
            """,
            ("ValidationModules_CodeNamespace", "shop")
        );

        result
            .Sources["Sample.BatchValidator.g.cs"]
            .Should()
            .Contain(
                "new global::Sample.EvenAttribute() { Code = \"shop.pair\", Message = \"{field} must come in pairs.\" }"
            );
        result.CompilationErrors.Should().BeEmpty();
    }

    /// <summary>
    /// Code is the base knob only on ValidationConstraintAttribute. A plain Attribute implementer's
    /// own property of that name is the author's, and keeps the value it was given.
    /// </summary>
    [VerifyTest]
    public void InterfaceConstraint_APlainAttributesOwnCode_IsNotPrefixed()
    {
        var result = GeneratorHarness.Run(
            """
            using System;
            using ValidationModules;

            namespace Sample;

            public sealed class RegionAttribute : Attribute, IConstraintFor<string> {
                public string? Code { get; init; }

                public bool IsValid(string value) => value == Code;
            }

            public record Shipment {
                [Region(Code = "eu")]
                public string? Region { get; init; }
            }
            """,
            ("ValidationModules_CodeNamespace", "shop")
        );

        result
            .Sources["Sample.ShipmentValidator.g.cs"]
            .Should()
            .Contain("new global::Sample.RegionAttribute() { Code = \"eu\" }");
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void InterfaceConstraint_WinsOverAValidationAttributeBase()
    {
        // One class, both worlds: under MVC and TryValidateObject it is a ValidationAttribute;
        // here the interface takes precedence and nothing goes through the bridge - no context,
        // no box, no VM2002.
        var result = GeneratorHarness.Run(
            """
            using System;
            using System.ComponentModel.DataAnnotations;
            using ValidationModules;

            namespace Sample;

            public sealed class SkuAttribute : ValidationAttribute, IConstraintFor<string> {
                public bool IsValid(string value) => value.StartsWith("SKU-", StringComparison.Ordinal);

                public override bool IsValid(object? value) => value is not string text || IsValid(text);

                // Qualified because this file imports both namespaces, and DataAnnotations has a
                // ValidationContext of its own - the CS0104 the Constraints namespace exists to
                // avoid, hit here from the other side.
                public ValidationFlow Validate(
                    ref ValidationModules.ValidationContext context, string value, string field) =>
                    IsValid(value) ? ValidationFlow.Continue : context.ReportCustom(field);
            }

            public record Product {
                [Sku]
                public string? Code { get; init; }
            }
            """
        );

        result.Diagnostics.Should().BeEmpty();

        var emitted = result.Sources["Sample.ProductValidator.g.cs"];

        emitted.Should().Contain("CodeConstraint0.Validate(ref ctx, value.Code, \"code\")");
        emitted.Should().NotContain("DataAnnotationsSupport");
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void InterfaceConstraint_ExactInstantiationBeatsAssignableOnes()
    {
        // Implements both the member's own type and object; the member's own type runs. The cast
        // in the emitted call is where the choice is visible.
        var result = GeneratorHarness.Run(
            """
            using System;
            using ValidationModules;

            namespace Sample;

            public sealed class WideAttribute : Attribute, IConstraintFor<string>, IConstraintFor<object> {
                public bool IsValid(string value) => value.Length > 0;

                bool IConstraintFor<object>.IsValid(object value) => true;
            }

            public record Product {
                [Wide]
                public string? Code { get; init; }
            }
            """
        );

        result.Diagnostics.Should().BeEmpty();
        result
            .Sources["Sample.ProductValidator.g.cs"]
            .Should()
            .Contain(
                "((global::ValidationModules.IConstraintFor<string>)CodeConstraint0).Validate"
            );
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void InterfaceConstraint_AUniqueAssignableInstantiation_Matches()
    {
        // No exact instantiation, one the member converts to: an IComparable check runs against a
        // string member, the way AcceptsMember already reads a static check's first parameter.
        var result = GeneratorHarness.Run(
            """
            using System;
            using ValidationModules;

            namespace Sample;

            public sealed class OrderedAttribute : Attribute, IConstraintFor<IComparable> {
                public bool IsValid(IComparable value) => true;

                public ValidationFlow Validate(ref ValidationContext context, IComparable value, string field) =>
                    ValidationFlow.Continue;
            }

            public record Product {
                [Ordered]
                public string? Code { get; init; }
            }
            """
        );

        result.Diagnostics.Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void InterfaceConstraint_OnABaseProperty_ReachesTheDerivedValidator()
    {
        var result = GeneratorHarness.Run(
            SkuCheckAttribute
                + """

                public abstract record Item {
                    [SkuCheck]
                    public string? Code { get; init; }
                }

                public record Product : Item;
                """
        );

        result
            .Sources["Sample.ProductValidator.g.cs"]
            .Should()
            .Contain("CodeConstraint0.Validate(ref ctx, value.Code, \"code\")");
    }

    [VerifyTest]
    public void InterfaceConstraint_OnARecordParameter_IsVM1008LikeAnyConstraint()
    {
        var result = GeneratorHarness.Run(
            SkuCheckAttribute
                + """

                public record Product([SkuCheck] string? Code);
                """
        );

        Single(result.Diagnostics, d => d.Id == "VM1008");
    }

    // VM1602 — every wrong shape is a build error naming the fix.

    [VerifyTest]
    public void InterfaceConstraint_NoInstantiationFitsTheMember_IsVM1602()
    {
        var result = GeneratorHarness.Run(
            """
            using System;
            using ValidationModules;

            namespace Sample;

            public sealed class EvenAttribute : Attribute, IConstraintFor<int> {
                public bool IsValid(int value) => value % 2 == 0;
            }

            public record Product {
                [Even]
                public string? Code { get; init; }
            }
            """
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM1602");

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Error);
        diagnostic.GetMessage().Should().Contain("none of those accepts");
        diagnostic.GetMessage().Should().Contain("IConstraintFor<int>");
    }

    [VerifyTest]
    public void InterfaceConstraint_AmbiguousInstantiations_IsVM1602()
    {
        // string is both an object and an IComparable, and implements neither instantiation
        // exactly - refusing beats picking one and silently running the other author's intent.
        var result = GeneratorHarness.Run(
            """
            using System;
            using ValidationModules;

            namespace Sample;

            public sealed class LooseAttribute : Attribute, IConstraintFor<object>, IConstraintFor<IComparable> {
                bool IConstraintFor<object>.IsValid(object value) => true;

                bool IConstraintFor<IComparable>.IsValid(IComparable value) => true;
            }

            public record Product {
                [Loose]
                public string? Code { get; init; }
            }
            """
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM1602");

        diagnostic.GetMessage().Should().Contain("more than one implemented instantiation");
        diagnostic.GetMessage().Should().Contain("implement IConstraintFor<string>");
    }

    [VerifyTest]
    public void InterfaceConstraint_MixedWithTheStaticShape_IsVM1602()
    {
        var result = GeneratorHarness.Run(
            """
            using System;
            using ValidationModules;
            using ValidationModules.Constraints;

            namespace Sample;

            public sealed class TornAttribute : CustomConstraintAttribute, IConstraintFor<string> {
                public bool IsValid(string value) => true;
            }

            public record Product {
                [Torn]
                public string? Code { get; init; }
            }
            """
        );

        Single(result.Diagnostics, d => d.Id == "VM1602").GetMessage().Should().Contain("pick one");
    }

    [VerifyTest]
    public void InterfaceConstraint_AGenericAttributeClass_IsVM1602()
    {
        var result = GeneratorHarness.Run(
            """
            using System;
            using ValidationModules;

            namespace Sample;

            public sealed class TypedAttribute<T> : Attribute, IConstraintFor<string> {
                public bool IsValid(string value) => true;
            }

            public record Product {
                [Typed<int>]
                public string? Code { get; init; }
            }
            """
        );

        Single(result.Diagnostics, d => d.Id == "VM1602")
            .GetMessage()
            .Should()
            .Contain("generic attribute class");
    }
}
