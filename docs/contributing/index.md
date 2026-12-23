---
title: Contributing
---

# Contributing

IO.Astrodynamics is free and open source under
[LGPL-3.0-or-later](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/blob/main/LICENSE),
published as a single package, [`IO.Astrodynamics`](https://www.nuget.org/packages/IO.Astrodynamics).

!!! info "One edition since 10.0.0"
    Up to 9.x there was a second, proprietary package, `IO.Astrodynamics.Pro`. It is discontinued:
    all of its code is now part of `IO.Astrodynamics`, under the same licence. See
    [Versioning](versioning.md) for the migration notes.

## Where To Contribute

Everything happens in the
[GitHub repository](https://github.com/IO-Aerospace-software-engineering/Astrodynamics): issues,
feature discussions and pull requests. The whole codebase is open to contributions, including the
adaptive integrator, the Earth orientation frames, the SSA module and the CCSDS message support.

The native C++ layer is a thin bridge to CSPICE. New capabilities belong in the .NET layer; the C++ layer
changes when a technical or ergonomic reason calls for it (a CSPICE call the .NET layer cannot make well, an
error a proxy drops, performance), with its P/Invoke declarations in the same pull request.

Before the first test run of a checkout, build the native library of your platform and copy it into
`IO.Astrodynamics.Net/IO.Astrodynamics/resources/`: the native libraries are not committed, and the NuGet package
carries those that CD builds (see
[Building the native library](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/blob/main/CONTRIBUTING.md#building-the-native-library)).

## Continuous Integration

The CI (`.github/workflows/ci.yml`) runs on each pull request to `main` or `develop`, and on pushes to `develop`,
`release/*` and `hotfix/*`. Its jobs:

- `docs`: the documented versions (`tools/ci/check-versions.sh`) and `mkdocs build --strict`;
- `build-native`, on Linux and Windows: the native library built, its C++ tests run and the library uploaded as the
  artifacts `native-linux` and `native-windows`;
- `build-dotnet`, on Linux and Windows, with the native library of its platform: the .NET tests (the
  `Validation` category on Linux only) and the spelling of the public names on Linux;
- `conformance`, on Linux and Windows: the conformance suite (see [Validation](../guides/validation.md)), its report
  kept as the artifact `conformance-report-<os>`.

macOS is a workflow of its own, `macos.yml`, on the release pull request (the one whose title starts with
`chore(release):`) and by hand on any branch: on Apple Silicon, in one job, the native library, its C++ tests, the .NET
tests and the conformance suite, then the x64 library built by cross-compiling and the smoke tests of a package that
holds both libraries. Once all of it has passed, it keeps the two libraries for 30 days as the artifact
`native-osx-<tree>`, named after the git tree it tested. It does not run on the other pull requests: GitHub's macOS pools
do not always acquire a job (#874), and their runs took the runners a release waited for. A pull request therefore merges
on a green CI, and a failure on macOS is corrected before the release, which needs a green run on its tree
([Releasing](versioning.md#releasing)). Run it by hand on a change that macOS can see differently: the native layer, the
threads, a threshold near the rounding noise.

A new push to a pull request cancels the runs of its previous commit (a concurrency group per pull request; pushes and
manual runs are never cancelled). The CD (`cd.yml`, on a tag) builds the native libraries with the same `build-native`
job, C++ tests included, packs the packages on Linux, compares the libraries inside with those tested, smoke-tests the
package and publishes the packages. It asks for no macOS runner when `macos.yml` has passed on the same files, as before
every release: it then packs the libraries that run kept (`tools/ci/macos-libraries.sh`: a successful run of `macos.yml`
from a branch of this repository, on the same git tree). Otherwise it builds them and smoke-tests the package on macOS
itself, on two of GitHub's Intel runners, which wait less and are retired in the fall of 2027; it then cannot run the arm64
library, which `macos.yml` tests. It runs the .NET tests before it packs only when the CI has not passed on the same files
(`tools/ci/already-tested.sh`: a successful CI run on the commit, or on the head of the merged pull request when both
hold the same tree; whatever cannot be told runs the tests, and so does a manual run): the releases 11.3.0 to 13.0.0
each held the files of a pull request whose CI had passed, and these tests took 11 of the 17 minutes of 13.0.0.

The workflow `rerun-not-acquired.yml` re-runs the failed jobs of a run of the CI, the CD or `macos.yml`, up to three
times, when every one of its failed or cancelled jobs carries GitHub's annotation "The job was not acquired by Runner
of type hosted even after multiple attempts", unless a later run of the same branch and event superseded it. Any other
failure is left to the author, a test failure beside a job without a runner included. It runs as it is on the default
branch (`workflow_run`), so a change to it takes effect once merged.

The workflow `coverage.yml` runs on each push to `main`, on a manual run from `main`, and on a pull request that changes
it, `coverage.runsettings`, the project of the library tests or `tools/ci/coverage-summary.py`: the library tests on
Linux, outside the `LongValidation` category, under Microsoft.CodeCoverage (dynamic instrumentation, Cobertura output,
the settings of `IO.Astrodynamics.Net/coverage.runsettings`); `coverage-summary.py` counts each line of the library
once and, from `main`, the figure is published to the branch `coverage-data`, which the website reads.
Microsoft.CodeCoverage replaced Coverlet in #868: on two runners that each ran the tests without coverage, with Coverlet
and with Microsoft.CodeCoverage (run 47169618308), the tests took 895 and 900 s, 1855 and 1819 s with Coverlet (×2.0),
1137 and 1096 s with Microsoft.CodeCoverage (×1.24); the two tools disagree on 1 of the 23,273 lines both measured, and
the auto-properties, which only Coverlet counted by default, are counted (`SkipAutoProperties` false).

## What A Good Contribution Looks Like

- A feature branch, and a pull request that explains the why rather than restating the diff.
- Unit tests for the new behaviour, including edge and error cases. Coverage is expected to stay
  above 95 percent.
- Numerical work validated against an authoritative source. Say which one and quote the residuals;
  a conformance case is better still, see [Validation](../guides/validation.md).
- Expected values from SPICE or another independent reference, never a snapshot of the code under test.
  Thresholds are set from a measurement on Linux, Windows and macOS arm64, and never relaxed to make a test pass.
- Tests that hold on one platform only, or take minutes (bit-for-bit goldens, statistical validations), carry
  `[Trait("Category", "Validation")]`. The CI runs them on Linux only; on Windows or macOS, run
  `dotnet test --filter "Category!=Validation&Category!=LongValidation"`. Validations and studies of
  minutes each carry `[Trait("Category", "LongValidation")]` instead, with `[LongValidationFact]` or
  `[LongValidationTheory]`: they are skipped unless `IO_ASTRODYNAMICS_LONG_VALIDATION` is 1, so neither a plain
  `dotnet test`, an IDE, the CI nor the CD runs them. The manual workflow `long-validation.yml` sets the variable (35 to
  60 min on the runner, classes one at a time: 36 min 36 s, run 48520994390, 2026-12-10, on the tree of 11.4.0; 59 min 58 s, run 48335073600, 2026-12-09, on the tree of #948, the same 37 tests); run it before each release, and on a pull request that changes the dynamics these tests measure. A golden is recaptured only for an intended change of results, which
  the pull request states: set `IO_ASTRODYNAMICS_GOLDEN_CAPTURE` to the `Data/Golden` directory of the test project and
  run `PropagationGoldenTests`.
- XML documentation comments on every public member, and a documentation update when the public
  API changes.
- A public member named and documented as [Public API](public-api.md) says: the build fails on a comment the
  compiler cannot read, and the tests of `IO.Astrodynamics.Tests/ApiConventions/` fail on a new name that breaks the
  naming rules, a member that breaks the options rule (an options type or parameter, two bool parameters, a time in
  double without `Seconds`), and a member a table of the documentation cites that is not public (#668). A member
  renamed, replaced or removed goes outright, without an `[Obsolete]` forwarder, and its change is listed in the
  release notes ([Versioning](versioning.md)) with its migration.
- Each csharp block of the pages of `docs/` and of `README.md` (the changelog aside) is compiled: it is the region
  `<page>:<n>` of a method of the page's file under `IO.Astrodynamics.Tests/Documentation/Pages/`
  (`docs/tutorials/tle-and-omm.md` in `Tutorials/TleAndOmmPage.cs`, n its rank among the page's compiled csharp
  blocks), whose parameters are the inputs its first comment names (`// Inputs: ...`), and
  `DocumentationPagesExamplesTests` fails when a block and its region differ, when a page with csharp blocks has no such
  file, or when a block of a page that declares using directives, whether the block declares some or not, does not
  compile with its own directives, the earlier blocks' of its page and a console application's implicit ones alone, as
  a reader who copies it compiles it (#716); a page that declares no directive gives the reader none and is not compiled
  this way. A signature listing
  or a fragment that is not a statement is fenced `csharp-signature`, highlighted as C# (`mkdocs.yml`) and checked
  against the library's public members by reflection (#705); the one exception is the excerpt of `Constants` that opens
  `docs/standards-and-units.md`, fenced `csharp`, with no region (so region 1 of that page is its second csharp block)
  and checked by value against the library.
- Microsoft C# conventions, SOLID and DRY, methods that do one thing.

The full guidelines live in
[CONTRIBUTING.md](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/blob/main/CONTRIBUTING.md),
alongside the
[code of conduct](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/blob/main/CODE_OF_CONDUCT.md).
Security reports follow
[SECURITY.md](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/blob/main/SECURITY.md).

## Supporting The Project

Keeping a .NET-first astrodynamics toolkit current with SPICE releases, kernel updates and
cross-platform packaging takes real effort. You can help through
[GitHub Sponsors](https://github.com/sponsors/IO-Aerospace-software-engineering), by backing a
specific issue, or by contributing kernel sets, scenarios and documentation.

If you need guarantees rather than best effort, see [Services](services.md).
