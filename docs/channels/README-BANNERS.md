# README banners

Each permanent branch's `README.md` starts with the banner for its own channel, directly under the title. Everything
else in the README is shared. CI (`scripts/Test-BranchReadme.ps1`) checks that the banner names the branch. After a
promotion merge, replace the merged banner with the target branch's banner from this page
([BRANCHING-STRATEGY.md](../BRANCHING-STRATEGY.md#the-readme-on-each-branch)).

## `main` — Stable

```markdown
<!-- release-channel-banner: main -->
> **Stable channel — the recommended release.** This default branch holds the code of the current Stable release.
> Download the [latest Stable release](https://github.com/Eliminater74/MetaQuestTrayTool/releases/latest); installed
> copies are offered new Stable releases in-app. Beta and Experimental builds for testers come from the
> [`beta`](https://github.com/Eliminater74/MetaQuestTrayTool/tree/beta) and
> [`experimental`](https://github.com/Eliminater74/MetaQuestTrayTool/tree/experimental) branches and are published as
> GitHub prereleases, never as the Latest release. Channels: [docs/channels/STABLE.md](docs/channels/STABLE.md).
<!-- /release-channel-banner -->
```

## `beta` — Beta

```markdown
<!-- release-channel-banner: beta -->
> **You are on the `beta` branch — the Beta channel.** Completed features under community validation before they
> become Stable; they may still have unresolved issues. No Beta release has been published yet. Ordinary users should
> install the [latest Stable release](https://github.com/Eliminater74/MetaQuestTrayTool/releases/latest) from the
> default branch [`main`](https://github.com/Eliminater74/MetaQuestTrayTool/tree/main). Beta downloads, what to
> expect, reporting bugs and returning to Stable: [docs/channels/BETA.md](docs/channels/BETA.md).
<!-- /release-channel-banner -->
```

## `experimental` — Experimental

```markdown
<!-- release-channel-banner: experimental -->
> **You are on the `experimental` branch — the Experimental channel.** This branch holds active development and early
> implementations that may be incomplete, unstable or changed before release. It is **not** the recommended download:
> install the [latest Stable release](https://github.com/Eliminater74/MetaQuestTrayTool/releases/latest) from the
> default branch [`main`](https://github.com/Eliminater74/MetaQuestTrayTool/tree/main). Experimental downloads, known
> issues, pending validation and how to send useful diagnostics: [docs/channels/EXPERIMENTAL.md](docs/channels/EXPERIMENTAL.md).
<!-- /release-channel-banner -->
```

The links in these banners are relative to the repository root, where `README.md` lives.
