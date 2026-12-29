using ValidationModules.Naming;
using ValidationModules.Rules;
using VerificationGlue.Fluent;

namespace ValidationModules.Runtime.Tests;

/// <summary>
/// Pins the selector and predicate text transforms.
/// </summary>
/// <remarks>
/// <see cref="RuleText"/> is compiled into the source generator as well as into the runtime, so
/// these assertions pin the transforms for both. That is the point of sharing the file: the message
/// and the code an <c>Ensure</c> bakes into generated source come from exactly one render, and two
/// implementations would agree only until someone edited one of them.
/// </remarks>
public partial class RuleTextTests
{
    private static string Name(string clr) => CamelCaseFieldNamer.Instance.ToFieldName(clr);

    [VerifyTest]
    [Row("x => x.Age", "Age")]
    [Row("pet => pet.Age", "Age")]
    [Row("(x) => x.Age", "Age")]
    [Row("(Pet x) => x.Age", "Age")]
    [Row("static x => x.Age", "Age")]
    [Row("x =>\n    x.Age", "Age")]
    public void PropertyOfSelector_ReadsTheProperty(string selector, string expected)
    {
        RuleText.PropertyOfSelector(selector).Should().Be(expected);
    }

    [VerifyTest]
    public void PropertyOfSelector_OnANestedPath_TakesTheOutermostProperty()
    {
        // The error is pathed against the property this type owns; "postalCode" belongs to Address.
        RuleText.PropertyOfSelector("x => x.Home.PostalCode").Should().Be("Home");
    }

    [VerifyTest]
    [Row("x => x.Age + 1")]
    [Row("x => 3")]
    [Row("x => Other.Age")]
    [Row(null)]
    public void PropertyOfSelector_OnSomethingThatIsNotAPath_IsNull(string? selector)
    {
        // VM3007's case. Naming the error "age" for "x => x.Age + 1" would be a guess.
        RuleText.PropertyOfSelector(selector).Should().BeNull();
    }

    [VerifyTest]
    [Row("x => x.Start < x.End", "Start")]
    [Row("x => x.Age is >= 0 and <= 30", "Age")]
    [Row("x => !string.IsNullOrWhiteSpace(x.Name)", "Name")]
    [Row("x => Patterns.Sku().IsMatch(x.Sku)", "Sku")]
    public void AnchorOfPredicate_TakesTheFirstMemberOfTheParameter(
        string predicate,
        string expected
    )
    {
        RuleText.AnchorOfPredicate(predicate).Should().Be(expected);
    }

    [VerifyTest]
    public void AnchorOfPredicate_WhenThePredicateNeverReadsItsParameter_IsNull()
    {
        // VM3102's case: nothing to anchor to and no field: supplied.
        RuleText.AnchorOfPredicate("x => Constants.Enabled").Should().BeNull();
    }

    [VerifyTest]
    public void AnchorOfPredicate_DoesNotMistakeAMemberNamedLikeTheParameter()
    {
        // "other.x" is a member of something else. Anchoring to "Name" here would be wrong twice:
        // wrong property, and a property this type does not have.
        RuleText.AnchorOfPredicate("x => Other.x.Name == x.Real").Should().Be("Real");
    }

    [VerifyTest]
    [Row("x => x.Start < x.End", "start < end.")]
    [Row("x => x.Age is >= 0 and <= 30", "age is >= 0 and <= 30.")]
    [Row("x => x.Name.Length is >= 1 and <= 100", "name.Length is >= 1 and <= 100.")]
    [Row("x => !string.IsNullOrWhiteSpace(x.Name)", "!string.IsNullOrWhiteSpace(name).")]
    [Row("x => Patterns.Sku().IsMatch(x.Sku)", "Patterns.Sku().IsMatch(sku).")]
    public void RenderPredicate_StripsTheParameterAndNamesTheMembers(
        string predicate,
        string expected
    )
    {
        RuleText.RenderPredicate(predicate, Name).Should().Be(expected);
    }

