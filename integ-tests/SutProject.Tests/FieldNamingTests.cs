using Microsoft.Extensions.DependencyInjection;
using SutProject.FieldNaming;
using ValidationModules;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace SutProject.Tests;

/// <summary>
/// The field is the wire name on every path, and <c>[Display(Name)]</c> only labels the message.
/// </summary>
/// <remarks>
/// A runner carries services, so its pass has the registered field namer. These run through one
/// and through the validator alone, because the two used to disagree: the namer respelled names
/// the generator had already resolved.
/// </remarks>
public partial class FieldNamingTests
{
    private static ValidationResult ThroughTheRunner<T>(T value)
    {
        var services = new ServiceCollection();

        services.AddSutProjectValidators();

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        return scope.ServiceProvider.GetRequiredService<ValidationRunner<T>>().Validate(value);
    }

    [VerifyTest]
    public void ADisplayName_LabelsTheMessage_AndTheFieldIsTheWireName()
    {
        var error = Single(
            new ContactValidator().Validate(Contact() with { PostalCode = null }).Errors
        );

        error.Field.Should().Be("postalCode");
        error.Message.Should().Be("Postal code is required.");
    }

    [VerifyTest]
    public void AnAuthoredMessage_NamesTheFieldByItsLabel()
    {
        var error = Single(
            new ContactValidator().Validate(Contact() with { Nickname = null }).Errors
        );

        error.Field.Should().Be("nickname");
        error.Message.Should().Be("Nick name needs a value.");
    }

    [VerifyTest]
    public void ResolvedNames_ReachTheErrorUnchanged_WithAndWithoutARunner()
    {
        var empty = new Contact();

        var direct = new ContactValidator().Validate(empty).Errors.Select(e => e.Field);
        var runner = ThroughTheRunner(empty).Errors.Select(e => e.Field);

        direct.Should().Equal(["postalCode", "GivenName", "family_name", "nickname"]);
        runner.Should().Equal(direct);
    }

    [VerifyTest]
    public void AValidatableObjectsMemberName_TakesTheResolvedFieldName()
    {
        var error = Single(ThroughTheRunner(new Registrant()).Errors);

        error.Field.Should().Be("given_name");
    }

    [VerifyTest]
    public void ACustomValidationResultsMemberName_TakesTheResolvedFieldName()
    {
        var error = Single(ThroughTheRunner(new Applicant { FamilyName = "x" }).Errors);

        error.Field.Should().Be("family_name");
    }

    [VerifyTest]
    public void AResourceMessage_FillsZeroWithTheDisplayName()
    {
        var messages = new SignatoryValidator()
            .Validate(new Signatory())
            .Errors.Select(e => (e.Field, e.Message));

        messages
            .Should()
            .Equal([("lastName", "LastName is missing"), ("firstName", "First name is missing")]);
    }

    [VerifyTest]
    public void AnEnsureMessage_NamesMembersByTheirFieldNames()
    {
        var stay = new Stay
        {
            StartDate = new DateOnly(2024, 5, 2),
            EndDate = new DateOnly(2024, 5, 1),
        };

        var error = Single(new StayValidator().Validate(stay).Errors);

        error.Field.Should().Be("start_date");
        error.Code.Should().Be("start_date_less_than_end_date");
        error.Message.Should().Be("start_date < end_date.");
    }

    [VerifyTest]
    public void ARulesClassRule_LabelsItsMessageToo()
    {
        var missing = Single(new ParcelValidator().Validate(new Parcel()).Errors);
        var tooShort = Single(
            new ParcelValidator().Validate(new Parcel { TrackingNumber = "AB" }).Errors
        );

        missing.Field.Should().Be("trackingNumber");
        missing.Message.Should().Be("Tracking number is required.");
        tooShort.Message.Should().Be("Tracking number must be between 5 and 20 characters.");
    }

    private static Contact Contact() =>
        new()
        {
            PostalCode = "12345",
            GivenName = "Ada",
            FamilyName = "Lovelace",
            Nickname = "ada",
        };
}
