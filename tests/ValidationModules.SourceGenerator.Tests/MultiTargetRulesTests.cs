using Microsoft.CodeAnalysis;

namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// One rules class, several targets: a class may implement <c>IValidationRulesFor&lt;T&gt;</c> for
/// as many types as it likes, providing one <c>Describe</c> overload per target. Each target still
/// gets its own validator; the regions share one companion file of <c>Describe</c> overloads.
/// </summary>
/// <remarks>
/// The pairing goes through <c>FindImplementationForInterfaceMember</c> rather than a name lookup,
/// which is what lands each overload on its own target whatever order anything is written in - and
/// what makes an explicitly implemented <c>Describe</c> visible at all.
/// </remarks>
public partial class MultiTargetRulesTests
{
    private const string TwoTargets = """
        using ValidationModules;

        namespace Sample;

        public sealed record Order {
            public string? Number { get; init; }
        }

        public sealed record Customer {
            public string? Name { get; init; }
        }

        public sealed class CatalogRules :
            IValidationRulesFor<Order>,
            IValidationRulesFor<Customer> {

            private const int MaxLength = 40;

            public static void Describe(ValidationRules<Order> rules, Order x) {
                rules.Require(x.Number).Length(2, MaxLength);
            }

            public static void Describe(ValidationRules<Customer> rules, Customer x) {
                rules.Require(x.Name).Length(2, MaxLength);
            }
        }
        """;

    [VerifyTest]
    public void TwoTargets_ProduceTwoValidatorsAndOneCompanion()
    {
        var result = GeneratorHarness.Run(TwoTargets);

        result.CompilationErrors.Should().BeEmpty();
        result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Should().BeEmpty();

        result.Sources.Keys.Should().Contain(key => key.Contains("OrderValidator"));
        result.Sources.Keys.Should().Contain(key => key.Contains("CustomerValidator"));

        var companion = result.Sources["Sample.CatalogRules_Rules.g.cs"];

        // One file, two Describe overloads - a second file would collide on the hint name and
        // AddSource throwing would fail the whole generator.
        (
            companion
                .Split("public static global::ValidationModules.ValidationFlow Describe(")
                .Length - 1
        )
            .Should()
            .Be(2);
        companion.Should().Contain("global::Sample.Order x");
        companion.Should().Contain("global::Sample.Customer x");
    }

    [VerifyTest]
    public void EachValidator_CallsItsOwnRegion()
    {
        var result = GeneratorHarness.Run(TwoTargets);

        result
            .Sources["Sample.OrderValidator.g.cs"]
            .Should()
            .Contain("global::Sample.CatalogRules_Rules.Describe(ref ctx, value)");
        result
            .Sources["Sample.CustomerValidator.g.cs"]
            .Should()
            .Contain("global::Sample.CatalogRules_Rules.Describe(ref ctx, value)");
    }

    [VerifyTest]
    public void ASharedPrivateConstant_BakesIntoBothRegions()
    {
        // The cohesion payoff: the class's own members serve every region, under the same
        // qualification and constant-baking rules as a single-target class.
        var companion = GeneratorHarness.Run(TwoTargets).Sources["Sample.CatalogRules_Rules.g.cs"];

        (companion.Split("Length > 40").Length - 1).Should().Be(2);
    }

    [VerifyTest]
    public void PairingFollowsTheImplementation_NotDeclarationOrder()
    {
        // Interfaces listed one way, overloads written the other: each region must still carry its
        // own target's rules. Before the interface-member pairing, the first Describe in source
        // was taken for the first interface, whatever its type.
        var result = GeneratorHarness.Run(
            """
            using ValidationModules;

            namespace Sample;

            public sealed record Order {
                public string? Number { get; init; }
            }

            public sealed record Customer {
                public string? Name { get; init; }
            }

            public sealed class CatalogRules :
                IValidationRulesFor<Order>,
                IValidationRulesFor<Customer> {

                public static void Describe(ValidationRules<Customer> rules, Customer x) {
                    rules.Require(x.Name);
                }

                public static void Describe(ValidationRules<Order> rules, Order x) {
                    rules.Require(x.Number);
                }
            }
            """
        );

        result.CompilationErrors.Should().BeEmpty();

        var companion = result.Sources["Sample.CatalogRules_Rules.g.cs"];

        companion.Should().Contain("ReportRequired(ctx, \"number\")");
        companion.Should().Contain("ReportRequired(ctx, \"name\")");
    }

