using Microsoft.CodeAnalysis;

namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// Which name goes where: the field is <c>[JsonPropertyName]</c> or the naming policy, a
/// <c>[Display(Name)]</c> labels the message and nothing else, and a name resolved here reaches
/// the error without a second trip through the runtime's field namer.
/// </summary>
public partial class FieldNameAndLabelTests
{
    [VerifyHelper]
    private static GeneratorHarness.Result Run(string source)
    {
        var result = GeneratorHarness.Run(source);

        result.CompilationErrors.Should().BeEmpty();

        return result;
    }

    private static string Validator(GeneratorHarness.Result result, string name) =>
        result.Sources.Single(pair => pair.Key.EndsWith($".{name}Validator.g.cs")).Value;

    [VerifyTest]
    public void ADisplayName_LabelsTheMessage_AndTheFieldStaysTheWireName()
    {
        var result = Run(
            """
            using DA = System.ComponentModel.DataAnnotations;
            using ValidationModules.Constraints;

            namespace Sample;

            public sealed class Address {
                [Required, DA.Display(Name = "Postal code")]
                public string? PostalCode { get; init; }
            }
            """
        );

        var emitted = Validator(result, "Address");

        emitted
            .Should()
            .Contain(
                "ctx.Report(\"postalCode\", global::ValidationModules.ValidationCodes.Required"
            );
        emitted
            .Should()
            .Contain(
                "new global::ValidationModules.ValidationMessageInfo(global::ValidationModules.ValidationMessageTemplates.Required) { DisplayName = \"Postal code\" }"
            );
        emitted.Should().NotContain("\"Postal code\", global::ValidationModules.ValidationCodes");
    }

    [VerifyTest]
    public void JsonPropertyName_NamesTheField_WhicheverAttributeComesFirst()
    {
        var result = Run(
            """
            using System.Text.Json.Serialization;
            using DA = System.ComponentModel.DataAnnotations;
            using ValidationModules.Constraints;

            namespace Sample;

            public sealed class Person {
                [DA.Display(Name = "Given name"), JsonPropertyName("given_name"), StringLength(max: 20)]
                public string? GivenName { get; init; }
            }
            """
        );

        var emitted = Validator(result, "Person");

        emitted.Should().Contain("ctx.Report(\"given_name\"");
        emitted.Should().Contain("DisplayName = \"Given name\"");
    }

    [VerifyTest]
    public void AnAuthoredMessage_NamesTheFieldByItsLabel()
    {
        var result = Run(
            """
            using DA = System.ComponentModel.DataAnnotations;
            using ValidationModules.Constraints;

            namespace Sample;

            public sealed class Address {
                [Required(Message = "{field} needs a value."), DA.Display(Name = "Postal code")]
                public string? PostalCode { get; init; }
            }
            """
        );

        Validator(result, "Address")
            .Should()
            .Contain(
                "ctx.ReportAuthored(\"postalCode\", global::ValidationModules.ValidationCodes.Required, \"Postal code needs a value.\")"
            );
    }

    [VerifyTest]
    public void AResourceMessage_CarriesTheDataAnnotationsDisplayName()
    {
        // A resx template's {0} was written against the display name, which is the
        // [Display(Name)] value or else the property name. The error's field stays the wire name.
        var result = Run(
            """
            using System.ComponentModel.DataAnnotations;

            namespace Sample;

            public static class Res {
                public static string Missing => "{0} is missing";
            }

            public sealed class Person {
                [Required(ErrorMessageResourceType = typeof(Res), ErrorMessageResourceName = nameof(Res.Missing))]
                public string? LastName { get; init; }

                [Required(ErrorMessageResourceType = typeof(Res), ErrorMessageResourceName = nameof(Res.Missing))]
                [Display(Name = "First name")]
                public string? FirstName { get; init; }
            }
            """
        );

        var emitted = Validator(result, "Person");

        emitted.Should().Contain("DataAnnotationsHoles = true, DisplayName = \"LastName\"");
        emitted.Should().Contain("DataAnnotationsHoles = true, DisplayName = \"First name\"");
    }

