using System.Collections;
using System.Collections.Immutable;
using System.Linq;
using ValidationModules.SourceGenerator.Impl;

namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// The value equality every incremental-generator model depends on.
/// </summary>
/// <remarks>
/// <see cref="ImmutableArray{T}"/> compares by reference, so a record holding one is never equal to
/// a structurally identical rebuild and every downstream stage re-runs on each keystroke. Nothing
/// fails when that goes wrong; the generator just gets slow, which is why it is worth asserting
/// directly rather than hoping a pipeline test would notice.
/// </remarks>
public partial class EquatableArrayTests
{
    private static EquatableArray<string> Of(params string[] values) =>
        new(values.ToImmutableArray());

    [VerifyTest]
    public void StructurallyEqualArrays_AreEqual()
    {
        // The whole reason the type exists: two separately-built arrays with the same contents.
        ((object)Of("a", "b"))
            .Should()
            .Be(Of("a", "b"));
        Of("a", "b").Equals(Of("a", "b")).Should().BeTrue();
        Of("a", "b").GetHashCode().Should().Be(Of("a", "b").GetHashCode());
    }

    [VerifyTest]
    public void DifferentContents_AreNotEqual()
    {
        ((object)Of("a", "c")).Should().NotBe(Of("a", "b"));
    }

    [VerifyTest]
    public void DifferentLengths_AreNotEqual()
    {
        ((object)Of("a", "b")).Should().NotBe(Of("a"));
        ((object)Of("a")).Should().NotBe(Of("a", "b"));
    }

    [VerifyTest]
    public void AnEmptyArray_EqualsAnotherEmptyOne()
    {
        ((object)Of()).Should().Be(EquatableArray<string>.Empty);
        Of().GetHashCode().Should().Be(EquatableArray<string>.Empty.GetHashCode());
    }

    [VerifyTest]
    public void TwoDefaults_AreEqual()
    {
        ((object)default(EquatableArray<string>)).Should().Be(default(EquatableArray<string>));
        default(EquatableArray<string>).GetHashCode().Should().Be(0);
    }

    [VerifyTest]
    public void ADefault_IsNotEqualToAnEmptyArray()
    {
        // Pinned rather than endorsed. Both report Count 0 and enumerate to nothing, so they are
        // observationally the same array, and a model reaching one stage as default and another as
        // Empty compares unequal for no reason a caller could see - the cache miss this type
        // exists to prevent. Changing it is a behaviour change, not a test change.
        ((object)EquatableArray<string>.Empty)
            .Should()
            .NotBe(default(EquatableArray<string>));
    }

    [VerifyTest]
    public void ADefault_ReadsAsAnEmptyArray()
    {
        var array = default(EquatableArray<string>);

        array.Count.Should().Be(0);
        array.Should().BeEmpty();
    }

    [VerifyTest]
    public void CountAndTheIndexer_ReadTheValues()
    {
        var array = Of("a", "b", "c");

        array.Count.Should().Be(3);
        array[1].Should().Be("b");
    }

    [VerifyTest]
    public void ItEnumeratesInOrder()
    {
        Of("a", "b", "c").ToArray().Should().Equal(["a", "b", "c"]);
    }

    [VerifyTest]
    public void TheNonGenericEnumerator_WalksTheSameValues()
    {
        var walked = new List<object?>();

        foreach (var value in (IEnumerable)Of("a", "b"))
        {
            walked.Add(value);
        }

        walked.Should().Equal(["a", "b"]);
    }

    [VerifyTest]
    public void EqualsAgainstAnObject_ComparesByValueAndRejectsOtherTypes()
    {
        Of("a").Equals((object)Of("a")).Should().BeTrue();
        Of("a").Equals((object)"a").Should().BeFalse();
        Of("a").Equals(null).Should().BeFalse();
    }

    [VerifyTest]
    public void ToEquatableArray_CarriesTheSequence()
    {
        ((object)new[] { "a", "b" }.AsEnumerable().ToEquatableArray()).Should().Be(Of("a", "b"));
    }
}