    [VerifyTest]
    public void RenderPredicate_NormalizesWhitespace()
    {
        // The runtime gets this text from the compiler and the generator reads it off a syntax node.
        // Both are the expression's source span, but interior trivia in a multi-line lambda is where
        // they would part company - and a reformatted lambda must not change a message either way.
        RuleText
            .RenderPredicate("x =>\n        x.Start\n            < x.End", Name)
            .Should()
            .Be(RuleText.RenderPredicate("x => x.Start < x.End", Name));
    }

    [VerifyTest]
    public void RenderPredicate_LeavesStringLiteralsAlone()
    {
        // "x." inside a literal is text, not a member access, and collapsing its spaces would edit
        // data the author wrote deliberately.
        RuleText
            .RenderPredicate("x => x.Sku.StartsWith(\"x.  INT\")", Name)
            .Should()
            .Be("sku.StartsWith(\"x.  INT\").");
    }

    [VerifyTest]
    public void RenderPredicate_DoesNotDoubleThePeriod()
    {
        RuleText.RenderPredicate("x => x.Name.Length > 3.", Name).Should().Be("name.Length > 3.");
    }

    [VerifyTest]
    [Row("x => x.Home?.PostalCode != null", "home?.PostalCode != null.")]
    [Row("x => x.Home!.PostalCode.Length > 3", "home!.PostalCode.Length > 3.")]
    [Row("x => x.Count!=0", "count!=0.")]
    public void RenderPredicate_KeepsMemberAccessSeparatorsAsWritten(
        string predicate,
        string expected
    )
    {
        RuleText.RenderPredicate(predicate, Name).Should().Be(expected);
    }

    [VerifyTest]
    public void RenderPredicate_HandsEachMemberPathToThePathNamer()
    {
        // The generator's form: it has the symbols to spell every segment, so it receives the
        // whole path and the separators stay as written.
        var paths = new List<string>();

        IReadOnlyList<string> Upper(IReadOnlyList<string> path)
        {
            paths.Add(string.Join("/", path));

            return path.Select(segment => segment.ToUpperInvariant()).ToList();
        }

        var rendered = RuleText.RenderPredicate("x => x.Home?.PostalCode != x.Name", Upper);

        rendered.Should().Be("HOME?.POSTALCODE != NAME.");
        paths.Should().Equal(["Home/PostalCode", "Name"]);
    }

    [VerifyTest]
    [Row("x => x.Start < x.End", "start_less_than_end")]
    [Row("x => x.Total <= x.CreditLimit", "total_less_than_or_equal_credit_limit")]
    [Row("x => x.Start > x.End", "start_greater_than_end")]
    [Row("x => x.Count >= x.Minimum", "count_greater_than_or_equal_minimum")]
    [Row("x => x.Status == x.Wanted", "status_equal_wanted")]
    [Row("x => x.CustomsCode != null", "customs_code_is_not_null")]
    [Row("x => x.Paid && x.Shipped", "paid_and_shipped")]
    [Row("x => x.Paid || x.Waived", "paid_or_waived")]
    [Row("x => !x.Cancelled", "not_cancelled")]
    public void CodeOfPredicate_SpellsTheOperator(string predicate, string expected)
    {
        RuleText.CodeOfPredicate(predicate, Name).Should().Be(expected);
    }

    [VerifyTest]
    public void CodeOfPredicate_WideningABoundMovesTheCode()
    {
        // The whole point. A key that survived this edit would assert that nothing happened, and a
        // translation carried across it would be quietly wrong.
        RuleText
            .CodeOfPredicate("x => x.Start <= x.End", Name)
            .Should()
            .NotBe(RuleText.CodeOfPredicate("x => x.Start < x.End", Name));
    }

    [VerifyTest]
    public void CodeOfPredicate_FollowsTheWireNameRatherThanTheClrName()
    {
        // The reason this derives from the render. A property renamed in C# behind a pinned
        // [JsonPropertyName] keeps its wire name, so neither the message nor the code moves.
        static string Pinned(string clr) =>
            clr == "BeginsAt" || clr == "Start" ? "start" : Name(clr);

        RuleText
            .CodeOfPredicate("x => x.BeginsAt < x.End", Pinned)
            .Should()
            .Be(RuleText.CodeOfPredicate("x => x.Start < x.End", Pinned));
    }