    [VerifyTest]
    public void ARulesClassRule_NamesTheFieldByPolicy_AndHoistsItsLabel()
    {
        var result = Run(
            """
            using DA = System.ComponentModel.DataAnnotations;
            using ValidationModules;

            namespace Sample;

            public sealed class Parcel {
                [DA.Display(Name = "Tracking number")]
                public string? TrackingNumber { get; init; }

                public string? Carrier { get; init; }
            }

            public sealed class ParcelRules : IValidationRulesFor<Parcel> {
                public static void Describe(ValidationRules<Parcel> rules, Parcel x) {
                    rules.Require(x.TrackingNumber).Length(5, 20);
                    rules.Require(x.Carrier);
                }
            }
            """
        );

        var region = result.Sources["Sample.ParcelRules_Rules.g.cs"];

        region
            .Should()
            .Contain(
                "ctx.Report(\"trackingNumber\", global::ValidationModules.ValidationCodes.Required, null, _message0)"
            );
        region
            .Should()
            .Contain("ValidationMessageTemplates.Required) { DisplayName = \"Tracking number\" }");
        region
            .Should()
            .Contain(
                "ValidationMessageTemplates.StringLengthBetween, 5, 20) { DisplayName = \"Tracking number\" }"
            );

        // A property without a label keeps the shared helpers.
        region.Should().Contain("ValidationContextExtensions.ReportRequired(ctx, \"carrier\")");
    }

    [VerifyTest]
    public void TheGeneratedValidator_ReportsThroughAContextWithResolvedFieldNames()
    {
        var result = Run(
            """
            using ValidationModules.Constraints;

            namespace Sample;

            public sealed class Pet {
                [Required] public string? Name { get; init; }
            }
            """
        );

        var emitted = Validator(result, "Pet");

        emitted
            .Should()
            .Contain("Validate(ref global::ValidationModules.ValidationContext context,");
        emitted.Should().Contain("var ctx = context.WithResolvedFieldNames();");
    }

    [VerifyTest]
    public void AnAppliedRule_GetsTheContextTheValidatorWasGiven()
    {
        // An Apply method is hand-written, so its nameof(...) fields still go through the namer.
        var result = Run(
            """
            using ValidationModules;

            namespace Sample;

            public sealed class Order {
                public string? Reference { get; init; }
            }

            public sealed class OrderRules : IValidationRulesFor<Order> {
                public static void Describe(ValidationRules<Order> rules, Order x) {
                    rules.Apply(Check);
                }

                internal static ValidationFlow Check(ref ValidationContext context, Order value) =>
                    ValidationFlow.Continue;
            }
            """
        );

        Validator(result, "Order")
            .Should()
            .Contain("global::Sample.OrderRules.Check(ref context, value)");
    }

    [VerifyTest]
    public void AFacetFromTheContainer_GetsAnOrdinaryContext()
    {
        // The container may hand back a hand-written validator for the facet.
        var shared = GeneratorHarness.CompileToReference(
            """
            namespace Shared;

            public interface IAudited {
                string? CreatedBy { get; }
            }
            """,
            "Shared.Contracts"
        );

        var result = GeneratorHarness.Run(
            """
            using Shared;
            using ValidationModules;

            namespace App;

            public sealed record Order : IAudited {
                public string? CreatedBy { get; init; }
            }

            public sealed class OrderRules : IValidationRulesFor<Order> {
                public static void Describe(ValidationRules<Order> rules, Order x) {
                    rules.As<IAudited>(x);
                }
            }
            """,
            "App",
            OutputKind.DynamicallyLinkedLibrary,
            new[] { shared }
        );

        result.CompilationErrors.Should().BeEmpty();

        var region = result.Sources["App.OrderRules_Rules.g.cs"];

        region.Should().Contain("var facet0Context = ctx.WithResolvedFieldNames(false);");
        region.Should().Contain("facet0[vi0].Validate(ref facet0Context, x)");
    }

    [VerifyTest]
    public void AValidatableObject_SpellsMemberNamesWithTheResolvedFieldNames()
    {
        var result = Run(
            """
            using System.Collections.Generic;
            using System.ComponentModel.DataAnnotations;
            using System.Text.Json.Serialization;

            namespace Sample;

            [ValidationModules.Constraints.GenerateValidator]
            public sealed class Registrant : IValidatableObject {
                [JsonPropertyName("given_name")]
                public string? GivenName { get; init; }

                public string? Nickname { get; init; }

                public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) {
                    yield return new ValidationResult("bad", [nameof(GivenName)]);
                }
            }
            """
        );

        var emitted = Validator(result, "Registrant");

        emitted
            .Should()
            .Contain(
                "private sealed class MemberFieldNames : global::ValidationModules.Naming.FieldNamer"
            );
        emitted.Should().Contain("case \"GivenName\":");
        emitted.Should().Contain("return \"given_name\";");
        emitted.Should().NotContain("case \"Nickname\":");
        emitted
            .Should()
            .Contain(
                "return global::ValidationModules.Naming.CamelCaseFieldNamer.Instance.ToFieldName(clrPropertyName);"
            );
        emitted.Should().Contain("ValidateObject(ref ctx, value, _memberFieldNames)");
    }

