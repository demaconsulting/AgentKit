## SbomMark

### Purpose

SbomMark (`DemaConsulting.SbomMark.MSBuild` and `DemaConsulting.SbomMark.Tool`) is chosen to give each shipped
package its software bill of materials (SBOM): a CycloneDX 1.6 and an SPDX 2.3 document that describe the package,
the components it contains, and the files it ships. Consumers of a package can use them to inventory its dependencies
and match them against vulnerability data, and the SBOM of a package that depends on another AgentKit package
describes that dependency as a component. Shipped third-party packages carry reviewed concluded licenses
(`SbomMarkConclude`) in the SBOMs.

### Features Used

- Generation of the SBOMs during `dotnet pack`, embedded in each package at
  `_manifest/cyclonedx_1.6/manifest.cdx.json` and `_manifest/spdx_2.3/manifest.spdx.json`
- Package verification (`sbommark verify`), which compares every file of the package with the files
  that the SBOM lists
- Conformance checking (`sbommark check --profile ntia-2021`), which evaluates the SBOM against the
  NTIA 2021 minimum elements
- Built-in self-validation suite (`--validate`)

### Integration Pattern

The MSBuild extension is a build-time package reference of each shipped project (`PrivateAssets="all"`), so it never
becomes a dependency of a package. The projects set no SBOM identity or supplier properties: the identity of an SBOM
comes from the nuspec of its package, and its supplier defaults to the package authors. Each project sets
`SbomMarkConformance` to `ntia-2021`, so that `dotnet pack` evaluates the same conformance profile as the CI gate, and
`SbomMarkDecorationFile`, which names `src/sbom-decoration.yaml`. That file credits Simon Cropp as the supplier and
manufacturer of the source-only Polyfill package, whose nuspec names only the package as its author, and records the
upstream source repository and a description of the package. The libraries are multi-targeted, so each package ships one
assembly per target framework, and every shipped file is recorded under the component that brought it. The packages
that reference `DemaConsulting.AgentKit.Core` list it as a NuGet dependency; none of them bundles another project, so
no bundled assets and no list of published projects are needed.

Each project lists a `SbomMarkConclude` item per shipped third-party package that was reviewed, with the declared
license, the concluded license and the reason. A shipped package whose review showed more than its declared license
(bundled data or third-party code under further licenses) carries the conjunction that the owner decided on
2026-12-17 (for example `MIT AND Unicode-3.0`). The one conclusion that names a license without an SPDX identifier,
`DemaConsulting.CanvasNet.VegaLite`, is stated in the decoration file
`src/DemaConsulting.AgentKit.Tools.Visual/sbom-vegalite-decoration.yaml`, because an `SbomMarkConclude` item cannot name
a `LicenseRef`; that file also supplies the text of the license. A stale
review stays a visible warning (`WarningsNotAsErrors` names `SBM3046` and `SBM3049`), so that a dependency update does
not fail the build.

The `sbommark` command is also consumed as a dotnet tool restored from the tool manifest. The CI build job runs
`dotnet sbommark --validate --results artifacts/sbommark-self-validation-{os}.trx` before the build. After
`dotnet pack` it loops over the packages in `packages/*.nupkg` and, for each one, runs
`dotnet sbommark verify <package>` and `dotnet sbommark check <package> --profile ntia-2021`, which fail the build on
any finding. A further informational step runs `dotnet sbommark check <package> --profile bsi-tr-03183-2` for each
package and never fails the job. The build job also runs
`dotnet fileassert --results artifacts/fileassert-sbommark-{os}.trx sbommark`, which asserts that every package
contains both SBOMs and stores the results as OTS evidence. The build-docs job runs `dotnet sbommark report` on each
package of the Windows build, which gives the build notes one dependency section per package. Each invocation is a
single process call with no persistent state.
