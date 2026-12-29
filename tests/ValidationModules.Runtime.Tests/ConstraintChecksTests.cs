using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace ValidationModules.Runtime.Tests;

/// <summary>
/// The checks generated validators call instead of writing a comparison.
/// </summary>
/// <remarks>
/// <para>
/// All are reached from emitted code rather than from a consumer's own source, so nothing else
/// would catch a change to them. The floating-point cases in particular are the whole argument for
/// <c>[MultipleOf]</c> accepting <c>double</c> at all, and are pinned here as evidence rather than
/// as a description.
/// </para>
/// <para>
/// The format checks claim bug-for-bug parity with <c>System.ComponentModel.DataAnnotations</c>,
/// so each is run against the real attribute over a canon chosen to reach every branch - the claim
/// is tested, not asserted. Null is outside the canon deliberately: the attributes pass null, and
/// the emitter expresses that as the null guard around the call, so the methods never see one.
/// </para>
/// </remarks>
public partial class ConstraintChecksTests
{
    /// <summary>
    /// Every one of these fails a naive <c>value % 0.01</c> in binary floating point - 0.3 % 0.01 is
    /// 0.00999999999999998 - and every one is a value a specification author would call valid. This
    /// is why the check converts to decimal first.
    /// </summary>
    [VerifyTest]
    [Row(0.3)]
    [Row(1.05)]
    [Row(2.10)]
    [Row(0.07)]
    [Row(99.99)]
    [Row(1234.56)]
    [Row(0.35)]
    public void IsMultipleOf_AcceptsValuesTheNaiveModuloRejects(double value)
    {
        (value % 0.01 == 0).Should().BeFalse("the premise: this value fails a binary-domain check");
        ConstraintChecks.IsMultipleOf(value, 0.01m).Should().BeTrue();
    }

    /// <summary>
    /// The double-to-decimal conversion rounds to 15 significant digits, so accumulated
    /// representation error cancels rather than compounding.
    /// </summary>
    [VerifyTest]
    public void IsMultipleOf_CancelsAccumulatedError()
    {
        ConstraintChecks.IsMultipleOf(0.1 + 0.2, 0.1m).Should().BeTrue();
    }

    [VerifyTest]
    [Row(0.125, 0.01)]
    [Row(1.005, 0.01)]
    [Row(7.0, 5.0)]
    public void IsMultipleOf_RejectsWhatIsNotAMultiple(double value, double divisor)
    {
        ConstraintChecks.IsMultipleOf(value, (decimal)divisor).Should().BeFalse();
    }

    [VerifyTest]
    [Row(0.0)]
    [Row(-10.0)]
    [Row(15.0)]
    public void IsMultipleOf_AcceptsZeroAndNegatives(double value)
    {
        ConstraintChecks.IsMultipleOf(value, 5m).Should().BeTrue();
    }

    /// <summary>
    /// None of these can be shown to be a multiple of anything. Reported as failures rather than
    /// passes, because passing would claim a check ran that did not - and a conversion that
    /// overflows would throw, which this runtime does not do on a validation path.
    /// </summary>
    [VerifyTest]
    [Row(double.NaN)]
    [Row(double.PositiveInfinity)]
    [Row(double.NegativeInfinity)]
    [Row(1e30)]
    [Row(-1e30)]
    public void IsMultipleOf_RejectsWhatItCannotEvaluate(double value)
    {
        ConstraintChecks.IsMultipleOf(value, 0.01m).Should().BeFalse();
    }

    [VerifyTest]
    public void IsMultipleOf_HandlesFloatThroughTheSamePath()
    {
        ConstraintChecks.IsMultipleOf(0.25f, 0.05m).Should().BeTrue();
        ConstraintChecks.IsMultipleOf(0.26f, 0.05m).Should().BeFalse();
    }

    [VerifyTest]
    public void AllUnique_IsTrueForDistinctElements()
    {
        ConstraintChecks.AllUnique(new[] { "a", "b", "c" }).Should().BeTrue();
    }

    [VerifyTest]
    public void AllUnique_IsFalseForARepeat()
    {
        ConstraintChecks.AllUnique(new[] { "a", "b", "a" }).Should().BeFalse();
    }

