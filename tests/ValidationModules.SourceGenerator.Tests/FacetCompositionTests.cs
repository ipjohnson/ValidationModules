using Microsoft.CodeAnalysis;

namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// <c>rules.As&lt;TFacet&gt;(x)</c>: validate the subject as one of its facets. One spelling, two
/// bindings - a facet generated in this compilation binds statically; a facet from a referenced
/// assembly resolves every registered <c>IValidatorFor&lt;TFacet&gt;</c> through the pass's
/// services, loudly.
/// </summary>
public partial class FacetCompositionTests
{
    private const string SameCompilation = """
        using ValidationModules;
        using ValidationModules.Constraints;

        namespace Sample;

        [GenerateValidator]
        public interface IAudited {
            [Required] string? CreatedBy { get; }
            [Range(1, 100)] int Version { get; }
        }

        public sealed record Order : IAudited {
            public string? CreatedBy { get; init; }
            public int Version { get; init; }
            public string? Number { get; init; }
        }

        public sealed class OrderRules : IValidationRulesFor<Order> {
            public static void Describe(ValidationRules<Order> rules, Order x) {
                rules.Require(x.Number);
                rules.As<IAudited>(x);
            }
        }
        """;

    [VerifyTest]
    public void ASameCompilationFacet_BindsStaticallyThroughACachedValidator()
    {
        var result = GeneratorHarness.Run(SameCompilation);

        result.CompilationErrors.Should().BeEmpty();
        result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();

        var region = result.Sources["Sample.OrderRules_Rules.g.cs"];

        // Lazily built, cached on the companion, no DI involved - and the path does not push:
        // the facet validates the subject through the same ctx, so its fields report at the
        // current level.
        region
            .Should()
            .Contain("(_facet0 ??= new global::Sample.IAuditedValidator()).Validate(ref ctx, x)");
        region.Should().NotContain("ctx.Push");
        region.Should().NotContain("GetService");
    }

    [VerifyTest]
    public void TheFacetInterfaceItself_GetsAGeneratedValidator()
    {
        // [GenerateValidator] already allows AttributeTargets.Interface; the facet's own validator
        // is what the As binds to.
        var result = GeneratorHarness.Run(SameCompilation);

        result.Sources.Keys.Should().Contain(key => key.Contains("IAuditedValidator"));
    }

    [VerifyTest]
    public void ACrossAssemblyFacet_ResolvesTheClosedServiceAndThrowsNamingTheModule()
    {
        var shared = GeneratorHarness.CompileToReference(
            """
            namespace Shared;

            public interface IAudited {
                string? CreatedBy { get; }
            }
            """,
            "Shared.Contracts"
        );

        var result = GeneratorHarness.Run(
            """
            using Shared;
            using ValidationModules;

            namespace App;

            public sealed record Order : IAudited {
                public string? CreatedBy { get; init; }
            }

            public sealed class OrderRules : IValidationRulesFor<Order> {
                public static void Describe(ValidationRules<Order> rules, Order x) {
                    rules.As<IAudited>(x);
                }
            }
            """,
            "App",
            OutputKind.DynamicallyLinkedLibrary,
            new[] { shared }
        );

        result.CompilationErrors.Should().BeEmpty();

        var region = result.Sources["App.OrderRules_Rules.g.cs"];

        // Statically closed: the facet type is written in source, so the service type is closed at
        // build time - no scanning, no MakeGenericType - and failure is loud, naming the module.
        // Every registration runs, as ValidationRunner<T> runs them, so the set is resolved.
        region
            .Should()
            .Contain(
                "ctx.Services?.GetService(typeof(global::System.Collections.Generic.IEnumerable<global::ValidationModules.IValidatorFor<global::Shared.IAudited>>))"
            );
        region
            .Should()
            .NotContain(
                "GetService(typeof(global::ValidationModules.IValidatorFor<global::Shared.IAudited>))"
            );
        region.Should().Contain("AddSharedContractsValidators()");
        region.Should().Contain("InvalidOperationException");
    }

