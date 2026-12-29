using System.Globalization;
using MessagesDemo;
using Microsoft.Extensions.DependencyInjection;
using ValidationModules;
using VerificationGlue;
using VerificationGlue.Fluent;

namespace MessagesDemo.Tests;

/// <summary>
/// The language-pack pipeline end to end: five JSON files compiled by the generator, registered
/// by <c>AddMessagesDemoValidators()</c>, selected by ambient culture through the formatter the
/// same registration TryAdds - and the app-local files layered over them. The override wins its
/// one key because it landed later in the additional-files order, and the files in <c>Codes/</c>
/// translate <c>date_order</c>, which no shipped pack carries.
/// </summary>
public partial class LanguagePackTests
{
    private static readonly Reservation Invalid = new()
    {
        Name = null,
        PartySize = 12,
        Code = "nope",
        Guests = [],
        Start = new DateOnly(2026, 9, 10),
        End = new DateOnly(2026, 9, 1),
    };

    private static ServiceProvider Services() =>
        new ServiceCollection().AddMessagesDemoValidators().BuildServiceProvider();

    [VerifyHelper]
    private static Dictionary<string, string> MessagesUnder(string culture)
    {
        using var services = Services();

        var validator = services.GetRequiredService<IValidatorFor<Reservation>>();
        var formatter = services.GetRequiredService<ValidationMessageFormatter>();
        var result = validator.Validate(Invalid);

        result.IsValid.Should().BeFalse();

        var previous = CultureInfo.CurrentUICulture;

        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);

            return result.Errors.ToDictionary(
                error => error.Field,
                error => error.ToMessage(formatter)
            );
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [VerifyTest]
    public void French_TranslatesEveryShape_AndTheOverrideWinsItsOneKey()
    {
        var messages = MessagesUnder("fr");

        // "required" comes from the override file, which registered later and wins per key…
        messages["name"].Should().Be("Merci de renseigner name.");
        // …while every other key inherits the full pack beneath it.
        messages["partySize"].Should().Be("partySize doit être compris entre 1 et 8.");
        messages["code"].Should().Be("code n'a pas le format requis.");
        messages["guests"].Should().Be("guests doit compter entre 1 et 4 éléments.");
        // …and the application's own code comes from its own file, Codes/codes.fr.
        messages["end"].Should().Be("la date de fin doit suivre la date de début.");
    }

    [VerifyTest]
    public void RegionalCulture_FallsBackToItsParentPack()
    {
        var messages = MessagesUnder("fr-CA");

        messages["partySize"].Should().Be("partySize doit être compris entre 1 et 8.");
    }

    [VerifyTest]
    public void UnpackedCulture_KeepsTheDefaultRender()
    {
        var messages = MessagesUnder("it");

        messages["name"].Should().Be("name is required.");
        messages["partySize"].Should().Be("partySize must be between 1 and 8.");
    }

    [VerifyTest]
    [Row("es", "partySize", "partySize debe estar entre 1 y 8.")]
    [Row("de", "partySize", "partySize muss zwischen 1 und 8 liegen.")]
    [Row("zh", "partySize", "partySize必须介于1和8之间。")]
    [Row("ja", "partySize", "partySizeは1から8の範囲で入力してください。")]
    [Row("zh-CN", "code", "code的格式不正确。")]
    public void EveryShippedLanguage_RendersFromItsPack(
        string culture,
        string field,
        string expected
    )
    {
        MessagesUnder(culture)[field].Should().Be(expected);
    }

    /// <summary>
    /// <c>date_order</c> is this application's code, so the application translates it, in files of
    /// its own layered over the shipped packs. The shipped packs carry library keys only.
    /// </summary>
    [VerifyTest]
    [Row("de", "das Enddatum darf nicht vor dem Startdatum liegen.")]
    [Row("es", "la fecha final debe ser posterior a la inicial.")]
    [Row("fr", "la date de fin doit suivre la date de début.")]
    [Row("ja", "終了日は開始日より後にしてください。")]
    [Row("zh-CN", "结束日期不能早于开始日期。")]
    public void TheApplicationsOwnCode_IsTranslatedByItsOwnFiles(string culture, string expected)
    {
        MessagesUnder(culture)["end"].Should().Be(expected);
    }

    /// <summary>
    /// A hand-written validator reports a built-in code with a finished message and no arguments.
    /// The shipped templates for these three codes need an argument, so the error keeps its own
    /// sentence rather than rendering the pack's with a literal <c>{0}</c> in it.
    /// </summary>
    [VerifyTest]
    [Row(ValidationCodes.Enum)]
    [Row(ValidationCodes.MultipleOf)]
    [Row(ValidationCodes.FileExtension)]
    public void AFinishedMessage_IsNotReplacedByATemplateNeedingAnArgument(string code)
    {
        using var services = Services();

        var formatter = services.GetRequiredService<ValidationMessageFormatter>();
        var error = new ValidationError("status", code, "status must be open or closed.");
        var previous = CultureInfo.CurrentUICulture;

        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr");

            error.ToMessage(formatter).Should().Be("status must be open or closed.");
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [VerifyTest]
    public void TheFormatter_IsTryAdded_SoAnAppsOwnStillWins()
    {
        var services = new ServiceCollection();

        services.AddSingleton<ValidationMessageFormatter>(
            new ValidationMessageMap().Map(
                ValidationCodes.Required,
                static (in ValidationError e) => $"{e.Field}?!"
            )
        );
        services.AddMessagesDemoValidators();

        using var provider = services.BuildServiceProvider();
        var error = new ValidationError(
            "name",
            ValidationCodes.Required,
            null,
            ValidationMessageInfo.Required
        );

        error
            .ToMessage(provider.GetRequiredService<ValidationMessageFormatter>())
            .Should()
            .Be("name?!");
    }

    [VerifyTest]
    public void ValidationCodes_AreUntouchedByAnyOfThis()
    {
        using var services = Services();

        var result = services.GetRequiredService<IValidatorFor<Reservation>>().Validate(Invalid);

        result
            .Errors.Select(error => error.Code)
            .ToArray()
            .Should()
            .Equal(["required", "range", "pattern", "array_bounds", "date_order"]);
    }
}
