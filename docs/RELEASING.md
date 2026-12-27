# Releasing

The checklist for every release, beta or full. The source, tags and releases are all in this repo; pushing a `v*` tag builds the release and publishes it here (`.github/workflows/release.yml`). Installed copies check this repo's releases from **Help > Check for Updates** (`src/MapEditor.App/Updates.cs`).

## Before tagging

1. **Issues.** Every issue in the release's milestone is closed, or moved to a later milestone. Bugs come before features.
2. **Tests.** `dotnet test MapEditor.slnx -c Release` passes with no warnings.
3. **Changelog.** Add the release to the top of `CHANGELOG.md`: `## vX (date)`, then `### New`, `### Fixes`, `### Changes` as needed. Write for players, in Simplified Technical English (lint with the `asd-ste100` skill's `ste-lint.py`). Link public issues as `([#N](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/N))`.
4. **Known issues.** List the open bugs players should know about:

   ```bash
   gh issue list -R jayfitt-droid/Gnostic-7d2d-map-editor -l known-issue --state open
   ```

   Add a `### Known issues` section last in the entry: one short sentence per issue, what players see and how much it matters, with its link. Leave the section out when the list is empty. A bug fixed in this release moves to Fixes; remove its `known-issue` label when the release is out. Label a bug `known-issue` only when it is confirmed and not fixed on `main`. Also keep the standing items that have no issue, such as the SmartScreen warning while the build is not signed. Copy the same list to the **Known issues** section of `release/mod-page.md` and `.bbcode` (above Install).
5. **User manual.** Update the pages in `docs/manual/` for anything that changed how a tool works (style: `CONTRIBUTING.md`). A lasting game limit (one with no fix) goes under **Good to know** on the page of its tool. For a full release, change the version in the note at the top of `docs/USER-MANUAL.md`, the contents page, to `vX` (text and link). The note tells readers of `main` where the manual for the latest release is. Betas and release candidates keep the note on the last full release.
6. **What's new.** For a release with new features, change the cards in `src/MapEditor.Core/Tips/WhatsNew.cs` to its best features and raise `Edition` by one. The editor then shows the dialog one time to each player. A new card can also need a picture in `src/MapEditor.App/WhatsNewCardArtwork.cs`. Update `WhatsNewTests` if the links change. In a fix-only release, leave the cards and the edition alone.

## Tagging

7. Commit "Add vX to the changelog" on a branch, open a PR and rebase-merge it when CI passes. Then `git switch main`, `git pull`, tag the merged changelog commit `vX` and push the tag. A `-` in the tag (`v2.1.0-beta.1`) makes a pre-release that only beta copies update to.
8. Watch the release workflow (`.github/workflows/release.yml`). If Publish fails, fix the cause (the workflow needs `contents: write`) and rerun with `gh run rerun <id> --failed`.

## After tagging

9. **Save sample.** `powershell -File tools/save-samples/make-sample.ps1 -Tag vX`, add the tag to every sample list in `SaveCompatibilityTests`: `Samples`, `PresetSamples`, `PinSamples`, `LandSamples`, `GeneratedLandSamples`, `ProjectDataSamples`, `GroupSamples` and `CameraPathSamples`. Run the tests, commit on a branch and merge it through a PR. Never remake a sample that is committed. When the sample tool starts saving new data, add a sample list for it and name the list here.
10. **Release notes.** Copy the release's changelog entry (without its heading) to the release: `gh release edit vX -R jayfitt-droid/Gnostic-7d2d-map-editor --notes-file notes.md`.
11. **Game Link.** Build the companion mod from the release source on Windows. Use the 7 Days to Die 3.4 install folder for `GnosticGameLink-<version>.zip` and the vanilla 2.6 install folder for `GnosticGameLink-<version>-game2.zip`. Check that each ZIP in `mod/GnosticGameLink/dist` contains only `GnosticGameLink/ModInfo.xml` and `GnosticGameLink/GnosticGameLink.dll`. Attach both ZIPs as separate assets on the editor release page after the workflow publishes the release. Use the mod version in `ModInfo.xml` for the ZIP names. [Build the Game Link mod](../README.md#build-the-game-link-mod).
    When the mod version changes, update `GameLinkInstallation.PackageVersion`. The Core test checks that it matches `ModInfo.xml`.
12. **Issues.** Close the issues the release fixed, and reply on the mod sites to reports that came from there.
13. **Mod pages (full releases only).** The editor and Game Link each have a page on 7daystodiemods.com (Markdown) and on Nexus (BBCode). Update the files in `release/`, keep each `.md` and `.bbcode` the same in content, and paste them onto the sites after step 11.
    - **Editor** (`mod-page.md`, `mod-page.bbcode`): update them if the release changes what the page says. For a release with new features, replace the **New in vX** section near the top: three to five one-line highlights from all of the version's betas and release candidates. Put the most eye-catching feature first, so players see it before the long feature list. Leave out fixes, unless one is big. Fix-only releases keep the last section. If the Game Link version changed, update it here too.
    - **Game Link** (`gamelink-page.md`, `gamelink-page.bbcode`): update them if the mod version or what the page says changed. Check the **New in** section, the sentence on which editor and mod versions work together, and the download link.
    - **Doc links:** the links to the user manual and the Game Link developer guide point to the release tag (`.../blob/vX/docs/USER-MANUAL.md`), not to `main`. The copy on `main` can describe changes that are not released yet, and a tag never changes. Change the version in every such link in the four files to `vX`. The Game Link part of the manual is `docs/manual/game-link.md` after v2.9.0: change the old `docs/USER-MANUAL.md#use-gnostic-game-link` links to it with the first release after v2.9.0. Check that each linked page exists at `vX`.
    - **Download link:** it names the ZIP of one mod version under `releases/latest/download/`. When the mod version changes, the old link stops working as soon as the release is the latest. Update it in both files, and check that it downloads the new ZIP after step 11. When the mod version did not change, attach the same ZIP to the new release, or the link stops working.
