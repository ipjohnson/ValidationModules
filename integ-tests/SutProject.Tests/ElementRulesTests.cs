using SutProject.Declared;
using ValidationModules;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace SutProject.Tests;

/// <summary>
/// <c>Each()</c> on a collection of strings: the chained rules apply per element, with indexed
/// paths and the element constraint's own code.
/// </summary>
/// <remarks>
/// Before this route existed, constraining a <c>List&lt;string&gt;</c> meant hand-writing the
/// check <c>[StringLength]</c> already implements - a <c>for</c> loop over
/// <c>rules.Context.Report</c>, because a rule declaration inside a loop is VM3003.
/// </remarks>
public partial class ElementRulesTests
{
    private static ValidationResult Validate(Procedure procedure) =>
        new ProcedureValidator().Validate(procedure);

    [VerifyTest]
    public void AnElementThatBreaksTheRule_ReportsAtItsIndexWithTheConstraintCode()
    {
        var result = Validate(new Procedure { Steps = ["ok", "this step is long enough to pass"] });

        var error = Single(result.Errors);

        error.Field.Should().Be("steps[0]");
        error.Code.Should().Be(ValidationCodes.StringLength);
        error.Message.Should().Contain("steps[0]");
    }

    [VerifyTest]
    public void EveryFailingElement_ReportsItsOwnIndex()
    {
        var result = Validate(
            new Procedure { Steps = ["ok", "this step is long enough to pass", "no"] }
        );

        result.Errors.Select(e => e.Field).ToArray().Should().Equal(["steps[0]", "steps[2]"]);
    }

    [VerifyTest]
    public void TheCollectionRule_AndTheElementRules_ComposeInOneChain()
    {
        // An empty list fails the Count and has no elements to walk; the two rules are one
        // statement and one suppression unit.
        var result = Validate(new Procedure { Steps = [] });

        var error = Single(result.Errors);

        error.Field.Should().Be("steps");
        error.Code.Should().Be(ValidationCodes.ArrayBounds);
    }

    [VerifyTest]
    public void AnArrayOfStrings_WalksByLengthRatherThanCount()
    {
        var result = Validate(
            new Procedure { Steps = ["a step long enough to pass"], Tags = ["x", "reasonable"] }
        );

        var error = Single(result.Errors);

        error.Field.Should().Be("tags[0]");
    }

    [VerifyTest]
    public void CleanElements_Pass()
    {
        var result = Validate(
            new Procedure
            {
                Steps = ["first step, long enough", "second step, also fine"],
                Tags = ["ok", "fine"],
            }
        );

        result.IsValid.Should().BeTrue();
    }
}