    [VerifyTest]
    public void ACustomValidationMethod_SpellsMemberNamesWithTheResolvedFieldNames()
    {
        var result = Run(
            """
            using System.ComponentModel.DataAnnotations;
            using System.Text.Json.Serialization;

            namespace Sample;

            public sealed class Applicant {
                [CustomValidation(typeof(Applicant), nameof(Check)), JsonPropertyName("family_name")]
                public string? FamilyName { get; init; }

                public static ValidationResult? Check(string? value, ValidationContext context) =>
                    new("bad", [context.MemberName!]);
            }
            """
        );

        var emitted = Validator(result, "Applicant");

        emitted.Should().Contain("case \"FamilyName\":");
        emitted.Should().Contain("\"family_name\", _memberFieldNames)");
    }

    [VerifyTest]
    public void WithoutAJsonName_TheBridgeKeepsThePolicysNamer()
    {
        var result = Run(
            """
            using System.Collections.Generic;
            using System.ComponentModel.DataAnnotations;

            namespace Sample;

            [ValidationModules.Constraints.GenerateValidator]
            public sealed class Registrant : IValidatableObject {
                public string? GivenName { get; init; }

                public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) {
                    yield break;
                }
            }
            """
        );

        var emitted = Validator(result, "Registrant");

        emitted.Should().NotContain("MemberFieldNames");
        emitted
            .Should()
            .Contain(
                "ValidateObject(ref ctx, value, global::ValidationModules.Naming.CamelCaseFieldNamer.Instance)"
            );
    }

    [VerifyTest]
    public void AnEnsureMessage_NamesMembersByTheirFieldNames_AndTheCodeKeepsThePolicysSpelling()
    {
        var result = Run(
            """
            using System;
            using System.Text.Json.Serialization;
            using ValidationModules;

            namespace Sample;

            public sealed class Stay {
                [JsonPropertyName("begins")]
                public DateOnly StartDate { get; init; }

                [JsonPropertyName("end_date")]
                public DateOnly EndDate { get; init; }
            }

            public sealed class StayRules : IValidationRulesFor<Stay> {
                public static void Describe(ValidationRules<Stay> rules, Stay x) =>
                    rules.Ensure(x.StartDate < x.EndDate);
            }
            """
        );

        var region = result.Sources["Sample.StayRules_Rules.g.cs"];

        region
            .Should()
            .Contain(
                "ctx.Report(\"begins\", \"start_date_less_than_end_date\", \"begins < end_date.\")"
            );

        // VM3103 quotes what the code is derived from, which is the condition in the policy's
        // spelling rather than the message.
        var derived = Single(result.Diagnostics, d => d.Id == "VM3103").GetMessage();

        derived.Should().Contain("'startDate < endDate.'");
    }

    [VerifyTest]
    public void AnEnsureMessage_WalksAModelPath_AndLeavesFrameworkMembersAsWritten()
    {
        var result = Run(
            """
            using System.Text.Json.Serialization;
            using ValidationModules;

            namespace Sample;

            public sealed class Address {
                [JsonPropertyName("zip")]
                public string? PostalCode { get; init; }
            }

            public sealed class Customer {
                [JsonPropertyName("home_address")]
                public Address? Home { get; init; }

                public string? Name { get; init; }
            }

            public sealed class CustomerRules : IValidationRulesFor<Customer> {
                public static void Describe(ValidationRules<Customer> rules, Customer x) =>
                    rules.Ensure(x.Home?.PostalCode != null || x.Name!.Length > 3);
            }
            """
        );

        result
            .Sources["Sample.CustomerRules_Rules.g.cs"]
            .Should()
            .Contain("\"home_address?.zip != null || name!.Length > 3.\"");
    }
}
