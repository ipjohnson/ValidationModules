namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// A Describe body is transcribed into <c>{RulesClass}_Rules</c> so it keeps its declaring file's
/// using directives — and a bare name that resolved inside the rules class does not resolve there.
/// </summary>
/// <remarks>
/// <para>
/// This used to surface as CS0103 inside generated code, for <b>any</b> bare reference to the rules
/// class's own members regardless of accessibility. It reads as an accessibility problem and is not
/// one: <c>internal const int Max</c> failed exactly as <c>private const int Max</c> did, because
/// the companion method is simply not in that scope.
/// </para>
/// <para>
/// So the fix is to qualify, which reads the real member. A private member cannot be reached even
/// qualified — that is VM3004 ("make it internal") — except a constant, which crosses by value
/// because C# already bakes a const at every use site.
/// </para>
/// </remarks>
public partial class RegionScopeTests
{
    private static GeneratorHarness.Result Run(string members, string statement) =>
        GeneratorHarness.Run(
            $$"""
            using ValidationModules;

            namespace Sample;

            public sealed record Model {
                public int Count { get; init; }
                public string? Name { get; init; }
            }

            public sealed class ModelRules : IValidationRulesFor<Model> {
            {{members}}
                public static void Describe(ValidationRules<Model> rules, Model x) {
                    {{statement}}
                }
            }
            """
        );

    [VerifyHelper]
    private static string Region(string members, string statement)
    {
        var result = Run(members, statement);

        result.CompilationErrors.Should().BeEmpty();
        result
            .Diagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
            .Should()
            .BeEmpty();

        return result.Sources.Single(source => source.Key.Contains("_Rules")).Value;
    }

    // -- qualification -------------------------------------------------------------------------

    [VerifyTest]
    [Row("    internal const int Max = 10;")]
    [Row("    public const int Max = 10;")]
    [Row("    internal static readonly int Max = 10;")]
    [Row("    public static int Max => 10;")]
    public void ANonPrivateMember_IsQualifiedRatherThanCopied(string member)
    {
        var region = Region(member, "rules.Ensure(x.Count <= Max);");

        region.Should().Contain("global::Sample.ModelRules.Max");
    }

    /// <summary>
    /// The point of qualifying rather than copying: the region reads the same field the author's
    /// file names, so a value that changes changes for the validator too.
    /// </summary>
    [VerifyTest]
    public void AStaticReadonlyField_IsReadRatherThanBaked()
    {
        var region = Region(
            "    internal static readonly int Max = 10;",
            "rules.Ensure(x.Count <= Max);"
        );

        region.Should().Contain("global::Sample.ModelRules.Max");
        region.Should().NotContain("<= 10");
    }

    [VerifyTest]
    public void AnInternalMethod_IsQualified()
    {
        var region = Region(
            "    internal static bool Ok(Model v) => true;",
            "rules.Ensure(x.Count > 0 && Ok(x));"
        );

        region.Should().Contain("global::Sample.ModelRules.Ok(x)");
    }

    [VerifyTest]
    public void AConstantUsedAsAChainBound_IsRewrittenTheSameWay()
    {
        // Island arguments are check text, not raw text: a private const bound bakes by value
        // exactly as it does in an Ensure condition. Carried raw, this emitted CS0103 in the
        // companion - the multi-target work is what surfaced it.
        var region = Region(
            "    private const int Max = 40;",
            "rules.Require(x.Name).Length(2, Max);"
        );

        region.Should().Contain("x.Name.Length > 40");
        region.Should().NotContain("ModelRules.Max");
    }

    [VerifyTest]
    public void AnIfCondition_IsRewrittenTheSameWay()
    {
        // Control flow is C# now, and its conditions transcribe under the same rewrites the
        // island arguments do.
        var region = Region(
            "    internal const int Max = 10;",
            "if (x.Count <= Max) { rules.Require(x.Name); }"
        );

        region.Should().Contain("global::Sample.ModelRules.Max");
    }

    [VerifyTest]
    public void AGenericMethod_IsQualified()
    {
        var region = Region(
            "    internal static bool Positive<T>(T value) where T : System.IComparable<T> => value.CompareTo(default!) > 0;",
            "rules.Ensure(Positive<int>(x.Count), message: \"The count must be positive.\");"
        );

        region.Should().Contain("global::Sample.ModelRules.Positive<int>(x.Count)");
    }

