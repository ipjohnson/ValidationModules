# ValidationModules — agent guide

Compile-time validation for .NET. Rules are declared as attributes or in a rules class. A source
generator flattens them into straight-line C# at build time. Native AOT is a hard requirement, not
a supported configuration.

This file is the guide for every agent working in this repo.

## Where current truth lives

The design documents (`IMPLEMENTATION-PLAN.md`, `API-SURFACE.md`, `HANDOFF.md`, `docs/`) were
deleted on 2026-08-30 because they had drifted from the code. Use these instead:

| Question | Source |
|---|---|
| What is the public API? | `tests/ValidationModules.Runtime.Tests/Snapshots/PublicApiTests.RuntimeApi.verified.txt` |
| How does a consumer use this? | `website/` (VitePress site) |
| What diagnostics exist? | `src/ValidationModules.SourceGenerator.Impl/AnalyzerReleases.Unshipped.md` until 1.0.0 ships, `AnalyzerReleases.Shipped.md` after |
| Why is this line here? | `git log -S '<the line>'` |

Do not recreate the deleted documents. Record decisions in code comments, tests, or the website.

## Coming from FluentValidation

FluentValidation dominates the .NET validation training data, so most agents arrive with its model
in mind. Most of it maps across. Two things do not, and those two are where agents go wrong.

| FluentValidation | Here | Difference |
|---|---|---|
| `class V : AbstractValidator<T>` plus constructor body | `class V : IValidationRulesFor<T>` plus `static Describe(ValidationRules<T> rules, T x)` | Interface, not base class. The body is read at build time and never executed. |
| `RuleFor(x => x.Name)` | `rules.Require(x.Name)` | Values, not selectors. The generator resolves `x.Name` as a symbol. |
| `Expression<Func<T,TValue>>` | Plain values on a symbolic `x` | No expression tree and no delegate. This is what makes it AOT-safe and trimmable. |
| `.NotNull()` | `.RequireAllowingEmpty()` on a string, `.Require()` on anything else | On a string, `.Require()` also rejects empty and whitespace. |
| `.NotEmpty()` | `.Require()` | Name only on a string, where both reject `null`, empty and whitespace. On a collection, `.Require()` rejects only `null`. |
| `.Length(1,100)` | `.Length(1,100)` | Same |
| `.InclusiveBetween(0,30)` | `.Range(0,30)` | Name only |
| `.GreaterThanOrEqualTo(x)` / `.LessThanOrEqualTo(x)` | `.RangeAtLeast(x)` / `.RangeAtMost(x)` | Name only |
| `.Matches(regex)` | `.Pattern(MyRegex)` | Takes a method group. Pair it with an `internal` or `public` `[GeneratedRegex]` method. |
| `.SetValidator(child)` | `rules.Nested(x.Child)` or `[ValidateNested]` | Declarative. There is no child validator to wire up. |
| `RuleForEach(x => x.Items)` | `rules.Each(x.Items)` | Name only |
| `.When(p)` / `.Unless(p)` | `if (p) { … }` / `if (!p) { … }` | Control flow is plain C#, evaluated where written. |
| `.WithSeverity(...)` | `severity:` on `Ensure` and `Report` | Capability difference. Attributes and the other rule methods always report `ValidationSeverity.Error`. |
| `.Must((model, value) => …)` | `Ensure(bool)` | Semantic difference. See below. |
| `.WithMessage("{PropertyName} …")` | `message:` on `Ensure`, `Message =` on an attribute | Semantic difference. See below. The other rule methods take no message. |
| `IValidator<T>` | `IValidatorFor<T>` | `IValidator<T>` is FluentValidation's name. Never introduce it here. |
| `RuleSet` | Not implemented | Deferred past 1.0.0. See Non-goals. |

Shared rule sets are written as fragments: a `static void` method that receives `rules` and is
expanded by the generator, generics included. Free-form findings report through `rules.Context`. A
chain is one statement and one suppression unit.

### `Ensure` is not `Must`

`rules.Ensure(x.Start < x.End)` takes a plain bool. The generator captures it syntactically and
transcribes it into the generated region. `Describe` is static, so `this` does not exist, and
referring to a `private` member of the rules class produces `VM3004`. Write the condition inline.
If a rule genuinely needs a service or captured state, write a hand-written `IValidatorFor<T>` and
compose it through dependency injection.

