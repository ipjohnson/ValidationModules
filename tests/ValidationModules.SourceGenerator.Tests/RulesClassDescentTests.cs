using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;

namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// <c>rules.Nested</c> and <c>rules.Each</c>: which descents a rules class can declare, and what
/// happens to one that has nothing to call.
/// </summary>
/// <remarks>
/// A rules-class descent is written into the region as a walk over an injected validator array, and
/// that array names the target's validator. So a descent the generator cannot call has to be
/// refused or dropped before the walk is written. Each case below would otherwise reach the
/// emitter, where it either throws (VM5002) or produces generated code that does not compile.
/// </remarks>
public partial class RulesClassDescentTests
{
    private static string Source(string body) =>
        $$"""
            using System.Collections.Generic;
            using ValidationModules;
            using ValidationModules.Constraints;

            namespace Sample;

            {{body}}
            """;

    private const string LineWithRules = """
        public sealed class Line {
            public string? Sku { get; init; }
        }

        public sealed class LineRules : IValidationRulesFor<Line> {
            public static void Describe(ValidationRules<Line> rules, Line x) => rules.Require(x.Sku);
        }
        """;

    private static string OrderRules(string statement) =>
        Source(
            LineWithRules
                + $$"""

                public sealed class Order {
                    public IReadOnlyList<Line>? Lines { get; init; }
                    public IReadOnlyDictionary<string, Line>? ByCode { get; init; }
                    public Line? First { get; init; }
                }

                public sealed class OrderRules : IValidationRulesFor<Order> {
                    public static void Describe(ValidationRules<Order> rules, Order x) {
                        {{statement}}
                    }
                }
                """
        );

    private static int Count(string text, string fragment) =>
        Regex.Matches(text, Regex.Escape(fragment)).Count;

    private static string AllSources(GeneratorHarness.Result result) =>
        string.Concat(result.Sources.Values);

