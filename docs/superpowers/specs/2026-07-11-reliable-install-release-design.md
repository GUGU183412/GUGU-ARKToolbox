# Reliable Install And Release Design

## Goal

Make patch installation recover the previous game state after a filesystem failure, keep the WPF interface responsive during installation, and prevent release packaging when the patch regression tests fail.

## Installation Transaction

The installer continues to unpack selected archive entries into a private temporary directory first. Before modifying `Paks`, it copies every recognized old translation file into a rollback directory. It also records the prior `winhttp.dll` when present.

The installer then deletes recognized old patch files and writes the new files. If any delete or copy operation fails, it removes files written by this attempt and restores the recorded patch and font files before rethrowing the original failure. Existing `.backup` behavior for `winhttp.dll` remains unchanged after a successful installation.

## Progress And UI

`PatchPackageInstaller.Install` accepts an optional progress callback that reports the current file and completed count. The WPF click handler disables installation while a `Task.Run` call executes the installer, then applies progress and final status updates on the UI dispatcher. Failed installation shows the existing error dialog after rollback completes.

## Release Gate

The patch test project is added to the solution. `release.ps1` builds the solution, runs the test executable with its generated-package tests, and creates the ZIP only when both commands exit successfully. The release package naming remains `GUGU方舟工具箱V<version>`.

## Tests

- Force a destination collision during installation and verify old `.pak`, `.ucas`, and `.utoc` files are restored.
- Verify no new patch file remains after that failure.
- Verify progress reports work for a successful IoStore package installation.
- Build the full solution and run all existing generated-package and three real-V9.7-package tests.
