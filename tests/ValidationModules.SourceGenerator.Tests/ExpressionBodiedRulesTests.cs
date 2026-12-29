namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// An expression-bodied <c>Describe</c> is one statement's worth of rules without a block, which
/// <c>RulesFrontEnd</c> accepts deliberately: a rules class that says one thing should not have to
/// open a block to say it.
/// </summary>
/// <remarks>
/// <para>
/// It used to crash the generator. The arrow's expression was wrapped in a synthesized
/// <c>ExpressionStatementSyntax</c> so it could reuse the statement path, and a synthesized node
/// belongs to no syntax tree - so the first <c>GetSymbolInfo</c> against it threw
/// <c>ArgumentException("Syntax node is not within syntax tree")</c>.
/// </para>
/// <para>
/// The blast radius is what makes this worth its own file. A generator that throws produces
/// <i>nothing</i> for the compilation, so every validator in the project disappeared at once and the
/// only visible symptom was CS0246 on a missing validator type - pointing at the consumer rather
/// than at the one rules class responsible.
/// </para>
/// </remarks>
public partial class ExpressionBodiedRulesTests
{
    private static string Rules(string describe) =>
        $$"""
            using ValidationModules;

            namespace Sample;

            public sealed record Model {
                public string? Name { get; init; }
            }

            public sealed class ModelRules : IValidationRulesFor<Model> {
                public static void Describe(ValidationRules<Model> rules, Model x){{describe}}
            }
            """;

    private const string Arrow = " => rules.Require(x.Name);";
    private const string Block = " { rules.Require(x.Name); }";

    [VerifyTest]
    public void ArrowForm_GeneratesTheValidatorRatherThanCrashingTheGenerator()
    {
        var result = GeneratorHarness.Run(Rules(Arrow));

        // CS8785 is how a generator exception surfaces, and it is a warning - so a test asserting
        // only on errors would have passed while the generator produced nothing at all.
        result.Diagnostics.Where(d => d.Id == "CS8785").Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
        result.Sources.Keys.Should().Contain(key => key.Contains("ModelValidator"));
    }

    /// <summary>
    /// The two spellings are one rule, so they have to transcribe to one region. Comparing the
    /// whole companion rather than probing for a substring pins that the arrow form carries the
    /// rule through the transcriber, not merely that something was emitted under the right name.
    /// </summary>
    [VerifyTest]
    public void ArrowForm_EmitsExactlyWhatTheBlockFormEmits()
    {
        var arrow = GeneratorHarness.Run(Rules(Arrow));
        var block = GeneratorHarness.Run(Rules(Block));

        arrow
            .Sources.Single(s => s.Key.Contains("_Rules"))
            .Value.Should()
            .Be(block.Sources.Single(s => s.Key.Contains("_Rules")).Value);
        arrow
            .Sources.Single(s => s.Key.Contains("ModelValidator"))
            .Value.Should()
            .Be(block.Sources.Single(s => s.Key.Contains("ModelValidator")).Value);
    }

    /// <summary>
    /// The arrow form is transcribed under the same rules as a block - here, plain computation is
    /// legal and lands in the region.
    /// </summary>
    [VerifyTest]
    public void ArrowFormWithOrdinaryComputation_Transcribes()
    {
        var result = GeneratorHarness.Run(Rules(" => System.Console.WriteLine(x.Name);"));

        result.Diagnostics.Where(d => d.Id == "CS8785").Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
        result
            .Sources.Single(s => s.Key.Contains("_Rules"))
            .Value.Should()
            .Contain("System.Console.WriteLine(x.Name);");
    }

    /// <summary>
    /// And the invariants still hold with no statement to anchor to - the diagnostic lands on the
    /// expression itself.
    /// </summary>
    [VerifyTest]
    public void ArrowFormThatLeaksTheBuilder_IsStillVM3002()
    {
        var result = GeneratorHarness.Run(
            $$"""
            using ValidationModules;

            namespace Sample;

            public sealed record Model {
                public string? Name { get; init; }
            }

            public sealed class ModelRules : IValidationRulesFor<Model> {
                internal static bool Helper(ValidationRules<Model> r) => true;

                public static void Describe(ValidationRules<Model> rules, Model x) => Helper(rules);
            }
            """
        );

        result.Diagnostics.Where(d => d.Id == "CS8785").Should().BeEmpty();
        result.Diagnostics.Should().Contain(d => d.Id == "VM3002");
    }
}
