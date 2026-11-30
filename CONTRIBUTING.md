# How to Contribute

## General Guidelines
* You can use the IDE of your choice
* You must create a feature branch before merge
* You have to be in the mindset of software craftsmanship
* You must apply OOP principles
* You must apply [S.O.L.I.D principles](https://en.wikipedia.org/wiki/SOLID)
* You must apply [DRY principles](https://en.wikipedia.org/wiki/Don%27t_repeat_yourself)
* Each development must be tested at least at the level of unit tests
* The code coverage level must always be greater than 95%

## Building the native library
The .NET library calls CSPICE through a native library built from the C++ layer (`IO.Astrodynamics/`). The native
libraries are not committed (#772): CI and CD build them for each platform (`build-native` in `ci.yml` and `cd.yml`) and
the NuGet package carries them. Build the one of your platform before your first .NET test run, and again after each
change of the native layer (or of a branch that changed it). From the repository root:

```bash
cmake -B build -DCMAKE_BUILD_TYPE=Release
cmake --build build --config Release --target IO.Astrodynamics
```

Then copy the library into `IO.Astrodynamics.Net/IO.Astrodynamics/resources/`, where the build copies it to the output
directory and `SpiceApi` loads it:

| Platform | Built file | Copied as |
|----------|------------|-----------|
| Linux x64 | `build/IO.Astrodynamics/libIO.Astrodynamics.so` | `resources/libIO.Astrodynamics.so` |
| Windows x64 | `build/IO.Astrodynamics/Release/IO.Astrodynamics.dll` | `resources/IO.Astrodynamics.dll` |
| macOS | `build/IO.Astrodynamics/libIO.Astrodynamics.dylib` | `resources/libIO.Astrodynamics.dylib` |

On macOS, build SOFA first, as `ci.yml` does: in `external-lib/sofa-src`, `cc -O2 -c $(ls *.c | grep -v '^t_')`, then
`ar rcs ../libsofa_c_osx_arm64.a *.o` (`x86_64` and `libsofa_c_osx_x64.a` on an Intel Mac). Without network access to
GitHub, give CMake a local GoogleTest with `-DFETCHCONTENT_SOURCE_DIR_GOOGLETEST=<path>`; `--target IO.Astrodynamics`
builds the library alone, the C++ tests need GoogleTest.

The files of `resources/` are ignored by Git. When the native library is missing, cannot be loaded or lacks an entry
point that the P/Invoke declarations of `SpiceApi` name, `NativeLibraryCheckTests`
of each test project, and every test class that loads the shared kernels, fail with a message that gives these commands
(`IO.Astrodynamics.Tests/NativeLibraryCheck.cs`, checked once per test process); the other tests that reach SPICE fail
with the runtime's `DllNotFoundException` or `EntryPointNotFoundException`.

The smoke tests (`IO.Astrodynamics.SmokeTests`, not in the solution) reference the library of the checkout by default,
and, given a version, that version of the `IO.Astrodynamics` package from `IO.Astrodynamics.Net/local-feed` and
nuget.org, as `cd.yml` runs them (#834). From `IO.Astrodynamics.Net/`, the first command tests the checkout, the next
two a package of it (a new version per pack: NuGet keeps the first package of a version in its global cache, so a
second pack under the same version would not be tested):

```bash
dotnet test IO.Astrodynamics.SmokeTests
v=0.0.0-local.$(date +%s)
dotnet pack IO.Astrodynamics -c Release -o local-feed -p:Version=$v
dotnet test IO.Astrodynamics.SmokeTests -p:IOAstrodynamicsVersion=$v
```

`-p:IOAstrodynamicsReference=Project` or `Package` overrides the choice; `Package` takes the latest prerelease (`*-*`)
without a version, and fails the restore without the feed (NU1301). `cd.yml` gives the version it packed as NuGet's exact
range, `-p:IOAstrodynamicsVersion=[<version>]`, and checks that the restored package is the one of its feed, byte for
byte: a plain version is a minimum, and nuget.org may hold a package of the same version (#852).

## Documentation
* Update the pages of `docs/` (the [documentation site](https://docs.io-aerospace.org/)) and the release notes of `docs/contributing/versioning.md` when adding new features or significant API changes
* Include XML documentation comments on all public APIs

## Code Standards
* Follow Microsoft C# coding conventions
* Use meaningful names for classes, methods, and variables
* Keep methods focused and concise (single responsibility)
* Handle edge cases and validate inputs appropriately

## Testing Guidelines
* Write unit tests for all new functionality
* Include tests for edge cases and error conditions
* Use descriptive test method names that explain the scenario being tested
* Follow the Arrange-Act-Assert pattern in test methods
