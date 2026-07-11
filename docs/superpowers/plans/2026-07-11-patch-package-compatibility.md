# V9.7 Patch Package Compatibility Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make the WPF patch installer validate and install both legacy `.pak` packages and V9.7 `.pak + .ucas + .utoc` IoStore packages, including the optional nested `winhttp.dll`.

**Architecture:** Move ZIP inspection and filesystem installation into a WPF-independent `PatchInstaller.cs` module. A small .NET Framework console test project links the same production source file and exercises it with generated archives, temporary game directories, and the three supplied V9.7 archives. `MainWindow` becomes a UI adapter that displays analysis results and invokes the tested installer.

**Tech Stack:** C# 7 compatible code, WPF, .NET Framework 4.8, `System.IO.Compression`, MSBuild, custom dependency-free console test runner.

---

## File Structure

- Create `PatchInstaller.cs`: package models, ZIP analysis, validation, extraction, cleanup, backup, and installation results.
- Create `Tests/GUGUToolbox.PatchTests.csproj`: .NET Framework 4.8 console test project linking `../PatchInstaller.cs`.
- Create `Tests/Program.cs`: dependency-free test runner and temporary ZIP/game-directory fixtures.
- Modify `GUGUToolbox.csproj`: compile `PatchInstaller.cs` into the WPF application.
- Modify `MainWindow.xaml.cs`: replace inline ZIP inspection and installation with the tested module.

### Task 1: Package Analysis

**Files:**
- Create: `PatchInstaller.cs`
- Create: `Tests/GUGUToolbox.PatchTests.csproj`
- Create: `Tests/Program.cs`

- [ ] **Step 1: Write failing analyzer tests**

Add tests that create ZIP files containing a legacy `.pak`, a complete IoStore group, an incomplete group, a nested `winhttp.dll`, and unrelated documentation. The desired API is:

```csharp
PatchPackageAnalysis analysis = PatchPackageAnalyzer.Analyze(zipPath);
AssertTrue(analysis.IsValid, "complete IoStore package should be valid");
AssertEqual(3, analysis.PatchFiles.Count, "three patch files should be selected");
AssertTrue(analysis.FontDll != null, "nested winhttp.dll should be detected");
AssertFalse(incomplete.IsValid, "incomplete IoStore group should be rejected");
AssertContains(incomplete.ErrorMessage, ".utoc", "missing component should be named");
```

- [ ] **Step 2: Run tests and verify RED**

Run:

```powershell
& 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe' 'Tests\GUGUToolbox.PatchTests.csproj' /t:Rebuild /p:Configuration=Debug /v:minimal
```

Expected: compilation fails because `PatchPackageAnalyzer` and its result types do not exist.

- [ ] **Step 3: Implement minimal analyzer**

Implement models with these stable members:

```csharp
public sealed class PatchPackageEntry
{
    public string ArchivePath { get; set; }
    public string FileName { get; set; }
    public string Extension { get; set; }
}

public sealed class PatchPackageAnalysis
{
    public bool IsValid { get; set; }
    public string ErrorMessage { get; set; }
    public List<PatchPackageEntry> PatchFiles { get; } = new List<PatchPackageEntry>();
    public PatchPackageEntry FontDll { get; set; }
}

public static class PatchPackageAnalyzer
{
    public static PatchPackageAnalysis Analyze(string zipPath);
}
```

Group `.pak`, `.ucas`, and `.utoc` case-insensitively by `Path.GetFileNameWithoutExtension(entry.Name)`. Accept a group with only `.pak`, accept a group with all three extensions, and reject any group containing `.ucas` or `.utoc` without all three components. Ignore directory entries and unrelated extensions.

- [ ] **Step 4: Run tests and verify GREEN**

Build the test project, then run:

```powershell
& 'Tests\bin\Debug\GUGUToolbox.PatchTests.exe'
```

Expected: analyzer tests report PASS and the process exits `0`.

- [ ] **Step 5: Commit analyzer work**

```powershell
git add PatchInstaller.cs Tests
git commit -m "test: define V9.7 patch package validation"
```

### Task 2: Filesystem Installation

**Files:**
- Modify: `PatchInstaller.cs`
- Modify: `Tests/Program.cs`

- [ ] **Step 1: Write failing installer tests**

Add tests for this API:

```csharp
PatchInstallationResult result = PatchPackageInstaller.Install(zipPath, gamePath, analysis);
AssertEqual(4, result.InstalledCount, "three IoStore files and font DLL should install");
AssertFileExists(Path.Combine(gamePath, "ShooterGame", "Content", "Paks", "ShooterGame-Windows_P.ucas"));
AssertFileDoesNotExist(Path.Combine(gamePath, "教程.pdf"));
```

