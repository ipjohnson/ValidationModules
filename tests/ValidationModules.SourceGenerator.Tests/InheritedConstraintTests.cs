namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// Constraints declared on a base type, or on an interface, apply to the type that inherits them.
/// </summary>
/// <remarks>
/// <para>
/// The front end used to walk <c>type.GetMembers()</c>, which returns <b>declared</b> members only.
/// A derived type therefore validated none of its base's constrained properties: the build was
/// clean, the base's own validator was correct, and only the derived type - the one actually being
/// validated - silently answered "valid" for input the base said was invalid. Every shared-base DTO
/// has this shape: a <c>BaseRequest</c> carrying correlation and tenant ids, an audited-entity base,
/// a paged-request base.
/// </para>
/// <para>
/// These assert on emitted text rather than on runtime behaviour because the failure was an absence
/// - the check was simply not written - and a golden file is what pins the absence closed.
/// </para>
/// </remarks>
public partial class InheritedConstraintTests
{
    [VerifyHelper]
    private static string Body(GeneratorHarness.Result result, string validator)
    {
        result.CompilationErrors.Should().BeEmpty();

        return result.Sources.Single(source => source.Key.Contains(validator)).Value;
    }

    // -- base classes ------------------------------------------------------------------------

    private const string BaseChain = """
        using ValidationModules.Constraints;

        namespace Sample;

        public record BaseRequest {
            [Required]
            public string? CorrelationId { get; init; }

            [Required]
            public string? TenantId { get; init; }
        }

        public record CreateOrder : BaseRequest {
            [Required]
            public string? Sku { get; init; }
        }
        """;

    [VerifyTest]
    public void BaseClassConstraints_AreCheckedByTheDerivedValidator()
    {
        var body = Body(GeneratorHarness.Run(BaseChain), "CreateOrderValidator");

        body.Should()
            .Contain(
                "global::ValidationModules.ValidationContextExtensions.ReportRequired(ctx, \"correlationId\", value: value.CorrelationId)"
            );
        body.Should()
            .Contain(
                "global::ValidationModules.ValidationContextExtensions.ReportRequired(ctx, \"tenantId\", value: value.TenantId)"
            );
        body.Should()
            .Contain(
                "global::ValidationModules.ValidationContextExtensions.ReportRequired(ctx, \"sku\", value: value.Sku)"
            );
    }

    /// <summary>
    /// Root-most base first, down the chain, then the type's own members. §4.2 guarantees
    /// declaration order, and this is the reading of it that matches what someone sees looking at
    /// the two declarations one above the other.
    /// </summary>
    [VerifyTest]
    public void InheritedConstraints_AreCheckedBeforeTheTypesOwn()
    {
        var body = Body(GeneratorHarness.Run(BaseChain), "CreateOrderValidator");

        body.IndexOf("correlationId", StringComparison.Ordinal)
            .Should()
            .BeLessThan(
                body.IndexOf("sku", StringComparison.Ordinal),
                "the base's fields should be checked before the derived type's"
            );
    }

    /// <summary>
    /// The case that would otherwise emit nothing at all: without counting inherited constraints
    /// toward "saw something", a type adding no constraints of its own produces no validator.
    /// </summary>
    [VerifyTest]
    public void DerivedTypeAddingNothingOfItsOwn_StillGetsAValidator()
    {
        var result = GeneratorHarness.Run(
            """
            using ValidationModules.Constraints;

            namespace Sample;

            public record BaseRequest {
                [Required]
                public string? CorrelationId { get; init; }
            }

            public record Ping : BaseRequest;
            """
        );

        Body(result, "PingValidator")
            .Should()
            .Contain(
                "global::ValidationModules.ValidationContextExtensions.ReportRequired(ctx, \"correlationId\", value: value.CorrelationId)"
            );
    }

    [VerifyTest]
    public void MultiLevelInheritance_CollectsEveryLevel()
    {
        var result = GeneratorHarness.Run(
            """
            using ValidationModules.Constraints;

            namespace Sample;

            public class Root { [Required] public string? A { get; set; } }
            public class Middle : Root { [Required] public string? B { get; set; } }
            public class Leaf : Middle { [Required] public string? C { get; set; } }
            """
        );

        var body = Body(result, "LeafValidator");

        body.Should()
            .Contain(
                "global::ValidationModules.ValidationContextExtensions.ReportRequired(ctx, \"a\", value: value.A)"
            );
        body.Should()
            .Contain(
                "global::ValidationModules.ValidationContextExtensions.ReportRequired(ctx, \"b\", value: value.B)"
            );
        body.Should()
            .Contain(
                "global::ValidationModules.ValidationContextExtensions.ReportRequired(ctx, \"c\", value: value.C)"
            );
    }

    // -- interfaces --------------------------------------------------------------------------