    [VerifyTest]
    [Row(0)]
    [Row(1)]
    public void AllUnique_IsTrueBelowTwoElements(int count)
    {
        ConstraintChecks.AllUnique(Enumerable.Range(0, count).ToList()).Should().BeTrue();
    }

    /// <summary>
    /// Both sides of the pairwise/set threshold, since they are separate implementations.
    /// </summary>
    [VerifyTest]
    [Row(10)]
    [Row(16)]
    [Row(17)]
    [Row(200)]
    public void AllUnique_AgreesAcrossTheThreshold(int count)
    {
        var distinct = Enumerable.Range(0, count).ToList();
        ConstraintChecks.AllUnique(distinct).Should().BeTrue();

        var repeated = new List<int>(distinct) { 0 };
        ConstraintChecks.AllUnique(repeated).Should().BeFalse();
    }

    /// <summary>
    /// An enumerable with no count and no indexer still validates - the check is typed on
    /// IEnumerable, so the fallback the count constraints need does not arise here.
    /// </summary>
    [VerifyTest]
    public void AllUnique_WalksAnEnumerableWithNoCount()
    {
        static IEnumerable<int> Sequence()
        {
            yield return 1;
            yield return 2;
            yield return 1;
        }

        ConstraintChecks.AllUnique(Sequence()).Should().BeFalse();
    }

    [VerifyTest]
    public void AllUnique_UsesValueEqualityWhereTheElementHasIt()
    {
        ConstraintChecks.AllUnique(new[] { new Point(1, 2), new Point(1, 2) }).Should().BeFalse();
    }

    /// <summary>
    /// The case VM1202 warns about, pinned so the warning's claim stays true: a class with no
    /// equality of its own compares by reference, and two equal-looking elements both pass.
    /// </summary>
    [VerifyTest]
    public void AllUnique_ComparesByReferenceWhereTheElementHasNoEquality()
    {
        ConstraintChecks.AllUnique(new[] { new Opaque("x"), new Opaque("x") }).Should().BeTrue();
    }

    [VerifyTest]
    public void AllUnique_StopsAtNullsRatherThanThrowing()
    {
        ConstraintChecks.AllUnique(new string?[] { null, "a", null }).Should().BeFalse();
        ConstraintChecks.AllUnique(new string?[] { null, "a" }).Should().BeTrue();
    }

    private sealed record Point(int X, int Y);

    private sealed class Opaque(string value)
    {
        public string Value { get; } = value;
    }

    /// <summary>
    /// A float and a double describing the same value must agree. They did not: the float overload
    /// widened to double first, which surfaced the float's representation error and carried it into
    /// the decimal comparison.
    /// </summary>
    [VerifyTest]
    [Row(0.3f)]
    [Row(0.7f)]
    [Row(1.0f)]
    [Row(0.1f)]
    [Row(12.5f)]
    public void IsMultipleOf_Float_AgreesWithTheSameValueAsADouble(float value)
    {
        ConstraintChecks
            .IsMultipleOf(value, 0.1m)
            .Should()
            .Be(ConstraintChecks.IsMultipleOf((double)(decimal)value, 0.1m));
    }

    [VerifyTest]
    [Row(0.3f, true)]
    [Row(0.7f, true)]
    [Row(0.25f, false)]
    [Row(0.05f, false)]
    public void IsMultipleOf_Float_MatchesWhatTheConstraintAuthorWrote(
        float value,
        bool expected
    ) => ConstraintChecks.IsMultipleOf(value, 0.1m).Should().Be(expected);

    [VerifyTest]
    [Row(float.NaN)]
    [Row(float.PositiveInfinity)]
    [Row(float.NegativeInfinity)]
    [Row(float.MaxValue)]
    [Row(float.MinValue)]
    public void IsMultipleOf_Float_RejectsWhatDecimalCannotHold(float value) =>
        ConstraintChecks.IsMultipleOf(value, 0.1m).Should().BeFalse();