    [VerifyTest]
    public void CodeOfPredicate_ReadsALiteralAsPartOfTheRule()
    {
        // Comparing against a different value is a different rule, so the code moves with it.
        RuleText
            .CodeOfPredicate("x => x.Status == \"active\"", Name)
            .Should()
            .Be("status_equal_active");
        RuleText
            .CodeOfPredicate("x => x.Status == \"pending\"", Name)
            .Should()
            .Be("status_equal_pending");
    }

    [VerifyTest]
    [Row("x => x.Name.Length > 3", "name_length_greater_than_3")]
    [Row("x => !string.IsNullOrWhiteSpace(x.Name)", "name_is_not_null_or_blank")]
    [Row("x => x.HTTPStatus == 200", "http_status_equal_200")]
    [Row("x => x.Total * 2 > x.Limit", "total_times_2_greater_than_limit")]
    public void CodeOfPredicate_SplitsHumpsAndAcronymsAndDropsStructure(
        string predicate,
        string expected
    )
    {
        RuleText.CodeOfPredicate(predicate, Name).Should().Be(expected);
    }

    [VerifyTest]
    public void CodeOfPredicate_IsUnaffectedByFormatting()
    {
        RuleText
            .CodeOfPredicate("x =>\n        x.Start\n            < x.End", Name)
            .Should()
            .Be(RuleText.CodeOfPredicate("x => x.Start < x.End", Name));
    }

    [VerifyTest]
    [Row("x => string.IsNullOrEmpty(x.Name)", "name_is_null_or_empty")]
    [Row("x => !string.IsNullOrEmpty(x.Name)", "name_is_not_null_or_empty")]
    [Row("x => string.IsNullOrWhiteSpace(x.Name)", "name_is_null_or_blank")]
    [Row("x => x.Name == null", "name_is_null")]
    [Row("x => x.Items.Count == 0", "items_is_empty")]
    [Row("x => x.Items.Length > 0", "items_is_not_empty")]
    public void CodeOfPredicate_NamesAnIdiomForWhatItAsserts(string predicate, string expected)
    {
        // The subject comes first even though the tokens do not, which is the readability the
        // table exists for: not_string_is_null_or_white_space_name said the same thing far worse.
        RuleText.CodeOfPredicate(predicate, Name).Should().Be(expected);
    }

    [VerifyTest]
    public void CodeOfPredicate_TwoSpellingsOfOneAssertion_Agree()
    {
        // Collapsing these is the point of the table, not a collision.
        RuleText
            .CodeOfPredicate("x => x.Name is null", Name)
            .Should()
            .Be(RuleText.CodeOfPredicate("x => x.Name == null", Name));
    }

    [VerifyTest]
    public void CodeOfPredicate_AnIdiomInsideALargerRule_KeepsTheRest()
    {
        // The emptiness idiom only fires when the comparison is the whole rule; a count being
        // used for something else still reads as a count.
        RuleText
            .CodeOfPredicate("x => x.Paid && !string.IsNullOrEmpty(x.Name)", Name)
            .Should()
            .Be("paid_and_name_is_not_null_or_empty");

        RuleText
            .CodeOfPredicate("x => x.Items.Count > 0 && x.Paid", Name)
            .Should()
            .Be("items_count_greater_than_0_and_paid");
    }

    [VerifyTest]
    public void CodeOfPredicate_DropsLambdaParameters()
    {
        // A parameter name is not part of the rule, so renaming one must not move the code.
        RuleText
            .CodeOfPredicate("x => x.Lines.Sum(line => line.Price) > 0", Name)
            .Should()
            .Be(RuleText.CodeOfPredicate("x => x.Lines.Sum(l => l.Price) > 0", Name));
    }

    [VerifyTest]
    public void CodeOfPredicate_KeepsPrecedenceAndPunctuation()
    {
        // Both pairs used to collide, which is two different rules under one wire code.
        RuleText
            .CodeOfPredicate("x => !x.Paid && x.Shipped", Name)
            .Should()
            .NotBe(RuleText.CodeOfPredicate("x => !(x.Paid && x.Shipped)", Name));

        RuleText
            .CodeOfPredicate("x => x.Email.Contains(\".\")", Name)
            .Should()
            .NotBe(RuleText.CodeOfPredicate("x => x.Email.Contains(\"@\")", Name));
    }

