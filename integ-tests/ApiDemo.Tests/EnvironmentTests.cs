using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using VerificationGlue.Fluent;
using VerificationGlue.Tests.AspNetCore;

namespace ApiDemo.Tests;

[AppEnvironment("Development")]
public partial class DevelopmentProblemResponseTests : ProblemResponseTests
{
    [VerifyTest]
    public void AnUnparseableBody_Throws(IOptions<RouteHandlerOptions> options) =>
        options.Value.ThrowOnBadRequest.Should().BeTrue();
}

[AppEnvironment("Production")]
public partial class ProductionProblemResponseTests : ProblemResponseTests
{
    [VerifyTest]
    public void AnUnparseableBody_DoesNotThrow(IOptions<RouteHandlerOptions> options) =>
        options.Value.ThrowOnBadRequest.Should().BeFalse();
}
