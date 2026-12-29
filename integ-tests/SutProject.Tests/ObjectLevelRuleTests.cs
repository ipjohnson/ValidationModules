using SutProject.ObjectLevel;
using ValidationModules;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;
using DA = System.ComponentModel.DataAnnotations;

namespace SutProject.Tests;

/// <summary>
/// The object-level DataAnnotations rules - attributes on the class, then
/// <c>IValidatableObject.Validate</c> - run in <c>Validator.TryValidateObject</c>'s order, and
/// only when the object's own validator found nothing blocking.
/// </summary>
/// <remarks>
/// Compiled by the real generator against the real runtime, so the gate these assert is the one
/// the emitted <c>ctx.Mark()</c> and <c>HasBlockingErrorsSince</c> implement.
/// </remarks>
public partial class ObjectLevelRuleTests
{
    [VerifyTest]
    public void ValidatableObject_RunsWhenItsOwnRulesReportOnlyAWarning()
    {
        var appointment = new Appointment();

        var result = new AppointmentValidator().Validate(appointment);

        appointment.ObjectRuleRan.Should().BeTrue();
        result.Errors.Should().HaveCount(2);
        result.Errors[0].Code.Should().Be("note_missing");
        result.Errors[0].Severity.Should().Be(ValidationSeverity.Warning);
        result.Errors[1].Code.Should().Be(ValidationCodes.Custom);
        result.Errors[1].Message.Should().Be("the appointment is not confirmed");
    }

    [VerifyTest]
    public void ValidatableObject_OnANestedObject_RunsDespiteAnErrorOnItsParent()
    {
        var shipment = new Shipment { Destination = new Destination { Street = "1 Main St" } };

        var result = new ShipmentValidator().Validate(shipment);

        shipment.Destination.ObjectRuleRan.Should().BeTrue();
        result.Errors.Select(e => e.Field).Should().Equal(["reference", "destination.street"]);
        result.Errors[1].Message.Should().Be("the destination is not served");
    }

    [VerifyTest]
    public void ValidatableObject_IsSkippedWhenItsOwnRulesReportAnError()
    {
        var shipment = new Shipment { Reference = "S-1", Destination = new Destination() };

        var result = new ShipmentValidator().Validate(shipment);

        shipment.Destination.ObjectRuleRan.Should().BeFalse();
        Single(result.Errors).Field.Should().Be("destination.street");
    }

    [VerifyTest]
    public void ClassLevelAttribute_RunsWhenThePropertyRulesPass_AndMatchesDataAnnotations()
    {
        var stay = new Stay
        {
            Guest = "Ada",
            Start = new DateOnly(2024, 5, 2),
            End = new DateOnly(2024, 5, 1),
        };

        var error = Single(new StayValidator().Validate(stay).Errors);

        // Reported against the object itself: the attribute's result names no member.
        error.Field.Should().Be(string.Empty);
        error.Code.Should().Be(ValidationCodes.Custom);
        error.Message.Should().Be("The stay must end after it starts.");

        var results = new List<DA.ValidationResult>();

        DA.Validator.TryValidateObject(stay, new DA.ValidationContext(stay), results, true)
            .Should()
            .BeFalse();
        Single(results).ErrorMessage.Should().Be(error.Message);
    }

    [VerifyTest]
    public void ClassLevelAttribute_ThatFails_HoldsBackValidatableObject()
    {
        var stay = new Stay
        {
            Guest = "Ada",
            Start = new DateOnly(2024, 5, 2),
            End = new DateOnly(2024, 5, 1),
        };

        new StayValidator().Validate(stay);

        stay.ObjectRuleRan.Should().BeFalse();
    }

    [VerifyTest]
    public void ClassLevelAttribute_IsSkippedWhenAPropertyRuleFails()
    {
        var stay = new Stay { Start = new DateOnly(2024, 5, 2), End = new DateOnly(2024, 5, 1) };

        var error = Single(new StayValidator().Validate(stay).Errors);

        error.Field.Should().Be("guest");
        error.Code.Should().Be(ValidationCodes.Required);
        stay.ObjectRuleRan.Should().BeFalse();
    }

    [VerifyTest]
    public void ClassLevelAttribute_ThatPasses_LetsValidatableObjectRun()
    {
        var stay = new Stay
        {
            Guest = "Ada",
            Start = new DateOnly(2024, 5, 1),
            End = new DateOnly(2024, 5, 2),
        };

        new StayValidator().Validate(stay).Errors.Should().BeEmpty();
        stay.ObjectRuleRan.Should().BeTrue();
    }

    [VerifyTest]
    public void ClassLevelCustomValidation_CallsTheMethodWithTheObject_AsDataAnnotationsDoes()
    {
        var party = new Party();

        var error = Single(new PartyValidator().Validate(party).Errors);

        error.Field.Should().Be("guests");
        error.Code.Should().Be(ValidationCodes.Custom);
        error.Message.Should().Be("Party needs a guest.");

        var results = new List<DA.ValidationResult>();

        DA.Validator.TryValidateObject(party, new DA.ValidationContext(party), results, true)
            .Should()
            .BeFalse();

        var expected = Single(results);

        expected.ErrorMessage.Should().Be(error.Message);
        expected.MemberNames.Should().Equal(["Guests"]);
    }
}
