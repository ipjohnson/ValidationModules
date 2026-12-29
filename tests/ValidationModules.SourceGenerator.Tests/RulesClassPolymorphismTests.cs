using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;

namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// <c>rules.Nested</c> and <c>rules.Each</c> passing a <c>Polymorphism</c>: the dispatch
/// <c>[ValidateNested]</c> gets, asked for from a rules class.
/// </summary>
/// <remarks>
/// <para>
/// The region owns the walk. It pushes the path and then calls a method the validator writes for
/// the descent, whose body is the one a <c>[ValidateNested]</c> descent gets. So each mode has one
/// implementation, and a rules class for a model its author cannot change runs the rules for the
/// value's actual type.
/// </para>
/// <para>
/// These check what is written and that it compiles. <c>SutProject</c> runs the same shapes.
/// </para>
/// </remarks>
public partial class RulesClassPolymorphismTests
{
    private const string Animals = """
        public class Animal {
            [Required] public string? Name { get; init; }
        }

        public sealed class Dog : Animal {
            [Required] public string? Breed { get; init; }
        }

        public sealed record Owner {
            public bool Strict { get; init; }
            public Animal? Pet { get; init; }
            public IReadOnlyList<Animal>? Pets { get; init; }
        }
        """;

    private static GeneratorHarness.Result Run(
        string statements,
        params (string Key, string Value)[] buildProperties
    ) =>
        GeneratorHarness.Run(
            $$"""
            using System.Collections.Generic;
            using ValidationModules;
            using ValidationModules.Constraints;

            namespace Sample;

            {{Animals}}

            public sealed class OwnerRules : IValidationRulesFor<Owner> {
                public static void Describe(ValidationRules<Owner> rules, Owner x) {
                    {{statements}}
                }
            }
            """,
            buildProperties
        );

    /// <summary>A run that compiles and reports nothing, with the two files that matter.</summary>
    [VerifyHelper]
    private static (string Validator, string Region) Clean(string statements)
    {
        var result = Run(statements);

        result.CompilationErrors.Should().BeEmpty();
        result.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning).Should().BeEmpty();