    /// <summary>
    /// The input that exhausts a match timeout is the hostile input the timeout exists for. It has
    /// to fail the pattern, because an exception out of <c>Validate</c> is a 500 from an endpoint.
    /// </summary>
    [VerifyTest]
    public void IsMatch_CountsATimeoutAsNoMatch()
    {
        var regex = new Regex("^(a+)+$", RegexOptions.None, TimeSpan.FromMilliseconds(1));
        var hostile = new string('a', 40) + "!";

        // The premise, so a regex engine that learned not to backtrack here fails this loudly
        // rather than letting it pass for the wrong reason.
        ThrowsExactly<RegexMatchTimeoutException>(() => regex.IsMatch(hostile));

        ConstraintChecks.IsMatch(regex, hostile).Should().BeFalse();
    }

    [VerifyTest]
    [Row("aaa", true)]
    [Row("aab", false)]
    [Row("", false)]
    public void IsMatch_AnswersWhatTheRegexAnswers(string value, bool expected) =>
        ConstraintChecks.IsMatch(new Regex("^a+$"), value).Should().Be(expected);

    // The format checks. Each parity theory runs the same input through the real attribute and
    // through the reproduction; the pinned theories state the semantics a reader should be able
    // to learn from this file without opening the BCL.

    [VerifyTest]
    [Row("a@b")]
    [Row("user@example.com")]
    [Row("root@localhost")]
    [Row("")]
    [Row(" ")]
    [Row("@")]
    [Row("a@")]
    [Row("@b")]
    [Row("a@@b")]
    [Row("a@b@c")]
    [Row("a b@c d")]
    [Row("\"a@b\"@example.com")]
    [Row("a@b\r")]
    [Row("a@b\n")]
    [Row("a@\rb")]
    [Row("no-at-sign")]
    [Row("ünïcode@dömain")]
    [Row("a@b ")]
    public void IsEmail_MatchesEmailAddressAttribute(string value) =>
        ConstraintChecks.IsEmail(value).Should().Be(new EmailAddressAttribute().IsValid(value));

    /// <summary>
    /// The semantics in one row each: one interior '@', no line breaks, nothing else. 'a@b' passing
    /// is not leniency to apologise for - RFC 5322's addr-spec permits a dotless domain.
    /// </summary>
    [VerifyTest]
    [Row("a@b", true)]
    [Row("root@localhost", true)]
    [Row("a b@c d", true)]
    [Row("@b", false)]
    [Row("a@", false)]
    [Row("a@b@c", false)]
    [Row("a@b\n", false)]
    public void IsEmail_PinsTheSemantics(string value, bool expected) =>
        ConstraintChecks.IsEmail(value).Should().Be(expected);

    [VerifyTest]
    [Row("+1 (555) 123-4567")]
    [Row("555-1234 ext. 89")]
    [Row("555-1234 ext 89")]
    [Row("555-1234 x89")]
    [Row("555-1234 X89")]
    [Row("555-1234 ext.")]
    [Row("555-1234 ext. abc")]
    [Row("555 ex+t. 12")]
    [Row("x")]
    [Row("ext. 123")]
    [Row("+")]
    [Row("")]
    [Row("abc")]
    [Row("123 456.789(0)")]
    [Row("123#456")]
    [Row("  123  ")]
    public void IsPhone_MatchesPhoneAttribute(string value) =>
        ConstraintChecks.IsPhone(value).Should().Be(new PhoneAttribute().IsValid(value));

    /// <summary>
    /// Above <c>PhoneStackLimit</c> the scratch copy moves to the heap; the answer must not.
    /// </summary>
    [VerifyTest]
    public void IsPhone_LongValues_TakeTheHeapPathToTheSameAnswer()
    {
        var longValid = string.Concat(new string(' ', 200), "555-1234");
        var longInvalid = string.Concat(new string(' ', 200), "abc");

        ConstraintChecks.IsPhone(longValid).Should().Be(new PhoneAttribute().IsValid(longValid));
        ConstraintChecks.IsPhone(longValid).Should().BeTrue();
        ConstraintChecks.IsPhone(longInvalid).Should().BeFalse();
    }

    [VerifyTest]
    [Row("http://example.com")]
    [Row("HTTPS://EXAMPLE.COM")]
    [Row("ftp://files.example.com")]
    [Row("http://")]
    [Row("gopher://example.com")]
    [Row("example.com")]
    [Row("www.example.com")]
    [Row(" http://example.com")]
    [Row("")]
    public void IsUrl_String_MatchesUrlAttribute(string value) =>
        ConstraintChecks.IsUrl(value).Should().Be(new UrlAttribute().IsValid(value));

