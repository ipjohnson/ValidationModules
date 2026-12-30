using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using ValidationModules;
using VerificationGlue.Fluent;
using static VerificationGlue.VerifySyntax;

namespace SutProject.Tests;

/// <summary>
/// Exercises validators the generator actually produced, in a project that compiled them against
/// the runtime a consumer would reference.
/// </summary>
/// <remarks>
/// This is the half of source-generator testing that golden files cannot do. A snapshot proves the
/// emitted text is what was expected; only a real compilation proves it is valid C# that binds, and
/// only running it proves the semantics survived the trip through the
/// emitter.
/// </remarks>
public partial class GeneratedValidatorTests
{
    [VerifyTest]
    public void Generator_ProducedAValidatorPerAnnotatedType()
    {
        NotNull(new PetValidator());
        NotNull(new AddressValidator());
        NotNull(new ToyValidator());
    }

    [VerifyTest]
    public void Validate_CleanValue_IsValid()
    {
        new PetValidator().IsValid(ValidPet()).Should().BeTrue();
    }

    /// <summary>
    /// A bare sequence is counted through <c>Enumerable.Count</c>: a list or an array by its
    /// count, and a lazy sequence by walking it once.
    /// </summary>
    [VerifyTest]
    public void ItemCount_OnABareSequence_CountsItsItems()
    {
        var validator = new PostValidator();

        validator.Validate(new Post { Tags = ["a", "b"] }).IsValid.Should().BeTrue();
        validator.Validate(new Post { Tags = null }).IsValid.Should().BeTrue();
        validator.Validate(new Post { Tags = [] }).IsValid.Should().BeFalse();
        validator
            .Validate(new Post { Tags = new[] { "a", "b", "c", "d" } })
            .IsValid.Should()
            .BeFalse();

        var walks = 0;
        var lazy = Enumerable
            .Range(0, 5)
            .Select(i =>
            {
                walks++;
                return i.ToString();
            });

        var error = Single(validator.Validate(new Post { Tags = lazy }).Errors);

        error.Code.Should().Be(ValidationCodes.ArrayBounds);
        walks.Should().Be(5);
        validator.IsValid(new Post { Tags = [] }).Should().BeFalse();
    }

    [VerifyTest]
    public void ItemCount_OnAnImmutableArray_ReadsLength()
    {
        var validator = new PostValidator();

        validator
            .Validate(new Post { Tags = ["a"], Labels = ["x", "y"] })
            .IsValid.Should()
            .BeTrue();

        var error = Single(
            validator.Validate(new Post { Tags = ["a"], Labels = ["w", "x", "y", "z"] }).Errors
        );

        error.Field.Should().Be("labels");
        error.Code.Should().Be(ValidationCodes.ArrayBounds);
    }

    /// <summary>
    /// A default ImmutableArray has no backing array, so reading its Length, enumerating it or
    /// boxing it as an IReadOnlyList throws. It reads as missing instead, the way null does for a
    /// reference-typed collection, under the attributes and the rules class alike.
    /// </summary>
    [VerifyTest]
    public void DefaultImmutableArrays_ReadAsMissing()
    {
        var validator = new PostValidator();
        var post = new Post
        {
            Tags = ["a"],
            Labels = default,
            Comments = default,
            Keywords = default,
            Replies = default,
        };

        validator.Validate(post).IsValid.Should().BeTrue();
        validator.IsValid(post).Should().BeTrue();
    }

    [VerifyTest]
    public void PresentImmutableArrays_AreStillChecked()
    {
        var result = new PostValidator().Validate(
            new Post
            {
                Tags = ["a"],
                Labels = ["x", "x"],
                Comments = [new Comment { Text = "b" }],
                Keywords = ["", "k", "k"],
                Replies = [new Comment { Text = "b" }],
            }
        );

        result
            .Errors.Select(e => (e.Field, e.Code))
            .OrderBy(e => e.Field, StringComparer.Ordinal)
            .ToArray()
            .Should()
            .Equal([
                ("comments[0].text", ValidationCodes.Pattern),
                ("keywords", ValidationCodes.UniqueItems),
                ("keywords[0]", ValidationCodes.StringLength),
                ("labels", ValidationCodes.UniqueItems),
                ("replies[0].text", ValidationCodes.Pattern),
            ]);
    }