        return (
            result.Sources["Sample.OwnerValidator.g.cs"],
            result.Sources["Sample.OwnerRules_Rules.g.cs"]
        );
    }

    private static int Count(string text, string fragment) =>
        Regex.Matches(text, Regex.Escape(fragment)).Count;

    // -- CompileTime ----------------------------------------------------------------------------

    [VerifyTest]
    [Row(
        "rules.Nested(x.Pet, Polymorphism.CompileTime);",
        "DescendPetCompileTime",
        "validator.DescendPetCompileTime(ref ctx0, nested0).ShouldStop"
    )]
    [Row(
        "rules.Each(x.Pets, Polymorphism.CompileTime);",
        "DescendPetsCompileTime",
        "validator.DescendPetsCompileTime(ref elementCtx0, element0).ShouldStop"
    )]
    public void CompileTime_TheRegionCallsTheValidatorsTypeSwitch(
        string statement,
        string method,
        string call
    )
    {
        var (validator, region) = Clean(statement);

        validator
            .Should()
            .Contain(
                $"internal global::ValidationModules.ValidationFlow {method}(ref global::ValidationModules.ValidationContext context, global::Sample.Animal value)"
            );
        validator.Should().Contain("switch (value)");
        validator.Should().Contain("case global::Sample.Dog __typed:");
        validator.Should().Contain("private global::Sample.DogValidator? _dispatch0;");
        validator
            .Should()
            .Contain("if ((_dispatch0 ??= new()).Validate(ref context, __typed).ShouldStop)");

        // An Animal that is not a Dog runs the injected validators for Animal, in the default arm,
        // as a [ValidateNested] descent's switch does.
        var defaultArm = validator.IndexOf("default:", StringComparison.Ordinal);
        var declared = validator.IndexOf(
            "validators[vi].Validate(ref context, value)",
            StringComparison.Ordinal
        );

        defaultArm.Should().BePositive();
        declared.Should().BeGreaterThan(defaultArm);

        // The validator hands itself to the region, and the region's walk calls back into it.
        validator.Should().Contain(".Describe(ref ctx, value, this).ShouldStop");
        region.Should().Contain("global::Sample.Owner x, global::Sample.OwnerValidator validator)");
        region.Should().Contain(call);
        region.Should().NotContain("Validators");
    }

    /// <summary>
    /// A subtype's validator is one field on the validator, however many descents dispatch to it.
    /// </summary>
    [VerifyTest]
    public void DescentsDispatchingToOneSubtype_ShareItsField()
    {
        var (validator, region) = Clean(
            """
            rules.Nested(x.Pet, Polymorphism.CompileTime);
                    rules.Each(x.Pets, Polymorphism.CompileTime);
            """
        );

        Count(validator, "global::Sample.DogValidator? _dispatch").Should().Be(1);
        Count(validator, "(_dispatch0 ??= new())").Should().Be(2);

        // One parameter carries the validator for every descent that calls into it.
        Count(region, "global::Sample.OwnerValidator validator").Should().Be(1);
    }

    // -- Runtime --------------------------------------------------------------------------------

    [VerifyTest]
    [Row(
        "rules.Nested(x.Pet, Polymorphism.Runtime);",
        "DescendPetRuntime",
        "\"pet\"",
        "validator.DescendPetRuntime(ref ctx0, nested0).ShouldStop"
    )]
    [Row(
        "rules.Each(x.Pets, Polymorphism.Runtime);",
        "DescendPetsRuntime",
        "\"pets\"",
        "validator.DescendPetsRuntime(ref elementCtx0, element0).ShouldStop"
    )]
    public void Runtime_TheRegionCallsTheValidatorsLookup(
        string statement,
        string method,
        string field,
        string call
    )
    {
        var result = Run(statement);

        result.CompilationErrors.Should().BeEmpty();
        result.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning).Should().BeEmpty();

        var validator = result.Sources["Sample.OwnerValidator.g.cs"];

        validator.Should().Contain($"internal global::ValidationModules.ValidationFlow {method}(");
        validator
            .Should()
            .Contain(
                $"if (global::ValidationModules.DynamicValidation.Validate(ref context, value, {field}, \"Owner\").ShouldStop)"
            );
        validator.Should().NotContain("switch (");
        result.Sources["Sample.OwnerRules_Rules.g.cs"].Should().Contain(call);

        // The lookup finds adapters, and a rules-class Runtime descent is the only one in this
        // assembly, so it alone has to be enough to emit them.
        var emitted = string.Concat(result.Sources.Values);

        emitted
            .Should()
            .Contain(
                "internal sealed class DogDynamicValidator : global::ValidationModules.IDynamicValidator"
            );
        emitted.Should().Contain("new global::ValidationModules.DynamicValidatorRegistry(");
    }

    // -- DeclaredOnly ---------------------------------------------------------------------------

    /// <summary>
    /// <c>DeclaredOnly</c> is the default, so passing it writes what omitting it writes. Only
    /// VM3111 tells the two apart.
    /// </summary>
    [VerifyTest]
    [Row("rules.Nested(x.Pet);", "rules.Nested(x.Pet, Polymorphism.DeclaredOnly);")]
    [Row("rules.Each(x.Pets);", "rules.Each(x.Pets, Polymorphism.DeclaredOnly);")]
    [Row(
        "rules.Require(x.Pet).Nested();",
        "rules.Require(x.Pet).Nested(Polymorphism.DeclaredOnly);"
    )]
    public void DeclaredOnly_WritesWhatOmittingTheModeWrites(string omitted, string passed)
    {
        var implicitRun = Run(omitted);
        var explicitRun = Run(passed);

        explicitRun.CompilationErrors.Should().BeEmpty();
        implicitRun.Diagnostics.Should().Contain(d => d.Id == "VM3111");
        explicitRun.Diagnostics.Where(d => d.Id == "VM3111").Should().BeEmpty();
        explicitRun.Sources.Should().Equal(implicitRun.Sources);
        string.Concat(explicitRun.Sources.Values).Should().NotContain("Descend");
    }

    // -- chains and conditions ------------------------------------------------------------------

    /// <summary>
    /// The chained forms take the mode too, and a failed <c>Require</c> earlier in the chain still
    /// skips the descent.
    /// </summary>
    [VerifyTest]
    [Row(
        "rules.Require(x.Pet).Nested(Polymorphism.CompileTime);",
        "if (!missingPet && x.Pet is { } nested0)",
        "validator.DescendPetCompileTime(ref ctx0, nested0)"
    )]
    [Row(
        "rules.Count(x.Pets, 1, 5).Each(Polymorphism.Runtime);",
        "if (x.Pets is not null && (x.Pets.Count < 1 || x.Pets.Count > 5)",
        "validator.DescendPetsRuntime(ref elementCtx0, element0)"
    )]
    public void TheChainedForms_Dispatch(string statement, string guard, string call)
    {
        var (_, region) = Clean(statement);

        region.Should().Contain(guard);
        region.Should().Contain(call);
    }

    /// <summary>
    /// Each descent keeps the mode it passed, so two into one property can differ. Every mode gets
    /// its own method, and a <c>DeclaredOnly</c> descent still walks the injected array.
    /// </summary>
    [VerifyTest]
    public void DescentsIntoOnePropertyWithDifferentModes_EachDispatchAsTheyAsk()
    {
        var (validator, region) = Clean(
            """
            if (x.Strict) {
                        rules.Nested(x.Pet, Polymorphism.CompileTime);
                    } else if (x.Pet is not null) {
                        rules.Nested(x.Pet, Polymorphism.Runtime);
                    } else {
                        rules.Nested(x.Pet, Polymorphism.DeclaredOnly);
                    }
            """
        );

        validator.Should().Contain("DescendPetCompileTime(");
        validator.Should().Contain("DescendPetRuntime(");
        region.Should().Contain("validator.DescendPetCompileTime(ref ctx0, nested0)");
        region.Should().Contain("validator.DescendPetRuntime(ref ctx1, nested1)");
        region.Should().Contain("petValidators[vi2].Validate(ref ctx2, nested2)");

        // The injected sets keep the places they always had, and the validator comes after them.
        region
            .Should()
            .Contain(
                "global::ValidationModules.IValidatorFor<global::Sample.Animal>[] petValidators, global::Sample.OwnerValidator validator)"
            );
        validator.Should().Contain(".Describe(ref ctx, value, PetValidators, this).ShouldStop");
    }

    /// <summary>
    /// The region transcribes the body's own parameters and locals, so the parameter holding the
    /// validator takes a name the body does not use.
    /// </summary>
    [VerifyTest]
    [Row(
        "Owner validator",
        "var validator1 = 1; rules.Ensure(validator1 > 0, field: \"one\"); rules.Nested(validator.Pet, Polymorphism.CompileTime);",
        "validator2"
    )]
    [Row(
        "Owner x",
        "var validator = x.Strict; rules.Ensure(validator || x.Pet is null); rules.Nested(x.Pet, Polymorphism.CompileTime);",
        "validator1"
    )]
    public void TheValidatorParameter_TakesANameTheBodyDoesNotUse(
        string subject,
        string body,
        string parameter
    )
    {
        var result = GeneratorHarness.Run(
            $$"""
            using System.Collections.Generic;
            using ValidationModules;
            using ValidationModules.Constraints;

            namespace Sample;

            {{Animals}}

            public sealed class OwnerRules : IValidationRulesFor<Owner> {
                public static void Describe(ValidationRules<Owner> rules, {{subject}}) {
                    {{body}}
                }
            }
            """
        );

        result.CompilationErrors.Should().BeEmpty();

        var region = result.Sources["Sample.OwnerRules_Rules.g.cs"];

        region.Should().Contain($"global::Sample.OwnerValidator {parameter})");
        region.Should().Contain($"{parameter}.DescendPetCompileTime(");
    }

    // -- where the validator lives --------------------------------------------------------------

    /// <summary>
    /// The region names the validator's type for the parameter it is passed, so the name has to
    /// resolve wherever the target is declared and whatever its accessibility.
    /// </summary>
    [VerifyTest]
    [Row("namespace Sample;", "public", "", "")]
    [Row("", "public", "", "")]
    [Row("namespace Sample;", "internal", "", "")]
    [Row("namespace Sample;", "public", "public static class Outer {", "}")]
    public void TheValidatorParameter_ResolvesWhereverTheTargetIsDeclared(
        string ns,
        string access,
        string open,
        string close
    )
    {
        var target = open.Length == 0 ? "Owner" : "Outer.Owner";
        var result = GeneratorHarness.Run(
            $$"""
            using ValidationModules;
            using ValidationModules.Constraints;

            {{ns}}

            {{access}} class Animal {
                [Required] public string? Name { get; init; }
            }

            {{access}} sealed class Dog : Animal {
                [Required] public string? Breed { get; init; }
            }

            {{open}}
            {{access}} sealed record Owner {
                public Animal? Pet { get; init; }
            }
            {{close}}

            {{access}} sealed class OwnerRules : IValidationRulesFor<{{target}}> {
                public static void Describe(ValidationRules<{{target}}> rules, {{target}} x) =>
                    rules.Nested(x.Pet, Polymorphism.CompileTime);
            }
            """
        );

        result.CompilationErrors.Should().BeEmpty();
        result.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning).Should().BeEmpty();
        string.Concat(result.Sources.Values).Should().Contain("DescendPetCompileTime(");
    }

    /// <summary>
    /// The method is the validator's, so <c>ValidationModules_FailFast</c> governs it as it
    /// governs the attribute's descent.
    /// </summary>
    [VerifyTest]
    public void WithFailFastOff_TheMethodDiscardsTheAnswer()
    {
        var result = Run(
            "rules.Nested(x.Pet, Polymorphism.CompileTime);",
            ("ValidationModules_FailFast", "Disabled")
        );

        result.CompilationErrors.Should().BeEmpty();

        var validator = result.Sources["Sample.OwnerValidator.g.cs"];

        validator.Should().Contain("(_dispatch0 ??= new()).Validate(ref context, __typed);");
        validator.Should().Contain("validators[vi].Validate(ref context, value);");
        validator.Should().NotContain("ShouldStop");
    }

    // -- diagnostics ----------------------------------------------------------------------------

    private static GeneratorHarness.Result RunSealed(string call) =>
        GeneratorHarness.Run(
            $$"""
            using System.Collections.Generic;
            using ValidationModules;
            using ValidationModules.Constraints;

            namespace Sample;

            public sealed class Address {
                [Required] public string? Street { get; init; }
            }

            public sealed record Person {
                public Address? Home { get; init; }
                public IReadOnlyList<Address>? Homes { get; init; }
            }

            public sealed class PersonRules : IValidationRulesFor<Person> {
                public static void Describe(ValidationRules<Person> rules, Person x) {
                    {{call}};
                }
            }
            """
        );

    /// <summary>
    /// A sealed type's runtime type is its declared type, so <c>Runtime</c> on it is a container
    /// lookup for nothing. Reported at the call, where the attribute reports it at the property.
    /// </summary>
    [VerifyTest]
    [Row("rules.Nested(x.Home, Polymorphism.Runtime)")]
    [Row("rules.Each(x.Homes, Polymorphism.Runtime)")]
    public void RuntimeOnASealedTarget_IsVM1504AtTheCall(
        string call,
        CancellationToken cancellationToken
    )
    {
        var result = RunSealed(call);

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM1504");

        diagnostic
            .GetMessage()
            .Should()
            .Be(
                "'Address' is sealed, so its runtime type can never differ from its declared type and "
                    + "dispatching on it costs a container lookup for the same answer. Use "
                    + "Polymorphism.DeclaredOnly"
            );
        diagnostic
            .Location.SourceTree!.GetText(cancellationToken)
            .ToString(diagnostic.Location.SourceSpan)
            .Should()
            .Be(call);
        result.CompilationErrors.Should().BeEmpty();
    }

    /// <summary>
    /// <c>CompileTime</c> on a sealed type is allowed, as it is on the attribute. There is nothing
    /// to switch over, so the method runs the declared type's validators.
    /// </summary>
    [VerifyTest]
    public void CompileTimeOnASealedTarget_RunsTheDeclaredTypesValidators()
    {
        var result = RunSealed("rules.Nested(x.Home, Polymorphism.CompileTime)");

        result.CompilationErrors.Should().BeEmpty();
        result.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning).Should().BeEmpty();

        var validator = result.Sources["Sample.PersonValidator.g.cs"];

        validator.Should().Contain("DescendHomeCompileTime(");
        validator.Should().NotContain("switch (");
        validator.Should().Contain("validators[vi].Validate(ref context, value)");
    }

    /// <summary>
    /// The mode decides which code is written, so it has to be a constant, as an attribute
    /// argument always is.
    /// </summary>
    [VerifyTest]
    public void AModeThatIsNotAConstant_IsVM3001()
    {
        var result = Run(
            """
            var mode = x.Strict ? Polymorphism.CompileTime : Polymorphism.DeclaredOnly;
                    rules.Nested(x.Pet, mode);
            """
        );

        Single(result.Diagnostics, d => d.Id == "VM3001")
            .GetMessage()
            .Should()
            .Contain(
                "a Polymorphism argument that is not a constant, 'mode' (pass Polymorphism.CompileTime, "
                    + "Polymorphism.Runtime or Polymorphism.DeclaredOnly)"
            );
        result.CompilationErrors.Should().BeEmpty();
    }

    // -- a target with no validator -------------------------------------------------------------

    /// <summary>
    /// A polymorphic descent passes the target's validator into the region, so the region names
    /// that validator's class. When the validator is not generated, the region is left out with
    /// it, and the diagnostic that dropped the validator is the only error.
    /// </summary>
    [VerifyTest]
    public void ATargetWithNoValidator_LeavesTheRegionOut_WhenItIsGeneric()
    {
        var result = GeneratorHarness.Run(
            $$"""
            using System.Collections.Generic;
            using ValidationModules;
            using ValidationModules.Constraints;

            namespace Sample;

            {{Animals}}

            public sealed class Envelope<T> {
                public Animal? Pet { get; init; }
            }

            public sealed class EnvelopeRules : IValidationRulesFor<Envelope<Owner>> {
                public static void Describe(ValidationRules<Envelope<Owner>> rules, Envelope<Owner> x) {
                    rules.Nested(x.Pet, Polymorphism.CompileTime);
                }
            }
            """
        );

        var error = Single(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        error.Id.Should().Be("VM1010");
        result.CompilationErrors.Should().BeEmpty();
        result.Sources.Keys.Should().NotContain("Sample.EnvelopeRules_Rules.g.cs");
    }

    [VerifyTest]
    public void ATargetWithNoValidator_LeavesTheRegionOut_WhenItsNameCollides()
    {
        var result = GeneratorHarness.Run(
            $$"""
            using System.Collections.Generic;
            using ValidationModules;
            using ValidationModules.Constraints;

            namespace Sample;

            {{Animals}}

            public class Order {
                public sealed class Item {
                    [Required] public string? Sku { get; init; }
                }
            }

            public sealed class Order_Item {
                [Required] public string? Sku { get; init; }
                public Animal? Pet { get; init; }
            }

            public sealed class ItemRules : IValidationRulesFor<Order_Item> {
                public static void Describe(ValidationRules<Order_Item> rules, Order_Item x) {
                    rules.Nested(x.Pet, Polymorphism.CompileTime);
                }
            }
            """
        );

        var error = Single(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        error.Id.Should().Be("VM1013");
        result.CompilationErrors.Should().BeEmpty();
        result.Sources.Keys.Should().NotContain("Sample.ItemRules_Rules.g.cs");
    }
}
