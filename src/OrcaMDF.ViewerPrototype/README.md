# PROTOTYPE: WPF viewer (branch `prototype/wpf-viewer`, never merges)

Throwaway code for the framework decision of spec 3b (viewer). No tests, no checks.

## Questions

1. Does RawCore's page and record API carry a hex view with marked fields?
2. Does the read API give each row its page and slot, for the jump from a value to its record?
3. Does a WPF project build in the Linux VM (`EnableWindowsTargeting`) and run on Windows?

## Run

- Model check on Linux: `dotnet run --project src/OrcaMDF.ViewerPrototype.Dump -- fixtures/2022/OrcaFixture.mdf DateTimeTable`
- Build on Linux: `dotnet build src/OrcaMDF.ViewerPrototype`
- Windows build: `dotnet publish src/OrcaMDF.ViewerPrototype -c Release -r win-x64 --self-contained true -p:RestoreLockedMode=false -o <dir>`
  (the flag rewrites the libraries' `packages.lock.json`; restore them with `git checkout -- '*packages.lock.json'`).
  Start `OrcaMDF.ViewerPrototype.exe [file.mdf ...]`.

The projects are not in `OrcaMDF.sln`. `InternalsVisibleTo("OrcaMDF.ViewerPrototype.Model")` in Read and
RawCore opens the internals the model needs; each use is tagged `API GAP` in the model.