    /// <summary>
    /// [Required] reads a default ImmutableArray as missing, from either namespace and inside a
    /// nullable, and captures no value for it. An empty array is present, as an empty collection
    /// is.
    /// </summary>
    [VerifyTest]
    public void Required_OnAnImmutableArray_FailsOnlyADefaultArray()
    {
        var validator = new PlaylistValidator();
        var missing = new Playlist
        {
            Tracks = default,
            Genres = default,
            Moods = default(ImmutableArray<string>),
        };
        var errors = validator.Validate(missing).Errors;

        errors
            .Select(e => (e.Field, e.Code))
            .OrderBy(e => e.Field, StringComparer.Ordinal)
            .ToArray()
            .Should()
            .Equal([
                ("genres", ValidationCodes.Required),
                ("moods", ValidationCodes.Required),
                ("tracks", ValidationCodes.Required),
            ]);
        errors.Should().OnlyContain(error => error.Value == null);
        validator.IsValid(missing).Should().BeFalse();
        validator.IsValid(new Playlist { Moods = null }).Should().BeFalse();

        var empty = new Playlist();
        var populated = new Playlist
        {
            Tracks = ["a"],
            Genres = ["b"],
            Moods = ImmutableArray.Create("c"),
        };

        validator.Validate(empty).IsValid.Should().BeTrue();
        validator.IsValid(empty).Should().BeTrue();
        validator.Validate(populated).IsValid.Should().BeTrue();
        validator.IsValid(populated).Should().BeTrue();
    }

    /// <summary>
    /// The collection rules read an ImmutableArray held in a nullable through the array it holds.
    /// Null and a default array are missing, so every rule passes them.
    /// </summary>
    [VerifyTest]
    public void CollectionRules_OnANullableImmutableArray_ReadTheArrayItHolds()
    {
        var validator = new SetlistValidator();
        var defaults = new Setlist
        {
            Songs = default(ImmutableArray<string>),
            Openers = default(ImmutableArray<Song>),
            Encores = default(ImmutableArray<string>),
            Covers = default(ImmutableArray<Song>),
        };

        validator.Validate(new Setlist()).IsValid.Should().BeTrue();
        validator.IsValid(new Setlist()).Should().BeTrue();
        validator.Validate(defaults).IsValid.Should().BeTrue();
        validator.IsValid(defaults).Should().BeTrue();

        var invalid = new Setlist
        {
            Songs = ImmutableArray.Create("a", "a", "b", "c"),
            Openers = ImmutableArray.Create(new Song()),
            Encores = ImmutableArray.Create("", "too long", "ok"),
            Covers = ImmutableArray.Create(new Song { Title = "t" }, new Song()),
        };

        validator
            .Validate(invalid)
            .Errors.Select(e => (e.Field, e.Code))
            .OrderBy(e => e.Field, StringComparer.Ordinal)
            .ThenBy(e => e.Code, StringComparer.Ordinal)
            .ToArray()
            .Should()
            .Equal([
                ("covers[1].title", ValidationCodes.Required),
                ("encores", ValidationCodes.ArrayBounds),
                ("encores[0]", ValidationCodes.StringLength),
                ("encores[1]", ValidationCodes.StringLength),
                ("openers[0].title", ValidationCodes.Required),
                ("songs", ValidationCodes.ArrayBounds),
                ("songs", ValidationCodes.UniqueItems),
            ]);
        validator.IsValid(invalid).Should().BeFalse();
    }

    /// <summary>
    /// Require reads a default ImmutableArray as missing and reports it once, as required, so the
    /// rules chained after it skip it. An empty array is present, so Require passes it and a
    /// chained Count still reads it.
    /// </summary>
    [VerifyTest]
    public void Require_OnAnImmutableArray_FailsOnlyADefaultArray()
    {
        var validator = new AlbumValidator();
        var missing = validator.Validate(
            new Album
            {
                Artists = default,
                Credits = default,
                Reviews = default,
            }
        );

        missing
            .Errors.Select(e => (e.Field, e.Code))
            .OrderBy(e => e.Field, StringComparer.Ordinal)
            .ToArray()
            .Should()
            .Equal([
                ("artists", ValidationCodes.Required),
                ("credits", ValidationCodes.Required),
                ("reviews", ValidationCodes.Required),
            ]);

        var empty = Single(validator.Validate(new Album()).Errors);

        (empty.Field, empty.Code).Should().Be(("credits", ValidationCodes.ArrayBounds));
        validator
            .Validate(
                new Album
                {
                    Artists = ["a"],
                    Credits = ["b"],
                    Reviews = [new Song { Title = "a" }],
                }
            )
            .IsValid.Should()
            .BeTrue();
    }

