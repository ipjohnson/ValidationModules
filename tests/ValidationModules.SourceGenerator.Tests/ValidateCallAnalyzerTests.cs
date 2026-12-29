using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// VM5003 — <c>.Validate&lt;T&gt;()</c> naming a type this compilation declares and generates no
/// validator for, reported where the call was written rather than when the endpoint is built.
/// </summary>
/// <remarks>
/// The analyzer matches the extension by name and namespace, so these tests declare the shape
/// themselves instead of referencing ASP.NET Core - only the genuine package declares
/// <c>Microsoft.AspNetCore.Builder.ValidationModulesEndpointExtensions</c>.
/// </remarks>
public partial class ValidateCallAnalyzerTests
{
    private const string EndpointShape = """
        namespace Microsoft.AspNetCore.Builder {
            public sealed class RouteHandlerBuilder { }

            public static class ValidationModulesEndpointExtensions {
                public static RouteHandlerBuilder Validate<T>(this RouteHandlerBuilder builder, int? statusCode = null)
                    => builder;
            }
        }
        """;

    private static ImmutableArray<Diagnostic> Analyze(
        string source,
        params (string Key, string Value)[] buildProperties
    )
    {
        var compilation = CSharpCompilation.Create(
            "AnalyzerTests",
            new[] { CSharpSyntaxTree.ParseText(source), CSharpSyntaxTree.ParseText(EndpointShape) },
            GeneratorHarness.ReferencesIncluding(),
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable
            )
        );

        var diagnostics = compilation
            .WithAnalyzers(
                ImmutableArray.Create<DiagnosticAnalyzer>(new ValidateCallAnalyzer()),
                new AnalyzerOptions(
                    ImmutableArray<AdditionalText>.Empty,
                    new GeneratorHarness.OptionsProvider(buildProperties)
                )
            )
            .GetAnalyzerDiagnosticsAsync()
            .GetAwaiter()
            .GetResult();

