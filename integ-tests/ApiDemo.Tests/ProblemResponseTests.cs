using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using VerificationGlue;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace ApiDemo.Tests;

/// <summary>
/// What a client actually receives from the documented wiring.
/// </summary>
/// <remarks>
/// Every assertion here is about a response over real HTTP - status, content type, and body -
/// because that is the whole of what this package promises. The cases that matter most are the ones
/// no unit test can reach: a body that never parsed, and a fault that has nothing to do with
/// validation. Both travel through middleware the test hosts elsewhere in this repository do not
/// build.
/// </remarks>
public partial class ProblemResponseTests
{
    private static CancellationToken Ct =>
        TestContext.Current?.CancellationToken ?? CancellationToken.None;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CreateOrder Valid() =>
        new()
        {
            Reference = "ORD-100",
            Quantity = 3,
            ShipTo = new Address { Postcode = "SW1A 1AA" },
            Lines = [new OrderLine { Sku = "SKU-1" }],
        };

    private static StringContent Malformed() =>
        new("{\"reference\": \"ORD-1\", \"quantity\": ", Encoding.UTF8, "application/json");

    [VerifyHelper]
    private static string[] CodesFor(Problem problem, string field)
    {
        var codes = NotNull(problem.ValidationCodes);
        codes.Should().ContainKey(field);
        return codes[field];
    }

    [VerifyHelper]
    private static async Task<Problem> ProblemFrom(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        body.Should().NotBeNullOrWhiteSpace("the response carried no body at all.");
        return JsonSerializer.Deserialize<Problem>(body, Json)
            ?? throw new InvalidOperationException($"not a problem document: {body}");
    }

    // ---- the filter path ------------------------------------------------------------------

    [VerifyTest]
    public async Task ValidBody_ReachesTheHandler()
    {
        using var api = DemoApi.Development();
        using var client = api.CreateClient();

        var response = await client.PostAsJsonAsync("/orders", Valid(), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [VerifyTest]
    public async Task InvalidBody_IsAProblemDocumentCarryingPathsAndCodes()
    {
        using var api = DemoApi.Development();
        using var client = api.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/orders",
            new CreateOrder
            {
                Reference = "x",
                Quantity = 0,
                ShipTo = new Address(),
                Lines = [new OrderLine()],
            },
            Ct
        );

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");

        var problem = await ProblemFrom(response);
        problem.Status.Should().Be(400);
        problem.Errors.Should().ContainKey("reference");
        problem.Errors.Should().ContainKey("shipTo.postcode");
        problem.Errors.Should().ContainKey("lines[0].sku");
        CodesFor(problem, "shipTo.postcode").Should().Equal(["required"]);
    }

    /// <summary>
    /// Two endpoints in one app answering different statuses: /orders keeps the application-wide
    /// 400 while /orders/strict overrides to 422 - and each body's type member matches its own
    /// status rather than pointing every failure at the definition of 400.
    /// </summary>
    [VerifyTest]
    public async Task PerEndpointStatus_OverridesOneEndpointAndItsTypeMember()
    {
        using var api = DemoApi.Development();
        using var client = api.CreateClient();

        var invalid = new CreateOrder { Reference = "x", Quantity = 0 };

        var wide = await client.PostAsJsonAsync("/orders", invalid, Ct);
        var strict = await client.PostAsJsonAsync("/orders/strict", invalid, Ct);

        wide.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        strict.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        var wideProblem = await ProblemFrom(wide);
        wideProblem.Status.Should().Be(400);
        wideProblem.Type.Should().Be("https://tools.ietf.org/html/rfc9110#section-15.5.1");

        var strictProblem = await ProblemFrom(strict);
        strictProblem.Status.Should().Be(422);
        strictProblem.Type.Should().Be("https://tools.ietf.org/html/rfc9110#section-15.5.21");
        strictProblem.Errors.Should().ContainKey("reference");
        CodesFor(strictProblem, "reference").Should().Equal(["string_length"]);
    }

    /// <summary>
    /// A type-level failure lands under the empty key, in both dictionaries. The guide's response
    /// sample never showed one, so nothing pinned it.
    /// </summary>
    [VerifyTest]
    public async Task ObjectLevelFailure_UsesTheEmptyFieldKey()
    {
        using var api = DemoApi.Development();
        using var client = api.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/orders",
            Valid() with
            {
                Quantity = 200,
                Lines = [],
            },
            Ct
        );

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var problem = await ProblemFrom(response);
        problem.Errors.Should().ContainKey("");
        CodesFor(problem, "").Should().Equal(["bulk_needs_lines"]);
    }

    // ---- the thrown path ------------------------------------------------------------------

    [VerifyTest]
    public async Task ValidateAndThrow_DeeperIn_ProducesTheSameShape()
    {
        using var api = DemoApi.Development();
        using var client = api.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/orders/deep",
            new CreateOrder { Reference = "x", Quantity = 0 },
            Ct
        );

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");

        var problem = await ProblemFrom(response);
        problem.Errors.Should().ContainKey("reference");
    }

    // ---- the paths the recipe used to break ------------------------------------------------

    /// <summary>
    /// The body never parsed, so validation never ran. This has to be a 400 a client can read -
    /// the documented recipe used to turn it into a 500 carrying a message about a 404.
    /// </summary>
    [VerifyTest]
    [Row("Development")]
    [Row("Production")]
    public async Task MalformedJson_IsABadRequest(string environment)
    {
        using var api = new DemoApi(environment);
        using var client = api.CreateClient();

        var response = await client.PostAsync("/orders", Malformed(), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");

        var problem = await ProblemFrom(response);
        problem.Status.Should().Be(400);
    }

    /// <summary>
    /// An ordinary fault must stay a 500 and must not be dressed up as a validation problem - the
    /// handler declines it, and something downstream still has to render it.
    /// </summary>
    [VerifyTest]
    [Row("Development")]
    [Row("Production")]
    public async Task NonValidationException_StaysAServerError(string environment)
    {
        using var api = new DemoApi(environment);
        using var client = api.CreateClient();

        var response = await client.GetAsync("/boom", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        var problem = await ProblemFrom(response);
        problem.Status.Should().Be(500);
        problem.Errors.Should().BeEmpty();
    }

    internal sealed record Problem
    {
        public string? Type { get; init; }
        public string? Title { get; init; }
        public int Status { get; init; }
        public Dictionary<string, string[]> Errors { get; init; } = new();

        [JsonPropertyName("validationCodes")]
        public Dictionary<string, string[]>? ValidationCodes { get; init; }
    }
}
