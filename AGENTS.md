# Notes for coding agents (Codex and others)

[CLAUDE.md](CLAUDE.md) is the rules file for every coding agent working in this repository, not only Claude: read it
and [CONTRIBUTING.md](CONTRIBUTING.md) before changing anything. Branches, releases, packaging, the build and test
commands, resource rules and the file-deletion rules are there and apply to you unchanged.

The policy below is repeated from CLAUDE.md because it is the one most often broken. Keep the two copies identical.

## Preserve working features (every change)

A regression in something the owner already relies on costs more than a missing feature.

1. **Extend before replacing.** Add new capabilities to the existing window, page, service or flow. Rewriting or
   replacing a working UI or service in place needs the owner's approval first.
2. **Reuse, do not duplicate.** One authoritative service per data source (one installed-game inventory,
   `PcvrGameLibrary` on `experimental`; one shared collector per telemetry source) and one shared style per kind of
   UI element (`App.xaml`). Do not add a second window, page, sidebar entry, list or style for something that already
   exists.
3. **Never silently remove a feature.** Removing or hiding a feature, sidebar entry, button, setting or behavior needs
   the owner's approval and a CHANGELOG entry. Consolidating duplicates is allowed only when what remains keeps every
   capability, and the change says what moved where.
4. **Keep the UI the owner knows.** Keep the layout, names, artwork, wording and navigation of existing windows unless
   the owner approves a redesign. The fixed sidebar footer (Donate, About, author, version) is not changed and never
   scrolls.
5. **Validate what users see.** For UI changes, render the shipped XAML at representative sizes
   (`tests/MetaQuestTrayTool.Tests/ShippedXamlHost.cs` on `experimental`) and look at the result; view-model tests
   alone are not enough. Produce screenshots before handing the owner an installer.
6. **Document intentional behavior changes** in CHANGELOG.md and the TODO category file in the same change.
7. **Fix regressions before new features.** A reported regression in previously working behavior takes priority over
   new work on the same branch.