    [VerifyTest]
    public void ANestedType_IsQualified()
    {
        var region = Region(
            "    internal static class Limits { public const int Max = 10; }",
            "rules.Ensure(x.Count <= Limits.Max);"
        );

        region.Should().Contain("global::Sample.ModelRules.Limits.Max");
    }

    /// <summary>
    /// A rules class declared inside another type reaches that type's members by their bare
    /// names, and the companion is not declared inside it.
    /// </summary>
    [VerifyTest]
    public void AMemberOfTheTypeThatEnclosesTheRulesClass_IsQualifiedWithThatType()
    {
        var result = GeneratorHarness.Run(
            """
            using ValidationModules;

            namespace Sample;

            public sealed record Model { public int Count { get; init; } }

            public static class Catalog {
                internal const int Max = 10;
                private const int Min = 1;
                internal static bool Ok(Model model) => true;
                internal enum Size { Small = 1 }

                public sealed class ModelRules : IValidationRulesFor<Model> {
                    public static void Describe(ValidationRules<Model> rules, Model x) {
                        rules.Ensure(x.Count <= Max && x.Count >= Min && Ok(x) && x.Count != (int)Size.Small);
                    }
                }
            }
            """
        );

        result.CompilationErrors.Should().BeEmpty();

        var region = result.Sources.Single(source => source.Key.Contains("_Rules")).Value;

        region.Should().Contain("global::Sample.Catalog.Max");
        region.Should().Contain("x.Count >= 1");
        region.Should().Contain("global::Sample.Catalog.Ok(x)");
        region.Should().Contain("(int)global::Sample.Catalog.Size.Small");
    }

    [VerifyTest]
    public void APrivateNestedType_IsVM3004()
    {
        var result = Run(
            "    private static class Limits { public const int Max = 10; }",
            "rules.Ensure(x.Count <= Limits.Max);"
        );

        var reported = Single(result.Diagnostics, d => d.Id == "VM3004");

        reported.GetMessage().Should().Contain("Limits");
    }

    // -- what is left alone ---------------------------------------------------------------------

    [VerifyTest]
    public void AMemberOfAnotherClass_IsUntouched()
    {
        var result = GeneratorHarness.Run(
            """
            using ValidationModules;

            namespace Sample;

            public static class Limits { public const int Max = 10; }

            public sealed record Model { public int Count { get; init; } }

            public sealed class ModelRules : IValidationRulesFor<Model> {
                public static void Describe(ValidationRules<Model> rules, Model x) {
                    rules.Ensure(x.Count <= Limits.Max);
                }
            }
            """
        );

        result.CompilationErrors.Should().BeEmpty();
        result.Sources.Single(s => s.Key.Contains("_Rules")).Value.Should().Contain("Limits.Max");
    }

    /// <summary>
    /// A static local function names the rules class as its containing type, but it is not a
    /// member. It is transcribed with the body, so qualifying its call failed with CS0117.
    /// </summary>
    [VerifyTest]
    [Row("static bool")]
    [Row("bool")]
    public void ALocalFunction_IsCalledAsWritten(string declaration)
    {
        var region = Region(
            string.Empty,
            $$"""
            rules.Ensure(IsLong(x.Name), message: "The name is too short.");
                    {{declaration}} IsLong(string? name) => name is { Length: > 2 };
            """
        );

        region.Should().Contain("!(IsLong(x.Name))");
        region.Should().NotContain("ModelRules.IsLong");
    }

    [VerifyTest]
    public void TheSubjectParameterIsNotRewritten()
    {
        var region = Region(string.Empty, "rules.Ensure(x.Count > 0);");

        region.Should().Contain("x.Count > 0");
        region.Should().NotContain("ModelRules.x");
    }

    // -- private -------------------------------------------------------------------------------

    /// <summary>
    /// A private member cannot be reached even qualified. A constant is the one thing that can
    /// cross by value without the region and the author's file being able to disagree, because C#
    /// already bakes a const at every use site.
    /// </summary>
    [VerifyTest]
    [Row("    private const int Max = 10;", "x.Count <= Max", "10")]
    [Row("    private const string Max = \"ab\";", "x.Name == Max", "\"ab\"")]
    [Row("    private const bool Max = true;", "x.Count > 0 == Max", "true")]
    public void APrivateConstant_IsCarriedAcrossByValue(
        string member,
        string condition,
        string expected
    )
    {
        var region = Region(member, $"rules.Ensure({condition});");

        region.Should().Contain(expected);
        region.Should().NotContain("ModelRules.Max");
    }

