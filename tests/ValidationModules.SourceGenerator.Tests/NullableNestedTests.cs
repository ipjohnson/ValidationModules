namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// <c>[ValidateNested]</c> on a nullable value type.
/// </summary>
/// <remarks>
/// The descent target is the underlying type. Reading the property's own type instead named
/// <c>System.Nullable</c>, and the validator name is built by appending <c>Validator</c> to it - so
/// the emitted file referenced <c>global::System.NullableValidator</c>, which does not exist. CS0234
/// inside generated code, with no diagnostic to say why.
/// </remarks>
public partial class NullableNestedTests
{
    private const string Source = """
        using ValidationModules.Constraints;

        namespace Sample;

        public readonly record struct Money {
            [Required] public string? Currency { get; init; }
        }

        public sealed record Invoice {
            [ValidateNested] public Money? Total { get; init; }
        }
        """;

    [VerifyTest]
    public void NullableStruct_Compiles()
    {
        var result = GeneratorHarness.Run(Source);

        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void NullableStruct_DescendsThroughTheUnderlyingTypesValidator()
    {
        var result = GeneratorHarness.Run(Source);

        var emitted = result.Sources["Sample.InvoiceValidator.g.cs"];

        emitted.Should().Contain("IValidatorFor<global::Sample.Money>");
        emitted.Should().NotContain("NullableValidator");
    }

    [VerifyTest]
    public void NullableStruct_RaisesNoDiagnostic()
    {
        // It is a supported shape, not a rejected one - the value types and nullable value types
        // already covered elsewhere would be odd to accept everywhere but here.
        GeneratorHarness.Run(Source).Diagnostics.Should().BeEmpty();
    }

    [VerifyTest]
    public void NonNullableStruct_IsUnaffected()
    {
        var result = GeneratorHarness.Run(
            """
            using ValidationModules.Constraints;

            namespace Sample;

            public readonly record struct Money {
                [Required] public string? Currency { get; init; }
            }

            public sealed record Invoice {
                [ValidateNested] public Money Total { get; init; }
            }
            """
        );

        result.CompilationErrors.Should().BeEmpty();
        result
            .Sources["Sample.InvoiceValidator.g.cs"]
            .Should()
            .Contain("IValidatorFor<global::Sample.Money>");
    }
}
