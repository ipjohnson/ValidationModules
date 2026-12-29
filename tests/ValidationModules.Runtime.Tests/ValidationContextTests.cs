using ValidationModules.Runtime.Tests.Infrastructure;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace ValidationModules.Runtime.Tests;

/// <summary>
/// Pins the path shapes and the ordering guarantees. Two engines
/// producing "the same" errors in different orders are not substitutable, so these are the
/// assertions the conformance suite will eventually run against every engine.
/// </summary>
public partial class ValidationContextTests
{
    [VerifyTest]
    public void TheResolvedFieldNamesFlag_TakesPaddingTheStructAlreadyHad()
    {
        // Every descent copies the context, so a field that grew it would cost on every Push.
        System.Runtime.CompilerServices.Unsafe.SizeOf<ValidationContext>().Should().Be(32);
    }

    [VerifyTest]
    public void Add_RootField_HasNoPathPrefix()
    {
        var result = PetValidator.Instance.Validate(new Pet { Toys = [new Toy { Name = "ball" }] });

        result.Errors[0].Field.Should().Be("name");
    }

    [VerifyTest]
    public void Push_NestedObject_PrefixesFieldWithParent()
    {
        var pet = ValidPet() with { Home = new Address() };

        var result = PetValidator.Instance.Validate(pet);

        result.Errors.Should().Contain(error => error.Field == "home.postalCode");
    }

    [VerifyTest]
    public void PushIndex_CollectionElement_UsesBracketedIndex()
    {
        var pet = ValidPet() with { Toys = [new Toy { Name = "ball" }, new Toy()] };

        var result = PetValidator.Instance.Validate(pet);

        Single(result.Errors).Field.Should().Be("toys[1].name");
    }

    [VerifyTest]
    public void Push_SequentialSiblingDescents_EachReportItsOwnPath()
    {
        // The shape every engine emits: descend, use, unwind, descend again. The emitter scopes
        // each child context to its own if-block or loop iteration, and EachRule/NestedRule do the
        // same, so two sibling contexts are never live at once.
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        {
            var home = context.Push("home");
            home.Report("postalCode", "required", "x");
        }

        {
            var work = context.Push("work");
            work.Report("postalCode", "required", "x");
        }

        collector
            .ToResult()
            .Errors.Select(error => error.Field)
            .Should()
            .Equal(["home.postalCode", "work.postalCode"]);
    }

    [VerifyTest]
    public void Push_ParentAddsAfterAChildHasUnwound_StillReportsItsOwnPath()
    {
        // A parent context stays valid across a completed child descent - the child's segments sit
        // above the parent's depth and are never read from it. This is what makes a validator able
        // to descend into a nested object and then report on its own fields afterwards.
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        context.Push("home").Report("postalCode", "required", "x");
        context.PushIndex("toys", 7).Report("name", "required", "x");
        context.Report("id", "required", "x");

        collector
            .ToResult()
            .Errors.Select(error => error.Field)
            .Should()
            .Equal(["home.postalCode", "toys[7].name", "id"]);
    }

    [VerifyTest]
    public void AddHere_AddsAgainstTheObjectRatherThanAField()
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        context.Push("home").ReportHere("incomplete", "address is incomplete.");

