using ValidationModules.Runtime.Tests.Infrastructure;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace ValidationModules.Runtime.Tests;

public partial class ValidationErrorCollectorTests
{
    [VerifyTest]
    public void ToResult_NoErrors_ReturnsTheSharedValidInstance()
    {
        var collector = new ValidationErrorCollector();

        collector.ToResult().Should().BeSameAs(ValidationResult.Valid);
    }

    [VerifyTest]
    public void Reset_ClearsErrors()
    {
        var collector = new ValidationErrorCollector();
        new ValidationContext(collector).Push("home").Report("postalCode", "required", "x");

        collector.Reset();
        new ValidationContext(collector).Push("work").Report("postalCode", "required", "x");

        Single(collector.ToResult().Errors).Field.Should().Be("work.postalCode");
    }

    [VerifyTest]
    public void Reset_ReusedAcrossManyPasses_KeepsPathsCorrect()
    {
        var collector = new ValidationErrorCollector();

        for (var pass = 0; pass < 50; pass++)
        {
            collector.Reset();

            var context = new ValidationContext(collector);
            context.PushIndex("toys", pass).Push("owner").Report("name", "required", "x");

            Single(collector.ToResult().Errors).Field.Should().Be($"toys[{pass}].owner.name");
        }
    }

    [VerifyTest]
    public void HasBlockingErrorsSince_AMarkFromBeforeReset_CountsEverythingRecordedSince()
    {
        // The node the mark names left the chain with the reset, so the walk reaches the end, and
        // every failure it passes was recorded after the mark was taken.
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        context.Report("name", "required", "x");

        var mark = context.Mark();

        collector.Reset();

        context.HasBlockingErrorsSince(mark).Should().BeFalse();

        context.Report("name", "required", "x");

        context.HasBlockingErrorsSince(mark).Should().BeTrue();
    }

    [VerifyTest]
    public void ToResult_SnapshotsRatherThanWrapping()
    {
        // A pooled collector resets under a result the caller is still holding. If ToResult wrapped
        // the live list instead of copying it, that result would silently empty.
        var collector = new ValidationErrorCollector();
        new ValidationContext(collector).Report("name", "required", "x");

        var result = collector.ToResult();
        collector.Reset();

        Single(result.Errors);
    }

    [VerifyTest]
    public void Push_ManySequentialSiblings_EachKeepsItsOwnPath()
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        // One at a time, as a generated loop does: the buffer slot for this depth is rewritten per
        // iteration and read before the next iteration touches it.
        for (var i = 0; i < 100; i++)
        {
            context.PushIndex("toys", i).Report("name", "required", "x");
        }

        var fields = collector.ToResult().Errors.Select(error => error.Field).ToArray();

        fields.Should().HaveCount(100);
        fields.Should().Equal(Enumerable.Range(0, 100).Select(i => $"toys[{i}].name"));
    }

    [VerifyTest]
    public void Reset_RepeatedPasses_KeepOrderAndCarryNothingOver()
    {
        // The chain is stored newest-first and unwound by ToResult, so declaration order depends on
        // that reversal rather than on the order things were linked. Getting it wrong shows up as
        // reversed errors or a stale one reappearing, neither of which a single-pass test catches.
        var collector = new ValidationErrorCollector();

        for (var pass = 0; pass < 5; pass++)
        {
            collector.Reset();

            var context = new ValidationContext(collector);
            for (var i = 0; i < 4 + pass; i++)
            {
                context.Report($"field{i}", "required", $"pass {pass}");
            }

            var errors = collector.ToResult().Errors;

            errors.Should().HaveCount(4 + pass);
            errors
                .Select(error => error.Field)
                .Should()
                .Equal(Enumerable.Range(0, 4 + pass).Select(i => $"field{i}"));
            foreach (var error in errors)
            {
                error.Message.Should().Be($"pass {pass}");
            }
        }
    }

    [VerifyTest]
    public void Reset_ShrinkingPass_DoesNotLeakTheLongerPassBehindIt()
    {
        var collector = new ValidationErrorCollector();
        var first = new ValidationContext(collector);

        for (var i = 0; i < 10; i++)
        {
            first.Report($"field{i}", "required", "x");
        }

        collector.Reset();
        new ValidationContext(collector).Report("only", "required", "x");

        Single(collector.ToResult().Errors).Field.Should().Be("only");
        collector.Count.Should().Be(1);
    }

    [VerifyTest]
    public void Add_PrePathedError_IsTakenAsGiven()
    {
        var collector = new ValidationErrorCollector();

        collector.Add(new ValidationError("Home.PostalCode", "required", "x"));

        Single(collector.ToResult().Errors).Field.Should().Be("Home.PostalCode");
    }

    [VerifyTest]
    public async Task ConcurrentValidations_EachWithItsOwnCollector_RecordEveryPathExactly(
        CancellationToken cancellationToken
    )
    {
        // A pass is single-threaded: its contexts share one depth-indexed path buffer, so two
        // branches walking at once would overwrite each other's segments. Concurrency is supported
        // by giving each branch its own collector and merging, which also measured faster than
        // sharing one under a lock.
        const int branches = 200;

        using var gate = new SemaphoreSlim(0);

        var tasks = Enumerable
            .Range(0, branches)
            .Select(i =>
                Task.Run(async () =>
                {
                    await gate.WaitAsync(cancellationToken);

                    var collector = new ValidationErrorCollector();
                    var context = new ValidationContext(collector);
                    context.PushIndex("toys", i).Report("name", "required", "x");

                    return collector.ToResult();
                })
            )
            .ToArray();

        gate.Release(branches);
        var results = await Task.WhenAll(tasks);

        var fields = results
            .SelectMany(result => result.Errors)
            .Select(error => error.Field)
            .ToArray();

        fields.Should().HaveCount(branches);
        fields.Distinct().Should().HaveCount(branches);
    }
}
