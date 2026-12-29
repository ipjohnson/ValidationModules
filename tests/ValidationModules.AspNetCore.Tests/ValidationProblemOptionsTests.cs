using ValidationModules.AspNetCore;
using VerificationGlue.Fluent;

namespace ValidationModules.AspNetCore.Tests;

/// <summary>
/// The <c>type</c> member follows <c>StatusCode</c> unless the author pinned it. Before this link
/// existed, an options object set to 422 still pointed every body at the RFC 9110 definition of
/// 400 - a document that contradicts itself.
/// </summary>
public partial class ValidationProblemOptionsTests
{
    [VerifyTest]
    public void DefaultType_IsTheBadRequestSection()
    {
        new ValidationProblemOptions()
            .Type.Should()
            .Be("https://tools.ietf.org/html/rfc9110#section-15.5.1");
    }

    [VerifyTest]
    public void Type_FollowsTheStatusCode()
    {
        var options = new ValidationProblemOptions { StatusCode = 422 };

        options.Type.Should().Be("https://tools.ietf.org/html/rfc9110#section-15.5.21");
    }

    [VerifyTest]
    public void ExplicitType_OutlivesAStatusChange()
    {
        var options = new ValidationProblemOptions
        {
            Type = "https://example.test/problems/order",
            StatusCode = 422,
        };

        options.Type.Should().Be("https://example.test/problems/order");
    }

    /// <summary>
    /// RFC 9457 defines <c>about:blank</c> as "the problem is the status code". For a status
    /// outside the RFC 9110 table that is the only link that cannot be wrong.
    /// </summary>
    [VerifyTest]
    public void UnknownStatus_FallsBackToAboutBlank()
    {
        new ValidationProblemOptions { StatusCode = 499 }
            .Type.Should()
            .Be("about:blank");
    }

    [VerifyTest]
    public void ToProblemDetails_CarriesTheDerivedType()
    {
        var collector = new ValidationErrorCollector();
        var context = new ValidationContext(collector);
        context.ReportRequired("name");

        var problem = ValidationProblem.ToProblemDetails(
            collector.ToResult(),
            new ValidationProblemOptions { StatusCode = 422 }
        );

        problem.Status.Should().Be(422);
        problem.Type.Should().Be("https://tools.ietf.org/html/rfc9110#section-15.5.21");
    }
}