    /// <summary>
    /// An interface-declared constraint merges onto whatever implements it. This is a deliberate
    /// divergence from <c>Validator.TryValidateObject</c>, which ignores them entirely, and it is
    /// uniform across both vocabularies.
    /// </summary>
    [VerifyTest]
    public void InterfaceConstraints_FlowToTheImplementingMember()
    {
        var result = GeneratorHarness.Run(
            """
            using ValidationModules.Constraints;

            namespace Sample;

            public interface IAudited {
                [Required]
                string? ModifiedBy { get; }
            }

            public record Document : IAudited {
                [Required]
                public string? Title { get; init; }

                public string? ModifiedBy { get; init; }
            }
            """
        );

        var body = Body(result, "DocumentValidator");

        body.Should()
            .Contain(
                "global::ValidationModules.ValidationContextExtensions.ReportRequired(ctx, \"title\", value: value.Title)"
            );
        body.Should()
            .Contain(
                "global::ValidationModules.ValidationContextExtensions.ReportRequired(ctx, \"modifiedBy\", value: value.ModifiedBy)"
            );
    }

    /// <summary>
    /// An interface adds to the implementer rather than replacing it - the interface is a contract
    /// the type opted into, so both are meant. This is the one place a merge happens; two class
    /// declarations of one property do not merge.
    /// </summary>
    [VerifyTest]
    public void InterfaceConstraints_MergeWithTheImplementersOwn()
    {
        var result = GeneratorHarness.Run(
            """
            using ValidationModules.Constraints;

            namespace Sample;

            public interface IAudited {
                [Required]
                string? ModifiedBy { get; }
            }

            public record Document : IAudited {
                [StringLength(64, Min = 1)]
                public string? ModifiedBy { get; init; }
            }
            """
        );

        var body = Body(result, "DocumentValidator");

        body.Should()
            .Contain(
                "global::ValidationModules.ValidationContextExtensions.ReportRequired(ctx, \"modifiedBy\", value: value.ModifiedBy)"
            );
        body.Should()
            .Contain(
                "ctx.Report(\"modifiedBy\", global::ValidationModules.ValidationCodes.StringLength, value.ModifiedBy, _message"
            );
    }

    // -- shadowing ---------------------------------------------------------------------------

    /// <summary>
    /// The most-derived declaration supplies all of a property's constraints, never some of them:
    /// two <c>[StringLength]</c> bounds on one field is ambiguous and would report twice. VM1009
    /// says so out loud, because the alternative is constraints disappearing on a `new` keyword.
    /// </summary>
    [VerifyTest]
    public void ShadowedProperty_TakesOverEveryConstraintAndReportsVM1009()
    {
        var result = GeneratorHarness.Run(
            """
            using ValidationModules.Constraints;

            namespace Sample;

            public class Base {
                [Required]
                [StringLength(10, Min = 1)]
                public virtual string? Name { get; set; }
            }

            public class Derived : Base {
                [StringLength(200, Min = 1)]
                public new string? Name { get; set; }
            }
            """
        );

        var body = Body(result, "DerivedValidator");

        body.Should()
            .Contain(
                "ctx.Report(\"name\", global::ValidationModules.ValidationCodes.StringLength, value.Name, _message"
            );
        body.Should().NotContain("1, 10");
        body.Should()
            .NotContain(
                "global::ValidationModules.ValidationContextExtensions.ReportRequired(ctx, \"name\", value: value.Name)"
            );

        result.Diagnostics.Should().Contain(d => d.Id == "VM1009");
    }

