using System.Text.Json;
using ValidationModules.Naming;
using VerificationGlue.Fluent;

namespace ValidationModules.Runtime.Tests;

public partial class FieldNamerTests
{
    [VerifyTest]
    [Row("PostalCode", "postalCode")]
    [Row("Name", "name")]
    [Row("URL", "url")]
    [Row("alreadyCamel", "alreadyCamel")]
    [Row("", "")]
    public void CamelCase_ToFieldName(string input, string expected)
    {
        CamelCaseFieldNamer.Instance.ToFieldName(input).Should().Be(expected);
    }

    [VerifyTest]
    [Row("SKU", "sku")]
    [Row("ID", "id")]
    [Row("IPAddress", "ipAddress")]
    [Row("HTTPStatus", "httpStatus")]
    [Row("A", "a")]
    [Row("AB", "ab")]
    [Row("ABc", "aBc")]
    public void CamelCase_LeadingAcronym_LowercasesTheWholeRun(string input, string expected)
    {
        // Lowercasing [0] alone returned "sKU" for a property named SKU, so the error key named a
        // field that is not in the payload the client sent. The whole leading uppercase run goes
        // down, except a final capital that starts the next word.
        CamelCaseFieldNamer.Instance.ToFieldName(input).Should().Be(expected);
    }

    [VerifyTest]
    [Row("PostalCode")]
    [Row("Name")]
    [Row("URL")]
    [Row("SKU")]
    [Row("ID")]
    [Row("IPAddress")]
    [Row("HTTPStatus")]
    [Row("alreadyCamel")]
    [Row("")]
    public void CamelCase_MatchesTheSerializer(string input)
    {
        // The contract this namer exists for: the XML doc says it produces what a JSON API puts on
        // the wire. Asserted against the serializer itself rather than against a table, because the
        // table is what drifted.
        CamelCaseFieldNamer
            .Instance.ToFieldName(input)
            .Should()
            .Be(JsonNamingPolicy.CamelCase.ConvertName(input));
    }

    [VerifyTest]
    [Row("PostalCode", "postal_code")]
    [Row("Name", "name")]
    [Row("HTTPStatus", "http_status")]
    [Row("ID", "id")]
    [Row("PostalCodeID", "postal_code_id")]
    [Row("", "")]
    public void SnakeCase_ToFieldName(string input, string expected)
    {
        SnakeCaseFieldNamer.Instance.ToFieldName(input).Should().Be(expected);
    }

    [VerifyTest]
    public void PascalCase_ToFieldName_IsIdentity()
    {
        PascalCaseFieldNamer.Instance.ToFieldName("PostalCode").Should().Be("PostalCode");
    }

    [VerifyTest]
    public void Combine_AtTheRoot_HasNoLeadingSeparator()
    {
        CamelCaseFieldNamer.Instance.Combine("", "home").Should().Be("home");
    }

    [VerifyTest]
    public void Combine_NestedPath_IsDotted()
    {
        CamelCaseFieldNamer.Instance.Combine("home", "postalCode").Should().Be("home.postalCode");
    }

    [VerifyTest]
    public void CombineIndex_MatchesWhatTheContextProduces()
    {
        // The adapter and the generated engine have to agree on this exactly, or the same field
        // gets two spellings depending on which engine found the error.
        CamelCaseFieldNamer.Instance.CombineIndex("", "toys", 3).Should().Be("toys[3]");
        CamelCaseFieldNamer.Instance.CombineIndex("pet", "toys", 3).Should().Be("pet.toys[3]");
    }
}
