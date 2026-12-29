using ValidationModules.SourceGenerator.Tests.Infrastructure;

namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// <c>ValidationModules_FailFast</c>: on unless the project turns it off.
/// </summary>
/// <remarks>
/// The property exists because the returns are not free - 54 bytes per report site on an osx-arm64
/// Native AOT publish, 27 KB across 500 sites. ILC cannot trim them, because
/// <c>ValidationErrorCollector.StopMode</c> is a runtime field with a public setter, so a consumer
/// who never sets the mode would otherwise carry the cost with no way to decline it.
/// </remarks>
public partial class FailFastGateTests
{
    private const string Source = """
        using ValidationModules.Constraints;

        namespace Sample;

        public sealed record Address {
            [Required]
            public string? PostalCode { get; init; }
        }

        public sealed record Pet {
            [Required]
            public string? Name { get; init; }

            [ValidateNested]
            public Address? Home { get; init; }
        }
        """;

    [VerifyHelper]
    private static string Emit(params (string Key, string Value)[] properties)
    {
        var result = GeneratorHarness.Run(Source, properties);

        result.CompilationErrors.Should().BeEmpty();

        return result.Sources.Single(source => source.Key.Contains("PetValidator")).Value;
    }

    [VerifyTest]
    public void Unset_EmitsTheReturns()
    {
        var body = Emit();

        body.Should()
            .Contain(
                "if (string.IsNullOrWhiteSpace(value.Name) && global::ValidationModules.ValidationContextExtensions.ReportRequired(ctx, \"name\", value: value.Name).ShouldStop)"
            );
        body.Should().Contain("return global::ValidationModules.ValidationFlow.Stop;");
    }

    [VerifyTest]
    [Row("Disabled")]
    [Row("disabled")]
    [Row("false")]
    [Row("False")]
    public void TurnedOff_DiscardsTheAnswerInstead(string setting)
    {
        var body = Emit(("ValidationModules_FailFast", setting));

        body.Should().Contain("if (string.IsNullOrWhiteSpace(value.Name))");
        body.Should()
            .Contain(
                "global::ValidationModules.ValidationContextExtensions.ReportRequired(ctx, \"name\", value: value.Name);"
            );
        body.Should().NotContain("ShouldStop");
        body.Should().NotContain("return global::ValidationModules.ValidationFlow.Stop;");
    }

    /// <summary>
    /// Any other value means on, as an unrecognised <c>ValidationModules_DataAnnotations</c> means
    /// "compile". A typo therefore keeps the safer behaviour, and VM5004 names it.
    /// </summary>
    [VerifyTest]
    [Row("Enabled")]
    [Row("true")]
    [Row("Off")]
    public void AnythingElse_LeavesItOn(string setting)
    {
        var body = Emit(("ValidationModules_FailFast", setting));

        body.Should().Contain("ShouldStop");
    }

    /// <summary>
    /// The signature is the interface's and does not move - only the body does. A per-project
    /// return type would make the assemblies incompatible with each other.
    /// </summary>
    [VerifyTest]
    [Row(null)]
    [Row("Disabled")]
    public void EitherWay_TheSignatureAndTerminalReturnAreTheSame(string? setting)
    {
        var body = setting is null ? Emit() : Emit(("ValidationModules_FailFast", setting));

        body.Should()
            .Contain(
                "public global::ValidationModules.ValidationFlow Validate(ref global::ValidationModules.ValidationContext context"
            );
        body.Should().Contain("return global::ValidationModules.ValidationFlow.Continue;");
    }

    [VerifyTest]
    public void TurnedOff_TheNestedDescentAlsoDiscards()
    {
        var body = Emit(("ValidationModules_FailFast", "Disabled"));

        body.Should().Contain("validatorsHome[vi].Validate(ref ctxHome, nestedHome);");
    }

    /// <summary>The boolean path never had returns to gate; it is unchanged either way.</summary>
    [VerifyTest]
    [Row(null)]
    [Row("Disabled")]
    public void IsValid_IsUnaffected(string? setting)
    {
        var body = setting is null ? Emit() : Emit(("ValidationModules_FailFast", setting));
        var isValid = body[body.IndexOf("public bool IsValid", System.StringComparison.Ordinal)..];

        isValid.Should().Contain("return false;");
    }
}
