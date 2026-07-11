# Reliable Install And Release Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans or superpowers:subagent-driven-development to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Preserve a working patch state when installation fails, keep the installer UI responsive, and gate release ZIP creation on automated tests.

**Architecture:** Extend the WPF-independent installer with rollback storage and optional progress reporting. Link the existing console test runner into the solution, then call that runner from the release script after a successful Release build. The WPF layer only dispatches progress and final result rendering.

**Tech Stack:** .NET Framework 4.8, WPF, System.IO.Compression, MSBuild, PowerShell.

---

### Task 1: Rollback Test And Installer Transaction

**Files:**
- Modify: `Tests/Program.cs`
- Modify: `PatchInstaller.cs`

- [ ] Add a test that creates old translation files, makes the incoming `.ucas` destination a directory, asserts installation throws, and asserts all old files are restored with no incoming `.pak` left behind.
- [ ] Run the test runner and confirm the new rollback assertion fails against the current direct-copy installer.
- [ ] Add rollback copies before deletion, track written targets, restore patch and font state in a catch block, and rethrow the original exception.
- [ ] Re-run the complete test runner and confirm all tests pass.

### Task 2: Progress And Responsive WPF Install

**Files:**
- Modify: `Tests/Program.cs`
- Modify: `PatchInstaller.cs`
- Modify: `MainWindow.xaml.cs`

- [ ] Add a successful-install test that captures progress updates and expects a final completed count equal to installed files.
- [ ] Run the test runner and confirm the progress API is missing.
- [ ] Add `PatchInstallProgress` and an optional progress callback to the installer.
- [ ] Change the WPF install handler to await `Task.Run`, marshal progress to the UI thread, and restore button state on success or failure.
- [ ] Rebuild the WPF project and run all patch tests.

### Task 3: Release Test Gate

**Files:**
- Modify: `GUGUToolbox.sln`
- Modify: `release.ps1`

- [ ] Add `Tests/GUGUToolbox.PatchTests.csproj` to the solution build configurations.
- [ ] Update `release.ps1` to build and run the test executable before touching the release output directory.
- [ ] Run `release.ps1 -NoPause` and verify it creates the expected ZIP only after test success.

### Task 4: Final Verification

**Files:**
- Review: changed files

- [ ] Run `git diff --check`.
- [ ] Rebuild Release from the solution.
- [ ] Run all generated and supplied V9.7 ZIP tests.
- [ ] Start the packaged executable, verify it stays running, then stop it.