    /// <summary>
    /// The Uri overload carries the current BCL semantics: absolute, scheme http/https/ftp. On
    /// net8 the attribute itself rejects every <see cref="Uri"/> - the branch arrived later - and
    /// one semantics is emitted for both TFMs, so the parity assertion is version-fenced and the
    /// net8 fence pins the divergence as deliberate rather than hiding it.
    /// </summary>
    [VerifyTest]
    [Row("http://example.com", true)]
    [Row("https://example.com/path", true)]
    [Row("ftp://files.example.com", true)]
    [Row("gopher://example.com", false)]
    [Row("mailto:a@b.com", false)]
    public void IsUrl_Uri_PinsTheSemantics(string uri, bool expected)
    {
        var value = new Uri(uri);

        ConstraintChecks.IsUrl(value).Should().Be(expected);

#if NET10_0_OR_GREATER
        ConstraintChecks.IsUrl(value).Should().Be(new UrlAttribute().IsValid(value));
#else
        new UrlAttribute().IsValid(value).Should().BeFalse();
#endif
    }

    [VerifyTest]
    public void IsUrl_Uri_RejectsARelativeUri() =>
        ConstraintChecks.IsUrl(new Uri("/path", UriKind.Relative)).Should().BeFalse();

    [VerifyTest]
    [Row("4111111111111111")]
    [Row("4111 1111 1111 1111")]
    [Row("4111-1111-1111-1111")]
    [Row(" 4111111111111111 ")]
    [Row("4111111111111112")]
    [Row("")]
    [Row("-")]
    [Row("abc")]
    [Row("41x11")]
    [Row("0")]
    [Row("59")]
    public void IsCreditCard_MatchesCreditCardAttribute(string value) =>
        ConstraintChecks.IsCreditCard(value).Should().Be(new CreditCardAttribute().IsValid(value));

    /// <summary>
    /// An empty string - and a string of only dashes and spaces - has checksum zero and passes,
    /// exactly as the attribute reads it. Pinned so the parity is visibly a choice: [Required] is
    /// the presence check, and [CreditCard] alone accepts absence-shaped values.
    /// </summary>
    [VerifyTest]
    [Row("")]
    [Row("- -")]
    [Row("0")]
    public void IsCreditCard_PassesTheChecksumOnNothing(string value)
    {
        ConstraintChecks.IsCreditCard(value).Should().BeTrue();
        new CreditCardAttribute().IsValid(value).Should().BeTrue();
    }

    [VerifyTest]
    [Row("")]
    [Row("YWJj")]
    [Row("YWJjZA==")]
    [Row("YW Jj")]
    [Row("YWJj===")]
    [Row("!!!")]
    [Row("YWJ")]
    public void IsBase64_MatchesBase64StringAttribute(string value) =>
        ConstraintChecks.IsBase64(value).Should().Be(new Base64StringAttribute().IsValid(value));

    [VerifyTest]
    [Row("photo.png")]
    [Row("photo.PNG")]
    [Row("photo.jpeg")]
    [Row("photo.txt")]
    [Row("photo")]
    [Row("")]
    [Row("photo.png ")]
    [Row("archive.tar.gz")]
    [Row("dir.png/file")]
    public void HasFileExtension_MatchesFileExtensionsAttribute(string value)
    {
        // The runtime receives the set the generator normalizes out of the attribute; this states
        // the default set post-normalization, which the reader's own tests pin against the source.
        string[] normalizedDefault = [".png", ".jpg", ".jpeg", ".gif"];

        ConstraintChecks
            .HasFileExtension(value, normalizedDefault)
            .Should()
            .Be(new FileExtensionsAttribute().IsValid(value));
    }

    [VerifyTest]
    public void HasFileExtension_ComparesCaseInsensitively_AgainstTheLoweredSet()
    {
        ConstraintChecks.HasFileExtension("a.GIF", [".gif"]).Should().BeTrue();
        ConstraintChecks.HasFileExtension("a.gif", [".png"]).Should().BeFalse();
    }
}