    [VerifyTest]
    public void AnExplicitlyImplementedDescribe_IsRead()
    {
        // An explicit implementation's metadata name is not "Describe", so the old name lookup
        // never saw it and the class was silently not a rules class at all.
        var result = GeneratorHarness.Run(
            """
            using ValidationModules;

            namespace Sample;

            public sealed record Order {
                public string? Number { get; init; }
            }

            public sealed class OrderRules : IValidationRulesFor<Order> {
                static void IValidationRulesFor<Order>.Describe(ValidationRules<Order> rules, Order x) {
                    rules.Require(x.Number);
                }
            }
            """
        );

        result.CompilationErrors.Should().BeEmpty();
        result
            .Sources["Sample.OrderRules_Rules.g.cs"]
            .Should()
            .Contain("ReportRequired(ctx, \"number\")");
    }

    [VerifyTest]
    public void ABrokenRegion_DropsOnlyItself()
    {
        // One target's body fails transcription; the other target still gets its validator, and
        // the diagnostic names the failure.
        var result = GeneratorHarness.Run(
            """
            using ValidationModules;

            namespace Sample;

            public sealed record Order {
                public string? Number { get; init; }
                public string? Mutable { get; set; }
            }

            public sealed record Customer {
                public string? Name { get; init; }
            }

            public sealed class CatalogRules :
                IValidationRulesFor<Order>,
                IValidationRulesFor<Customer> {

                public static void Describe(ValidationRules<Order> rules, Order x) {
                    x.Mutable = "no";
                }

                public static void Describe(ValidationRules<Customer> rules, Customer x) {
                    rules.Require(x.Name);
                }
            }
            """
        );

        result.Diagnostics.Should().Contain(d => d.Id == "VM3001");
        result.Sources.Keys.Should().Contain(key => key.Contains("CustomerValidator"));
        result
            .Sources["Sample.CatalogRules_Rules.g.cs"]
            .Should()
            .Contain("ReportRequired(ctx, \"name\")");
    }

    [VerifyTest]
    public void FacetFields_StayDistinctAcrossRegions()
    {
        // Both regions cache a facet validator; merged into one companion, the fields must not
        // collide - the seed carries the count across writers.
        var result = GeneratorHarness.Run(
            """
            using ValidationModules;
            using ValidationModules.Constraints;

            namespace Sample;

            public interface IAudited {
                string? CreatedBy { get; }
            }

            public sealed class AuditRules : IValidationRulesFor<IAudited> {
                public static void Describe(ValidationRules<IAudited> rules, IAudited x) {
                    rules.Require(x.CreatedBy);
                }
            }

            public sealed record Order : IAudited {
                public string? CreatedBy { get; init; }
            }

            public sealed record Refund : IAudited {
                public string? CreatedBy { get; init; }
            }

            public sealed class CatalogRules :
                IValidationRulesFor<Order>,
                IValidationRulesFor<Refund> {

                public static void Describe(ValidationRules<Order> rules, Order x) {
                    rules.As<IAudited>(x);
                }

                public static void Describe(ValidationRules<Refund> rules, Refund x) {
                    rules.As<IAudited>(x);
                }
            }
            """
        );

        result.CompilationErrors.Should().BeEmpty();

        var companion = result.Sources["Sample.CatalogRules_Rules.g.cs"];

        companion.Should().Contain("_facet0");
        companion.Should().Contain("_facet1");
    }
}