    [VerifyTest]
    public void APrivateMethod_IsVM3004RatherThanAnErrorInGeneratedCode()
    {
        var result = Run(
            "    private static bool Ok(Model v) => true;",
            "rules.Ensure(x.Count > 0 && Ok(x));"
        );

        result.Diagnostics.Should().Contain(d => d.Id == "VM3004");
    }

    [VerifyTest]
    public void APrivateStaticReadonlyField_IsVM3004()
    {
        var result = Run(
            "    private static readonly int Max = 10;",
            "rules.Ensure(x.Count <= Max);"
        );

        var reported = Single(result.Diagnostics, d => d.Id == "VM3004");

        reported.GetMessage().Should().Contain("Max");
        reported.GetMessage().Should().Contain("Make it internal");
    }

    /// <summary>
    /// Every C# constant type reads back as the same value <b>and</b> the same type. The suffix is
    /// not decoration - without it <c>1.5</c> is a double where a decimal was meant, and <c>10</c>
    /// is an int where a double was.
    /// </summary>
    [VerifyTest]
    [Row("decimal", "1.5m", "1.5m")]
    [Row("double", "1.5", "1.5D")]
    [Row("double", "10.0", "10D")]
    [Row("float", "1.5f", "1.5F")]
    [Row("long", "10L", "10L")]
    [Row("uint", "10U", "10U")]
    [Row("ulong", "10UL", "10UL")]
    [Row("short", "10", "10")]
    public void APrivateConstantOfAnyNumericType_IsWrittenBackWithItsType(
        string type,
        string literal,
        string expected
    )
    {
        var region = Region(
            $"    private const {type} Max = {literal};",
            "rules.Ensure(x.Count <= (double)Max);"
        );

        region.Should().Contain(expected);
    }

    /// <summary>
    /// Round-trip formatting, not the default. Shortest-round-trip <c>ToString</c> only became the
    /// default in .NET Core 3.0, and this generator is netstandard2.0 and may be loaded into a .NET
    /// Framework host — where the default would quietly drop the last two digits here.
    /// </summary>
    [VerifyTest]
    public void ADoubleConstant_KeepsEveryDigit()
    {
        var region = Region(
            "    private const double Max = 1.2345678901234567;",
            "rules.Ensure(x.Count <= Max);"
        );

        region.Should().Contain("1.2345678901234567D");
    }

    /// <summary>
    /// A decimal carries its scale, and the two are the same value but not the same representation.
    /// </summary>
    [VerifyTest]
    public void ADecimalConstant_KeepsItsScale()
    {
        var region = Region(
            "    private const decimal Max = 1.50m;",
            "rules.Ensure(x.Count <= (double)Max);"
        );

        region.Should().Contain("1.50m");
    }

    /// <summary>
    /// An enum constant arrives as its underlying number, so the cast is what makes it read back as
    /// itself. A cast rather than a member name because a value need not name one — a `[Flags]`
    /// combination is an ordinary constant.
    /// </summary>
    [VerifyTest]
    public void AnEnumConstant_IsWrittenBackAsACast()
    {
        var result = GeneratorHarness.Run(
            """
            using ValidationModules;

            namespace Sample;

            public enum Status { Draft = 0, Active = 1 }

            public sealed record Model { public Status Status { get; init; } }

            public sealed class ModelRules : IValidationRulesFor<Model> {
                private const Status Wanted = Status.Active;

                public static void Describe(ValidationRules<Model> rules, Model x) {
                    rules.Ensure(x.Status == Wanted);
                }
            }
            """
        );

        result.CompilationErrors.Should().BeEmpty();
        result
            .Sources.Single(source => source.Key.Contains("_Rules"))
            .Value.Should()
            .Contain("(global::Sample.Status)1");
    }

    [VerifyTest]
    public void ANullConstant_IsWrittenBackAsNull()
    {
        var region = Region(
            "    private const string? Missing = null;",
            "rules.Ensure(x.Name != Missing);"
        );

        region.Should().Contain("x.Name != null");
    }

    /// <summary>
    /// The three floating-point values that have no literal form are named instead.
    /// </summary>
    [VerifyTest]
    [Row("double.NaN", "double.NaN")]
    [Row("double.PositiveInfinity", "double.PositiveInfinity")]
    [Row("double.NegativeInfinity", "double.NegativeInfinity")]
    public void AFloatingPointConstantWithNoLiteralForm_IsNamed(string literal, string expected)
    {
        var region = Region(
            $"    private const double Max = {literal};",
            "rules.Ensure(x.Count <= Max);"
        );

        region.Should().Contain(expected);
    }
}
