using ValidationModules;
using Xunit;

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

        Assert.Equal(expected, result.IsValid);
    }

    [VerifyTest]
    public void DataAnnotationsEnumValues_AreNamedInTheMessages()
    {
        var result = new PlanChangeValidator().Validate(
            new PlanChange { Plan = Tier.Free, Downgrade = Tier.Free }
        );

        Assert.Collection(
            result.Errors,
            error => Assert.Equal("plan must be one of: Pro, Enterprise.", error.Message),
            error => Assert.Equal("downgrade must not be one of: Free.", error.Message)
        );
    }

    [VerifyTest]
    public void RulesClass_ChecksEveryValueItWasGiven()
    {
        IValidatorFor<Consignment> validator = new ConsignmentValidator();

        Assert.True(validator.Validate(new Consignment()).IsValid);
        Assert.True(validator.Validate(new Consignment { Kind = "pallet", Mode = "rail" }).IsValid);

        var result = validator.Validate(
            new Consignment
            {
                Kind = "z",
                Mode = "sea",
                Tier = Tier.Free,
            }
        );

        Assert.Collection(
            result.Errors,
            error => Assert.Equal("kind must be one of: parcel, pallet.", error.Message),
            error => Assert.Equal("mode must be one of: road, rail.", error.Message),
            error => Assert.Equal("tier must be one of: Pro, Enterprise.", error.Message)
        );
    }
}