        GeneratorHarness.TrackDiagnostics(diagnostics);
        return diagnostics;
    }

    private const string Usings = """
        using System.Collections.Generic;
        using Microsoft.AspNetCore.Builder;
        using ValidationModules;
        using ValidationModules.Constraints;

        namespace Sample;
        """;

    [VerifyTest]
    public void ARulelessDeclaredType_IsVM5003()
    {
        var diagnostics = Analyze(
            Usings
                + """

                public sealed record Coupon {
                    public string? Code { get; init; }
                }

                public static class Wiring {
                    public static void Map(RouteHandlerBuilder builder) => builder.Validate<Coupon>();
                }
                """
        );

        var diagnostic = Single(diagnostics, d => d.Id == "VM5003");

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Warning);
        diagnostic.GetMessage().Should().Contain("Coupon");

        // The filter factory checks when the endpoint is built, which is not application startup:
        // a default application builds its endpoints on the first request.
        diagnostic.GetMessage().Should().Contain("when the endpoint is built");
        diagnostic.GetMessage().Should().NotContain("startup");
    }

    private const string DataAnnotationsOnlyProduct = """

        public sealed record Product {
            [System.ComponentModel.DataAnnotations.Required] public string? Name { get; init; }
        }

        public static class Wiring {
            public static void Map(RouteHandlerBuilder builder) => builder.Validate<Product>();
        }
        """;

    [VerifyTest]
    [Row("Ignore")]
    [Row("ignore")]
    [Row(" Ignore ")]
    public void ADataAnnotationsOnlyType_UnderIgnore_IsVM5003(string setting)
    {
        // Under Ignore the generator emits no validator for Product, so the endpoint fails on its
        // first request. The analyzer has to read the same setting the same way to say so.
        var diagnostics = Analyze(
            Usings + DataAnnotationsOnlyProduct,
            ("ValidationModules_DataAnnotations", setting)
        );

        Single(diagnostics, d => d.Id == "VM5003").GetMessage().Should().Contain("Product");
    }

    [VerifyTest]
    public void ADataAnnotationsOnlyType_WhenDataAnnotationsCompile_IsSilent()
    {
        var diagnostics = Analyze(Usings + DataAnnotationsOnlyProduct);

        diagnostics.Where(d => d.Id == "VM5003").Should().BeEmpty();
    }

    [VerifyTest]
    public void ATypeWhoseOnlyAttributeIsDisplay_IsVM5003()
    {
        // [Display] labels a property and produces no check, so the type gets no validator.
        var diagnostics = Analyze(
            Usings
                + """

                public sealed record Coupon {
                    [System.ComponentModel.DataAnnotations.Display(Name = "Coupon code")]
                    public string? Code { get; init; }
                }

                public static class Wiring {
                    public static void Map(RouteHandlerBuilder builder) => builder.Validate<Coupon>();
                }
                """
        );

        Single(diagnostics, d => d.Id == "VM5003");
    }

    [VerifyTest]
    public void AListOfARulelessDeclaredType_IsVM5003AtTheElement()
    {
        var diagnostics = Analyze(
            Usings
                + """

                public sealed record Coupon {
                    public string? Code { get; init; }
                }

                public static class Wiring {
                    public static void Map(RouteHandlerBuilder builder) => builder.Validate<List<Coupon>>();
                }
                """
        );

        Single(diagnostics, d => d.Id == "VM5003").GetMessage().Should().Contain("Coupon");
    }

    [VerifyTest]
    public void ATypeWhoseOnlyRuleIsAClassLevelValidationAttribute_IsSilent()
    {
        // The generator gives it a validator that runs the attribute, as
        // Validator.TryValidateObject would, so there is nothing for the endpoint to miss.
        var diagnostics = Analyze(
            Usings
                + """

                [System.AttributeUsage(System.AttributeTargets.Class)]
                public sealed class NonEmptyCartAttribute : System.ComponentModel.DataAnnotations.ValidationAttribute {
                    public override bool IsValid(object? value) => true;
                }

                [NonEmptyCart]
                public abstract class CartBase { }

                public sealed class Cart : CartBase {
                    public string? Code { get; init; }
                }

                public static class Wiring {
                    public static void Map(RouteHandlerBuilder builder) => builder.Validate<Cart>();
                }
                """
        );

        diagnostics.Where(d => d.Id == "VM5003").Should().BeEmpty();
    }

    [VerifyTest]
    public void AConstrainedType_AndItsListAndArray_AreSilent()
    {
        var diagnostics = Analyze(
            Usings
                + """

                public sealed record Order {
                    [Required] public string? Reference { get; init; }
                }

                public static class Wiring {
                    public static void Map(RouteHandlerBuilder builder) {
                        builder.Validate<Order>();
                        builder.Validate<List<Order>>();
                        builder.Validate<Order[]>();
                    }
                }
                """
        );

        diagnostics.Where(d => d.Id == "VM5003").Should().BeEmpty();
    }

    [VerifyTest]
    public void ARulesClassTarget_IsSilent()
    {
        // The compilation-wide half: the type carries nothing, and its rules live elsewhere.
        var diagnostics = Analyze(
            Usings
                + """

                public sealed record Coupon {
                    public string? Code { get; init; }
                }

                public sealed class CouponRules : IValidationRulesFor<Coupon> {
                    public static void Describe(ValidationRules<Coupon> rules, Coupon x) {
                        rules.Require(x.Code);
                    }
                }

                public static class Wiring {
                    public static void Map(RouteHandlerBuilder builder) => builder.Validate<Coupon>();
                }
                """
        );

        diagnostics.Where(d => d.Id == "VM5003").Should().BeEmpty();
    }

    [VerifyTest]
    public void AHandWrittenValidatorTarget_IsSilent()
    {
        // A hand-registered IValidatorFor<T> satisfies the startup check, so the analyzer must
        // not be louder than the check it fronts.
        var diagnostics = Analyze(
            Usings
                + """

                public sealed record Coupon {
                    public string? Code { get; init; }
                }

                public sealed class CouponValidator : IValidatorFor<Coupon> {
                    public ValidationFlow Validate(ref ValidationContext context, Coupon value) =>
                        ValidationFlow.Continue;
                }

                public static class Wiring {
                    public static void Map(RouteHandlerBuilder builder) => builder.Validate<Coupon>();
                }
                """
        );

        diagnostics.Where(d => d.Id == "VM5003").Should().BeEmpty();
    }

    [VerifyTest]
    public void ATypeFromAnotherAssembly_IsSilent()
    {
        // The cross-assembly caution VM1501 set: a metadata type may carry a validator generated
        // over there, so the startup check owns it.
        var diagnostics = Analyze(
            Usings
                + """

                public static class Wiring {
                    public static void Map(RouteHandlerBuilder builder) =>
                        builder.Validate<System.Text.StringBuilder>();
                }
                """
        );

        diagnostics.Where(d => d.Id == "VM5003").Should().BeEmpty();
    }

    [VerifyTest]
    public void AGenerateValidatorMarkedType_IsSilent()
    {
        var diagnostics = Analyze(
            Usings
                + """

                [GenerateValidator]
                public sealed record Coupon {
                    public string? Code { get; init; }
                }

                public static class Wiring {
                    public static void Map(RouteHandlerBuilder builder) => builder.Validate<Coupon>();
                }
                """
        );

        diagnostics.Where(d => d.Id == "VM5003").Should().BeEmpty();
    }
}
