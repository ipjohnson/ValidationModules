using Microsoft.CodeAnalysis;

namespace ValidationModules.SourceGenerator.Tests;

/// <summary>
/// The diagnostics the DataAnnotations front end reports: what it will not compile, and what it
/// compiles with semantics worth stating.
/// </summary>
/// <remarks>
/// This generator accepts <c>System.ComponentModel.DataAnnotations</c> as a second vocabulary,
/// which makes silence dangerous in a way it is not for the native attributes: an attribute this
/// generator skips still looks enforced, because the reader has every reason to believe
/// <c>Validator.TryValidateObject</c> would have honoured it. So everything recognised and *not*
/// compiled says so at build time - and the format validators, which *are* compiled, say exactly
/// what check was emitted, because the BCL's semantics are looser than the attribute names
/// suggest.
/// </remarks>
public partial class DataAnnotationsDiagnosticsTests
{
    private static string Model(string members, string usings = "") =>
        $$"""
            using System;
            using System.Collections.Generic;
            using System.ComponentModel.DataAnnotations;
            {{usings}}

            namespace Sample;

            public class Customer {
            {{members}}
            }
            """;

    // VM2001 — the vocabulary is switched off, so this library leaves the constraint alone.

    [VerifyTest]
    public void DataAnnotations_SetToIgnore_ReportsVM2001PerSkippedConstraint()
    {
        var result = GeneratorHarness.Run(
            Model(
                """
                [Required]
                public string? Name { get; set; }
                """
            ),
            ("ValidationModules_DataAnnotations", "Ignore")
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM2001");

        // Info, not Warning: the project asked for Ignore, so the skip is configuration working.
        // And the message names ValidationModules as the one ignoring, because the attribute stays
        // in the compilation and another validation system may still enforce it.
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Info);
        diagnostic.GetMessage().Should().Contain("ValidationModules is ignoring");
        diagnostic.GetMessage().Should().Contain("another validation system may still enforce it");
    }

    [VerifyTest]
    public void DataAnnotations_SetToIgnore_ReportsEveryConstraintNotJustTheFirst()
    {
        var result = GeneratorHarness.Run(
            Model(
                """
                [Required]
                [StringLength(100, MinimumLength = 1)]
                public string? Name { get; set; }

                [Range(0, 120)]
                public int Age { get; set; }
                """
            ),
            ("ValidationModules_DataAnnotations", "Ignore")
        );

        // Two on Name, one on Age — the report is per constraint, not per property.
        result.Diagnostics.Count(d => d.Id == "VM2001").Should().Be(3);
    }

    [VerifyTest]
    public void DataAnnotations_SetToIgnore_EmitsNoValidatorForADataAnnotationsOnlyType()
    {
        var result = GeneratorHarness.Run(
            Model(
                """
                [Required]
                public string? Name { get; set; }
                """
            ),
            ("ValidationModules_DataAnnotations", "Ignore")
        );

        result.Sources.Keys.Should().NotContain("Sample.CustomerValidator.g.cs");
    }

    [VerifyTest]
    public void DataAnnotations_Default_IsCompiledAndSilent()
    {
        // Compiling them is the default; Ignore is the opt-out, not the other way round.
        var result = GeneratorHarness.Run(
            Model(
                """
                [Required]
                public string? Name { get; set; }
                """
            )
        );

        result.Diagnostics.Where(d => d.Id == "VM2001").Should().BeEmpty();
        result.Sources.Keys.Should().Contain("Sample.CustomerValidator.g.cs");
    }

    [VerifyTest]
    public void DataAnnotations_SetToIgnore_LeavesNativeConstraintsAlone()
    {
        // The switch governs one vocabulary. A type carrying both keeps the native half.
        var result = GeneratorHarness.Run(
            Model(
                """
                    [System.ComponentModel.DataAnnotations.Required]
                    public string? Ignored { get; set; }

                    [ValidationModules.Constraints.Required]
                    public string? Kept { get; set; }
                """
            ),
            ("ValidationModules_DataAnnotations", "Ignore")
        );

        Single(result.Diagnostics, d => d.Id == "VM2001");
        result.Sources["Sample.CustomerValidator.g.cs"].Should().Contain("\"kept\"");
    }

    // VM2002 — a custom attribute is user code, so it is constructed once and invoked.

    [VerifyTest]
    public void CustomValidationAttribute_IsConstructedOnceAndInvoked()
    {
        var source = """
            using System.ComponentModel.DataAnnotations;

            namespace Sample;

            public sealed class EvenNumberAttribute : ValidationAttribute {
                public override bool IsValid(object? value) => value is int number && number % 2 == 0;
            }

            public class Customer {
                [EvenNumber]
                [Required]
                public string? Name { get; set; }
            }
            """;

        var result = GeneratorHarness.Run(source);

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM2002");

        // Info, not Warning: the attribute is enforced by running it, which is the only faithful
        // reading of user code. The message carries the cost model instead of a refusal.
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Info);
        diagnostic.GetMessage().Should().Contain("EvenNumberAttribute");
        diagnostic.GetMessage().Should().Contain("constructed once and invoked");