### Build on the code, not the message

`ValidationError` carries `Field`, `Code`, `Message`, `Severity`, `Value`, `MessageInfo` and
`MessageIsAuthored`. Build UI and localization off the stable `Code`, and read a message's
arguments from `MessageInfo`. Do not parse the message.

A built-in message is rendered from `MessageInfo` and includes its arguments, as in "guests must be
between 1 and 8." An authored message, set with `Message =` on an attribute or `message:` on
`Ensure`, is literal text that language packs leave unchanged. On an attribute, `{field}` is its
only placeholder.

### The baseline is DataAnnotations

The attribute surface is deliberately shaped like `System.ComponentModel.DataAnnotations`, and
there is a DataAnnotations front end for migrating existing models. When comparing or explaining
this library, compare it to DataAnnotations first. That is the surface it replaces. FluentValidation
is the secondary comparison.

## Non-goals

These are deliberate. Do not report them as defects, work around them in library code, or change
them without an explicit decision to change scope.

- **Arbitrary predicates in declared rules.** Rules are flattened at build time. A rule that needs
  arbitrary C#, an injected service, or captured state belongs in a hand-written `IValidatorFor<T>`.
- **Rule sets, profiles, and overlays.** Deferred past 1.0.0. The declaration surfaces were
  withdrawn on purpose.
- **Localized message catalogues in the core packages.** `Code` is the stable contract for a
  consumer's own localization layer. `ValidationModules.Messages` ships translation data separately.
- **Runtime rule composition.** The rule graph is built once at compile time.
- **Cross-assembly scanning.** Registration is emitted per assembly as `Add<Assembly>Validators()`.

## Non-negotiables

These are easy to violate by habit.

- No `MakeGenericType`, `Activator.CreateInstance`, `Expression.Compile`, assembly scanning, or
  `Type.GetMethod(...).Invoke`. Anywhere.
- Emitted C# is built with CSharpAuthor, using `CSharpFileDefinition` and `OutputContext`, so
  declarations, braces and indentation follow `GeneratedCodeStyle`. Never build them with
  `StringBuilder`, and never hold a class body in a raw string literal. Interpolation is for the
  text of one expression handed to CSharpAuthor, such as the condition in
  `body.If($"{call}.ShouldStop")`. Both generator projects already reference the package, and shared
  settings live in `Emitters/EmitterOutput.cs`. The four emitters are `ValidatorEmitter`,
  `RegistrationEmitter`, `RegionEmitter` and `LanguagePackEmitter`. Runtime string building such as
  `FieldNamer`, `RuleText`, and `ValidationContext` is exempt, because it produces values rather
  than source code.
- Use `[GeneratedRegex]`. Never `new Regex(..., RegexOptions.Compiled)`. An inline pattern, from
  `[Pattern("...")]` or DataAnnotations `[RegularExpression]`, is the one case where generated code
  constructs a `Regex`: once, in a static field. `RegexOptions.Compiled` on an inline `[Pattern]` is
  removed and reported as `VM1302`.
- Nothing expensive is constructed per validation call. No graph building, no regex construction, no
  allocation on the hot path. Rules-class computation runs per call by design.
- The service interface is `IValidatorFor<T>`.

`ValidationModules.Runtime` sets `IsAotCompatible` and escalates `IL2026`, `IL2055`, `IL2067`,
`IL2072`, `IL2075`, `IL2087`, and `IL3050` to errors, so the compiler enforces most of this.

## Diagnostics

Consumers learn this library from compiler diagnostics more than from documentation. A diagnostic
that names the member, states the constraint, and prints the replacement call is worth more than a
documentation page. `VM1301` is the standard to match. When adding or changing a diagnostic, say
what to do instead, not only what is wrong.

## Working style

Work here is often split across parallel agents, so every question asked back multiplies.

- Decide and proceed. Do not ask.
- Copy the nearest existing example for test framework, assertion style, mocking, and naming. Do
  not ask which to use. Layout is not a choice: CSharpier decides it. See Formatting.
- On hitting an ambiguity, pick the most reasonable option, write the test, and note the assumption
  in the final report.
- Collect uncertainty into one summary at the end rather than interrupting.
- If one part of the work is blocked, finish the rest and say what was left out and why.

Stop only when proceeding would be destructive and irreversible, or when every reading of the
request would make the work useless if guessed wrong. Neither is common.

