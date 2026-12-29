using SutProject.Declared;
using ValidationModules;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace SutProject.Tests;

/// <summary>
/// Private constants referenced from a transcribed body, compiled and run.
/// </summary>
/// <remarks>
/// A private member cannot be reached from the companion class a body is transcribed into, so a
/// constant is carried across by value. That is safe because C# bakes a constant into every use
/// site anyway — but only if the literal we write reads back as the same value <i>and</i> the same
/// type, which is what these check where a golden file could not.
/// </remarks>
public partial class LiftedConstantTests
{
    private static readonly IValidatorFor<Quote> Validator = new QuoteValidator();

    private static Quote Valid() =>
        new()
        {
            Amount = 1000.50m,
            Ratio = 1.2345678901234567,
            Tier = QuoteTier.Standard,
        };

    /// <summary>
    /// Exactly on the bound. A decimal rendered without its suffix would not have compiled; one
    /// rendered through a double would land a hair off and fail here.
    /// </summary>
    [VerifyTest]
    public void ADecimalConstantKeepsItsValueToTheLastPlace()
    {
        Validator.Validate(Valid()).IsValid.Should().BeTrue();

        Single(Validator.Validate(Valid() with { Amount = 1000.51m }).Errors)
            .Code.Should()
            .Be("ceiling");
    }

    /// <summary>
    /// The digits a lossy round-trip would drop are the ones that decide this case.
    /// </summary>
    [VerifyTest]
    public void ADoubleConstantKeepsEveryDigit()
    {
        Validator.Validate(Valid()).IsValid.Should().BeTrue();

        Single(Validator.Validate(Valid() with { Ratio = 1.2345678901234569 }).Errors)
            .Code.Should()
            .Be("ratio");
    }

    [VerifyTest]
    public void AnEnumConstantStillNamesItsMember()
    {
        // Restricted is Tier.Premium, so the guarded rule only runs for a premium quote.
        Validator
            .Validate(Valid() with { Amount = 0m, Tier = QuoteTier.Standard })
            .IsValid.Should()
            .BeTrue();

        Single(Validator.Validate(Valid() with { Amount = 0m, Tier = QuoteTier.Premium }).Errors)
            .Code.Should()
            .Be("positive");
    }
}
