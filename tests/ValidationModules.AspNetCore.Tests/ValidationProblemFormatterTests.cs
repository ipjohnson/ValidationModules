using ValidationModules.AspNetCore;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace ValidationModules.AspNetCore.Tests;

/// <summary>
/// The HTTP boundary's read-side render: a formatter on the options rewrites the <c>errors</c>
/// object, and the <c>validationCodes</c> extension stays exactly what it was - the stable
/// vocabulary must not depend on how prose was rendered.
/// </summary>
public partial class ValidationProblemFormatterTests
{
    private static ValidationResult TwoFailures()
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);

        context.ReportRequired("name", value: null);
        context.ReportStringLength("nickname", 1, 20, value: "much-too-long-for-anyone");

        return collector.ToResult();
    }

    [VerifyTest]
    public void NoFormatter_KeepsTheDefaultRender()
    {
        var errors = ValidationProblem.ToDictionary(TwoFailures());

        Single(errors["name"]).Should().Be("name is required.");
        Single(errors["nickname"]).Should().Be("nickname must be between 1 and 20 characters.");
    }

    [VerifyTest]
    public void Formatter_RewritesMessages_AndTheCodesStayPut()
    {
        var options = new ValidationProblemOptions
        {
            MessageFormatter = new ValidationMessageMap().Map(
                ValidationCodes.Required,
                static (in ValidationError error) => $"{error.Field} est obligatoire."
            ),
        };

        var result = TwoFailures();
        var errors = ValidationProblem.ToDictionary(result, options);
        var codes = ValidationProblem.ToCodeDictionary(result, options);

        Single(errors["name"]).Should().Be("name est obligatoire.");
        // Unmapped codes keep the default render, per the map's fallback.
        Single(errors["nickname"]).Should().Be("nickname must be between 1 and 20 characters.");
        Single(codes["name"]).Should().Be("required");
        Single(codes["nickname"]).Should().Be("string_length");
    }

    [VerifyTest]
    public void Formatter_IsWhereAResponseOptsIntoValues()
    {
        var options = new ValidationProblemOptions
        {
            MessageFormatter = new ValidationMessageMap().Map(
                ValidationCodes.StringLength,
                static (in ValidationError error) => $"'{error.Value}' does not fit {error.Field}."
            ),
        };

        var errors = ValidationProblem.ToDictionary(TwoFailures(), options);

        Single(errors["nickname"]).Should().Be("'much-too-long-for-anyone' does not fit nickname.");

        // And without that deliberate opt-in, the value appears nowhere in a body.
        var defaults = ValidationProblem.ToDictionary(TwoFailures());
        foreach (var message in defaults.Values.SelectMany(messages => messages))
        {
            message.Should().NotContain("much-too-long");
        }
    }
}