        Single(collector.ToResult().Errors).Field.Should().Be("home");
    }

    [VerifyTest]
    public void Push_TwoDeep_ReportsEverySegment()
    {
        // The boundary case for elision: two descents is the whole path, so the marker must not
        // appear. Getting this off by one would put `...` into the commonest nested shape there is.
        var collector = new ValidationErrorCollector();

        new ValidationContext(collector)
            .Push("body")
            .PushIndex("lines", 3)
            .Report("sku", "required", "x");

        Single(collector.ToResult().Errors).Field.Should().Be("body.lines[3].sku");
    }

    [VerifyTest]
    public void Push_ThreeDeep_ElidesTheMiddleAndSaysSo()
    {
        var collector = new ValidationErrorCollector();

        new ValidationContext(collector)
            .Push("body")
            .Push("order")
            .Push("address")
            .Report("postalCode", "required", "x");

        Single(collector.ToResult().Errors).Field.Should().Be("body...address.postalCode");
    }

    [VerifyTest]
    public void Push_FarDeeper_StillKeepsOnlyOutermostAndImmediateParent()
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector).Push("body");

        for (var i = 0; i < 20; i++)
        {
            context = context.Push($"level{i}");
        }

        context.Report("name", "required", "x");

        Single(collector.ToResult().Errors).Field.Should().Be("body...level19.name");
    }

    [VerifyTest]
    public void Push_IndexedOutermostSegment_KeepsItsIndex()
    {
        // Rendering `toys.owner.name` for what is really `toys[3].owner.name` would not be a
        // shortened path, it would be a false one - it asserts an object at `toys`.
        var collector = new ValidationErrorCollector();

        new ValidationContext(collector)
            .PushIndex("toys", 3)
            .Push("owner")
            .Report("name", "required", "x");

        Single(collector.ToResult().Errors).Field.Should().Be("toys[3].owner.name");
    }

    [VerifyTest]
    public void Push_IndexAndKeyOnBothRetainedSegments_SurviveElision()
    {
        var collector = new ValidationErrorCollector();

        new ValidationContext(collector)
            .PushIndex("lines", 2)
            .Push("shipTo")
            .PushKey("tags", "a")
            .Report("value", "required", "x");

        Single(collector.ToResult().Errors).Field.Should().Be("lines[2]...tags[a].value");
    }

    [VerifyTest]
    public void AddHere_AtDepth_PathsTheObjectRatherThanAField()
    {
        var collector = new ValidationErrorCollector();

        new ValidationContext(collector)
            .Push("body")
            .Push("order")
            .PushIndex("lines", 4)
            .ReportHere("incomplete", "line is incomplete.");

        Single(collector.ToResult().Errors).Field.Should().Be("body...lines[4]");
    }

    [VerifyTest]
    public void Push_PastMaxDepth_ThrowsRatherThanOverflowingTheStack()
    {
        var context = new ValidationContext(new ValidationErrorCollector());

        for (var i = 0; i < ValidationErrorCollector.DefaultDepthLimit; i++)
        {
            context = context.Push("child");
        }

        var exception = ThrowsExactly<InvalidOperationException>(() => context.Push("child"));

        exception.Message.Should().Contain("cycle");
    }

    [VerifyTest]
    public void Validate_MultipleFailures_EmitsInDeclarationOrder()
    {
        var pet = new Pet { Home = new Address(), Toys = [new Toy()] };

        var result = PetValidator.Instance.Validate(pet);

        result
            .Errors.Select(error => error.Field)
            .Should()
            .Equal(["name", "home.postalCode", "toys[0].name"]);
    }

    [VerifyTest]
    public void Validate_FailedRequired_SuppressesOtherConstraintsOnTheSameField()
    {
        var pet = ValidPet() with { Name = "   " };

        var result = PetValidator.Instance.Validate(pet);

        var error = Single(result.Errors);
        error.Code.Should().Be("required");
    }

    [VerifyTest]
    public void Validate_MultipleFailures_CollectsAllOfThem()
    {
        var pet = new Pet { Home = new Address(), Toys = [new Toy(), new Toy()] };

        var result = PetValidator.Instance.Validate(pet);

        result.Errors.Should().HaveCount(4);
    }

    [VerifyTest]
    public void ErrorCount_SnapshottedAroundABlock_DetectsLocalFailure()
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        var before = context.ErrorCount;
        context.Report("name", "required", "x");
        var after = context.ErrorCount;

        before.Should().Be(0);
        after.Should().Be(1);
    }

    [VerifyTest]
    public void HasBlockingErrorsSince_CountsOnlyErrorsRecordedAfterTheMark()
    {
        var context = new ValidationContext(new ValidationErrorCollector());

        context.Report("parent", "required", "x");

        var mark = context.Mark();

        context.HasBlockingErrorsSince(mark).Should().BeFalse();

        context.Report("note", "advisory", "x", ValidationSeverity.Warning);
        context.Report("note", "fyi", "x", ValidationSeverity.Info);

        context.HasBlockingErrorsSince(mark).Should().BeFalse();

        context.Push("home").Report("postalCode", "required", "x");

        context.HasBlockingErrorsSince(mark).Should().BeTrue();
    }

    [VerifyTest]
    public void HasBlockingErrorsSince_TheDefaultMark_IsTheStartOfThePass()
    {
        var context = new ValidationContext(new ValidationErrorCollector());

        context.HasBlockingErrorsSince(default).Should().BeFalse();

        context.Report("name", "required", "x");

        context.HasBlockingErrorsSince(default).Should().BeTrue();
    }

    [VerifyTest]
    public void MarkAndHasBlockingErrorsSince_AllocateNothing()
    {
        // Generated validators with object-level rules take a mark on every pass, clean ones
        // included, so neither half may cost an allocation.
        var context = new ValidationContext(new ValidationErrorCollector());

        context.Report("parent", "required", "x");

        var before = GC.GetAllocatedBytesForCurrentThread();
        var blocked = false;

        for (var i = 0; i < 100; i++)
        {
            blocked |= context.HasBlockingErrorsSince(context.Mark());
        }

        (GC.GetAllocatedBytesForCurrentThread() - before).Should().Be(0);
        blocked.Should().BeFalse();
    }

    [VerifyTest]
    public void Constructor_NullCollector_Throws()
    {
        ThrowsExactly<ArgumentNullException>(() => new ValidationContext(null!));
    }

    private static Pet ValidPet() =>
        new()
        {
            Name = "Rex",
            Tag = "tag",
            Sku = "ABC",
            Toys = [new Toy { Name = "ball" }],
        };

    // ---- path mode -----------------------------------------------------------------------

    [VerifyTest]
    public void Bounded_IsTheDefault_AndElidesTheMiddle()
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        context.Push("body").Push("order").Push("address").Report("postalCode", "required", "x");

        Single(collector.ToResult().Errors).Field.Should().Be("body...address.postalCode");
    }

    [VerifyTest]
    public void Full_RendersEverySegmentWalked()
    {
        var collector = new ValidationErrorCollector(ValidationPathMode.Full);
        var context = new ValidationContext(collector);

        context.Push("body").Push("order").Push("address").Report("postalCode", "required", "x");

        Single(collector.ToResult().Errors).Field.Should().Be("body.order.address.postalCode");
    }

    [VerifyTest]
    public void Full_KeepsIndicesAndKeysOnEverySegment()
    {
        var collector = new ValidationErrorCollector(ValidationPathMode.Full);
        var context = new ValidationContext(collector);

        context
            .Push("spec")
            .PushIndex("containers", 2)
            .PushKey("labels", "app")
            .Report("value", "required", "x");

        Single(collector.ToResult().Errors)
            .Field.Should()
            .Be("spec.containers[2].labels[app].value");
    }

    [VerifyTest]
    public void Full_AtDepthOneAndZero_MatchesBounded()
    {
        var full = new ValidationErrorCollector(ValidationPathMode.Full);
        var context = new ValidationContext(full);

        context.Report("id", "required", "x");
        context.Push("home").Report("postalCode", "required", "x");

        full.ToResult()
            .Errors.Select(error => error.Field)
            .Should()
            .Equal(["id", "home.postalCode"]);
    }

    [VerifyTest]
    public void Full_ReportsTheContainerItselfWithAddHere()
    {
        var collector = new ValidationErrorCollector(ValidationPathMode.Full);
        var context = new ValidationContext(collector);

        context.Push("body").PushIndex("lines", 4).ReportHere("invalid", "x");

        Single(collector.ToResult().Errors).Field.Should().Be("body.lines[4]");
    }

    // ---- depth-first contract ------------------------------------------------------------

    [VerifyTest]
    public void Push_TwoLiveSiblingContexts_ThrowsRatherThanReportingTheWrongPath()
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        var first = context.Push("home");
        var second = context.Push("work");

        second.Report("postalCode", "required", "x");

        // `first` now describes a segment that has been overwritten. Reporting it would attribute
        // the error to "work", so it fails instead.
        var exception = ThrowsExactly<InvalidOperationException>(() =>
            first.Report("postalCode", "required", "x")
        );

        exception.Message.Should().Contain("no longer describes where it was created");
    }

    [VerifyTest]
    public void Push_ContextUsedAfterADeeperDescentUnwound_IsStillValid()
    {
        // The legitimate shape: a parent reports on itself after a child has finished.
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        var body = context.Push("body");
        body.Push("address").Report("postalCode", "required", "x");
        body.Report("id", "required", "x");

        collector
            .ToResult()
            .Errors.Select(error => error.Field)
            .Should()
            .Equal(["body.address.postalCode", "body.id"]);
    }

    [VerifyTest]
    public void Push_LoopOverElements_ReusesTheSameDepthWithoutTripping()
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        for (var i = 0; i < 50; i++)
        {
            context.PushIndex("toys", i).Push("owner").Report("name", "required", "x");
        }

        collector.ToResult().Errors.Should().HaveCount(50);
    }
}
