using System.Globalization;
using MessagesDemo;
using Microsoft.Extensions.DependencyInjection;
using ValidationModules;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace MessagesDemo.Filtered.Tests;

/// <summary>
/// The csproj opt-out, proven from inside the binary it produced: this assembly compiled the same
/// sources and had the same five pack files on disk as MessagesDemo, with
/// <c>&lt;ValidationModulesLanguages&gt;fr&lt;/ValidationModulesLanguages&gt;</c> set - so French
/// exists, and German is not disabled but absent.
/// </summary>
public partial class FilteredLanguageTests
{
    private static ServiceProvider Services() =>
        new ServiceCollection().AddMessagesDemoFilteredTestsValidators().BuildServiceProvider();

    [VerifyTest]
    public void OnlyTheOptedInLanguage_WasCompiledIn()
    {
        using var services = Services();

        var pack = Single(services.GetServices<IValidationLanguagePack>());

        pack.Culture.Should().Be("fr");
    }

    [VerifyTest]
    public void TheOptedInLanguage_Renders_AndTheExcludedOneFallsBackToDefaults()
    {
        using var services = Services();

        var validator = services.GetRequiredService<IValidatorFor<Reservation>>();
        var formatter = services.GetRequiredService<ValidationMessageFormatter>();
        var error = validator
            .Validate(
                new Reservation
                {
                    Name = "x",
                    PartySize = 12,
                    Guests = ["a"],
                }
            )
            .Errors.Single(e => e.Field == "partySize");

        var previous = CultureInfo.CurrentUICulture;

        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr");
            error.ToMessage(formatter).Should().Be("partySize doit être compris entre 1 et 8.");

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de");
            error.ToMessage(formatter).Should().Be("partySize must be between 1 and 8.");
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