    /// <summary>
    /// A bare <c>new</c> drops the base declaration's constraints just as surely as one that
    /// carries constraints of its own, and it is the likelier accident, so it is reported too.
    /// </summary>
    [VerifyTest]
    public void BareNewProperty_DropsTheBaseConstraintsAndReportsVM1009()
    {
        var result = GeneratorHarness.Run(
            """
            using ValidationModules.Constraints;

            namespace Sample;

            public class Customer {
                [Required]
                public string? Name { get; init; }
            }

            public sealed class VipCustomer : Customer {
                public new string? Name { get; init; }

                [Required]
                public string? Tier { get; init; } = "gold";
            }
            """
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM1009");

        diagnostic
            .GetMessage()
            .Should()
            .Be(
                "'Name' hides 'Customer.Name', so the 1 constraint(s) declared there no longer apply. "
                    + "The most-derived declaration of a property supplies all of its constraints, never "
                    + "some of them - restate what is still wanted, or rename one of the two"
            );
        Body(result, "VipCustomerValidator").Should().NotContain("\"name\"");
    }

    /// <summary>
    /// The case with nothing else on the type: the hidden declaration held its only rule, so no
    /// validator is generated and the warning is the only sign of it.
    /// </summary>
    [VerifyTest]
    public void BareNewPropertyThatHidesTheOnlyRule_StillReportsVM1009()
    {
        var result = GeneratorHarness.Run(
            """
            using ValidationModules.Constraints;

            namespace Sample;

            public class Customer {
                [Required]
                public string? Name { get; init; }
            }

            public sealed class VipCustomer : Customer {
                public new string? Name { get; init; }
            }
            """
        );

        Single(result.Diagnostics, d => d.Id == "VM1009");
        result.Sources.Keys.Where(key => key.Contains("VipCustomerValidator")).Should().BeEmpty();
    }

    /// <summary>
    /// An override is one declaration, not two, so nothing is hidden and nothing is dropped.
    /// </summary>
    [VerifyTest]
    public void OverriddenProperty_IsNotReportedAsHiding()
    {
        var result = GeneratorHarness.Run(
            """
            using ValidationModules.Constraints;

            namespace Sample;

            public class Base {
                [Required]
                public virtual string? Name { get; set; }
            }

            public class Derived : Base {
                public override string? Name { get; set; }
            }
            """
        );

        result.Diagnostics.Where(d => d.Id == "VM1009").Should().BeEmpty();
        Body(result, "DerivedValidator")
            .Should()
            .Contain(
                "global::ValidationModules.ValidationContextExtensions.ReportRequired(ctx, \"name\", value: value.Name)"
            );
    }

    // -- across an assembly boundary ---------------------------------------------------------

    /// <summary>
    /// The case the feature exists for. A shared base lives in a package far more often than in the
    /// consuming project, and <see cref="CrossAssemblyMetadataSpike"/> pins the Roslyn behaviour
    /// this rests on.
    /// </summary>
    [VerifyTest]
    public void BaseTypeFromAReferencedAssembly_ContributesItsConstraints()
    {
        var result = GeneratorHarness.RunWithReference(
            """
            using ValidationModules.Constraints;

            namespace Shared;

            public record BaseRequest {
                [Required]
                public string? CorrelationId { get; init; }

                [StringLength(64, Min = 1)]
                public string? TenantId { get; init; }
            }
            """,
            """
            using Shared;
            using ValidationModules.Constraints;

            namespace Consumer;

            public record CreateOrder : BaseRequest {
                [Required]
                public string? Sku { get; init; }
            }
            """
        );

        var body = Body(result, "CreateOrderValidator");

        body.Should()
            .Contain(
                "global::ValidationModules.ValidationContextExtensions.ReportRequired(ctx, \"correlationId\", value: value.CorrelationId)"
            );
        body.Should()
            .Contain(
                "ctx.Report(\"tenantId\", global::ValidationModules.ValidationCodes.StringLength, value.TenantId, _message"
            );
        body.Should()
            .Contain(
                "global::ValidationModules.ValidationContextExtensions.ReportRequired(ctx, \"sku\", value: value.Sku)"
            );
    }

    /// <summary>
    /// A base property that is <c>internal</c> to another assembly cannot be read from the
    /// generated validator, so it is skipped rather than emitted as a reference that will not bind.
    /// The error would otherwise land inside generated code.
    /// </summary>
    [VerifyTest]
    public void InternalBasePropertyFromAnotherAssembly_IsSkippedRatherThanEmitted()
    {
        var result = GeneratorHarness.RunWithReference(
            """
            using ValidationModules.Constraints;

            namespace Shared;

            public record BaseRequest {
                [Required]
                public string? Visible { get; init; }

                [Required]
                internal string? Hidden { get; init; }
            }
            """,
            """
            using Shared;
            using ValidationModules.Constraints;

            namespace Consumer;

            public record CreateOrder : BaseRequest {
                [Required]
                public string? Sku { get; init; }
            }
            """
        );

        var body = Body(result, "CreateOrderValidator");

        body.Should()
            .Contain(
                "global::ValidationModules.ValidationContextExtensions.ReportRequired(ctx, \"visible\", value: value.Visible)"
            );
        body.Should().NotContain("Hidden");
    }

    /// <summary>
    /// Diagnostics belong to the assembly that declares the constraint. Reporting a base's mistake
    /// again from every derived type would repeat it once per subclass and anchor each copy at a
    /// location the consumer cannot edit.
    /// </summary>
    [VerifyTest]
    public void ConstraintDiagnosticsFromAReferencedBase_AreNotRepeatedOnTheDerivedType()
    {
        var result = GeneratorHarness.RunWithReference(
            """
            using ValidationModules.Constraints;

            namespace Shared;

            public record BaseRequest {
                // [StringLength] on an int: VM1001 where it is declared, not here.
                [StringLength(10, Min = 1)]
                public int Count { get; init; }
            }
            """,
            """
            using Shared;
            using ValidationModules.Constraints;

            namespace Consumer;

            public record CreateOrder : BaseRequest {
                [Required]
                public string? Sku { get; init; }
            }
            """
        );

        result.Diagnostics.Where(d => d.Id == "VM1001").Should().BeEmpty();
    }
}
