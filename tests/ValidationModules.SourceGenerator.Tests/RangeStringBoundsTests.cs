namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// <c>[Range]</c>'s string-bounds overload, for the types with no constant form in metadata.
/// </summary>
/// <remarks>
/// The bound is parsed against the member's own type at generation time and emitted as a
/// constructor call, which is what <c>RangeAttribute</c>'s documentation has always promised. A
/// bound that does not parse is VM1103 at the declaration, rather than a comparison between a
/// <c>DateOnly</c> and a <c>string</c> inside a generated file.
/// </remarks>
public partial class RangeStringBoundsTests
{
    private static string Model(string member) =>
        $$"""
            using System;
            using ValidationModules.Constraints;

            namespace Sample;

            public record Pet {
            {{member}}
            }
            """;

    [VerifyTest]
    [Row("[Range(\"2000-01-01\", \"2100-01-01\")] public DateOnly Born { get; init; }")]
    [Row("[Range(\"2000-01-01\", \"2100-01-01\")] public DateTime Effective { get; init; }")]
    [Row("[Range(\"0.00\", \"9.99\")] public decimal Price { get; init; }")]
    [Row("[Range(\"00:00:00\", \"23:59:59\")] public TimeSpan Window { get; init; }")]
    [Row("[Range(\"00:00:00\", \"23:59:59\")] public TimeOnly OpensAt { get; init; }")]
    [Row(
        "[Range(\"2000-01-01T00:00:00+00:00\", \"2100-01-01T00:00:00+00:00\")] public DateTimeOffset At { get; init; }"
    )]
    [Row("[Range(\"2000-01-01\", \"2100-01-01\")] public DateOnly? MaybeBorn { get; init; }")]
    [Row("[Range(\"0.00\", \"9.99\")] public decimal? MaybePrice { get; init; }")]
    public void StringBounds_ParseAndCompile(string member)
    {
        var result = GeneratorHarness.Run(Model(member));

        result.Diagnostics.Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void DateOnlyBounds_BecomeConstructorCalls()
    {
        var result = GeneratorHarness.Run(
            Model("[Range(\"2000-01-15\", \"2100-12-31\")] public DateOnly Born { get; init; }")
        );

        var emitted = result.Sources["Sample.PetValidator.g.cs"];

        emitted.Should().Contain("new global::System.DateOnly(2000, 1, 15)");
        emitted.Should().Contain("new global::System.DateOnly(2100, 12, 31)");
        emitted.Should().NotContain("\"2000-01-15\"");
    }

    [VerifyTest]
    public void DecimalBounds_CarryTheSuffixSoTheyDoNotBecomeDoubles()
    {
        var result = GeneratorHarness.Run(
            Model("[Range(\"0.00\", \"9.99\")] public decimal Price { get; init; }")
        );

        result.Sources["Sample.PetValidator.g.cs"].Should().Contain("9.99m");
    }

    [VerifyTest]
    public void TimeSpanBounds_KeepDaysAndMilliseconds()
    {
        var result = GeneratorHarness.Run(
            Model(
                "[Range(\"1.02:03:04.005\", \"9.00:00:00\")] public TimeSpan Window { get; init; }"
            )
        );

        result
            .Sources["Sample.PetValidator.g.cs"]
            .Should()
            .Contain("new global::System.TimeSpan(1, 2, 3, 4, 5)");
    }

    [VerifyTest]
    public void DateTimeBounds_AreUnspecifiedRatherThanTheBuildMachinesZone()
    {
        // A bound written "2000-01-01" carries no zone. Anchoring it to whatever the build machine
        // happened to be in would make the same source mean two things.
        var result = GeneratorHarness.Run(
            Model(
                "[Range(\"2000-01-01\", \"2100-01-01\")] public DateTime Effective { get; init; }"
            )
        );

        result
            .Sources["Sample.PetValidator.g.cs"]
            .Should()
            .Contain("global::System.DateTimeKind.Unspecified");
    }

    /// <summary>
    /// A bound written with a zone is an instant, and keeps it in UTC. The expected text is the
    /// instant worked out by hand rather than by anything that reads the machine's zone, so a build
    /// that converted to local time fails here in any zone but UTC.
    /// </summary>
    [VerifyTest]
    [Row(
        "2024-01-01T00:00:00Z",
        "new global::System.DateTime(2024, 1, 1, 0, 0, 0, 0, global::System.DateTimeKind.Utc)"
    )]
    [Row(
        "2024-01-01T02:00:00+05:00",
        "new global::System.DateTime(2023, 12, 31, 21, 0, 0, 0, global::System.DateTimeKind.Utc)"
    )]
    [Row(
        "2024-01-01T00:00:00-08:00",
        "new global::System.DateTime(2024, 1, 1, 8, 0, 0, 0, global::System.DateTimeKind.Utc)"
    )]
    public void DateTimeBoundWithAZone_KeepsItsInstantInUtc(string bound, string expected)
    {
        var result = GeneratorHarness.Run(
            Model(
                $"[Range(\"{bound}\", \"2100-01-01\")] public DateTime Effective {{ get; init; }}"
            )
        );

        result.CompilationErrors.Should().BeEmpty();
        result.Sources["Sample.PetValidator.g.cs"].Should().Contain(expected);
    }

    /// <summary>
    /// A DateTimeOffset bound without an offset is read as UTC rather than taking the build
    /// machine's offset for that date. One written with an offset keeps it.
    /// </summary>
    [VerifyTest]
    [Row(
        "2024-01-01",
        "new global::System.DateTimeOffset(2024, 1, 1, 0, 0, 0, 0, new global::System.TimeSpan(0, 0, 0))"
    )]
    [Row(
        "2024-07-01T12:30:00",
        "new global::System.DateTimeOffset(2024, 7, 1, 12, 30, 0, 0, new global::System.TimeSpan(0, 0, 0))"
    )]
    [Row(
        "2024-01-01T00:00:00+05:30",
        "new global::System.DateTimeOffset(2024, 1, 1, 0, 0, 0, 0, new global::System.TimeSpan(5, 30, 0))"
    )]
    public void DateTimeOffsetBoundWithoutAnOffset_IsUtc(string bound, string expected)
    {
        var result = GeneratorHarness.Run(
            Model(
                $"[Range(\"{bound}\", \"2100-01-01T00:00:00+00:00\")] public DateTimeOffset At {{ get; init; }}"
            )
        );

        result.CompilationErrors.Should().BeEmpty();
        result.Sources["Sample.PetValidator.g.cs"].Should().Contain(expected);
    }

    [VerifyTest]
    public void DateOnlyBoundWithAZone_TakesTheDateOfTheInstantInUtc()
    {
        var result = GeneratorHarness.Run(
            Model(
                "[Range(\"2024-01-01T00:00:00Z\", \"2100-01-01\")] public DateOnly Born { get; init; }"
            )
        );

        result
            .Sources["Sample.PetValidator.g.cs"]
            .Should()
            .Contain("new global::System.DateOnly(2024, 1, 1)");
    }

    [VerifyTest]
    public void StringBounds_AppearInTheMessageAsWellAsTheComparison()
    {
        // Every site takes the same expression, so the message cannot disagree with the check and
        // the boolean fast path cannot disagree with either: twice in Validate (the comparison and
        // the message it reports) and once more in IsValid, which reuses the comparison.
        var result = GeneratorHarness.Run(
            Model("[Range(\"2000-01-01\", \"2100-01-01\")] public DateOnly Born { get; init; }")
        );

        var emitted = result.Sources["Sample.PetValidator.g.cs"];
        var occurrences =
            emitted
                .Split(["new global::System.DateOnly(2000, 1, 1)"], StringSplitOptions.None)
                .Length - 1;

        occurrences.Should().Be(3);
    }

    [VerifyTest]
    [Row("[Range(\"not-a-date\", \"2100-01-01\")] public DateOnly Born { get; init; }")]
    [Row("[Range(\"2000-01-01\", \"also-not\")] public DateOnly Born { get; init; }")]
    [Row("[Range(\"abc\", \"def\")] public decimal Price { get; init; }")]
    [Row("[Range(\"2000-01-01\", \"2100-01-01\")] public int Age { get; init; }")]
    [Row("[Range(\"25:00:00\", \"26:00:00\")] public TimeOnly OpensAt { get; init; }")]
    public void BoundsThatDoNotParse_AreVM1103(string member)
    {
        var result = GeneratorHarness.Run(Model(member));

        Single(result.Diagnostics, d => d.Id == "VM1103");
    }

    [VerifyTest]
    public void VM1103_NamesTheMemberAndTheTypeItWouldNotParseAs()
    {
        var result = GeneratorHarness.Run(
            Model("[Range(\"not-a-date\", \"2100-01-01\")] public DateOnly Born { get; init; }")
        );

        var message = Single(result.Diagnostics, d => d.Id == "VM1103").GetMessage();

        message.Should().Contain("Born");
        message.Should().Contain("DateOnly");
    }

    [VerifyTest]
    public void BoundsThatDoNotParse_DropTheConstraintRatherThanEmitBrokenCode()
    {
        // The build fails on VM1103 alone, not also on a comparison the compiler cannot make.
        var result = GeneratorHarness.Run(
            Model(
                """
                [Required]
                public string? Name { get; init; }

                [Range("not-a-date", "2100-01-01")]
                public DateOnly Born { get; init; }
                """
            )
        );

        Single(result.Diagnostics, d => d.Id == "VM1103");
        result.CompilationErrors.Should().BeEmpty();
        result
            .Sources["Sample.PetValidator.g.cs"]
            .Should()
            .Contain(
                "global::ValidationModules.ValidationContextExtensions.ReportRequired(ctx, \"name\", value: value.Name)"
            );
    }

    [VerifyTest]
    public void StringBoundsOnAStringMember_AreVM1003AndNotAlsoVM1103()
    {
        // [Range] on a string is unordered, and saying so twice would be worse than saying it once.
        var result = GeneratorHarness.Run(
            Model("[Range(\"a\", \"z\")] public string? Grade { get; init; }")
        );

        Single(result.Diagnostics, d => d.Id == "VM1003");
        result.Diagnostics.Where(d => d.Id == "VM1103").Should().BeEmpty();
    }

    [VerifyTest]
    public void NumericBounds_AreUnaffected()
    {
        var result = GeneratorHarness.Run(
            Model(
                """
                [Range(0, 30)] public int Age { get; init; }
                [Range(0.0, 1.0)] public double Ratio { get; init; }
                [Range(0L, 9000000000L)] public long Ticks { get; init; }
                """
            )
        );

        result.Diagnostics.Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void IntBoundsOnADecimal_StillWorkWithoutBeingRewritten()
    {
        // The int literal already has a type the comparison accepts, so nothing needs resolving.
        var result = GeneratorHarness.Run(
            Model("[Range(0, 30)] public decimal Price { get; init; }")
        );

        result.Diagnostics.Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void ExclusiveBoundsSurviveTheRewrite()
    {
        var result = GeneratorHarness.Run(
            Model(
                "[Range(\"2000-01-01\", \"2100-01-01\", ExclusiveMax = true)] public DateOnly Born { get; init; }"
            )
        );

        result
            .Sources["Sample.PetValidator.g.cs"]
            .Should()
            .Contain(">= new global::System.DateOnly(2100, 1, 1)");
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void DataAnnotationsTypedRangeOverload_IsResolvedToo()
    {
        // [Range(typeof(DateTime), "…", "…")] is the DataAnnotations spelling of the same thing,
        // and reaches the emitter through the same bounds.
        var result = GeneratorHarness.Run(
            """
            using System;
            using System.ComponentModel.DataAnnotations;

            namespace Sample;

            public class Customer {
                [Range(typeof(DateTime), "2000-01-01", "2100-01-01")]
                public DateTime Effective { get; set; }
            }
            """
        );

        result.Diagnostics.Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
    }
}