    [VerifyTest]
    public void ASameCompilationFacetWithNoRules_IsVM3105()
    {
        // A facet declared here with nothing declaring rules for it would make the As a silent
        // no-op, which is the failure this library refuses everywhere else.
        var result = GeneratorHarness.Run(
            """
            using ValidationModules;

            namespace Sample;

            public interface IAudited {
                string? CreatedBy { get; }
            }

            public sealed record Order : IAudited {
                public string? CreatedBy { get; init; }
            }

            public sealed class OrderRules : IValidationRulesFor<Order> {
                public static void Describe(ValidationRules<Order> rules, Order x) {
                    rules.As<IAudited>(x);
                }
            }
            """
        );

        result.Diagnostics.Should().Contain(d => d.Id == "VM3105");
    }

    [VerifyTest]
    public void AFacetWhoseRulesComeFromARulesClass_IsSilent()
    {
        // The facet's rules arrive from another rules class rather than attributes - the pre-scan
        // is what keeps VM3105 from firing on correct code whatever the candidate order.
        var result = GeneratorHarness.Run(
            """
            using ValidationModules;

            namespace Sample;

            public interface IAudited {
                string? CreatedBy { get; }
            }

            public sealed record Order : IAudited {
                public string? CreatedBy { get; init; }
            }

            public sealed class AuditRules : IValidationRulesFor<IAudited> {
                public static void Describe(ValidationRules<IAudited> rules, IAudited x) {
                    rules.Require(x.CreatedBy);
                }
            }

            public sealed class OrderRules : IValidationRulesFor<Order> {
                public static void Describe(ValidationRules<Order> rules, Order x) {
                    rules.As<IAudited>(x);
                }
            }
            """
        );

        result.Diagnostics.Where(d => d.Id == "VM3105").Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
    }