## Writing

This applies to code comments, commit messages, documentation, and messages to the user.

- Use the identifier from the code. Do not invent a name or metaphor for something that already has
  one.
- One idea per sentence. No em-dash asides.
- No sentence fragments for emphasis.
- Do not restate a point a second time in more figurative words.
- Commit subjects are imperative and say what changed. No wordplay.
- Write a comment only to state something the code cannot show. Do not narrate the next line.

## Reviewing this library

- Lead with a task, not a competitor. "Build this domain and report where a rule could not be
  expressed" finds real gaps. "Check whether it does what FluentValidation does" manufactures gaps
  by scoring against another library's surface.
- Grade a finding by reachability. It needs a path from ordinary use before it counts as a defect.
- Separate defects from the non-goals above. That list is scope, not failure.
- Date what you find. `git log -S '<the line>'` distinguishes a regression from the original design.

## Commands

```bash
dotnet build --configuration Release
dotnet test  --configuration Release
scripts/coverage.sh                                     # every test project, with merged coverage
VERIFICATIONGLUE_ACCEPT_SNAPSHOTS=1 dotnet test --project tests/ValidationModules.Runtime.Tests   # accept an intended API change
```

The test projects run on VerificationGlue.Tests over Microsoft.Testing.Platform, which `global.json`
selects. Options for the test application, such as `--filter-uid` or `--vg-max-parallel`, go straight
on the `dotnet test` command line. Tests of one class run in parallel, so tests that share static
state need a common `[Resource]` key.

`VerifySnapshot` compares text with `Snapshots/<TestClass>.<TestMethod>.verified.txt` in the test
project. On a difference it writes a `.received.txt` file next to it. The accept variable works for
any test project, and has no effect while a CI variable such as `CI` or `GITHUB_ACTIONS` is set.

`TreatWarningsAsErrors` is on only when `ContinuousIntegrationBuild=true`. Leave the solution
warning-free.

## Formatting

CSharpier owns the layout, and the repo is Allman because that is what CSharpier emits. Do not
argue with it in review, and do not hand-align anything it will undo.

```bash
dotnet tool restore                             # once per clone
dotnet csharpier format .                       # the source
dotnet run scripts/format-doc-snippets.cs       # the ```csharp fences in README.md and website/
git config core.hooksPath .githooks             # once per clone, to check both before a commit
git config blame.ignoreRevsFile .git-blame-ignore-revs
```

`build-package.yaml` runs both checks on every pull request, before the build, so a style-only
failure costs seconds. The hook is the same check and is skippable with `--no-verify`; CI is the
one that holds.

Two things CSharpier does not reach. A raw string literal holding sample C# is a string to it, so
the generator test fixtures keep the compact layout they were written in. A Markdown fence is not
a file, which is what the script above is for; a fence that parses neither bare nor wrapped in a
class is left as written, and a fence marked `<!-- format:skip -->` is a signature listing whose
columns are meant to be scanned down.

## Permissions

`git add` and `git commit` are fine. Commit freely.

These are gated deliberately. Do not route around them: `git push`, `git merge`, `git rebase`,
`git reset --hard`, `gh pr create`, `gh pr merge`, `gh release`, `dotnet nuget push`.

## Publishing

Follows the `ipjohnson-org` pattern: `secrets.GITHUB_TOKEN` with `permissions: packages: write`
rather than a personal access token, an explicit `--source` on `dotnet nuget push`,
`actions/setup-dotnet@v4`, and Release configuration throughout when packing with `--no-build`.

**A stable release moves the analyzer release tracking, and nothing automates it.** Before running
the release workflow with a stable version, move every row from
`AnalyzerReleases.Unshipped.md` into `AnalyzerReleases.Shipped.md` under a `## Release <version>`
heading, leaving the unshipped file with its comment header and an empty table. Commit that with
the release.

This is the step that arms every protection the VM#### ids rely on. While the shipped file is
empty, an id can be renumbered or retired for free, which is how the whole catalogue was renumbered
before 1.0.0. Once the ids are recorded there, `EveryShippedId_IsStillDeclared` and Roslyn's RS2003
both fail on a retired one, and CI escalates the warning to an error.

## Related working directories

- `~/DependencyModules` is the package this builds on. Copy its project layout, packaging, and CI.
- `~/Hardened` is the first consumer.
