using ValidationModules;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace SutProject.Tests;

/// <summary>
/// The native format attributes running for real, against the semantics
/// <c>ConstraintChecks</c> pins: the generator tests prove the emitted text matches the
/// DataAnnotations spelling, and this proves the compiled validator gives the BCL's answers.
/// </summary>
public partial class NativeFormatConstraintTests
{
    private static ValidationResult Validate(Registration value)
    {
        var collector = new ValidationErrorCollector();
        new RegistrationValidator().ValidateInto(collector, value);
        return collector.ToResult();
    }

    [VerifyTest]
    public void CleanValue_IsValid()
    {
        var result = Validate(
            new Registration
            {
                Email = "a@b",
                Contact = "+1 (555) 123-4567 ext. 89",
                Homepage = "https://example.test",
                Docs = new Uri("https://example.test/docs"),
                CardNumber = "4012-8888-8888-1881",
                Signature = "aGVsbG8=",
                Attachment = "report.PDF",
                Username = "ordinary",
            }
        );

        result.IsValid.Should().BeTrue();
    }

    /// <summary>Every property is nullable and unconstrained by [Required]: null passes, as the
    /// BCL attributes read it - presence is [Required]'s question.</summary>
    [VerifyTest]
    public void AllNull_IsValid()
    {
        Validate(new Registration()).IsValid.Should().BeTrue();
    }

    [VerifyTest]
    [Row("no-at-sign", "email")]
    [Row("two@@signs", "email")]
    public void Email_FailsWithItsCode(string value, string code)
    {
        var result = Validate(new Registration { Email = value });

        var error = Single(result.Errors);
        error.Field.Should().Be("email");
        error.Code.Should().Be(code);
    }

    [VerifyTest]
    public void EachFormat_FailsUnderItsOwnCode()
    {
        var result = Validate(
            new Registration
            {
                Contact = "letters",
                Homepage = "gopher://old",
                Docs = new Uri("relative", UriKind.Relative),
                CardNumber = "4012-8888-8888-1882",
                Signature = "not base64!",
                Attachment = "report.exe",
                Username = "admin",
            }
        );

        result.IsValid.Should().BeFalse();
        Single(result.Errors, e => e.Field == "contact").Code.Should().Be("phone");
        Single(result.Errors, e => e.Field == "homepage").Code.Should().Be("url");
        Single(result.Errors, e => e.Field == "docs").Code.Should().Be("url");
        Single(result.Errors, e => e.Field == "cardNumber").Code.Should().Be("credit_card");
        Single(result.Errors, e => e.Field == "signature").Code.Should().Be("base64");
        Single(result.Errors, e => e.Field == "attachment").Code.Should().Be("file_extension");

        // [DeniedValues] shares [AllowedValues]' code, negation and all.
        var denied = Single(result.Errors, e => e.Field == "username");
        denied.Code.Should().Be("enum");
        denied.Message.Should().Contain("admin");
    }
}