Tests must also verify that an existing `winhttp.dll` creates one `.backup`, known translation files are removed across all three extensions, unrelated game files remain, and invalid analysis causes no writes.

- [ ] **Step 2: Run tests and verify RED**

Run the rebuilt test executable. Expected: compilation or assertions fail because installation types and behavior do not exist.

- [ ] **Step 3: Implement minimal installer**

Implement:

```csharp
public sealed class PatchInstallationResult
{
    public int InstalledCount { get; set; }
    public int DeletedCount { get; set; }
    public List<string> InstalledFiles { get; } = new List<string>();
    public List<string> DeletedFiles { get; } = new List<string>();
}

public static class PatchPackageInstaller
{
    public static PatchInstallationResult Install(
        string zipPath,
        string gamePath,
        PatchPackageAnalysis analysis);
}
```

Validate before writes, extract selected entries to a unique temporary directory, create target directories, back up `winhttp.dll` once, remove only recognized translation patch files, copy selected files by sanitized `FileName`, and delete the temporary directory in `finally`.

- [ ] **Step 4: Run tests and verify GREEN**

Rebuild and run the test executable. Expected: all generated-archive analyzer and installer tests pass with exit code `0`.

- [ ] **Step 5: Commit installer work**

```powershell
git add PatchInstaller.cs Tests/Program.cs
git commit -m "feat: install complete IoStore patch groups"
```

### Task 3: WPF Integration And Real Archive Verification

**Files:**
- Modify: `GUGUToolbox.csproj`
- Modify: `MainWindow.xaml.cs`
- Modify: `Tests/Program.cs`

- [ ] **Step 1: Add failing real-archive checks**

Allow the test runner to accept ZIP paths as command-line arguments. For each supplied archive, require a valid analysis, exactly one complete IoStore group, three selected patch files, and a detected `winhttp.dll`.

- [ ] **Step 2: Run checks against all three V9.7 ZIP files**

Run:

```powershell
& 'Tests\bin\Debug\GUGUToolbox.PatchTests.exe' `
  'D:\下载\V9.7-(恐龙&物品双语)汉化修复补丁.zip' `
  'D:\下载\V9.7-(物品双语)汉化修复补丁.zip' `
  'D:\下载\V9.7-方舟飞升汉化修复补丁.zip'
```

Expected before final integration: business-layer checks pass; the WPF project still lacks the new source include and UI adapter.

- [ ] **Step 3: Integrate the tested module into WPF**

Add `PatchInstaller.cs` to `GUGUToolbox.csproj`. Add a `_selectedPatchAnalysis` field. Update `ProcessPatchFile` to call `PatchPackageAnalyzer.Analyze`, show `.pak/.ucas/.utoc` and font detection counts, display validation errors, and only enable installation for valid packages. Update `InstallPatch` to call `PatchPackageInstaller.Install` and display installed/deleted file names and counts. Remove the old inline `DeleteOldPatches` method.

- [ ] **Step 4: Build and run the complete verification suite**

Run:

```powershell
& 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe' 'GUGUToolbox.sln' /t:Rebuild /p:Configuration=Release /p:Platform="Any CPU" /v:minimal
& 'Tests\bin\Debug\GUGUToolbox.PatchTests.exe' `
  'D:\下载\V9.7-(恐龙&物品双语)汉化修复补丁.zip' `
  'D:\下载\V9.7-(物品双语)汉化修复补丁.zip' `
  'D:\下载\V9.7-方舟飞升汉化修复补丁.zip'
```

Expected: Release build succeeds, every generated test passes, all three real ZIP checks pass, and commands exit `0`.

- [ ] **Step 5: Commit integration**

```powershell
git add GUGUToolbox.csproj MainWindow.xaml.cs Tests/Program.cs
git commit -m "feat: support V9.7 translation patch archives"
```

### Task 4: Final Review

**Files:**
- Review: all changed files

- [ ] **Step 1: Inspect final diff and repository status**

Run `git diff origin/main...HEAD --check`, `git log --oneline --decorate -5`, and `git status --short --branch`.

- [ ] **Step 2: Verify requirements against the design**

Confirm the installer handles the three-file IoStore group, legacy `.pak`, nested `winhttp.dll`, ignored documentation, incomplete-group rejection, old patch cleanup, backup behavior, and temporary cleanup.

- [ ] **Step 3: Report concrete artifacts and verification results**

Provide the built executable path, test totals, real ZIP validation results, commits, and any remaining environmental limitation.
