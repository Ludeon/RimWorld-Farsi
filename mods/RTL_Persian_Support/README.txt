# RTL_Persian_Support — Build & Packaging Instructions (RimWorld 1.7 Waylith)

`RTL_Persian_Support` provides native `IGuiBackend` + FreeType 2.15 + HarfBuzz/SheenBidi RTL support for RimWorld `1.7` (`.NET 10.0` Waylith engine), bundling **Vazirmatn** (`Vazirmatn.ttf`), interactive BiDi editing, rich-text layout (`RtlTextLayoutEngine`), world-map TMP shaping, and `LanguageWorker_Persian`.

## Building from Source (.NET SDK 10.0+)

### Without Local RimWorld Assemblies (CI / Cross-Platform Stubs)
Compiles against `Stubs/WaylithCiStubs.cs` when `RimWorldManagedDir` does not contain RimWorld `1.7` binaries:

```bash
dotnet build mods/RTL_Persian_Support/Source/RTL_Persian_Support.csproj -c Release -p:UseLocalManaged=false
dotnet test mods/RTL_Persian_Support/Tests/RTL_Persian_Support.Tests.csproj -c Release
```

### Against Local RimWorld 1.7 Installation
```bash
dotnet build mods/RTL_Persian_Support/Source/RTL_Persian_Support.csproj -c Release -p:UseLocalManaged=true -p:RimWorldManagedDir="/path/to/RimWorld"
```

Or open `RimWorld-Farsi.sln` at the repository root in Visual Studio / Rider.

## Custom Fonts & Licenses
- Default bundled font: `Vazirmatn.ttf` (SIL Open Font License 1.1 — see `Licenses/Vazirmatn-OFL.txt`).
- To add extra Persian/Arabic fonts at runtime, place any `.ttf` or `.otf` font files into `Fonts/` inside the mod folder and select them under **Options -> Mod settings -> RTL Persian Support**.