    /// <summary>
    /// A null value is rejected where it enters. <c>IsValid</c> reached through the interface binds
    /// straight to the generated method, which is why that method carries a guard of its own.
    /// </summary>
    [VerifyTest]
    public void ANullValue_IsRejectedRatherThanDereferenced()
    {
        IValidatorFor<Pet> validator = new PetValidator();

        ThrowsExactly<ArgumentNullException>(() => validator.IsValid(null!))
            .ParamName.Should()
            .Be("value");
        ThrowsExactly<ArgumentNullException>(() => validator.Validate(null!))
            .ParamName.Should()
            .Be("value");
    }

    [VerifyTest]
    public void Validate_CleanValue_AllocatesNothing()
    {
        // The validator is held, not constructed per call — which is what a container does with a
        // singleton, and what any caller should do. Constructing one per validation allocates the
        // object and, on first descent, the array of nested validators behind it.
        var validator = new PetValidator();
        var collector = new ValidationErrorCollector();
        var pet = ValidPet();

        for (var i = 0; i < 200; i++)
        {
            collector.Reset();
            validator.ValidateInto(collector, pet);
        }

        // The best of several windows rather than one, because tiered JIT can rejit inside a window
        // and the rejit itself allocates. That made this flaky under the full suite — it failed at
        // 784 and 1,568 bytes on separate runs and passed every time in isolation, which is the
        // signature of a measurement artefact rather than a leak.
        //
        // Taking the minimum does not weaken the assertion. A validator that genuinely allocated
        // per call would allocate in *every* window; only a one-off can be escaped by looking at
        // more than one. Steady state is what the promise is about, and this is how you observe it.
        BestOf(
                windows: 5,
                () =>
                {
                    for (var i = 0; i < 500; i++)
                    {
                        collector.Reset();
                        validator.ValidateInto(collector, pet);
                    }
                }
            )
            .Should()
            .Be(0);
    }

    /// <summary>
    /// The smallest number of bytes <paramref name="work"/> allocated across
    /// <paramref name="windows"/> runs.
    /// </summary>
    private static long BestOf(int windows, Action work)
    {
        var best = long.MaxValue;

        for (var window = 0; window < windows; window++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();

            work();

            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            if (allocated < best)
            {
                best = allocated;
            }

            if (best == 0)
            {
                return 0;
            }
        }

        return best;
    }

    [VerifyTest]
    public void Validate_MissingRequired_UsesTheSharedCodeAndComposedMessage()
    {
        var result = new PetValidator().Validate(ValidPet() with { Name = null });

        var error = Single(result.Errors, e => e.Field == "name");
        error.Code.Should().Be(ValidationCodes.Required);
        error.Message.Should().Be("name is required.");
    }

    [VerifyTest]
    public void Validate_FailedRequired_SuppressesTheLengthConstraintOnTheSameField()
    {
        // Name carries both [Required] and [StringLength]. One error, not two.
        var result = new PetValidator().Validate(ValidPet() with { Name = null });

        Single(result.Errors);
    }

    [VerifyTest]
    public void Validate_Errors_EmitInDeclarationOrder()
    {
        var pet = new Pet
        {
            Home = new Address(),
            Toys = new List<Toy> { new() },
        };

        var result = new PetValidator().Validate(pet);

        result
            .Errors.Select(error => error.Field)
            .Should()
            .Equal(["name", "home.postal_code", "toys[0].name"]);
    }

    [VerifyTest]
    public void Validate_NestedObject_IsPathedThroughItsProperty()
    {
        var result = new PetValidator().Validate(ValidPet() with { Home = new Address() });

        // The field name comes from [JsonPropertyName], which outranks the camel-case default.
        Single(result.Errors).Field.Should().Be("home.postal_code");
    }