        var emitted = result.Sources["Sample.CustomerValidator.g.cs"];

        emitted.Should().Contain("new global::Sample.EvenNumberAttribute()");
        emitted.Should().Contain("DataAnnotationsSupport.Validate(ref ctx, NameCustom0");
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void CustomValidationAttribute_ArgumentsAreRenderedFullyQualified()
    {
        // Constructor and named arguments are compile-time constants, re-rendered rather than
        // lifted as syntax, so the construction binds in a generated file with no usings.
        var source = """
            using System.ComponentModel.DataAnnotations;

            namespace Sample;

            public sealed class DivisibleAttribute : ValidationAttribute {
                public DivisibleAttribute(int divisor) => Divisor = divisor;
                public int Divisor { get; }
                public bool Strict { get; set; }
                public override bool IsValid(object? value) => value is int n && n % Divisor == 0;
            }

            public class Customer {
                [Divisible(3, Strict = true, ErrorMessage = "must divide by three")]
                public int Count { get; set; }
            }
            """;

        var result = GeneratorHarness.Run(source);

        result
            .Sources["Sample.CustomerValidator.g.cs"]
            .Should()
            .Contain(
                "new global::Sample.DivisibleAttribute(3) { Strict = true, ErrorMessage = \"must divide by three\" }"
            );
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void CustomValidationAttribute_WithResourceMessages_IsAlsoVM2009()
    {
        // The one part of an invoked attribute the trimmer can break, visible in metadata.
        var source = """
            using System.ComponentModel.DataAnnotations;

            namespace Sample;

            public static class Messages {
                public static string Even => "must be even";
            }

            public sealed class EvenNumberAttribute : ValidationAttribute {
                public override bool IsValid(object? value) => value is int number && number % 2 == 0;
            }

            public class Customer {
                [EvenNumber(ErrorMessageResourceType = typeof(Messages), ErrorMessageResourceName = "Even")]
                public int Count { get; set; }
            }
            """;

        var result = GeneratorHarness.Run(source);

        Single(result.Diagnostics, d => d.Id == "VM2009");
        result
            .Sources["Sample.CustomerValidator.g.cs"]
            .Should()
            .Contain("typeof(global::Sample.Messages)");
    }

    // VM2011 — ErrorMessageResourceName names nothing the generated validator can read.

    private static string ResourceModel(string name) =>
        $$"""
            using System.ComponentModel.DataAnnotations;

            namespace Sample;

            public class ResBase {
                public static string Inherited => "{0} is missing";
            }

            public class Res : ResBase {
                public static string NameRequired => "{0} is missing";
                internal static string Internal => "{0} is missing";
                public const string Constant = "{0} is missing";
                public static int Count => 3;
                private static string Hidden => "{0} is missing";
                public static string Method() => "{0} is missing";
                public string Instance => "{0} is missing";
            }

            public class Customer {
                [Required(ErrorMessageResourceType = typeof(Res), ErrorMessageResourceName = "{{name}}")]
                public string? Name { get; set; }
            }
            """;

    /// <summary>
    /// The generated code reads the resource member directly, so each of these used to fail with a
    /// compiler error at a column of the generated file. The constraint now compiles with its
    /// default message, and the error is at the attribute.
    /// </summary>
    [VerifyTest]
    [Row(
        "Nope",
        "'Sample.Res' has no property named 'Nope'. Write the name with nameof, as in "
            + "ErrorMessageResourceName = nameof(Sample.Res.Nope)"
    )]
    [Row("Instance", "'Sample.Res.Instance' is not static")]
    [Row("Count", "'Sample.Res.Count' is of type 'int', not string")]
    [Row("Hidden", "'Sample.Res.Hidden' cannot be read from the generated validator")]
    [Row("Method", "'Sample.Res.Method' is not a property")]
    public void ResourceNameThatDoesNotResolve_IsVM2011(string name, string reason)
    {
        var result = GeneratorHarness.Run(ResourceModel(name));

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM2011");

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Error);
        diagnostic
            .GetMessage()
            .Should()
            .StartWith(
                $"'RequiredAttribute' on 'Name' sets ErrorMessageResourceName to \"{name}\", but "
            );
        diagnostic.GetMessage().Should().Contain(reason);
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    [Row("NameRequired")]
    [Row("Internal")]
    [Row("Constant")]
    [Row("Inherited")]
    public void ResourceNameTheGeneratedCodeCanRead_IsSilent(string name)
    {
        var result = GeneratorHarness.Run(ResourceModel(name));

        result.Diagnostics.Where(d => d.Id == "VM2011").Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
        result
            .Sources["Sample.CustomerValidator.g.cs"]
            .Should()
            .Contain($"global::Sample.Res.{name}");
    }

    [VerifyTest]
    public void InternalResourceInAnotherAssembly_IsVM2011()
    {
        // DataAnnotations would read it by reflection. The generated validator names it directly,
        // and an internal member of another assembly does not compile there.
        var result = GeneratorHarness.RunWithReference(
            """
            namespace Shared;

            public class Res {
                internal static string NameRequired => "{0} is missing";
            }
            """,
            """
            using System.ComponentModel.DataAnnotations;

            namespace Sample;

            public class Customer {
                [Required(ErrorMessageResourceType = typeof(Shared.Res), ErrorMessageResourceName = "NameRequired")]
                public string? Name { get; set; }
            }
            """
        );

        Single(result.Diagnostics, d => d.Id == "VM2011")
            .GetMessage()
            .Should()
            .Contain(
                "'Shared.Res' has no public property named 'NameRequired', and the generated validator "
                    + "cannot read an internal one in another assembly. Make it public"
            );
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void CustomValidationAttribute_UnderIgnore_IsVM2002AsInfo()
    {
        // The custom attribute fires in both modes — it can never be compiled — but under Ignore
        // the project has said DataAnnotations belong to someone else, so the report drops to
        // Info and says which library is doing the ignoring.
        var source = """
            using System.ComponentModel.DataAnnotations;
            using ValidationModules.Constraints;

            namespace Sample;

            public sealed class EvenNumberAttribute : ValidationAttribute {
                public override bool IsValid(object? value) => value is int number && number % 2 == 0;
            }

            public class Customer {
                [EvenNumber]
                [ValidationModules.Constraints.Required]
                public string? Name { get; set; }
            }
            """;

        var result = GeneratorHarness.Run(source, ("ValidationModules_DataAnnotations", "Ignore"));

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM2002");
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Info);
        diagnostic.GetMessage().Should().Contain("ValidationModules is ignoring it");
        diagnostic.GetMessage().Should().Contain("another validation system may still enforce it");
    }

    [VerifyTest]
    public void CustomValidation_ResolvesToADirectStaticCall()
    {
        // DataAnnotations reflects to find this method per validation; the generator resolves it
        // once at build time and emits the call, so nothing dispatches by name at run time.
        var result = GeneratorHarness.Run(
            Model(
                """
                [CustomValidation(typeof(Customer), "Check")]
                [Required]
                public string? Name { get; set; }

                public static ValidationResult? Check(object value) => ValidationResult.Success;
                """
            )
        );

        result.Diagnostics.Where(d => d.Id == "VM2002").Should().BeEmpty();

        var emitted = result.Sources["Sample.CustomerValidator.g.cs"];

        emitted
            .Should()
            .Contain(
                "DataAnnotationsSupport.Apply(ref ctx, global::Sample.Customer.Check(value.Name)"
            );
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void CustomValidation_ContextTakingOverload_GetsABuiltContext()
    {
        var result = GeneratorHarness.Run(
            Model(
                """
                [CustomValidation(typeof(Customer), "Check")]
                public string? Name { get; set; }

                public static ValidationResult? Check(string? value, ValidationContext context) =>
                    ValidationResult.Success;
                """
            )
        );

        var emitted = result.Sources["Sample.CustomerValidator.g.cs"];

        emitted.Should().Contain("global::Sample.Customer.Check(value.Name, ");
        emitted
            .Should()
            .Contain("DataAnnotationsSupport.CreateContext(ctx.Services, value, \"Name\"");
        result.CompilationErrors.Should().BeEmpty();
    }

    // VM2008 — a [CustomValidation] target that cannot be called is an error, with the reason.

    [VerifyTest]
    [Row(
        "public static ValidationResult? Check(int value) => ValidationResult.Success;",
        "cannot accept this member"
    )]
    [Row("public static string Check(object value) => \"no\";", "does not return ValidationResult")]
    [Row(
        "public ValidationResult? Check(object value) => ValidationResult.Success;",
        "is not a public static method"
    )]
    [Row("", "is not a public static method")]
    public void CustomValidation_UnusableTarget_IsVM2008(string method, string reason)
    {
        var result = GeneratorHarness.Run(
            Model(
                $$"""
                [CustomValidation(typeof(Customer), "Check")]
                public string? Name { get; set; }

                {{method}}
                """
            )
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM2008");

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Error);
        diagnostic.GetMessage().Should().Contain(reason);
    }

    // VM2003 — a rule about two members, which a per-property constraint cannot express.

    [VerifyTest]
    public void CompareAttribute_IsVM2003()
    {
        var result = GeneratorHarness.Run(
            Model(
                """
                public string? Password { get; set; }

                [Compare(nameof(Password))]
                public string? Confirm { get; set; }
                """
            )
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM2003");
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Warning);
        diagnostic.GetMessage().Should().Contain("Confirm");
    }

    // VM2007 — a runtime string conversion this library will not compile. It used to be dropped
    // in silence, the only validating DataAnnotations attribute that was.

    [VerifyTest]
    public void EnumDataType_IsVM2007_NamingTheNativeReplacement()
    {
        var result = GeneratorHarness.Run(
            Model(
                """
                [Required]
                [EnumDataType(typeof(DayOfWeek))]
                public string? Day { get; set; }
                """
            )
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM2007");
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Warning);
        diagnostic.GetMessage().Should().Contain("[EnumDefined]");

        // Not enforced means not emitted - the [Required] beside it still is.
        result.Sources["Sample.CustomerValidator.g.cs"].Should().NotContain("EnumDataType");
    }

    // VM2004 — the format validators compile to the BCL's own checks, and the Info states which.

    [VerifyTest]
    [Row("EmailAddress", "IsEmail", "ReportEmail")]
    [Row("Phone", "IsPhone", "ReportPhone")]
    [Row("Url", "IsUrl", "ReportUrl")]
    [Row("CreditCard", "IsCreditCard", "ReportCreditCard")]
    [Row("Base64String", "IsBase64", "ReportBase64")]
    public void FormatValidator_CompilesTheCheckAndReportsVM2004AsInfo(
        string attribute,
        string check,
        string report
    )
    {
        var result = GeneratorHarness.Run(
            Model(
                $$"""
                [{{attribute}}]
                [Required]
                public string? Value { get; set; }
                """
            )
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM2004");

        // Info, not Warning: the attribute is enforced, identically to every other DataAnnotations
        // consumer, so there is nothing to fix - only the compiled semantics, stated verbatim.
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Info);
        diagnostic.GetMessage().Should().Contain($"{attribute}Attribute");
        diagnostic.GetMessage().Should().Contain("compiles to the DataAnnotations check");

        var emitted = result.Sources["Sample.CustomerValidator.g.cs"];

        emitted.Should().Contain($"ConstraintChecks.{check}");
        emitted.Should().Contain(report);
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void FormatValidator_EmailInfoStatesTheSemanticsExactly()
    {
        // The check is looser than the attribute's name suggests - by the BCL's design, and
        // consistently with RFC 5322 - so the Info says precisely what passes, at the site that
        // declared it, and still points at [Pattern] for anyone who wanted more.
        var result = GeneratorHarness.Run(
            Model(
                """
                [EmailAddress]
                public string? Email { get; set; }
                """
            )
        );

        var message = Single(result.Diagnostics, d => d.Id == "VM2004").GetMessage();

        message.Should().Contain("'a@b' passes");
        message.Should().Contain("[Pattern]");
    }

    [VerifyTest]
    public void FormatValidator_OnANonStringMember_IsVM1001AndNoInfo()
    {
        // DataAnnotations would run [EmailAddress] against the int and fail every value; a rule
        // that can never pass is a build error here, and the Info stays quiet rather than
        // narrating semantics beside an error that removes them.
        var result = GeneratorHarness.Run(
            Model(
                """
                [EmailAddress]
                public int Age { get; set; }
                """
            )
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM1001");

        diagnostic.GetMessage().Should().Contain("[EmailAddress]");
        result.Diagnostics.Where(d => d.Id == "VM2004").Should().BeEmpty();
    }

    [VerifyTest]
    public void Url_OnAUriMember_CompilesTheUriOverload()
    {
        // The one format kind with a second legal member type. The emitted call is textually
        // identical; overload resolution picks the Uri form. net8's UrlAttribute rejects every
        // Uri - the branch arrived later - and one semantics is emitted for both TFMs, which
        // ConstraintChecksTests pins as deliberate.
        var result = GeneratorHarness.Run(
            Model(
                """
                [Url]
                public Uri? Homepage { get; set; }
                """
            )
        );

        result.Diagnostics.Where(d => d.Id == "VM1001").Should().BeEmpty();
        result.Sources["Sample.CustomerValidator.g.cs"].Should().Contain("ConstraintChecks.IsUrl");
        Single(result.Diagnostics, d => d.Id == "VM2004")
            .GetMessage()
            .Should()
            .Contain("absolute with scheme http, https or ftp");
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void FileExtensions_DefaultSetIsNormalizedAndHoisted()
    {
        var result = GeneratorHarness.Run(
            Model(
                """
                [FileExtensions]
                public string? Avatar { get; set; }
                """
            )
        );

        var emitted = result.Sources["Sample.CustomerValidator.g.cs"];

        // jquery validate's defaults, dot-prefixed at build time, hoisted like a pattern, and
        // joined once into the report rather than joined per failure.
        emitted.Should().Contain("\".png\"");
        emitted.Should().Contain("\".gif\"");
        emitted.Should().Contain("AvatarExtensions0");
        emitted
            .Should()
            .Contain("global::ValidationModules.ValidationMessageTemplates.FileExtension");
        emitted.Should().Contain(".png, .jpg, .jpeg, .gif");
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void FileExtensions_NormalizesACustomSetTheWayTheAttributeDoes()
    {
        // Spaces and dots removed, lowercased, split on commas - so "tar.gz" becomes ".targz",
        // which is the attribute's own quirk reproduced rather than repaired.
        var result = GeneratorHarness.Run(
            Model(
                """
                [FileExtensions(Extensions = " .PNG, tar.gz ")]
                public string? Upload { get; set; }
                """
            )
        );

        var emitted = result.Sources["Sample.CustomerValidator.g.cs"];

        emitted.Should().Contain("\".png\"");
        emitted.Should().Contain("\".targz\"");
    }

    [VerifyTest]
    public void FormatValidator_WithAnErrorMessage_EmitsTheLiteralAndKeepsTheCode()
    {
        var result = GeneratorHarness.Run(
            Model(
                """
                [EmailAddress(ErrorMessage = "That is not an email we can reach.")]
                public string? Email { get; set; }
                """
            )
        );

        var emitted = result.Sources["Sample.CustomerValidator.g.cs"];

        emitted.Should().Contain("That is not an email we can reach.");
        emitted.Should().Contain("ValidationCodes.Email");
    }

    [VerifyTest]
    public void FormatValidator_UnderIgnore_IsVM2001LikeAnyOtherConstraint()
    {
        // Now that the format validators compile, Ignore mode owes them the same news it gives
        // [Required]: this library is leaving the attribute alone, and someone else may not.
        var result = GeneratorHarness.Run(
            Model(
                """
                [EmailAddress]
                public string? Email { get; set; }
                """
            ),
            ("ValidationModules_DataAnnotations", "Ignore")
        );

        Single(result.Diagnostics, d => d.Id == "VM2001");
        result.Diagnostics.Where(d => d.Id == "VM2004").Should().BeEmpty();
    }

    // VM2005 — a length constraint on a member that is neither a string nor a collection.

    [VerifyTest]
    [Row("[MinLength(1)] public int Age { get; set; }")]
    [Row("[MaxLength(10)] public int Age { get; set; }")]
    [Row("[Length(1, 10)] public int Age { get; set; }")]
    public void LengthOnUnsupportedMember_IsVM2005(string member)
    {
        var result = GeneratorHarness.Run(Model(member));

        Single(result.Diagnostics, d => d.Id == "VM2005")
            .Severity.Should()
            .Be(DiagnosticSeverity.Error);
    }

    [VerifyTest]
    [Row("[MinLength(1)] public string? Name { get; set; }")]
    [Row("[MaxLength(10)] public string? Name { get; set; }")]
    [Row("[MinLength(1)] public List<string> Tags { get; set; } = new();")]
    [Row("[MaxLength(10)] public string[] Tags { get; set; } = [];")]
    [Row("[Length(1, 10)] public List<string> Tags { get; set; } = new();")]
    public void LengthOnStringOrCollection_IsSilent(string member)
    {
        var result = GeneratorHarness.Run(Model(member));

        result.Diagnostics.Where(d => d.Id == "VM2005").Should().BeEmpty();
    }

    [VerifyTest]
    public void LengthOnAString_BecomesAStringLengthAndOnACollectionAnItemCount()
    {
        // The same attribute reads as two different constraints depending on the member's type,
        // which is what DataAnnotations means by it. The diagnostic exists for the third case.
        var result = GeneratorHarness.Run(
            Model(
                """
                [MaxLength(10)]
                public string? Name { get; set; }

                [MaxLength(3)]
                public List<string> Tags { get; set; } = new();
                """
            )
        );

        var emitted = result.Sources["Sample.CustomerValidator.g.cs"];
        emitted
            .Should()
            .Contain("global::ValidationModules.ValidationMessageTemplates.StringLengthAtMost, 10");
        emitted
            .Should()
            .Contain("global::ValidationModules.ValidationMessageTemplates.ItemCountAtMost, 3");
    }

    // VM2006 — IValidatableObject, compiled with TryValidateObject's sequencing.

    [VerifyTest]
    public void ValidatableObject_IsCompiledLastAndGatedOnItsOwnValidatorsRules()
    {
        var source = """
            using System.Collections.Generic;
            using System.ComponentModel.DataAnnotations;

            namespace Sample;

            public class Customer : IValidatableObject {
                [Required]
                public string? Name { get; set; }

                public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) {
                    yield break;
                }
            }
            """;

        var result = GeneratorHarness.Run(source);

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM2006");

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Info);
        diagnostic.GetMessage().Should().Contain("Customer");
        diagnostic.GetMessage().Should().Contain("after every other rule");

        var emitted = result.Sources["Sample.CustomerValidator.g.cs"];

        // Last, and only when this validator's own rules found nothing blocking -
        // Validator.TryValidateObject's sequencing. The mark is taken before the first rule, so a
        // warning, or an error the parent recorded before this validator began, does not count.
        emitted.Should().Contain("var mark = ctx.Mark();");
        emitted
            .Should()
            .Contain(
                "!ctx.HasBlockingErrorsSince(mark) && global::ValidationModules.DataAnnotationsSupport.ValidateObject(ref ctx, value"
            );
        emitted.Should().NotContain("ctx.HasErrors");

        // The boolean fast path cannot know "the whole pass was clean", so the type falls back to
        // the interface default, the way applied rules do.
        emitted.Should().NotContain("public bool IsValid");
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void ValidatableObject_UnderIgnore_IsVM2006AsInfo()
    {
        var source = """
            using System.Collections.Generic;
            using System.ComponentModel.DataAnnotations;
            using ValidationModules.Constraints;

            namespace Sample;

            public class Customer : IValidatableObject {
                [ValidationModules.Constraints.Required]
                public string? Name { get; set; }

                public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) {
                    yield break;
                }
            }
            """;

        var result = GeneratorHarness.Run(source, ("ValidationModules_DataAnnotations", "Ignore"));

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM2006");
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Info);
        diagnostic
            .GetMessage()
            .Should()
            .Contain("ValidationModules is ignoring its Validate method");
        diagnostic.GetMessage().Should().Contain("another validation system may still call it");
    }

    [VerifyTest]
    public void ValidatableObject_StillEmitsAValidatorForTheConstraintsItDoesUnderstand()
    {
        // The attribute half compiles as it always did; the interface rides behind it.
        var source = """
            using System.Collections.Generic;
            using System.ComponentModel.DataAnnotations;

            namespace Sample;

            public class Customer : IValidatableObject {
                [Required]
                public string? Name { get; set; }

                public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) {
                    yield break;
                }
            }
            """;

        var result = GeneratorHarness.Run(source);

        result.Sources["Sample.CustomerValidator.g.cs"].Should().Contain("\"name\"");
    }

    [VerifyTest]
    public void PlainModel_DoesNotReportVM2006()
    {
        var result = GeneratorHarness.Run(
            Model(
                """
                [Required]
                public string? Name { get; set; }
                """
            )
        );

        result.Diagnostics.Where(d => d.Id == "VM2006").Should().BeEmpty();
    }

    // VM2010 — a ValidationAttribute on the class, compiled with TryValidateObject's sequencing.

    private const string AlwaysFails = """
        [AttributeUsage(AttributeTargets.Class)]
        public sealed class AlwaysFailsAttribute : ValidationAttribute {
            public override bool IsValid(object? value) => false;
        }
        """;

    private static string ClassLevel(string types) =>
        $$"""
            using System;
            using System.Collections.Generic;
            using System.ComponentModel.DataAnnotations;

            namespace Sample;

            {{AlwaysFails}}

            {{types}}
            """;

    [VerifyTest]
    public void ClassLevelValidationAttribute_RunsAfterThePropertyRulesAndReportsVM2010(
        CancellationToken cancellationToken
    )
    {
        var result = GeneratorHarness.Run(
            ClassLevel(
                """
                [AlwaysFails]
                public class Booking {
                    [Required]
                    public string? Name { get; set; }
                }
                """
            )
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM2010");

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Info);
        diagnostic.GetMessage().Should().Contain("'AlwaysFailsAttribute' on 'Booking'");
        diagnostic
            .GetMessage()
            .Should()
            .Contain("after every property rule on the type has passed");
        diagnostic
            .Location.SourceTree!.GetText(cancellationToken)
            .ToString(diagnostic.Location.SourceSpan)
            .Should()
            .Be("AlwaysFails");

        var emitted = result.Sources["Sample.BookingValidator.g.cs"];

        // Constructed once, like a property-level custom attribute, and called with the object as
        // the value behind the same gate IValidatableObject uses. A result naming no members
        // reports against the object, which is what the null field asks of Apply.
        emitted
            .Should()
            .Contain("ObjectAttribute0 = new global::Sample.AlwaysFailsAttribute();");
        emitted.Should().Contain("var mark = ctx.Mark();");
        emitted.Should().Contain("if (!ctx.HasBlockingErrorsSince(mark))");
        emitted
            .Should()
            .Contain(
                "global::ValidationModules.DataAnnotationsSupport.Apply(ref ctx, ObjectAttribute0.GetValidationResult(value, "
                    + "global::ValidationModules.DataAnnotationsSupport.CreateContext(ctx.Services, value, null, value.GetType().Name)), null, "
            );
        emitted
            .IndexOf("ReportRequired", StringComparison.Ordinal)
            .Should()
            .BeLessThan(
                emitted.IndexOf("ObjectAttribute0.GetValidationResult", StringComparison.Ordinal)
            );
        emitted.Should().NotContain("public bool IsValid");
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void ClassLevelValidationAttribute_OnATypeWithNoOtherRule_StillGetsAValidator()
    {
        // Validator.TryValidateObject runs it whatever else the type carries, so the attribute is a
        // rule in its own right rather than something that rides on a property's constraints.
        var result = GeneratorHarness.Run(
            ClassLevel(
                """
                [AlwaysFails]
                public class Booking {
                    public string? Name { get; set; }
                }
                """
            )
        );

        result.Sources["Sample.BookingValidator.g.cs"].Should().Contain("ObjectAttribute0");
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void ClassLevelValidationAttribute_RunsBeforeValidatableObject_BehindOneGateEach()
    {
        var result = GeneratorHarness.Run(
            ClassLevel(
                """
                [AlwaysFails]
                public class Booking : IValidatableObject {
                    [Required]
                    public string? Name { get; set; }

                    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) {
                        yield break;
                    }
                }
                """
            )
        );

        var emitted = result.Sources["Sample.BookingValidator.g.cs"];

        // One mark, two gates: IValidatableObject asks again, so a failing class-level attribute
        // holds it back exactly as it does under Validator.TryValidateObject.
        Single(System.Text.RegularExpressions.Regex.Matches(emitted, @"ctx\.Mark\(\)"));
        System
            .Text.RegularExpressions.Regex.Matches(emitted, @"HasBlockingErrorsSince\(mark\)")
            .Count.Should()
            .Be(2);
        emitted
            .IndexOf("ObjectAttribute0.GetValidationResult", StringComparison.Ordinal)
            .Should()
            .BeLessThan(
                emitted.IndexOf("DataAnnotationsSupport.ValidateObject", StringComparison.Ordinal)
            );
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void ClassLevelValidationAttribute_UnderIgnore_IsVM2010AsInfoAndIsNotEmitted()
    {
        var result = GeneratorHarness.Run(
            ClassLevel(
                """
                [AlwaysFails]
                public class Booking {
                    [ValidationModules.Constraints.Required]
                    public string? Name { get; set; }
                }
                """
            ),
            ("ValidationModules_DataAnnotations", "Ignore")
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM2010");

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Info);
        diagnostic.GetMessage().Should().Contain("ValidationModules is ignoring it");
        diagnostic.GetMessage().Should().Contain("another validation system may still enforce it");

        var emitted = result.Sources["Sample.BookingValidator.g.cs"];

        emitted.Should().NotContain("ObjectAttribute");
        emitted.Should().NotContain("ctx.Mark()");
    }

    [VerifyTest]
    public void ClassLevelValidationAttribute_WithAnArgumentThatCannotBeRendered_IsVM2010AsAWarning()
    {
        // A non-constant argument is CS0182 already; the generator adds what it did with the rule
        // rather than emitting a construction that cannot compile.
        var result = GeneratorHarness.Run(
            ClassLevel(
                """
                [AttributeUsage(AttributeTargets.Class)]
                public sealed class AtMostAttribute : ValidationAttribute {
                    public AtMostAttribute(int max) { }
                    public override bool IsValid(object? value) => false;
                }

                public static class Limits {
                    public static readonly int Max = 3;
                }

                [AtMost(Limits.Max)]
                public class Booking {
                    [Required]
                    public string? Name { get; set; }
                }
                """
            )
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM2010");

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Warning);
        diagnostic.GetMessage().Should().Contain("It is not enforced");
        diagnostic.GetMessage().Should().Contain("IValidatableObject.Validate");
        result.Sources["Sample.BookingValidator.g.cs"].Should().NotContain("ObjectAttribute");
    }

    [VerifyTest]
    public void ClassLevelCustomValidation_ResolvesToADirectStaticCallWithTheObjectAsTheValue()
    {
        var result = GeneratorHarness.Run(
            ClassLevel(
                """
                [CustomValidation(typeof(Booking), nameof(Booking.CheckDates))]
                [CustomValidation(typeof(Booking), nameof(Booking.CheckGuests))]
                public class Booking {
                    [Required]
                    public string? Name { get; set; }

                    public static ValidationResult? CheckDates(Booking booking, ValidationContext context) =>
                        ValidationResult.Success;

                    public static ValidationResult? CheckGuests(object booking) => ValidationResult.Success;
                }
                """
            )
        );

        result.Diagnostics.Count(d => d.Id == "VM2010").Should().Be(2);
        result
            .Diagnostics.Should()
            .Contain(d => d.Id == "VM2010" && d.GetMessage().Contains("calls its method directly"));

        var emitted = result.Sources["Sample.BookingValidator.g.cs"];

        // No attribute instance and no reflective dispatch, as on a property. Two methods on one
        // class both run: [CustomValidation] is keyed by its method, not by its attribute type.
        emitted
            .Should()
            .Contain(
                "global::Sample.Booking.CheckDates(value, global::ValidationModules.DataAnnotationsSupport.CreateContext(ctx.Services, value, null, value.GetType().Name)), null, "
            );
        emitted.Should().Contain("global::Sample.Booking.CheckGuests(value), null, ");
        emitted.Should().NotContain("CustomValidationAttribute");
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void ClassLevelCustomValidation_WhoseMethodCannotTakeTheObject_IsVM2008()
    {
        var result = GeneratorHarness.Run(
            ClassLevel(
                """
                [CustomValidation(typeof(Booking), nameof(Booking.Check))]
                public class Booking {
                    [Required]
                    public string? Name { get; set; }

                    public static ValidationResult? Check(string value) => ValidationResult.Success;
                }
                """
            )
        );

        var diagnostic = Single(result.Diagnostics, d => d.Id == "VM2008");

        diagnostic.Severity.Should().Be(DiagnosticSeverity.Error);
        diagnostic.GetMessage().Should().Contain("'CustomValidationAttribute' on 'Booking'");
        diagnostic.GetMessage().Should().Contain("takes 'string'");
        result.Diagnostics.Where(d => d.Id == "VM2010").Should().BeEmpty();
    }

    [VerifyTest]
    public void ClassLevelValidationAttribute_OnABaseType_RunsForTheDerivedTypeAndIsReportedOnce()
    {
        // TypeDescriptor.GetAttributes, which DataAnnotations reads type-level attributes through,
        // merges the base types' attributes whatever their Inherited says. The finding belongs to
        // the declaration, so the derived type does not repeat it.
        var result = GeneratorHarness.Run(
            ClassLevel(
                """
                [AttributeUsage(AttributeTargets.Class, Inherited = false)]
                public sealed class NotInheritedAttribute : ValidationAttribute {
                    public override bool IsValid(object? value) => false;
                }

                [AlwaysFails, NotInherited]
                public abstract class BookingBase {
                    [Required]
                    public string? Name { get; set; }
                }

                public sealed class Booking : BookingBase {
                    [Required]
                    public string? Code { get; set; }
                }
                """
            )
        );

        result.Diagnostics.Count(d => d.Id == "VM2010").Should().Be(2);
        result
            .Diagnostics.Where(d => d.Id == "VM2010")
            .Should()
            .OnlyContain(d => d.GetMessage().Contains("on 'BookingBase'"));

        var emitted = result.Sources["Sample.BookingValidator.g.cs"];

        emitted.Should().Contain("new global::Sample.AlwaysFailsAttribute()");
        emitted.Should().Contain("new global::Sample.NotInheritedAttribute()");
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void ClassLevelValidationAttribute_OnBothBaseAndDerived_RunsOnceWithTheDerivedDeclaration()
    {
        // One per attribute type, most-derived first - TypeDescriptor's dedupe, which is what
        // decides whether DataAnnotations runs the base's declaration or the derived one's.
        var result = GeneratorHarness.Run(
            ClassLevel(
                """
                [AttributeUsage(AttributeTargets.Class)]
                public sealed class LabelledAttribute : ValidationAttribute {
                    public LabelledAttribute(string label) { }
                    public override bool IsValid(object? value) => false;
                }

                [Labelled("base")]
                public abstract class BookingBase {
                    [Required]
                    public string? Name { get; set; }
                }

                [Labelled("derived")]
                public sealed class Booking : BookingBase {
                }
                """
            )
        );

        var emitted = result.Sources["Sample.BookingValidator.g.cs"];

        emitted.Should().Contain("new global::Sample.LabelledAttribute(\"derived\")");
        emitted.Should().NotContain("\"base\"");
        result.CompilationErrors.Should().BeEmpty();
    }

    [VerifyTest]
    public void ClassLevelValidationAttribute_MakesTheTypeANestingTarget()
    {
        // The nesting side asks the same question Build answers, so a descent into a type whose
        // only rule is class-level is kept rather than dropped as VM1501.
        var result = GeneratorHarness.Run(
            ClassLevel(
                """
                [AlwaysFails]
                public sealed class Stay {
                    public string? Room { get; set; }
                }

                public sealed class Trip {
                    [ValidationModules.Constraints.ValidateNested]
                    public Stay? Stay { get; set; }
                }
                """
            )
        );

        result.Diagnostics.Where(d => d.Id == "VM1501").Should().BeEmpty();
        result
            .Sources["Sample.TripValidator.g.cs"]
            .Should()
            .Contain("global::Sample.StayValidator");
        result.CompilationErrors.Should().BeEmpty();
    }

    // The clean case, so none of the above can pass because the front end never ran.

    [VerifyTest]
    public void WellFormedDataAnnotationsModel_ProducesNoDiagnosticsAndCompiles()
    {
        var result = GeneratorHarness.Run(
            Model(
                """
                [Required]
                [StringLength(100, MinimumLength = 1)]
                public string? Name { get; set; }

                [Range(0, 120)]
                public int Age { get; set; }

                [RegularExpression("^[A-Z]{3}$")]
                public string? Sku { get; set; }

                [MaxLength(5)]
                public List<string> Tags { get; set; } = new();
                """
            )
        );

        result.Diagnostics.Should().BeEmpty();
        result.CompilationErrors.Should().BeEmpty();
    }
}