    /// <summary>
    /// A rules class may describe several facets. The pre-scan records every target it implements,
    /// not only the first, so an As over the second one is not accused of having no rules.
    /// </summary>
    [VerifyTest]
    public void AFacetDescribedByAMultiTargetRulesClass_IsSilent()
    {
        var result = GeneratorHarness.Run(
            """
            using ValidationModules;

            namespace Sample;

            public interface IA { string? A { get; } }
            public interface IB { string? B { get; } }

            public sealed class Facets : IValidationRulesFor<IA>, IValidationRulesFor<IB> {
                public static void Describe(ValidationRules<IA> rules, IA x) { rules.Require(x.A); }
                public static void Describe(ValidationRules<IB> rules, IB x) { rules.Require(x.B); }
            }

            public sealed record M : IA, IB {
                public string? A { get; init; }
                public string? B { get; init; }
            }

            public sealed class MRules : IValidationRulesFor<M> {
                public static void Describe(ValidationRules<M> rules, M x) {
                    rules.As<IA>(x);
                    rules.As<IB>(x);
                }
            }
            """
        );

        result.Diagnostics.Where(d => d.Id == "VM3105").Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void TheArgument_MustBeTheSubject()
    {
        // A facet of a child is Nested's territory, where the path pushes.
        var result = GeneratorHarness.Run(
            SameCompilation.Replace("rules.As<IAudited>(x);", "rules.As<IAudited>(new Order());")
        );

        result.Diagnostics.Should().Contain(d => d.Id == "VM3002");
    }

    /// <summary>
    /// A facet is an interface or base type of the subject. The subject's own type would run the
    /// validator the call is in, which calls the same region again until the stack overflows.
    /// </summary>
    [VerifyTest]
    public void TheSubjectsOwnType_IsVM3110AndDoesNotDescend(CancellationToken cancellationToken)
    {
        var result = GeneratorHarness.Run(
            """
            using ValidationModules;

            namespace Sample;

            public record Pet { public string? Name { get; init; } }

            public sealed class PetRules : IValidationRulesFor<Pet> {
                public static void Describe(ValidationRules<Pet> rules, Pet x) {
                    rules.Require(x.Name);
                    rules.As<Pet>(x);
                }
            }
            """
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM3110");

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Error);
        diagnostic
            .GetMessage()
            .Should()
            .Be(
                "As<Pet> names the subject's own type, so the validator for 'Pet' would call itself "
                    + "and never return. Remove the call, because the rules for 'Pet' already run "
                    + "here, or name an interface or base type of 'Pet' instead"
            );
        diagnostic
            .Location.SourceTree!.GetText(cancellationToken)
            .ToString(diagnostic.Location.SourceSpan)
            .Should()
            .Be("rules.As<Pet>(x)");
        result
            .Sources.Values.Where(source => source.Contains("PetValidator()).Validate"))
            .Should()
            .BeEmpty();
    }

    /// <summary>
    /// In a generic fragment, <c>As&lt;T&gt;</c> over the fragment's subject parameter is the
    /// subject's own type in every expansion. It used to be dropped without a word.
    /// </summary>
    [VerifyTest]
    public void AFragmentsAsOverItsSubjectTypeParameter_IsVM3110(
        CancellationToken cancellationToken
    )
    {
        var result = GeneratorHarness.Run(
            AttributedFacet
                .Replace("rules.As<IAudited>(x);", "Auditing.Standard(rules, x);")
                .Replace(
                    "public sealed record Receipt",
                    """
                    public static class Auditing {
                        public static void Standard<T>(ValidationRules<T> rules, T audited)
                            where T : IAudited {
                            rules.As<T>(audited);
                        }
                    }

                    public sealed record Receipt
                    """
                )
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM3110");

        diagnostic.GetMessage().Should().StartWith("As<Invoice> names the subject's own type");
        diagnostic
            .Location.SourceTree!.GetText(cancellationToken)
            .ToString(diagnostic.Location.SourceSpan)
            .Should()
            .Be("rules.As<T>(audited)");
    }

    /// <summary>
    /// The facet is compared after the fragment's type arguments are put in, so a facet passed as
    /// a type argument is validated like one written out.
    /// </summary>
    [VerifyTest]
    public void AFragmentsAsOverAFacetTypeParameter_BindsTheFacet()
    {
        var result = GeneratorHarness.Run(
            SameCompilation
                .Replace("rules.As<IAudited>(x);", "Auditing.Standard<Order, IAudited>(rules, x);")
                .Replace(
                    "public sealed class OrderRules",
                    """
                    public static class Auditing {
                        public static void Standard<T, TFacet>(ValidationRules<T> rules, T audited)
                            where T : TFacet {
                            rules.As<TFacet>(audited);
                        }
                    }

                    public sealed class OrderRules
                    """
                )
        );

        result.CompilationErrors.Should().BeEmpty();
        result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();
        result
            .Sources["Sample.Auditing_Fragments.g.cs"]
            .Should()
            .Contain("new global::Sample.IAuditedValidator()).Validate(ref ctx, audited)");
    }

    [VerifyTest]
    public void AnAsUnderAnIf_IsGuardedLikeAnyIsland()
    {
        var result = GeneratorHarness.Run(
            SameCompilation.Replace(
                "rules.As<IAudited>(x);",
                "if (x.Version > 0) { rules.As<IAudited>(x); }"
            )
        );

        result.CompilationErrors.Should().BeEmpty();
        result
            .Sources["Sample.OrderRules_Rules.g.cs"]
            .Should()
            .Contain("if (x.Version > 0)\n        {");
    }

    /// <summary>
    /// The model from #91: constraint attributes on the facet's properties, and a rules class that
    /// validates the implementer through the facet.
    /// </summary>
    private const string AttributedFacet = """
        using ValidationModules;
        using ValidationModules.Constraints;

        namespace Sample;

        public interface IAudited {
            [Required] string? CreatedBy { get; }
        }

        public sealed record Invoice : IAudited {
            public string? CreatedBy { get; init; }

            [Required] public string? Carrier { get; init; }
        }

        public sealed class InvoiceRules : IValidationRulesFor<Invoice> {
            public static void Describe(ValidationRules<Invoice> rules, Invoice x) {
                rules.As<IAudited>(x);
            }
        }

        public sealed record Receipt : IAudited {
            public string? CreatedBy { get; init; }
        }
        """;

    /// <summary>
    /// The facet's validator checks its attributes when the <c>As</c> runs it, so the implementer's
    /// validator leaves them out. An implementer with no <c>As</c> still takes them.
    /// </summary>
    [VerifyTest]
    public void AnAttributedFacet_IsCheckedByTheFacetAlone()
    {
        var result = GeneratorHarness.Run(AttributedFacet);

        result.CompilationErrors.Should().BeEmpty();

        var invoice = result.Sources["Sample.InvoiceValidator.g.cs"];

        invoice.Should().NotContain("value.CreatedBy");
        invoice.Should().Contain("value.Carrier");
        result.Sources["Sample.IAuditedValidator.g.cs"].Should().Contain("value.CreatedBy");
        result.Sources["Sample.ReceiptValidator.g.cs"].Should().Contain("value.CreatedBy");
    }

    /// <summary>
    /// Only the facet's declarations are handed over. The implementer's own declaration of the same
    /// property keeps its constraints.
    /// </summary>
    [VerifyTest]
    public void TheImplementersOwnDeclaration_KeepsItsConstraints()
    {
        var result = GeneratorHarness.Run(
            """
            using ValidationModules;
            using ValidationModules.Constraints;

            namespace Sample;

            public interface IAudited {
                [Required] string? CreatedBy { get; }
            }

            public sealed record Invoice : IAudited {
                [StringLength(Max = 3)] public string? CreatedBy { get; init; }
            }

            public sealed class InvoiceRules : IValidationRulesFor<Invoice> {
                public static void Describe(ValidationRules<Invoice> rules, Invoice x) {
                    rules.As<IAudited>(x);
                }
            }
            """
        );

        result.CompilationErrors.Should().BeEmpty();

        var invoice = result.Sources["Sample.InvoiceValidator.g.cs"];

        invoice.Should().Contain("value.CreatedBy.Length > 3");
        invoice.Should().NotContain("string.IsNullOrWhiteSpace(value.CreatedBy)");
    }

    [VerifyTest]
    public void ABaseClassFacet_IsCheckedByTheFacetAlone()
    {
        var result = GeneratorHarness.Run(
            """
            using ValidationModules;
            using ValidationModules.Constraints;

            namespace Sample;

            public abstract record Audited {
                [Required] public string? CreatedBy { get; init; }
            }

            public sealed record Invoice : Audited {
                [Required] public string? Carrier { get; init; }
            }

            public sealed class InvoiceRules : IValidationRulesFor<Invoice> {
                public static void Describe(ValidationRules<Invoice> rules, Invoice x) {
                    rules.As<Audited>(x);
                }
            }
            """
        );

        result.CompilationErrors.Should().BeEmpty();

        var invoice = result.Sources["Sample.InvoiceValidator.g.cs"];

        invoice.Should().NotContain("value.CreatedBy");
        invoice.Should().Contain("value.Carrier");
    }

    /// <summary>
    /// A facet from a referenced assembly resolves a validator generated there from the same
    /// declarations, so it is handed over the same way.
    /// </summary>
    [VerifyTest]
    public void ACrossAssemblyAttributedFacet_IsCheckedByTheFacetAlone()
    {
        var shared = GeneratorHarness.CompileToReference(
            """
            using ValidationModules.Constraints;

            namespace Shared;

            public interface IAudited {
                [Required] string? CreatedBy { get; }
            }
            """,
            "Shared.Contracts"
        );

        var result = GeneratorHarness.Run(
            """
            using Shared;
            using ValidationModules;
            using ValidationModules.Constraints;

            namespace App;

            public sealed record Order : IAudited {
                public string? CreatedBy { get; init; }

                [Required] public string? Number { get; init; }
            }

            public sealed class OrderRules : IValidationRulesFor<Order> {
                public static void Describe(ValidationRules<Order> rules, Order x) {
                    rules.As<IAudited>(x);
                }
            }
            """,
            "App",
            OutputKind.DynamicallyLinkedLibrary,
            new[] { shared }
        );

        result.CompilationErrors.Should().BeEmpty();
        result.Sources["App.OrderValidator.g.cs"].Should().NotContain("value.CreatedBy");
    }

    /// <summary>An <c>As</c> inside a fragment hands the facet over for every caller.</summary>
    [VerifyTest]
    public void AnAsInAFragment_HandsTheFacetOverToTheCaller()
    {
        var result = GeneratorHarness.Run(
            AttributedFacet
                .Replace("rules.As<IAudited>(x);", "Auditing.Standard(rules, x);")
                .Replace(
                    "public sealed record Receipt",
                    """
                    public static class Auditing {
                        public static void Standard(ValidationRules<Invoice> rules, Invoice invoice) {
                            rules.As<IAudited>(invoice);
                        }
                    }

                    public sealed record Receipt
                    """
                )
        );

        result.CompilationErrors.Should().BeEmpty();
        result.Sources["Sample.InvoiceValidator.g.cs"].Should().NotContain("value.CreatedBy");
    }
}
