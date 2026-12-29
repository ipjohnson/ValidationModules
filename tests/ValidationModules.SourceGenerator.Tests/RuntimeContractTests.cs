using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using ValidationModules.SourceGenerator.Impl;

namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// VM5001, version lockstep. Plan §7.5.
/// </summary>
/// <remarks>
/// The probe is exercised against hand-built compilations rather than through
/// <see cref="GeneratorHarness"/>, because the harness always references the real runtime and so can
/// only ever produce the passing case. Declaring a second <c>RuntimeContract</c> in harness source
/// would not help either - two definitions of one metadata name make
/// <c>GetTypeByMetadataName</c> return null, which is the missing case, not the old one.
/// </remarks>
public partial class RuntimeContractTests
{
    [VerifyTest]
    public void Probe_ReportsWhenRuntimeIsAbsent()
    {
        var diagnostic = NotNull(EmitterContract.Probe(Compile("")));

        diagnostic.Id.Should().Be("VM5001");
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Error);
    }

    [VerifyTest]
    public void Probe_ReportsWhenContractIsOlderThanRequired()
    {
        var diagnostic = NotNull(
            EmitterContract.Probe(Compile(MarkerWith(EmitterContract.RequiredRuntimeContract - 1)))
        );

        diagnostic.Id.Should().Be("VM5001");
    }

    [VerifyTest]
    public void Probe_NamesBothVersionsInTheMessage()
    {
        var message = EmitterContract.Probe(Compile(MarkerWith(0)))!.GetMessage();

        message.Should().Contain($"contract {EmitterContract.RequiredRuntimeContract} or later");
        message.Should().Contain("is contract 0");
    }

    [VerifyTest]
    public void Probe_PassesWhenContractMatchesExactly()
    {
        EmitterContract
            .Probe(Compile(MarkerWith(EmitterContract.RequiredRuntimeContract)))
            .Should()
            .BeNull();
    }

    [VerifyTest]
    public void Probe_PassesWhenContractIsNewerThanRequired()
    {
        EmitterContract
            .Probe(Compile(MarkerWith(EmitterContract.RequiredRuntimeContract + 5)))
            .Should()
            .BeNull();
    }

    [VerifyTest]
    public void ResolveRuntimeContract_TreatsAMarkerWithNoVersionFieldAsZero()
    {
        var source = "namespace ValidationModules { public static class RuntimeContract { } }";

        EmitterContract.ResolveRuntimeContract(Compile(source)).Should().Be(0);
    }

    [VerifyTest]
    public void ResolveRuntimeContract_TreatsANonIntegerVersionAsZero()
    {
        var source = """
            namespace ValidationModules {
                public static class RuntimeContract { public const string Version = "1"; }
            }
            """;

        EmitterContract.ResolveRuntimeContract(Compile(source)).Should().Be(0);
    }

    [VerifyTest]
    public void ResolveRuntimeContract_IgnoresANonConstantVersion()
    {
        var source = """
            namespace ValidationModules {
                public static class RuntimeContract { public static readonly int Version = 9; }
            }
            """;

        EmitterContract.ResolveRuntimeContract(Compile(source)).Should().Be(0);
    }

    /// <summary>
    /// The failure mode that would hurt most. A probe that misfires does not degrade one feature -
    /// it fails every build that references the package, so the ordinary path is pinned explicitly
    /// rather than left to be implied by other tests passing.
    /// </summary>
    [VerifyTest]
    public void Generator_DoesNotReportVM5001AgainstTheRealRuntime()
    {
        var result = GeneratorHarness.Run(
            """
            using ValidationModules.Constraints;

            namespace Sample;

            [GenerateValidator]
            public class Person {
                [Required] public string? Name { get; set; }
            }
            """
        );

        result.Diagnostics.Where(diagnostic => diagnostic.Id == "VM5001").Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
    }

    /// <summary>
    /// The emitters in this repo must not require more than the runtime in this repo supplies. A
    /// bump to <see cref="EmitterContract.RequiredRuntimeContract"/> without the matching bump to
    /// <c>RuntimeContract.Version</c> would ship a package that rejects its own sibling.
    /// </summary>
    [VerifyTest]
    public void RequiredContract_DoesNotExceedTheRuntimeInThisRepo()
    {
        EmitterContract
            .RequiredRuntimeContract.Should()
            .BeLessThanOrEqualTo(RuntimeContract.Version);
    }

    /// <summary>
    /// MSBuild hosts read the props rather than the constant, so the two are one value in two files
    /// and nothing but this test keeps them together.
    /// </summary>
    [VerifyTest]
    public void PropsContractVersion_MatchesTheRuntimeConstant()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "ValidationModules.Runtime.props");
        File.Exists(path)
            .Should()
            .BeTrue($"Expected the runtime props to be copied to output at {path}.");

        var match = Regex.Match(
            File.ReadAllText(path),
            @"<ValidationModulesRuntimeContract>\s*(\d+)\s*</ValidationModulesRuntimeContract>"
        );

        match
            .Success.Should()
            .BeTrue("ValidationModulesRuntimeContract is not declared in the runtime props.");
        int.Parse(match.Groups[1].Value).Should().Be(RuntimeContract.Version);
    }

    private static string MarkerWith(int version) =>
        $$"""
            namespace ValidationModules {
                public static class RuntimeContract { public const int Version = {{version}}; }
            }
            """;

    /// <summary>
    /// A compilation carrying only corlib, so the runtime this test project references cannot
    /// satisfy the probe by accident.
    /// </summary>
    private static Compilation Compile(string source) =>
        CSharpCompilation.Create(
            "ContractProbeTests",
            new[] { CSharpSyntaxTree.ParseText(source) },
            new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) },
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );
}
