using System.Globalization;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace ValidationModules.Runtime.Tests;

/// <summary>
/// The default <c>Validate</c> on <c>IConstraintFor&lt;T&gt;</c>: the verdict from <c>IsValid</c>,
/// reported with the declaration's knobs when the attribute derives from the constraint base and
/// with the terse custom default when it does not. The knobs are the contract under test - they
/// are what makes <c>Code</c> and <c>Message</c> behave identically across every custom shape.
/// </summary>
public partial class ConstraintForTests
{
    private sealed class BareEvenAttribute : Attribute, IConstraintFor<int>
    {
        public bool IsValid(int value) => value % 2 == 0;
    }

    private sealed class KnobbedEvenAttribute
        : Constraints.ValidationConstraintAttribute,
            IConstraintFor<int>
    {
        public bool IsValid(int value) => value % 2 == 0;
    }

    [VerifyTest]
    public void DefaultValidate_PassingValue_ReportsNothingAndContinues()
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);
        IConstraintFor<int> even = new BareEvenAttribute();

        var flow = even.Validate(ref context, 4, "count");

        flow.Should().Be(ValidationFlow.Continue);
        collector.ToResult().Errors.Should().BeEmpty();
    }

    [VerifyTest]
    public void DefaultValidate_ReportsTheCustomCodeAndTerseMessage()
    {
        var error = Single(new BareEvenAttribute(), 3);

        error.Code.Should().Be(ValidationCodes.Custom);
        error.Message.Should().Be("count is invalid.");
        error.Field.Should().Be("count");
    }

    [VerifyTest]
    public void DefaultValidate_HonoursACodeFromTheConstraintBase()
    {
        var error = Single(new KnobbedEvenAttribute { Code = "pair" }, 3);

        error.Code.Should().Be("pair");
        error.Message.Should().Be("count is invalid.");
    }

    [VerifyTest]
    public void DefaultValidate_HonoursAMessageAndSubstitutesTheField()
    {
        // Substituted when the failure is reported rather than at generation time: the instance is
        // shared across every field it is declared on, so the message cannot be baked to one.
        var error = Single(new KnobbedEvenAttribute { Message = "{field} must come in pairs" }, 3);

        error.Code.Should().Be(ValidationCodes.Custom);
        error.Message.Should().Be("count must come in pairs");
    }

    [VerifyTest]
    public void DefaultValidate_HonoursBothKnobsTogether()
    {
        var error = Single(new KnobbedEvenAttribute { Code = "pair", Message = "unpaired" }, 3);

        error.Code.Should().Be("pair");
        error.Message.Should().Be("unpaired");
    }

    /// <summary>
    /// A declared Message is the application's own text, as it is on every other attribute shape,
    /// so a language pack with an entry for the code leaves it alone.
    /// </summary>
    [VerifyTest]
    public void DefaultValidate_ReportsADeclaredMessageAsAuthored()
    {
        var error = Single(new KnobbedEvenAttribute { Message = "{field} must come in pairs." }, 3);

        error.MessageIsAuthored.Should().BeTrue();
        InFrench(error, ValidationCodes.Custom, "{field} n'est pas valide.")
            .Should()
            .Be("count must come in pairs.");
    }

    /// <summary>
    /// Without a declared Message the text is the library's terse default, which a pack may
    /// reword under the declared Code.
    /// </summary>
    [VerifyTest]
    public void DefaultValidate_ACodeWithoutAMessage_StaysReplaceable()
    {
        var error = Single(new KnobbedEvenAttribute { Code = "pair" }, 3);

        error.MessageIsAuthored.Should().BeFalse();
        InFrench(error, "pair", "{field} n'est pas pair.").Should().Be("count n'est pas pair.");
    }

    private static string InFrench(in ValidationError error, string key, string template)
    {
        var formatter = new LanguagePackFormatter([new FrenchPack(key, template)]);
        var previous = CultureInfo.CurrentUICulture;

        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr");

            return error.ToMessage(formatter);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    private sealed class FrenchPack(string key, string template) : IValidationLanguagePack
    {
        public string Culture => "fr";

        public IReadOnlyList<KeyValuePair<string, string>> Templates { get; } =
        [new(key, template)];
    }

    private static ValidationError Single(IConstraintFor<int> constraint, int value)
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        constraint.Validate(ref context, value, "count");

        return collector.ToResult().Errors.Should().ContainSingle().Which;
    }
}