    [VerifyTest]
    public void NestedOverACollection_IsVM3001NamingEach()
    {
        var result = GeneratorHarness.Run(OrderRules("rules.Nested(x.Lines);"));

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM3001");

        diagnostic.GetMessage().Should().Contain("rules.Each(x.Lines)");
        result.Diagnostics.Where(d => d.Id == "VM5002").Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void NestedOverADictionary_IsVM3001NamingValidateNested()
    {
        // Each takes a list, so the advice for a dictionary is the attribute, which walks values.
        var result = GeneratorHarness.Run(OrderRules("rules.Nested(x.ByCode);"));

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM3001");

        diagnostic.GetMessage().Should().Contain("[ValidateNested]");
        result.Diagnostics.Where(d => d.Id == "VM5002").Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    [Row("rules.Each(x.Lines).Nested();", "a descent chained after element rules")]
    [Row("rules.Each(x.Lines).Each();", "a second Each chained after element rules")]
    [Row("rules.Nested(x.First).Nested();", "a descent chained after another descent")]
    public void ASecondDescentInOneChain_IsVM3001(string statement, string refusal)
    {
        // An Each over objects leaves the collection as the chain's anchor, so a second descent
        // chained after it would walk the elements twice, or walk the list as one object.
        var result = GeneratorHarness.Run(OrderRules(statement));

        Single(result.Diagnostics, d => d.Id == "VM3001").GetMessage().Should().Contain(refusal);
        result.Diagnostics.Where(d => d.Id == "VM5002").Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    [Row("rules.Nested(x.First);")]
    [Row("rules.Each(x.Lines);")]
    [Row("rules.Count(x.Lines, 1, 50).Each();")]
    [Row("rules.Each(x.Lines).Count(1, 50);")]
    public void OneDescentPerChain_StillDescends(string statement)
    {
        var result = GeneratorHarness.Run(OrderRules(statement));

        result.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning).Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
        AllSources(result).Should().Contain("LineValidator");
    }

    [VerifyTest]
    public void EachOverElementsThatCanNeverHaveAValidator_IsVM1502AndBuildsClean()
    {
        // The element type is List<int>, a constructed generic no validator can exist for. Its
        // name would reach EmitterOutput.TypeRef, which throws on a generic name.
        var result = GeneratorHarness.Run(
            Source(
                """
                public sealed class Grid {
                    public IReadOnlyList<List<int>>? Rows { get; init; }
                    public string? Title { get; init; }
                }

                public sealed class GridRules : IValidationRulesFor<Grid> {
                    public static void Describe(ValidationRules<Grid> rules, Grid x) {
                        rules.Require(x.Title);
                        rules.Each(x.Rows);
                    }
                }
                """
            )
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM1502");

        diagnostic.GetMessage().Should().Contain("rules.Each on 'Rows'");
        result.Diagnostics.Where(d => d.Id is "VM5002" or "VM1503").Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
        result.Sources.Keys.Should().Contain("Sample.GridValidator.g.cs");
    }

    [VerifyTest]
    [Row("rules.Nested(x.Home);", "rules.Nested")]
    [Row("rules.Each(x.Homes);", "rules.Each")]
    public void ADescentIntoATypeWithNoRules_IsVM1501AndBuildsClean(
        string statement,
        string construct
    )
    {
        // The warning says the descent is dropped. A region that kept it would name a
        // NoRulesValidator that is never generated, which fails with CS0400.
        var result = GeneratorHarness.Run(
            Source(
                $$"""
                public sealed class NoRules {
                    public string? S { get; init; }
                }

                public sealed class Q {
                    public NoRules? Home { get; init; }
                    public IReadOnlyList<NoRules>? Homes { get; init; }
                    public string? T { get; init; }
                }

                public sealed class QRules : IValidationRulesFor<Q> {
                    public static void Describe(ValidationRules<Q> rules, Q x) {
                        rules.Require(x.T);
                        {{statement}}
                    }
                }
                """
            )
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM1501");

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Warning);
        diagnostic.GetMessage().Should().Contain($"{construct} on '");
        diagnostic.GetMessage().Should().NotContain("[ValidateNested]");
        result.CompilationErrors.Should().BeEmpty();
        AllSources(result).Should().NotContain("NoRulesValidator");
        result.Sources.Keys.Should().Contain("Sample.QValidator.g.cs");
    }

    [VerifyTest]
    public void ADescentIntoATypeFromAnotherAssemblyWithNoValidator_IsVM1505()
    {
        var result = GeneratorHarness.Run(
            Source(
                """
                public sealed class Document {
                    public System.Text.StringBuilder? Body { get; init; }
                }

                public sealed class DocumentRules : IValidationRulesFor<Document> {
                    public static void Describe(ValidationRules<Document> rules, Document x) =>
                        rules.Nested(x.Body);
                }
                """
            )
        );

        Single(result.Diagnostics, d => d.Id == "VM1505")
            .GetMessage()
            .Should()
            .Contain("rules.Nested on 'Body'");
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void ADescentIntoTheSecondTargetOfAMultiTargetRulesClass_Descends()
    {
        // BothRules declares Right's rules through its second contract, so Right has a validator.
        var result = GeneratorHarness.Run(
            Source(
                """
                public sealed class Left {
                    public string? A { get; init; }
                }

                public sealed class Right {
                    public string? B { get; init; }
                }

                public sealed class BothRules : IValidationRulesFor<Left>, IValidationRulesFor<Right> {
                    public static void Describe(ValidationRules<Left> rules, Left x) => rules.Require(x.A);

                    public static void Describe(ValidationRules<Right> rules, Right x) => rules.Require(x.B);
                }

                public sealed class Holder {
                    public Right? R { get; init; }
                }

                public sealed class HolderRules : IValidationRulesFor<Holder> {
                    public static void Describe(ValidationRules<Holder> rules, Holder x) => rules.Nested(x.R);
                }
                """
            )
        );

        result.Diagnostics.Where(d => d.Id == "VM1501").Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
        result.Sources["Sample.HolderValidator.g.cs"].Should().Contain("RightValidator");
    }

    [VerifyTest]
    [Row(
        "[ValidateNested] public Address? Home { get; init; }",
        "rules.Nested(x.Home);",
        "Push(\"home\")"
    )]
    [Row(
        "[ValidateNested] public IReadOnlyList<Address>? Homes { get; init; }",
        "rules.Each(x.Homes);",
        "PushIndex(\"homes\""
    )]
    public void ADescentThatRepeatsValidateNested_IsVM3106AndDescendsOnce(
        string property,
        string statement,
        string push
    )
    {
        // Attributes and a rules class merge onto one validator, so keeping both descents would
        // report every nested error twice.
        var result = GeneratorHarness.Run(
            Source(
                $$"""
                public sealed class Address {
                    [Required] public string? Postcode { get; init; }
                }

                public sealed class Person {
                    {{property}}
                }

                public sealed class PersonRules : IValidationRulesFor<Person> {
                    public static void Describe(ValidationRules<Person> rules, Person x) {
                        {{statement}}
                    }
                }
                """
            )
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM3106");

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Warning);
        result.CompilationErrors.Should().BeEmpty();
        Count(AllSources(result), push).Should().Be(1);
    }

    private static string OrderWithAddresses(string call) =>
        Source(
            $$"""
            public class Address {
                [Required] public string? Street { get; init; }
            }

            public sealed record Order {
                public Address? ShipTo { get; init; }
                public IReadOnlyList<Address>? Stops { get; init; }
            }

            public sealed class OrderRules : IValidationRulesFor<Order> {
                public static void Describe(ValidationRules<Order> rules, Order x) {
                    {{call}};
                }
            }
            """
        );

    /// <summary>
    /// A rules-class descent that passes no <c>Polymorphism</c> runs the validators for the
    /// declared type. It is reported at the call, as VM1503 is at a <c>[ValidateNested]</c>
    /// property, and the advice prints the call with the mode added.
    /// </summary>
    [VerifyTest]
    [Row(
        "rules.Nested(x.ShipTo)",
        "rules.Nested",
        "ShipTo",
        "rules.Nested(x.ShipTo, Polymorphism.CompileTime)"
    )]
    [Row(
        "rules.For(x.ShipTo).Nested()",
        "rules.Nested",
        "ShipTo",
        "rules.For(x.ShipTo).Nested(Polymorphism.CompileTime)"
    )]
    [Row(
        "rules.Each(x.Stops)",
        "rules.Each",
        "Stops",
        "rules.Each(x.Stops, Polymorphism.CompileTime)"
    )]
    [Row(
        "rules.Count(x.Stops, 1, 5).Each()",
        "rules.Each",
        "Stops",
        "rules.Count(x.Stops, 1, 5).Each(Polymorphism.CompileTime)"
    )]
    [Row(
        "rules.Nested(x.ShipTo, \"shipping\")",
        "rules.Nested",
        "ShipTo",
        "rules.Nested(x.ShipTo, Polymorphism.CompileTime, \"shipping\")"
    )]
    [Row(
        "rules.Nested(x.ShipTo, field: \"shipping\")",
        "rules.Nested",
        "ShipTo",
        "rules.Nested(x.ShipTo, field: \"shipping\", polymorphism: Polymorphism.CompileTime)"
    )]
    public void ADescentIntoATypeThatIsNotSealed_IsVM3111AtTheCall(
        string call,
        string construct,
        string property,
        string replacement,
        CancellationToken cancellationToken
    )
    {
        var result = GeneratorHarness.Run(OrderWithAddresses(call));

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM3111");

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Warning);
        diagnostic
            .GetMessage()
            .Should()
            .Be(
                $"'Address' is not sealed, so a value of a more derived type may reach '{property}'. "
                    + $"{construct} checks it against the rules for 'Address' only. Seal 'Address', "
                    + "or pass Polymorphism.CompileTime to run the rules for its actual type, as in "
                    + $"{replacement}. To keep checking 'Address' only, pass Polymorphism.DeclaredOnly"
            );
        diagnostic
            .Location.SourceTree!.GetText(cancellationToken)
            .ToString(diagnostic.Location.SourceSpan)
            .Should()
            .Be(call);
        result.Diagnostics.Where(d => d.Id == "VM1503").Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
        AllSources(result).Should().Contain("AddressValidator");

        // The printed call is the fix: written in place of the original, it compiles and answers
        // the warning.
        var fixedResult = GeneratorHarness.Run(OrderWithAddresses(replacement));

        fixedResult.Diagnostics.Where(d => d.Id == "VM3111").Should().BeEmpty();
        fixedResult.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void ADescentIntoAnInterface_IsVM3111WithoutTheAdviceToSealIt()
    {
        var result = GeneratorHarness.Run(
            Source(
                """
                public interface IStop {
                    [Required] string? Code { get; }
                }

                public sealed class Route {
                    public IReadOnlyList<IStop>? Stops { get; init; }
                }

                public sealed class RouteRules : IValidationRulesFor<Route> {
                    public static void Describe(ValidationRules<Route> rules, Route x) =>
                        rules.Each(x.Stops);
                }
                """
            )
        );

        // An interface cannot be sealed, so that advice is left out.
        Single(result.Diagnostics, d => d.Id == "VM3111")
            .GetMessage()
            .Should()
            .Be(
                "'IStop' is not sealed, so a value of a more derived type may reach 'Stops'. rules.Each "
                    + "checks it against the rules for 'IStop' only. Pass Polymorphism.CompileTime to "
                    + "run the rules for its actual type, as in rules.Each(x.Stops, "
                    + "Polymorphism.CompileTime). To keep checking 'IStop' only, pass "
                    + "Polymorphism.DeclaredOnly"
            );
        result.CompilationErrors.Should().BeEmpty();
    }

    /// <summary>
    /// Any mode passed is an answer, <c>DeclaredOnly</c> included, as a mode stated on
    /// <c>[ValidateNested]</c> silences VM1503.
    /// </summary>
    [VerifyTest]
    [Row("rules.Nested(x.ShipTo, Polymorphism.DeclaredOnly)")]
    [Row("rules.Nested(x.ShipTo, Polymorphism.CompileTime)")]
    [Row("rules.Nested(x.ShipTo, Polymorphism.Runtime)")]
    [Row("rules.For(x.ShipTo).Nested(Polymorphism.DeclaredOnly)")]
    [Row("rules.Each(x.Stops, Polymorphism.DeclaredOnly)")]
    [Row("rules.Each(x.Stops, Polymorphism.CompileTime)")]
    [Row("rules.Each(x.Stops, Polymorphism.Runtime)")]
    [Row("rules.Count(x.Stops, 1, 5).Each(Polymorphism.Runtime)")]
    public void APassedMode_SilencesVM3111(string call)
    {
        var result = GeneratorHarness.Run(OrderWithAddresses(call));

        result.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning).Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
    }
}
