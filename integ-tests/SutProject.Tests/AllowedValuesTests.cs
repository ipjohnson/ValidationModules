using ValidationModules;
using VerificationGlue.Fluent;

namespace SutProject.Tests;

/// <summary>
/// The allowed-values constraint from all three places it can be written, run rather than
/// inspected.
/// </summary>
public partial class AllowedValuesTests
{
    [VerifyTest]
    [Row("active", true)]
    [Row("ACTIVE", true)]
    [Row("Pending", true)]
    [Row("closed", false)]
    public void Comparison_IsApplied(string status, bool expected)
    {
        var result = new SubscriptionValidator().Validate(new Subscription { Status = status });

        result.IsValid.Should().Be(expected);
    }

    [VerifyTest]
    public void DataAnnotationsEnumValues_AreNamedInTheMessages()
    {
        var result = new PlanChangeValidator().Validate(
            new PlanChange { Plan = Tier.Free, Downgrade = Tier.Free }
        );

        result
            .Errors.Select(error => error.Message)
            .Should()
            .Equal([
                "plan must be one of: Pro, Enterprise.",
                "downgrade must not be one of: Free.",
            ]);
    }

    [VerifyTest]
    public void RulesClass_ChecksEveryValueItWasGiven()
    {
        IValidatorFor<Consignment> validator = new ConsignmentValidator();

        validator.Validate(new Consignment()).IsValid.Should().BeTrue();
        validator
            .Validate(new Consignment { Kind = "pallet", Mode = "rail" })
            .IsValid.Should()
            .BeTrue();

        var result = validator.Validate(
            new Consignment
            {
                Kind = "z",
                Mode = "sea",
                Tier = Tier.Free,
            }
        );

        result
            .Errors.Select(error => error.Message)
            .Should()
            .Equal([
                "kind must be one of: parcel, pallet.",
                "mode must be one of: road, rail.",
                "tier must be one of: Pro, Enterprise.",
            ]);
    }
}