    [VerifyTest]
    public void Validate_CollectionElements_AreIndexed()
    {
        var pet = ValidPet() with
        {
            Toys = new List<Toy>
            {
                new() { Name = "ball" },
                new(),
            },
        };

        var result = new PetValidator().Validate(pet);

        Single(result.Errors).Field.Should().Be("toys[1].name");
    }

    [VerifyTest]
    public void Validate_ItemCount_ReadsTheCollectionRatherThanItsElements()
    {
        var result = new PetValidator().Validate(ValidPet() with { Toys = new List<Toy>() });

        var error = Single(result.Errors);
        error.Code.Should().Be(ValidationCodes.ArrayBounds);
        error.Message.Should().Be("toys must be between 1 and 3 items.");
    }

    [VerifyTest]
    public void Validate_Pattern_IsUnanchoredForTheNativeAttribute()
    {
        // [Pattern("^[A-Z]{3}$")] - the anchors are the author's, not ours.
        new PetValidator()
            .IsValid(ValidPet() with { Sku = "ABC" })
            .Should()
            .BeTrue();
        new PetValidator().IsValid(ValidPet() with { Sku = "abc" }).Should().BeFalse();
    }

    [VerifyTest]
    public void Validate_PatternTimeout_FailsThePatternInsteadOfThrowing()
    {
        // The input that exhausts a match timeout is the hostile input the timeout exists for, so
        // it has to come back as a validation failure rather than as an exception.
        var hostile = new Comment { Text = new string('a', 40) + "!" };

        var error = Single(new CommentValidator().Validate(hostile).Errors);
        error.Field.Should().Be("text");
        error.Code.Should().Be(ValidationCodes.Pattern);
        new CommentValidator().IsValid(hostile).Should().BeFalse();
    }

    [VerifyTest]
    public void Validate_Range_ProducesTheComposedMessage()
    {
        var result = new PetValidator().Validate(ValidPet() with { Age = 99 });

        Single(result.Errors).Message.Should().Be("age must be between 0 and 30.");
    }

    [VerifyTest]
    public void Validate_AllowedValues_ListsThePermittedSet()
    {
        var result = new PetValidator().Validate(ValidPet() with { Status = "unknown" });

        var error = Single(result.Errors);
        error.Code.Should().Be(ValidationCodes.Enum);
        error.Message.Should().Be("status must be one of: available, pending, sold.");
    }

    [VerifyTest]
    public void Validate_ExplicitMessage_IsEmittedVerbatim()
    {
        var result = new OwnerValidator().Validate(new Owner());

        Single(result.Errors).Message.Should().Be("an owner must be named");
    }

    [VerifyTest]
    public void Validate_NullableValueType_IsReadThroughItsValue()
    {
        new ReadingValidator().IsValid(new Reading { Ratio = 0.5 }).Should().BeTrue();

        var missing = new ReadingValidator().Validate(new Reading());
        Single(missing.Errors).Code.Should().Be(ValidationCodes.Required);
    }

    [VerifyTest]
    public void Validate_ExclusiveUpperBound_RejectsTheBoundItself()
    {
        new ReadingValidator().IsValid(new Reading { Ratio = 1.0 }).Should().BeFalse();
        new ReadingValidator().IsValid(new Reading { Ratio = 0.999 }).Should().BeTrue();
    }

    [VerifyTest]
    public void GeneratedValidators_RegisterThroughTheGeneratedExtension()
    {
        // DependencyModules is not referenced here, so the IServiceCollection branch is what was
        // emitted. The container constructs the validator and owns it; there is no shared static to
        // compare against, so what is asserted is that one resolves and that it is a singleton.
        var services = new ServiceCollection();
        services.AddSutProjectValidators();

        using var provider = services.BuildServiceProvider();

        var pet = provider.GetRequiredService<IValidatorFor<Pet>>();

        IsExactly<PetValidator>(pet);
        IsExactly<AddressValidator>(provider.GetRequiredService<IValidatorFor<Address>>());

        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        second
            .ServiceProvider.GetRequiredService<IValidatorFor<Pet>>()
            .Should()
            .BeSameAs(first.ServiceProvider.GetRequiredService<IValidatorFor<Pet>>());
    }

    private static Pet ValidPet() =>
        new()
        {
            Name = "Rex",
            Sku = "ABC",
            Age = 3,
            Status = "available",
            Toys = new List<Toy> { new() { Name = "ball" } },
        };
}