    [VerifyTest]
    [Row("@", "at")]
    [Row(".", "dot")]
    [Row("-", "dash")]
    [Row("_", "underscore")]
    [Row("/", "slash")]
    [Row(":", "colon")]
    [Row(";", "semicolon")]
    [Row(",", "comma")]
    [Row("+", "plus")]
    [Row("*", "star")]
    [Row("#", "hash")]
    [Row("%", "percent")]
    [Row("&", "amp")]
    [Row("?", "question")]
    [Row("!", "bang")]
    [Row("=", "equals")]
    [Row("|", "pipe")]
    [Row("^", "caret")]
    [Row("~", "tilde")]
    [Row("$", "dollar")]
    [Row("'", "quote")]
    [Row("(", "lparen")]
    [Row(")", "rparen")]
    [Row("[", "lbracket")]
    [Row("]", "rbracket")]
    [Row("{", "lbrace")]
    [Row("}", "rbrace")]
    [Row("<", "lt")]
    [Row(">", "gt")]
    [Row("\u00a7", "cpa7")]
    public void CodeOfPredicate_NamesPunctuationInsideALiteral(string literal, string expected)
    {
        // Every one of these is a wire contract. Dropping punctuation collided Contains("@") with
        // Contains("."), so each character has to reach the code as something.
        RuleText
            .CodeOfPredicate($"x => x.Sku.Contains(\"{literal}\")", Name)
            .Should()
            .Be("sku_contains_" + expected);
    }

    [VerifyTest]
    public void CodeOfPredicate_NamesABackslashInALiteral()
    {
        // Separate from the theory because the escape has to survive being read as source. The
        // text carries both characters of the escape, so both are named.
        RuleText
            .CodeOfPredicate("x => x.Path.Contains(\"\\\\\")", Name)
            .Should()
            .Be("path_contains_backslash_backslash");
    }

    [VerifyTest]
    public void CodeOfPredicate_IgnoresTheNullForgivingOperator()
    {
        // "!" after a value tells the compiler what the author knows. Reading it as a negation
        // made x.Name!.Length and x.Name.Length two rules, and claimed a "not" that is not there.
        RuleText
            .CodeOfPredicate("x => x.Name!.Length > 3", Name)
            .Should()
            .Be(RuleText.CodeOfPredicate("x => x.Name.Length > 3", Name));

        // The prefix form still negates.
        RuleText.CodeOfPredicate("x => !x.Cancelled", Name).Should().Be("not_cancelled");
    }

    [VerifyTest]
    public void CodeOfPredicate_ReadsATypedLambdaHead()
    {
        // "(Line l) => …" names a type then a parameter; the parameter is the last identifier, and
        // neither belongs in the code.
        RuleText
            .CodeOfPredicate("x => x.Lines.Any((Line l) => l.Sku == null)", Name)
            .Should()
            .Be(RuleText.CodeOfPredicate("x => x.Lines.Any(l => l.Sku == null)", Name));
    }

    [VerifyTest]
    public void CodeOfPredicate_DoesNotMistakeAParenthesisInsideALiteralForTheEndOfAnIdiom()
    {
        // MatchingParenthesis skips literals, so the argument is not cut short at that ')' and the
        // idiom still closes on the real one.
        //
        // Punctuation inside an idiom's argument is dropped rather than named, unlike a literal
        // anywhere else: the argument is read as a path, which is what an argument to a null check
        // is in every case worth optimising for. Two arguments differing only in the punctuation of
        // an embedded literal would share a code, which is accepted rather than unnoticed.
        RuleText
            .CodeOfPredicate("x => string.IsNullOrEmpty(x.Name + \")\")", Name)
            .Should()
            .Be("name_is_null_or_empty");
    }

    [VerifyTest]
    public void CodeOfPredicate_WithNothingDerivable_IsNull()
    {
        // The caller keeps the generic code rather than emitting an empty one.
        RuleText.CodeOfPredicate(null, Name).Should().BeNull();
    }
}
