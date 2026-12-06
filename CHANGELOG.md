# Changelog

All notable changes to **Meta Quest Tray Tool** are documented here.

Format follows [Keep a Changelog](https://keepachangelog.com/). Versions use [SemVer](https://semver.org/).

The in-app updater and GitHub Releases show the notes for each version so you can decide whether to install.

## [Unreleased]

### Added
- **PCVR Game Library (Experimental).** Browse one installed inventory on the desktop and in the SteamVR dashboard, view launch availability and session status, choose favorites, and return to recently played games. The desktop also shows session history. Supported SteamVR titles launch through the verified unelevated Steam client. Meta Horizon Link titles appear in the library and are launched through Meta Horizon Link.
- **Game session profiles (Experimental).** Associate an existing profile per title with Never, Ask, or Automatic behavior. New associations start at Never. A Steam launch can request one installed Windows power plan with the unelevated tray, the dashboard companion active, and global automatic power switching off. The original plan is recorded before the change for exit and restart recovery. A different plan selected during play is preserved.
- **VR desktop interaction foundation.** Added internal contracts for selecting a display or window, pulling frames from an explicitly started session, mapping a focused pointer, and releasing resources. Synthetic providers exercise these contracts. Windows application input remains future work.
- **VR Desktop Phase 1 (Experimental).** Select one Windows application window on the PC and view it through the SteamVR dashboard using Windows Graphics Capture. The dashboard offers fit-to-panel scaling, an optional floating panel, a view-only pointer, and Stop Viewing. Capture stops when the panel closes or the runtime disconnects. Native Windows capture passed a generated-window test. Headset acceptance remains open.
- **VR Desktop Phase 2 (Experimental).** The selected foreground window can receive explicitly authorized controller actions through Windows UI Automation. Supported controls include invocation, vertical scrolling and a SteamVR keyboard for a verified writable non-password field.
- **VR workspaces (Experimental).** Add up to four independently managed application panels. Save layouts and placement locally, choose a capture performance preset, and manage per-panel quality, visibility and ownership from the tray or SteamVR workspace controls. Loading a layout requires fresh window selection and capture consent.
- **Physical monitor viewing (Experimental).** Mix explicitly authorized, view-only monitor panels and application windows within the same four-panel budget. The tray and SteamVR list monitor details. Monitor viewing requires separate confirmation and stops when the authorized display or topology changes. Layouts can be duplicated and keep monitor preferences without authorizing capture.
- **PureFusion VR dashboard (Experimental).** From Performance, enable the SteamVR tab and use the headset dashboard controls to open or close it. Home, Performance, Quick Settings and System show runtime and headset status, the active profile, available PC metrics and compositor timing. Quick Settings offers session-only display controls and can cancel a running PC benchmark.
- **Update Recovery Center (Experimental).** Open the authenticated, on-demand companion from the main window to see the installed Meta Horizon Link version, update target, Windows build, known issue and integrity results, local recovery history and report export. Resolved historical failures are distinguished from current failures and retries. Debug builds rehearse recovery and fresh-consent restoration with synthetic files. Live REC-001 repair remains unavailable pending signed targets and procedure approval.
- **Unelevated control through a privileged bridge (Experimental foundation for VR menus).** Service & Startup → *Unelevated control*. The elevated tray now answers status requests from its own unelevated programs over a secured local pipe, so SteamVR's desktop view and other unelevated tools can interact with them (Windows blocks unelevated input to elevated windows). First client: **Bridge Control** (*Open Bridge Control (unelevated)*), which shows the tray's status, what it allows and why, OVRService and OpenXR state, and a rejection self-test.
  - Read-only by default. *Allow changes from unelevated clients* (off by default, never taken from an imported backup) enables only: the OpenXR runtime (Meta or SteamVR), OVRService start, stop and restart (stop and restart confirmed, together at most one a minute), the OVRService startup type (Automatic or Manual, confirmed) and PreventDashLaunch for Air Link → SteamVR (On or Off, confirmed). Every change is read back before it is reported as done.
  - Stopping or restarting OVRService is refused during any VR session or while a game profile is active; OpenXR changes during a PCVR session only to the runtime that is rendering; everything is refused in Observe Only and when the tray is not elevated. Bridge Control greys out what is not available and says why. Only programs running as you, in your Windows session, from the tray's folder are accepted; remote, sandboxed and other users' programs are refused.
  - No new elevated process, service or UAC prompt: the bridge runs inside the tray you already started. The tray's own windows still run elevated. Not hardware-tested yet (HW-034). Design and limits: docs/PRIVILEGED-BRIDGE.md.
- Support bundles include a *Privileged bridge* section (state, refusals and outcomes; no identities or payloads) and an *OpenXR runtime check* line per runtime.
- Support bundles and System info show whether the installation folder is protected (SEC-013) and the state of each optional module.
- Setup explains, when you choose *Install for me only*, that this installation runs without Administrator rights and how to install for all users instead.

### Changed
- The main sidebar opens **Update Recovery Center** directly, and it now looks and behaves like the other sidebar entries. **VR Desktop** can start and stop the same PureFusion VR companion as **Performance**.
- **One game library window.** The separate **PCVR Game Library** sidebar entry opened a second copy of the library and was removed. Favorites, recently played, profile associations, automatic profile behavior, launch and session history are in the original **Steam & Meta library** (**Game Settings → Steam & Meta library**, or **Advanced → Steam + Meta Library**). The desktop window and the SteamVR dashboard read the same inventory, favorites and history.
- The library's **Profile** box now explains, in its tooltip, that it lists your saved personal profiles (the same ones as **View & edit profiles**), and that built-in presets such as Beat Saber or Microsoft Flight Simulator 2024 are templates in the profile editor, reached for a game through **Add selected**. The tooltip shows even before a game is selected.
- The SteamVR dashboard's **Game Library** offers only titles Steam lists as SteamVR games, Meta Horizon Link titles and your custom entries. Desktop-only Steam games and SteamVR tools stay in the desktop library. Steam runtime components (Steamworks Common Redistributables, SteamVR, Proton and similar) are no longer listed as games.
- Setup requests graceful shutdown from the verified installed tray, waits for its files and companion processes to be released, and offers to launch the updated tray after installation. Busy recovery work, pending restoration and locked files can defer Setup. The private Release candidate carries the source revision in its filename and product version.
- **Administrator only from a protected installation (SEC-013).** The tray now runs as Administrator — automatically, through the logon task or with *Restart as Administrator* — only when it is installed in a folder that only administrators can change (the default all-users installation in Program Files). Installed *for me only*, copied to a user folder or run from a build folder, it runs without Administrator rights, does not ask for them, and tells you why; an elevated start from such a folder removes its own elevated logon task (keeping Start with Windows) and continues without Administrator rights. Everything that needs no Administrator rights works as before. To get OpenXR switching, OVRService control and hands-free Administrator start back, uninstall and install for all users; settings and profiles are kept. Nothing changes for the default all-users installation.
- **Lighter in the background.** The Performance page and the benchmark now share one PC GPU collector, which runs only while something uses it and never starts two `nvidia-smi` probes at once. The tray no longer wakes twice a second to listen for a second launch, and the start-up hand-over to the elevated copy no longer runs the exit sequence. These savings are by construction; they have not been measured yet.
- A SteamVR runtime that is neither registered with OpenXR by SteamVR itself nor in a folder only administrators can change (for example a custom Steam folder found only through Steam's own settings) is no longer registered; let SteamVR register itself (SteamVR → Settings → OpenXR → *Set SteamVR as OpenXR Runtime*). The default SteamVR install keeps working; its result notes that Steam's folder is writable by standard users.

### Security
- **PCVR Game Library.** The authenticated dashboard sends typed selections and launch requests for issued library rows. Game dispatch accepts a validated Steam app ID and VR mode and starts the signed Valve client without elevation. Profile recovery uses installed plan GUIDs; the library command path carries no custom commands, runtime switches, or privileged service controls.
- **SEC-013:** an elevated tray never runs from a folder standard users can change (see Changed). Programs the tray and Setup start by a fixed name (`sc.exe`, `powercfg.exe`, `nvidia-smi`, `taskkill.exe`, `schtasks.exe`) are started from their System32 or driver folder (`nvidia-smi` only from System32 or `Program Files\NVIDIA Corporation\NVSMI`, otherwise the GPU probe is unavailable), never looked up in the current directory or PATH, and the current directory is no longer searched for DLLs. Those path checks are already in GitHub `experimental` through SEC-013, and the same hotfix is in GitHub `main` (SEC-015, PR #38, `e9a47c1`). As of 2026-12-04 the `beta` carry was local only (GitHub `beta` was `191126b`). They are not in the published v1.2.2 (`1f24c53`) or v1.3.0-experimental.1 (`4414219`) installers. The installation-folder gate remains experimental only and is not in a published installer.
- The tray now connects to its own session helper with identification-level impersonation, so a program that answers on the helper's pipe name can never act with the elevated tray's token.
- **OpenXR runtime check (SEC-011).** Every OpenXR switch — tray menu, hot keys, voice, game profiles and their restore, PCVR Ready, recovery, the automatic Steam Link switch and Bridge Control — now checks the runtime right before registering it machine-wide: where it was found (a location only administrators control, or one any program could have changed), that the manifest and its library are plain local files in the runtime's own folder with no junction or redirection, and who can modify them. Runtimes that fail are never registered, and the tray says why and what to do. The check never changes permissions or moves files.
- **Overlay companion (SEC-012).** The SteamVR overlay companion now checks that the pipe really belongs to this tray, in this session, before it sends its access token, and the tray accepts only its own user's, session's and folder's processes on a pipe that no other process can take over.

### Fixed
- The tray now checks the overlay's full build identity before launching it, as it already does for Recovery Center. Reinstall the matching package if the tray detects files from different builds.
- The performance overlay's pipe dropped every connection (a timeout setting that asynchronous pipes do not support), so the SteamVR overlay companion never received the tray's telemetry. It now answers.
- Release workflow: the publish job's check for a leftover draft could not run on GitHub's Linux runner (a quoted filter reached `gh` with escaped quotes). The first publish run of v1.3.0-experimental.1 stopped there before creating anything; v1.3.0-experimental.1 was then published by the fixed workflow from the same tagged commit.
- Messages about Experimental builds say "an Experimental build" (they said "a Experimental build").
- **Steam & Meta library (Show Games) restored.** The Experimental library work had replaced the original window: games showed without cover art, and Steam games whose manifest has no name showed as `appid_<number>`. The original window is back, with cover art beside every game, its name, the "Steam · process" line, search, platform filter and Launch / Add selected / Cancel. The shared library's favorites, profile association and session history sit beneath the list. Names come from Steam's manifest, then SteamVR's app list, then the installation folder. Covers come from Steam's local library cache, Meta's store assets or the game's icon; missing Steam covers are downloaded only while no game session is active. The process beside each game, which **Add selected** puts into the new profile, is found again for games that keep their executable in a subfolder (for example `amtrucks`), and crash reporters and installers (`crashpad_handler`, `UnityCrashHandler64`, `unins000`) are no longer offered as the game. The window opens tall enough to show as many games as the original did (it never opens taller than the screen). Favorites and profile associations are kept, because they are stored by Steam or Meta app ID rather than by name.
- **Desktop Steam games launch from the library again.** As in the original library, **Launch** starts a Steam game that Steam does not list for SteamVR with Steam's own `steam://run` request; the Profiles window's **Launch** for such a game opens the library with it selected. The request goes through the same Valve-verified Steam client as SteamVR titles and always starts it as a normal user, so an elevated tray never starts Steam as Administrator, and it is refused while a library game session or settings restoration is in progress. A desktop launch is not a game session: the session profile association, Windows power plan and session history do not apply to it.
- **Steam and Meta personal profiles apply automatically again.** The Experimental game-session work had limited automatic profiles to custom-process profiles and paused them whenever the library saw a game running, so Steam and Meta personal profiles (SS, ASW, FOV, Link, OpenXR, headset and priority overrides) no longer applied when their game started. They apply again when the game's process starts, however it was started (Steam, Meta Horizon Link, the library or a shortcut), and global defaults return when it exits, as in v1.2.2. The controls are named **Auto-apply profiles** (Game Settings) and **Auto-apply when a game launches** (tray) again. A game-session profile chosen in the library changes only the Windows power plan and restores only that, and a personal profile never changes the power plan, so the two cannot overwrite or restore each other's settings. One profiled game at a time still applies: a library launch is refused while another game's personal profile is active.
- **Long tooltips wrap instead of being cut off.** Since v1.0.10 the shared tooltip style has limited tooltips to a fixed width without wrapping their text, so a tooltip longer than one line showed only its first line, cut off at the right edge (317 of the 387 text tooltips in this build). Among them were the Headset page's GPU-level safety notes and the version details in the sidebar footer. Tooltip text now wraps inside the tooltip. Its colors, font, size and maximum width are unchanged, and short tooltips stay compact.
- **Sidebar entries match.** Update Recovery Center used a different button style. Every sidebar entry now has the same size, padding, font, alignment, hover, selection and corners.
- **No half-visible sidebar entries.** When the window is too short for the whole sidebar, scrolling by mouse wheel, scroll bar or keyboard now stops on whole entries, and an entry that does not fit is not drawn instead of being cut off. The Donate / About footer is unchanged and stays fixed.

### Known issues
- **PCVR Game Library Phase 2** has synthetic coverage. Installed Steam and game launch, controller confirmation, return to the game, and active-session resource measurements remain open. Meta launch from the library is unavailable. Windows power plan recovery can stay pending while SteamVR is running and the tray cannot observe the scene.
- **PureFusion VR Phase 1** has synthetic runtime, input, rendering and pipe coverage. Physical headset visibility, controller routing, SteamVR restart, and game performance remain open. A secondary laser depends on SteamVR and its bindings. CPU temperature and transports without reliable evidence show as unavailable.
- **Not hardware-validated.** The privileged bridge (HW-034, HW-035), the installation-folder check (HW-036) and the module and resource changes (HW-037) have automated tests only.
- **Meta titles in the library** still show a name derived from Meta's package name (for example "inc google earth vr"), as in earlier versions: Meta's local library files carry no display name.
- **Visual checks.** The library and sidebar corrections were checked with automated layout tests and screenshots that WPF renders from the shipped windows outside the running app. The installed build has not been checked visually yet (UI-011, UI-012).
- **Update Recovery Center** has passed isolated packaged-file checks. Installed launch, mixed integrity, upgrade, uninstall and active PCVR still require acceptance. The retained December 4 Meta-signed Daybreak original is research evidence. Live REC-001 repair remains disabled, independently of diagnostics-only release qualification.
- **Per-user installations lose Administrator features** on purpose (see Changed). Development builds run from a build folder do too; testers can start one with `--dev-allow-unprotected-elevation` for a single elevated run.

## [1.3.0-experimental.1] - 2026-11-29

**First Experimental release — a prerelease for testers, not for everyday use.** It is published from the `experimental` branch as a GitHub prerelease and never becomes GitHub's Latest release, so installed Stable copies (v1.1.37 – v1.2.2) are not offered it; v1.2.2 stays the recommended release. It installs over an existing Meta Quest Tray Tool and keeps settings and profiles. The new features below are covered by automated tests but are **not hardware-validated** yet (see Known issues). It is also the first release published through the new channel-aware release pipeline.

### Added
- **PCVR Display Management — automatic monitor sleep during PCVR** (Power Options; off by default). After a confirmed Meta Air Link, wired Meta Link or Steam Link session and a delay you choose (immediately to 10 minutes, default 30 seconds), the tray asks Windows to put the physical monitors into their normal power-saving state, as Windows Mixed Reality does. The PC, headset, audio and streaming keep running.
  - Moving the mouse or pressing a key wakes the monitors normally and the tray leaves them on; optionally they go back to sleep after 1–10 minutes without desktop input (default 2 minutes).
  - If the monitors come back on without input (a video player or game keeping the display on), the tray stops for that session instead of fighting it.
  - Optional: wake the monitors when PCVR disconnects, and keep the PC awake during the session with a Windows "system required" power request that never keeps the displays on and is released when the session ends.
  - Only confirmed streams count: a USB cable, ADB, SteamVR, Meta Horizon Link or OVRService running on their own do not. Observe Only suppresses it. The tray reports what Windows confirms rather than assuming it worked.
- **Update channels: Stable, Beta and Experimental** (Tray Tool → Update channel). **Stable (Recommended)** stays selected for every existing and new install and receives official releases only. **Beta** also receives upcoming releases before they become Stable; **Experimental** also receives development builds.
  - Opting into Beta or Experimental needs an explicit Yes in a confirmation (default No); choosing a channel never installs anything by itself.
  - The page shows the installed version and its own channel separately from the selected channel, and every offered update names its channel (for example `v1.3.0-beta.1 (Beta)`).
  - If you install a Beta or Experimental build by hand while your update channel would not offer its later builds, the tray asks once whether to switch to that build's channel (default No).
- **Channel-aware release discovery.** The updater reads the full public release list (not only GitHub's Latest), accepts only `vX.Y.Z`, `vX.Y.Z-beta.N` and `vX.Y.Z-experimental.N` releases whose GitHub prerelease flag matches the tag and that carry exactly the x64 installer and its checksum, and offers the newest eligible release that is newer than what you have — for the same base version in the order Experimental → Beta → Stable.
- Support bundles include `updates.txt` (installed build and channel, selected channel, last check and why releases were skipped).

### Changed
- **No downgrades.** Switching back to Stable keeps your installed build until a newer Stable release exists, and the tray tells you so. An older release is never offered as an upgrade.
- **Installer checksum verification.** The updater downloads the release's `.sha256.txt` and requires it to name the installer and agree with GitHub's digest; the installer's size and SHA-256 must match. The download is checked again right before Setup starts. This proves integrity, not the publisher (installers are still not code-signed).
- **Settings backup before installation.** Settings and profiles are exported to `%AppData%\MetaQuestTrayTool\update-backups` before Setup runs; if that fails, Setup is not started.
- **Active-session safeguard.** Updates are not installed while a PCVR session or a game profile is active; a scheduled check during a session shows one notification instead of a dialog. The updater never stops or restarts OVRService or SteamVR.
- A check that fails (no network, GitHub rate limit) says it could not check instead of looking like "up to date".
- **Release and distribution infrastructure.** One packaging script builds every channel as an optimized Release build; Setup names the channel in its title ("Meta Quest Tray Tool 1.3.0-experimental.1 (Experimental)") and its "What's new" page is this section; releases are uploaded as drafts and published only after the installer and checksum are verified on GitHub; Beta and Experimental releases are prereleases that never replace GitHub's Latest Stable release.
- Builds made outside the Release workflow say "development build — not an official release" (About, Tray Tool, log, support bundles), and locally built installers are named `…-dev.exe`.

### Known issues
- **Not hardware-validated.** Automatic monitor sleep (HW-032) and the update channels with live in-app updates (HW-033) have automated tests only; no hardware acceptance run has been completed. Please report what you see.
- **This is the first public run of the new release pipeline.** Discovering, downloading and installing a newer Experimental, Beta or Stable release from inside this build has not been tested with a real later release yet; the next Experimental release will be the first real update test.
- **Monitor sleep — sessions it cannot confirm.** Virtual Desktop and ALVR are not offered: the tray cannot reliably confirm their streams (Virtual Desktop is only seen from its resident Streamer process; ALVR has no live detection). Meta Link counts only when the tray sees a *streaming* Meta Link: if it reports only "auto-connect / not streaming" (as during the owner's Air Link test on 2026-11-29), the monitors stay on. Steam Link counts only while SteamVR runs and Steam Streaming is the default audio device.
- **Monitor sleep — hardware behaviour.** Windows turns all monitors off together; there is no per-monitor control. USB display adapters, docks, OLED panels, TVs and virtual display drivers are untested and some may drop out of the display layout while asleep. Viewing the desktop from inside the headset (SteamVR desktop, Meta Link desktop, Virtual Desktop) while the monitors are off is untested; desktop capture may pause for powered-down outputs on some drivers.
- **Monitor sleep — input.** Windows cannot tell physical mouse and keyboard input from input injected by other programs (VR desktop overlays, Steam Input desktop configurations), so such input also wakes the monitors and postpones returning to sleep.
- **Installers are not code-signed** (Windows SmartScreen may warn). The SHA-256 checksum proves the file is the one attached to the release, not who published it.
- **Automatic downgrades are not supported.** To go back to v1.2.2, export your settings first (Advanced → Export settings…), then run the v1.2.2 Setup by hand; monitor sleep and the update-channel setting simply stop in that build. Builds before 1.2.1 cannot read settings that use the Air Link Stability (Workaround) preset.
- Everything listed under the 1.2.1 and 1.2.2 known issues still applies.

## [1.2.2] - 2026-11-29

**Stable maintenance release.** Installing by hand over an existing copy works again, and v1.2.1's Exit fix is now confirmed on hardware. The in-app updaters in v1.1.37, v1.2.0-beta.1 and v1.2.1 offer this version; settings and profiles are kept. Everything in [1.2.1] below still applies, including its known issues.

### Fixed
- **Setup no longer stops with "DeleteFile failed; code 5" on `platform-tools\adb.exe`.** The tray leaves its ADB server running after sessions and at exit, and since v1.1.20 Setup no longer closed it, so installing over an existing copy by hand failed until that `adb.exe` was ended. Setup now closes every running `adb.exe` before it installs or uninstalls, as it did before v1.1.20. That includes ADB servers started by other tools (SideQuest, Android Studio, another platform-tools copy); they start a new server the next time they use ADB. In-app updates were not affected: the updater already ended the tray's own `adb.exe` before starting Setup.
- A slow but finished exit step is now logged as information instead of a warning. The short-lived copy that hands over to the elevated tray at every start spends about 4 seconds there and logged a warning each time.

### Verification
- The v1.2.1 Exit fix was confirmed with the installed v1.2.1: the session helper started ("Started session helper in 2.2s"), Exit asked it to quit and finished in 0.1 seconds, and the tray started again normally.

## [1.2.1] - 2026-11-29

**Stable release.** The version is numeric with no beta suffix, so the in-app updaters in both v1.1.37 and v1.2.0-beta.1 find and install it. Settings, profiles and backups in `%AppData%\MetaQuestTrayTool\` are kept. Items marked "Not yet confirmed" are covered by automated tests but still need community hardware confirmation; experimental features stay opt-in.

### Highlights
- **Air Link Stability (Workaround)** global preset for Air Link shaking or judder. It eliminated the shaking on the owner's Quest 3 (RTX 4070 SUPER, NVIDIA 621.40, Meta Horizon Link 210.0.0.99.541). It is a tested workaround for that system, not a guaranteed fix for every Air Link problem.
- Explicit **H.264** and **sliced encoding On** for Quest Link, using the values Oculus Debug Tool writes.
- Link settings are written and read back so the selected configuration persists, and a previous preset does not silently come back.
- An OVRService restart that you request and that is refused while a VR session or game profile is active.
- **Exit always completes.** A deadlock with the session helper could hold Exit forever; it is fixed, and every exit step is now time-limited.
- Calmer Steam Link ↔ Air Link handling: no stray OVRService or SteamVR stops, provider-aware audio, one announcement per session.
- One tray process and one main window, even after a crash.
- Headset CPU/GPU, network and USB checks on the Performance page, and SteamVR frame timing through the overlay companion.
- Imported settings can no longer run commands on their own.

### Changed
- **Thermal protection now covers the standard CPU and GPU levels 0–4**, not only experimental GPU level 7. Meta documents that any pinned level overrides the one-level reduction Horizon OS applies under severe thermal throttling. A pin is now written only after battery temperature and Android thermal status pass the same check the watch uses; it is snapshotted and read back, and while it stays pinned the app samples battery temperature and thermal status every 20 seconds (one ADB process per sample). The pin is removed, restoring the previous value or clearing it when it was unset, at thermal status 3 (severe) or higher, at 45 °C battery temperature, when a reading is missing, stale, or the headset stops answering, and when the tray exits. 45 °C is an application gate on battery temperature, not CPU or GPU junction temperature. Nothing is sampled while no level is pinned. The Headset page shows what is pinned and the last reading under the CPU/GPU boxes. Not yet confirmed on a headset.
- After thermal protection removes a level, **Apply when headset connects** and game profiles no longer pin it again; **Apply to headset now** does. Before, apply-on-connect re-applied GPU level 7 after a thermal trip. A clean tray exit still allows standard levels to be applied again on the next connection; experimental GPU level 7 keeps its stricter rule.
- **Reset live ADB overrides** restores everything this app tracked for the headset first, then clears CPU/GPU levels with Meta's documented empty value and reports whether they read back empty.
- Restoration retries while the headset is unreachable back off from 20 seconds to every 5 minutes.
- Startup recovery of a leftover CPU/GPU level runs in the background, so the tray icon is not held up by ADB timeouts.
- New **Set aside other headset's snapshot…** button for a snapshot left by a headset that is no longer available. It asks first, keeps the file as `.discarded`, and writes nothing to either headset.
- **Imported settings can no longer run commands by themselves.** Headset ADB lines, Debug Tool CLI lines, profile commands, and the list of processes closed on Link connect are kept from the backup but held back until you approve them under **Advanced → Review imported commands…**, or edit them yourself. Imported start-with-Windows, start-as-administrator, and automatic elevation choices are ignored in favour of this PC's. Malformed values, oversized lists, control characters, and unknown option values are corrected, and files larger than 5 MB are refused.
- Closing overlays on Link connect and restarting SteamVR now check more than the process name: the process must be in your Windows session, and it must not be part of Windows, this app, a VR runtime, or a streaming app. A SteamVR restart only stops processes inside the SteamVR folder when that folder is known.
- Headset property writes refuse names other than `debug.*` and values with characters the headset shell would interpret.

### Added
- **Air Link Stability (Workaround) global preset** (Global defaults → Global preset), an optional troubleshooting configuration for Air Link shaking, juddering, stuttering or unstable frame pacing. It was built from real-world Quest 3 testing (Meta Horizon Link 210.0.0.99.541, NVIDIA 621.40). There, this combined configuration followed by an OVRService restart and an Air Link reconnect eliminated the shaking. Which individual setting matters is not known, and results may vary. The values are SS 1.0, ASW off, FOV 1.00 / 1.00, OpenXR Meta, H.264, sliced encoding On, encode width 2912, dynamic bitrate on with a 150 Mbps maximum, encode bitrate 0 (automatic), offset 0, distortion Low and sharpening Normal; Local Dimming is left at Meta's default. Applying it asks first, saves the global defaults, writes the Link settings to the registry and reads every value back, then offers to restart OVRService. The restart is never automatic. It is refused while any VR session or personal profile is active and needs the tray to run as Administrator, and afterwards the registry is read back again. Then reconnect Air Link. A **Restart OVRService…** button offers the same guarded restart later. The preset is never selected for anyone automatically, Balanced stays first, and existing settings are not changed. The other presets behave as before. Confirmed on the owner's Quest 3 system (HW-030); not yet confirmed on other hardware.
- Quest Link codec and sliced-encoding choices gain **H.264 (explicit, HEVC = 0)** and **On (NumSlices = 5)**. These are the values Oculus Debug Tool wrote for H.264 and Sliced Encoding On on Meta Horizon Link 210.0.0.99.541. The existing H.264 choice, now labelled **H.264 (remove HEVC override)**, still only removes the HEVC value, so it writes exactly what it did before. Note: a `settings.json` that uses either new choice cannot be read by earlier builds; choose another preset before installing an older version.
- **Troubleshooting Mode — Observe Only** (tray menu): the tray keeps watching and logging but stops restarting OVRService, starting or stopping SteamVR, switching audio or OpenXR, applying profiles or headset settings, and closing overlays on its own, logging what it would have done. Thermal protection for CPU/GPU levels it already set keeps running, and it still undoes its own changes. It ends when the tray restarts.
- **Performance → Read headset CPU/GPU now** reads, in one ADB command, the CPU/GPU level property readback, the GPU clock now and its range (`/sys/class/kgsl/kgsl-3d0/devfreq/cur_freq`, the path Meta documents), GPU busy %, each CPU cluster's clock, CPU utilization (from two readings), battery, power source, and Android thermal status. Values the firmware does not let ADB read show as unavailable with the reason, never as 0. The requested level, its readback, and the measured clock are shown separately. The same reading is taken with each live headset sample while you monitor a PCVR session. On a Quest 3/3S on USB power the page explains Meta's charging boost. Not yet confirmed on a headset.
- The Performance page shows the thermal watch status for pinned CPU/GPU levels.
- When an Oculus Rift or Rift S is plugged in, the Headset and Quest Link pages say which settings do not apply to a PC-connected headset and which PC-side features still do. Nothing is hidden. Rift S recognition uses a community-reported USB ID and has not been confirmed on hardware; see docs/wiki/Rift-and-Rift-S.md.
- Developers and tests can point all app data to another folder with `METAQUESTTRAYTOOL_DATA_DIR`. The installed default is unchanged, and an isolated build still refuses to run beside the installed tray.
- **Performance → Check network connection** shows which PC network interface reaches the headset (Ethernet or Wi-Fi) and its negotiated speed, the PC's Wi-Fi link when it uses one, and, with a trusted headset on ADB, the headset's Wi-Fi band, channel, signal, and link speed. It flags a 2.4 GHz headset connection, a PC on Wi-Fi, a 100 Mbps wired link, and PC and headset on different subnets. No packets are sent and nothing is changed; latency, jitter, packet loss, and throughput are not measured yet. Not yet confirmed with a headset.
- **Performance → Check USB connection** shows, for each connected Meta USB device, whether Windows negotiated USB 3.x or USB 2.0, the host controller, external hubs in between, and whether it is your trusted headset. A USB 2.0 Link connection is flagged as a likely bandwidth limit. The check is read-only: nothing is reset, re-plugged, or changed, and no ADB command runs. A negotiated speed is not a throughput measurement. Not yet confirmed with a headset.
- **SteamVR frame timing.** With SteamVR running, **Toggle overlay pipe** now also forwards SteamVR's per-frame timing (OpenVR `GetFrameTimings`) from the separate overlay companion. The Performance page shows the game's own frame rate (not the headset's refresh rate when frames are reprojected), 1% lows from real frame times, GPU time percentiles, and the share of reprojected, dropped, and mispresented frames. A timed benchmark adds these for its measured window. The tray itself still never loads SteamVR. Not yet confirmed in a headset.

### Fixed
- **Exit no longer hangs while the session helper is running.** The tray and its normal-user session helper deadlocked on every request. The pipe between them has no buffer, and both ends wrote a UTF-8 byte-order mark the moment they opened it, before reading, so each waited for the other forever. A 1-second timeout could not stop that wait because the tray opened the pipe in blocking mode. Exit sends the helper a quit request on the window thread, so with a helper running (normal for an elevated tray) Exit stopped after "Application shutting down." and the tray had to be ended in Task Manager. The same deadlock blocked the helper's startup check and, from v1.1.37 through v1.2.0-beta.1, meant helper launches could not complete and used the fallback launch instead. Both ends now send plain UTF-8 complete lines, and every connect, write and read has a working time limit. Reproduced and fixed with the real helper and client in automated tests; not yet confirmed in the running app (HW-031).
- **Every exit step now has a time limit.** If a cleanup step still runs past its limit (15 to 45 seconds, depending on the step), the log names the stuck step and the tray process ends, so Exit always completes. The profile, CPU/GPU-level and HDR restores run before that, and the next start takes over the single-instance lock as after a crash. Steps that take longer than 3 seconds are logged.
- Editing Global defaults while a game with a personal profile is running no longer pushes the global SS / ASW / FOV over the profile's values; they are saved and applied when the game exits, as the global baseline already did.
- PCVR Ready no longer lists "Apply GPU presets" while Air Link Stability (Workaround) is selected, so **Fix all** cannot replace the workaround with the GPU-recommended Link preset.
- Reading the Link registry now recognizes `HEVC=0` and `NumSlices=5` instead of showing them as Default.
- **Opening the tray window again no longer creates another copy of it.** Clicking or double-clicking the tray icon, or starting the app again, while the window was still opening (for example right after logon) built a second main window and left the first one hidden in the background; one installed tray had ten of them. The tray now keeps exactly one main window, and one of each settings window, and brings the existing one forward. Only one tray runs per PC, and it now also starts after a previous tray crashed while holding its single-instance lock.
- **Switching from Steam Link to Air Link no longer drops the new Air Link session.** A SteamVR left over from the Steam Link session (still closing when Air Link connected) was treated as SteamVR over Air Link, and its exit stopped OVRService. Only a SteamVR started during the current Meta Link stream counts now, and the restart also requires PreventDashLaunch to actually be set and Steam Link not to own the session. Not yet confirmed on hardware.
- **A SteamVR that is still starting is never stopped or started a second time.** Starting SteamVR from the tray, a hotkey, voice or the automatic start on a Meta Link connect used to stop any SteamVR that was not fully up yet — including one Steam Link or you had just started. After a SteamVR exit restart, a SteamVR you or Steam start again is left running.
- SteamVR running on the PC without a headset stream no longer counts as a PCVR session: no automatic headset ADB (for example a Quest on a charging cable), no overlay closing, no "Connected" announcement, no audio switch and no "PCVR session ended" toast. When Air Link drops and SteamVR keeps running, the Air Link session now ends instead of being announced as a new connection.
- The automatic "apply preferred OpenXR runtime" (at tray start and when ADB sees the headset) no longer switches OpenXR away from the runtime a live session is using, such as SteamVR during Steam Link.
- Restarting OVRService after the PC wakes from sleep no longer starts a service that was stopped.
- Starting SteamVR through the normal-user session helper: the helper serves several requests at once and gets more time, SteamVR is never started twice, and a start that needed the fallback is shown as a success with a warning instead of an error. Requests to the helper only complete with the deadlock fix above; SteamVR, URL and game launches from an elevated tray now go through the helper as the normal user, as designed. Not yet confirmed on hardware (HW-028). The notification no longer repeats itself and mentions the OVRService restart only when it applies (Meta Link streaming with Dash blocked).
- Support bundles include `persistent-overrides.txt`: the Meta Link encoder settings stored on this PC and the headset debug properties the tray still owns, which stay in effect with the tray closed, with how each can affect the picture.
- **SteamVR exit handling no longer fights Steam Link, Air Link or SteamVR itself.** With PreventDashLaunch, the tray stops OVRService for 10 seconds only when SteamVR exits while a Meta Link / Air Link stream is still running under it, which is the black-screen case the feature exists for. Ending a Steam Link session, or quitting SteamVR without a Meta stream, no longer stops OVRService. After a recovery, SteamVR you start during a live stream is left running; a SteamVR that keeps reappearing is stopped at most twice, then the tray stops intervening and says so. At most two automatic recoveries run in 10 minutes. The tray's own stops are never mistaken for a SteamVR exit. Before, one Steam Link → Air Link evening produced three OVRService stops, 38 SteamVR process stops, and ended a working Air Link session. Not yet confirmed on hardware.
- Exiting the tray during that 10-second hold left OVRService stopped. The exit now waits (at most 20 seconds) for the service to start again, and the log says if it could not. A recovery never starts a service that was already stopped, and Start / Stop / Restart / recovery no longer overlap: a second request while one runs answers "skipped".
- A change in Meta's DeviceCache during a Steam Link session (for example plugging in a charging cable) no longer counts as a new connection, and each PCVR session is announced once. A switch between Steam Link and Air Link without a gap is logged as a provider change.
- **Audio follows the streaming provider.** Steam Link uses Steam Streaming Speakers / Microphone, Meta Link uses Meta's headset audio, Virtual Desktop its own devices; when the provider is unclear, Windows audio is left alone. A VR device you chose is still used, unless it belongs to a different provider (Oculus Virtual Audio cannot carry Steam Link audio). Steam Link's and Virtual Desktop's devices are never saved as your desktop devices, and at the end the tray restores only what it changed and you did not change yourself. Not yet confirmed on hardware.
- Headset serial numbers no longer appear in `app.log`, the Log page, `session-trace.log` or support ZIPs, including inside status lines; each serial is replaced by the same short token for the whole run, so lines can still be matched. The Info page still shows the serial on this PC.
- Log lines from the session helper and from a second copy of the tray are labeled with that process, so the helper's exit is no longer read as the tray exiting.
- The overlay companion no longer starts SteamVR when it is not already running.
- Benchmark averages from frame times are now frames divided by time. Averaging per-frame FPS overstated uneven runs.
- Headset recognition no longer relies on the text "quest" appearing anywhere (it matched names such as "Conquest"), and a phone model containing "3S" is no longer treated as a Quest 3S. CPU/GPU levels are written only to a recognized Meta Quest.
- Monitor history points taken during a session but without a headset sample were labeled as runtime evidence; they are now labeled as PC live samples.
- Importing a copied `settings.json` (rather than an exported backup) replaced every setting with defaults and deleted all game profiles. Both file shapes now import their own content.
- Turning GPU level 7 off while the snapshot tracked only the experimental refresh rate left a false "restoration pending" warning that survived restarts.
- A fully rolled-back headset apply kept its snapshot, which blocked a different headset and caused a false recovery at the next start.
- **Import settings** treats the backup file as untrusted. Quest 3 GPU level 7, experimental 144/207 Hz refresh, and the experimental headset preferences in game profiles are turned off on import, so a shared backup cannot opt you into them. After import, a summary lists anything that can run commands or close processes automatically: headset ADB lines, Debug Tool CLI lines, profile commands, launch arguments, overlay process names closed on Link connect, and a disabled trusted-headset check. Nothing imported is removed.
- GPU level 7 messages and tooltips said firmware thermal management was unchanged. Meta's CPU and GPU levels page (updated 2026-11-12) says a pinned level overrides the one-level reduction Horizon OS applies under severe thermal throttling. The disclaimer, refusal text, tooltip, and wiki now say that. The CPU and GPU level boxes have tooltips describing the pin for the first time.
- Turning **Experimental refresh** off, or leaving its rate unselected, now restores the 144/207 Hz request this app wrote, on the next apply. Before, the request stayed until reboot. A standard rate chosen later was written outside the snapshot, which left a stale entry that later showed as a conflict. When the display dump disagrees with an experimental request, only the refresh property is rolled back. A GPU level 7 override owned by the thermal watch is left in place. The experimental refresh write now needs the firmware fingerprint, as GPU level 7 already does.
- GPU level 7 restoration could not remove the override when `debug.oculus.gpuLevel` was unset beforehand, which is the usual state. A thermal trip reported "restoration pending" and left level 7 active until reboot, while retrying over ADB every 20 seconds. Restoration now writes an empty value (`setprop debug.oculus.gpuLevel ''`, the same form Quest3-Pyrowave's restore uses) only when the current value is still the one this app wrote, and accepts it only when the readback is empty. A value changed by something else is left in place and reported as a conflict. Rolling back a failed apply uses the same clear. This has not been confirmed on a headset; if the clear does not verify, the existing reboot-required path still applies.
- The thermal watch now reads Android's numeric overall thermal status (`Thermal Status: 3` or higher, meaning severe or worse) from `dumpsys thermalservice`. The previous word match could not fire, because AOSP prints that status as a number.
- Restored property values are no longer passed to the headset shell unchecked. An apply refuses to snapshot a current value that `setprop` could not restore safely, and a recovery file entry with an unexpected property name or value is treated as corrupt, so nothing is written.
- An unreadable or locked thermal latch file now blocks automatic GPU level 7 reapplication instead of throwing during application startup.
- The updater's download step refused every beta installer. The check chose `MetaQuestTrayTool-Setup-1.2.0-beta.1.exe` for a `v1.2.0-beta.1` tag, but the download step only trusted `MetaQuestTrayTool-Setup-1.2.0.exe`, so a beta update stopped with "Installer metadata is not a trusted GitHub release asset". The download step now expects the name the release workflow publishes for that tag, and the URL must be this repository's release-download path for that tag and file, with no port or query. This affected unreleased builds after v1.2.0-beta.1 only.
- The Headset page's collapsed **Experimental headset rendering** section is now **Advanced & Experimental Options**, with a description of what it holds (Quest Pro local dimming, subsampled foveation, Quest 3 GPU level 7, and 144/207 Hz requests). WPF's default expander forced black text, so the header and the labels inside it were nearly invisible in Pure Black. A themed expander makes the whole header row clickable, keeps the chevron visible, and shows hover, pressed, keyboard focus, and disabled states in Pure Black, Dark, and Light. Nothing inside it is enabled automatically.
- Scroll bars follow the theme instead of the light Windows style.
- Long check box labels wrap instead of running past the window edge. One example is the NO_UPDATES option on Service & Startup at the minimum window width. The box stays aligned with the first line.
- Controls that ran past the right edge at the default or minimum window width now wrap: the Headset GPU level box, FFR row, and apply/proximity/guardian buttons; the Service & Startup OVRService and CoreChannel rows; the Game Settings apply row; the Advanced update description; and the Capture FPS label.
- The update checker follows GitHub's latest release when the tag keeps a beta suffix, such as `v1.2.0-beta.1`. It selects `MetaQuestTrayTool-Setup-1.2.0-beta.1.exe`, says the update is a beta before asking, and does not offer an older version. The checker already published in v1.1.37 and in the v1.2.0-beta.1 installer does not include this fix. v1.1.37 accepts only a tag shaped exactly like `v1.1.37` and looks for `MetaQuestTrayTool-Setup-1.2.0.exe`, so that install cannot download `v1.2.0-beta.1` by itself.

### Known issues
- On Meta Horizon Link 210.0.0.99.541, `OculusDebugToolCLI.exe` exits with code `0xC0000409` when the tray applies super sampling, ASW or FOV, and the tray reports "OculusDebugToolCLI failed". Those runtime values are then not applied. The same failure appears with v1.2.0-beta.1, so it comes from that Meta build, not from this release. Quest Link registry settings (bitrate, codec, encode width and the rest) are not affected. During the owner's Air Link Stability test the CLI failed this way, so the preset's Link settings and the OVRService restart were applied, but its SS / ASW / FOV values were not.
- Builds earlier than 1.2.1 cannot read a `settings.json` that uses **H.264 (explicit)** or sliced encoding **On**. Choose another preset before installing an older version.
- Experimental Quest 3 GPU level 7, 144/207 Hz refresh and the SteamVR overlay companion stay opt-in and have not been accepted on hardware.
- Installers are not code-signed, so Windows SmartScreen may warn. The updater verifies the download against GitHub's SHA-256 digest.

### Verification
- Automated: Debug and Release builds with 0 warnings and 0 errors; the full test suite passes in both. The updater's v1.1.37 and v1.2.0-beta.1 rules are modeled by tests that accept this tag and installer name. The in-app update itself (REL-003 / HW-015) was not run end to end.
- Hardware: the Air Link Stability preset was applied, verified, restarted and read back on the owner's Quest 3 PC, and the owner reported Air Link without the earlier shaking (HW-030, partly). The exit fix was reproduced and confirmed in automated tests, not yet in the running app (HW-031). Other hardware requests remain open; see docs/TODO/19-TESTING-AND-HARDWARE-VALIDATION.md.

## [1.2.0-beta.1] - 2026-11-24

Latest public release for community testing. The version number stays a beta. **v1.1.37 remains available as the previous stable installer.** GitHub issue #27 is addressed in this build and stays open until the reporter confirms it. The updater shipped in v1.1.37 cannot install this beta-suffixed tag.

### Added
- Runtime headset capability reports, with Quest 3S kept distinct from Quest 3.
- Transactional ADB property snapshots in `%AppData%\MetaQuestTrayTool\headset-property-recovery.json`.
- Opt-in Quest 3 GPU level 7. Levels 0–4 are unchanged. Quest 3S is refused. A missing battery temperature refuses the write, as does a battery reading at or above 45 °C. While an override owned by this app is active, battery and thermal status are sampled on a bounded timer. The original GPU property is restored if the reading is missing, stale, unreachable, at the gate, or severe, and also when that watch is cancelled or the application exits. A watch replaced by a newer explicit apply does not restore the newer value. That 45 °C value is an application gate on battery temperature, not GPU junction temperature, and not an established universal hardware limit. Property readback is not a clock measurement. A completed restoration, a failed restoration, and an external change that this app did not write all block automatic reapplication until the Headset page applies it again. A failed restoration stays visible and is retried only while the failure is still an incomplete or unreadable restore.
- Opt-in Quest 3 refresh property requests for 144 Hz and 207 Hz. After readback, a display dump is parsed separately from the property. A dump that shows a different rate is restored. 240 Hz and `debug.oculus.forceDisplayScaling` are not written. Neither result is reported as OpenXR, streaming, or fresh-frame FPS.
- Performance page with a session monitor, pasted-log analysis labeled as pasted, an explicit headset sample labeled as runtime evidence, optional nvidia-smi PC samples, CSV and JSON export, and advisory bottleneck text. Unavailable measurements stay unavailable. Headset ADB for the monitor runs only while the page is open, monitoring is started, and a PCVR session is already active.
- Timed 30-second, 60-second, and five-minute PC benchmarks with a warm-up, cancel, history, and CSV/JSON export. A PC comparison runs only when the two sides name different values of a supported setting. Repeated samples of an unchanged workload are refused before anything is applied. ABBA order is baseline, candidate, candidate, baseline. Periodic samples still do not produce 1% lows. Refresh, bitrate, and GPU-level comparisons are not offered from the page. The page's PC GPU button does not record identical samples as a comparison. A comparison that needs a reconnect or SteamVR restart does not run unless it is authorized, and a SteamVR restart is still refused.
- A separate overlay process. It uses the unmodified OpenVR C# binding from ValveSoftware/openvr tag v2.5.1 and is not loaded into the tray. The pipe token is written to the companion's standard input. The pipe allows the current user only and is labeled medium integrity. An elevated tray starts that companion with the interactive Explorer token and does not fall back to an elevated process. A missing SteamVR library exits the companion and leaves the tray running. The companion asks OpenVR for mouse input and acknowledges a SteamVR quit event. Neither request has been accepted inside a headset. Controller interaction is not claimed.
- Provider classification for Meta Link, SteamVR, Steam Link, Virtual Desktop, ALVR, and Quest3-Pyrowave. ALVR library code can update an existing preferred FPS, an existing ConstantMbps number, and an existing resolution leaf while the caller says the server is stopped, and can restore the adjacent backup. It does not switch variants, invent an HTTP API, or edit a running server. No page calls that editor yet. Pyrowave session files are not edited. A dashboard SetValues body can be built for bitrate, chroma, wavelet, and resolution from tools/quest3/control.py at 1b529ef. A post is refused unless the supplied session JSON contains `session_settings.video.pyrowave` as an object, and a body that asks for RestartSteamvr or UpdateClientList is refused. No page posts that body. Wired mode, automatic bitrate, and refresh writes remain unavailable.
- Game profiles can apply opted-in GPU level 7 when the named provider is already active, the trusted headset matches, and the current GPU level is not already 7. That profile restores the value it applied when the game exits. A level 7 that was already present is left in place and is not restored on exit. Experimental refresh, named ALVR or Pyrowave presets, and auto-switch are not applied. No streaming provider is launched. ALVR, Pyrowave, and Steam Link sessions do not authorize the write.
- A redacted `performance-diagnostics.txt` entry in the support ZIP.
- Custom notification windows for startup and the existing tray notices. Modern windows are on by default for a missing preference. The window has the application icon, a severity label, a dismiss button, and action buttons. Pure Black, Dark, and Light use different surfaces. Transparency stays readable and turns opaque in high contrast or when the preference is off.
- A quick-control flyout on the tray menu. Its Exit action uses the same shutdown path as the other Exit commands.

### Fixed
- Startup still showed the standard Windows balloon, “Running in the notification area. Right-click the headset icon to open settings or Exit.” `TrayIconHost.Show` called `NotifyIcon.ShowBalloonTip` and never opened the custom window. That call is now only the logged fallback, used when modern windows are turned off or the window cannot be created. The same event does not show both.
- GitHub issue #27: Exit now closes the installed Meta Horizon Link client before stopping OVRService when “stop on exit” is enabled. The hotkey, voice command, tray menu, settings window, updater, and Windows session end all use that same exit. Stopping the service alone left `Client.exe` open. The option still leaves Link and OVRService running when it is off, and it does not stop SteamVR or the shared ADB server.
- An owned GPU level 7 override is restored when its thermal watch is cancelled, the application exits, or the process restarts with a pending lease. A cancelled watch no longer leaves the override applied with sampling stopped.
- A property snapshot saved and then cancelled before any write is removed, so a later apply is not blocked by a transaction that never wrote.
- GPU level 7 is refused when the firmware fingerprint was not read.
- The overlay companion is not started elevated from an elevated tray. The performance pipe no longer grants Administrators.
- Live performance sampling stops when the Performance page closes.
- A Pyrowave dashboard post is refused when the session is not identified as Pyrowave.
- Identical PC samples are not recorded as an A/B comparison. ABBA runs four legs in A-B-B-A order.
- A game profile does not restore a GPU level 7 override it did not apply.
- Setup closes `MetaQuestTrayTool.Overlay.exe` as well as the tray before replacing files.

### Verification limits
- Desktop notification check on 2026-11-24. The debug build was launched with `--no-elevate` because automatic elevation had opened a secure-desktop consent prompt. The visible startup window read “Ready for Virtual Reality” with Open Settings and Open Performance. Success, warning, and error windows, the quick-control flyout, and the Tray Tool notification preferences were also on screen. Pure Black, Dark, and Light surfaces were captured from that process. No Quest headset was used. An opaque system backdrop behind the rounded card was removed after the first capture showed a gray rectangle.
- Integration audit on 2026-11-24, starting at `399cddb`. Debug app build: 0 warnings. Release app build: 0 warnings. `dotnet build` of the solution with `-r win-x64` fails with NETSDK1134; the test project was built and tested instead. Release tests: 376 passed, 0 failed, 0 skipped. Line coverage 17.80% against an 8% floor. Local installer `dist/MetaQuestTrayTool-Setup-1.1.37.exe` is 75.6 MB and was not published. The public version was not changed. No physical Quest, ALVR, Pyrowave, or SteamVR session was measured.
- GPU level 7, 144 Hz, and 207 Hz still need hardware acceptance. See `docs/research/HARDWARE-ACCEPTANCE.md`.
- Experimental GPU level 7 and experimental 144/207 Hz stay off unless you opt in. The 45 °C value is an application battery-temperature gate, not GPU junction temperature and not a firmware limit.
- No page edits a running ALVR server or posts a Pyrowave dashboard request. Those provider paths are not a supported setup flow.
- The SteamVR overlay companion has not been accepted inside a headset. Controller interaction is not claimed.
- v1.2.0-beta.1 is the latest public download. v1.1.37 remains the previous stable installer. The beta designation stays in the version number.

## [1.1.37] - 2026-10-03

### Changed
- Headset ADB is on demand. The tray can sit idle without starting or polling ADB. A confirmed PCVR session (Air Link, wired Link, Steam Link / SteamVR, or Virtual Desktop) is what starts automatic discovery, wireless reconnect, and apply-on-connect. When that session ends, this app stops issuing ADB commands and leaves the shared ADB server running.
- Opening the tray menu, Status, Info, or Headset page no longer queries the headset. Use **Check ADB now** or an existing headset action when you want a one-time ADB read.
- Wireless auto-reconnect runs only during a live PCVR session. Pause ADB suppresses that automatic path. Resume allows the next session to use ADB and does not poll while idle.
- Automatic disconnect of phones, TVs, emulators, and other wireless ADB devices is retired. A saved `HeadsetOnlyWirelessAdb=true` is cleared on load. Quest commands still target only a classified, trusted headset.
- Installer updates still stop this app's packaged `adb.exe` so Setup can replace platform-tools. That path does not run `adb kill-server` against a shared server.

### Validation
- Local suite passes 231/231.

### Verification limits
- Coexistence with Android Studio, SideQuest, and other ADB clients still needs a check on a machine that has those tools and a Quest. The automated tests do not start or kill a developer ADB server.

## [1.1.36] - 2026-10-02

### Added
- Tray Tool can open or activate Meta Horizon Link once at startup. The option is off by default and uses the existing unelevated Meta client launch path. See #19.
- Quest Link encode width presets include 4128. Widths outside the preset list still apply.
- Quest Link video codec is a Default / H.264 / H.265 choice. H.265 writes the observed `HEVC=1` override. H.264 removes that override. No `HEVC=0` value is written.
- Quest Link sliced encoding is Default or Disabled (`NumSlices=1`, observed Off in ODT). Enabled is not offered.
- Tray Tool can temporarily turn Windows HDR off while the app is running and restore only the displays it changed. The option is off by default. A recovery snapshot is saved before the change.

### Validation
- Local suite passes 212/212.

### Verification limits
- H.264 is implemented by deleting `HEVC`. An explicit DWORD that forces H.264 was not observed, and a missing `HEVC` value still reads back as Default.
- Sliced encoding On has no observed registry value, so it cannot be forced.
- HDR uses the documented DisplayConfig advanced-color query/set APIs. Whether a given GPU driver treats advanced color as the Windows HDR toggle still needs a check on that machine.

## [1.1.35] - 2026-09-16

### Added
- Bounded session flight recorder logs Link fingerprint / ADB / mutating Link-ODT-OVRService-profile-audio-power edges only (not every poll) to `%AppData%\MetaQuestTrayTool\session-trace.log` and support ZIP, without writing Link state. Use this to timeline issue #12 freezes on a physical Quest 3.

### Fixed
- Startup Link auto-apply now skips the automatic Link registry write if the preflight read fails, avoiding a possible downgrade of unknown high ODT fixed bitrate or DBRMax values.

### Docs
- Recorded the issue #12 freeze call-path audit: no proven app-side compositor freeze; ADB reconnect can still re-apply globals during a live Meta Link session.
- Renamed the old issue #4 reproduction TODO to post-fix physical regression validation now that the tracked issue has shipped fixes.

### Validation
- Local suite passes 183/183.

### Verification limits
- Physical Quest 3 confirmation of the reported Meta Link freeze still needs hardware reproduction. This release ships diagnostics and the startup preflight skip; it does not claim the freeze is fixed.

## [1.1.34] - 2026-09-13

### Fixed
- Startup high-bitrate preservation now covers Dynamic Bitrate Max (`DBRMax`) as well as fixed Link bitrate, so a saved baseline from the old 500 Mbps preset range cannot silently downgrade an existing high DBR ceiling.

### Validation
- Local suite passes 168/168.

### Verification limits
- Physical Quest confirmation of the active Link stream bitrate and DBR ceiling still needs hardware validation; this release verifies startup merge behavior and saved-setting precedence with local regression coverage.

## [1.1.33] - 2026-09-12

### Fixed
- Performance samples start logcat at the headset's current timestamp without clearing its log buffer. VrRuntime and OVRPlugin metric lines no longer require FPS or VrApi text to be parsed.
- Stop & download waits for a new or changed recording to have matching size and timestamp across two reads, polling up to ten times at one-second intervals. If nothing stabilizes, it reports a retry instead of downloading an unchanged previous recording.
- Automatic Meta compatibility validation requires a successful Debug Tool read probe, readable component versions, and no registry/probe warnings. First detection remains pending, and explicit acknowledgement remains available.
- Quest Link bitrate controls now expose high presets through 960 Mbps, and startup preserves an existing fixed ODT bitrate above the old 500 Mbps preset ceiling instead of downgrading it to a stale saved cap.

### Validation
- Local suite passes 166/166.

### Verification limits
- Physical Quest recording finalization, current-firmware performance output, active Link stream bitrate adoption, and OVRService restart effects still need hardware validation.

## [1.1.32] - 2026-09-11

### Fixed
- **Read live registry** on the Quest Link page now stays read-only while it loads controls, so queued selection changes cannot save/apply settings or replace the read result with a non-Meta streamer skip message.
- Live operable Meta Link cache evidence now beats resident Virtual Desktop desktop processes, while stale/inoperable Meta cache records still leave Virtual Desktop / Steam Link guards in place.

## [1.1.31] - 2026-09-10

### Added
- Structured profile-apply results now report success, partial success, failed, skipped, and no-change outcomes instead of collapsing multi-system applies into one generic message.
- Headset ADB controls now include explicit **Start headset recording** / **Stop headset recording**, **Stop & download latest recording**, **Capture 10-second performance sample**, 30 Mbps and 40 Mbps capture bitrate presets, independent CPU and GPU levels 0-4, headset-aware refresh-rate choices, clearer Quest 2/Pro and Quest 3/3S texture labels, Dynamic vs Fixed foveation, and a collapsed **Experimental headset rendering** section for Quest Pro local dimming plus subsampled foveation.
- Added **Reset live ADB overrides** for documented texture, refresh, and capture defaults, with reboot guidance for CPU/GPU, foveation, chroma, local dimming, subsampled foveation, custom props, and other temporary values that do not have a proven safe clear.
- Added read-only Meta runtime compatibility checks that separate detected Meta runtime / Oculus Debug Tool versions from the validated baseline, keeping runtime-change warnings pending until the user runs the full check or acknowledges externally validated versions.
- Added **Export support ZIP** on the Info page with sanitized summary, settings counts, compatibility status, and recent logs. Successful export logs now avoid the full chosen output path.
- Added Dependabot, CodeQL, Cobertura coverage collection, and a conservative line-coverage floor for CI and release validation.

### Changed
- OpenXR switching now reads and writes the 64-bit and 32-bit HKLM registry views explicitly, clearing stale 32-bit ActiveRuntime values when the selected runtime has no matching 32-bit JSON and showing mixed-view diagnostics in reports.
- Headset UI labels now call out High Top FFR as legacy/VrApi behavior where OpenXR behaves as High, and Capture FPS as legacy/firmware-dependent until physical Quest validation confirms current support.
- Headset ADB command selection now prefers the trusted physical headset across USB and wireless transports, matching hardware identity before falling back to any ready recognized headset.
- ADB process launches now use `ProcessStartInfo.ArgumentList` for outer `adb.exe` tokens and async process waiting with timeout/cancellation cleanup.
- CI, Release, and installer build restores now use locked `win-x64` restore for normal validation instead of refreshing package lock evaluation.
- The Release workflow now installs a pinned Inno Setup 6.7.1 upstream installer and verifies its SHA-256 digest before running it.

### Security
- The in-app updater now stores downloads in a private random temp directory, revalidates installer size and SHA-256 immediately before launch, and holds the verified installer handle open while starting Setup so local replacement/tampering is blocked.
- Support ZIP export applies a second redaction pass for user-profile paths, IPv4/IPv6 endpoints, MAC/BSSID values, email-address-looking strings, labeled serial/fingerprint/SSID values, and long device-like tokens.

### Validation
- Local suite passes 145/145 after locked restore/build changes and the second-pass regressions.

### Verification limits
- Physical Quest headset behavior, active Link stream adoption, and OVRService restart effects remain unverified for this release; local source validation and hosted installer checksum verification are tracked separately from active-headset proof.

## [1.1.30] - 2026-09-10

### Fixed
- HotKeys configuration now resizes and scrolls, with a bounded binding list, so Add binding and the Action/Record editor remain reachable. Added guidance for assigning Exit without introducing a default quit shortcut.
- Meta device-cache selection prioritizes live Link evidence over newer idle or weak headset entries. This prevents those entries from incorrectly routing SteamVR-over-Link through the non-Meta registry-write guard.

### Changed
- Quest Link skips identify the detected streamer and log the session state and requested settings.
- Updated hotkey instructions and documented the reproduced detection defect and its verification limits.

### Validation
- Ten new regression cases since v1.1.29; full suite passes 106/106. Release build has zero warnings/errors.
- Original-layout checks failed both new layout cases; the original cache-selection algorithm failed three detection cases. All pass with the repairs.

### Verification limits
- The multi-headset detection defect is reproduced with synthetic cache records. Whether it explains the tester's ODT failure remains unconfirmed; physical headset verification is still open. Registry mappings and non-Meta session guards remain unchanged.

## [1.1.29] - 2026-09-08

### Fixed
- Quest Link sharpening now matches observed ODT DWORD values (Disabled=1, Normal=2, Quality=3); encode-width reads prefer ODT's current value over a stale legacy alias.
- Link applies verify every attempted registry write/deletion and report mismatches or access failures. Read live registry refreshes the controls without applying stale saved settings.
- Custom bitrate, width, supersampling and signed dynamic-bitrate offset values survive editor loading and unrelated edits.
- Separate horizontal/vertical FOV values survive JSON reload, including legacy migration. Profile/global editors expose both axes, reject non-finite input, and applying 1/1 explicitly restores the default multiplier.
- Performance HUD selections use explicit Meta CLI mappings instead of saved enum ordinals; App Render Timing, Compositor Timing and performance-headroom summary now select the intended modes.
- Wireless ADB connect/pair and Send text capture WPF input before background work, avoiding cross-thread control access failures.

### Changed
- Clarified **Start with Windows as Administrator (hands-free)** while preserving the separate current-session elevation command and assignable Exit action with no default shortcut.
- Marked unverified legacy capture/Mobile ASW behavior clearly; legacy Version HUD remains available with a display-verification qualification.

### Added
- Read-only Link registry snapshot script and detailed control audit covering 177 inputs / 260 declarative event bindings.
- 42 regression cases since v1.1.28; full suite passes 96/96.

### Verification limits
- Rebuilt service and installed ODT synchronized bitrate in both directions (500/450 Mbps). The tester-specific bitrate failure was not reproduced; OVRService restart and active-headset effects remain unverified. Registry read-back does not claim runtime application.

## [1.1.28] - 2026-09-04

### Added
- Added a bindable **Exit Meta Quest Tray Tool** action to HotKeys and custom voice-command phrases so users can quit the tray from VR without opening the tray menu.

### Fixed
- Quest Link presets and saved Link fields stay editable during Steam Link / SteamVR or Virtual Desktop sessions. Live Meta Link registry and ODT writes are still skipped under those streamers, but settings can now be saved for the next Meta Link / Air Link session.
- Custom Quest Link settings no longer visually fall back to the first preset when reopening the Quest Link page.

## [1.1.27] - 2026-09-03

### Fixed
- Headset announcements now show and honor explicit default-on categories for **HotKey action results**, **Voice command results**, and **Screenshot taken confirmations**. Screenshot success/failure speech no longer depends on the broader headset/ADB bucket, and HotKey/voice command result speech no longer depends on the generic important-action bucket.

## [1.1.26] - 2026-09-03

### Added
- Quest Link / Air Link mirror screenshots can now be captured through Meta's `OculusMirror.exe` from the tray **Screenshots** menu, the **Quest Link** page, voice phrases like “take link screenshot”, or a bindable hotkey action. This path requires an active Meta Link stream but does **not** require ADB.
- A new smart screenshot action prefers Quest Link mirror capture when Meta Link is actively streaming, then falls back to the trusted-headset ADB screenshot path. It is exposed from the tray **Screenshots** menu, the Headset / Quest Link / Tray Tool pages, voice phrases like “take screenshot”, and default hotkey **Ctrl+Shift+Num 8**.

### Changed
- Screenshot labels now distinguish **Quest Link mirror** from **Headset ADB** capture. ADB screenshots remain available from the Headset page/menu, voice phrases like “take headset screenshot”, and default hotkey **Ctrl+Shift+Num 9**.
- The tray menu now has dedicated **Screenshots** and **HotKeys / Voice** submenus, and the Tray Tool page surfaces voice/hotkey controls near headset announcements with screenshot phrases and a **Listen once** action.

## [1.1.25] - 2026-09-03

### Added
- Quest headset screenshots can be captured from tray → **Headset (ADB) → Take screenshot**, default hotkey **Ctrl+Shift+Num 9**, or voice phrases like “take screenshot” / “capture screenshot.” Captures use the trusted-headset ADB guard, save timestamped PNGs under `%AppData%\MetaQuestTrayTool\screenshots\`, show a tray result, and say **“Screenshot taken.”** in the headset when the announcement audio path is available.
- Advanced now includes **Repair stuck helper** and **Copy diagnostics** actions for hidden helper/process situations, and the Info dump includes main/helper PID details and settings/profile paths.
- Installer builds now emit a `MetaQuestTrayTool-Setup-<version>.exe.sha256.txt` sidecar, and the Release workflow verifies and uploads that checksum alongside the Setup.exe.

### Changed
- Status, Info, PCVR Ready, and tray menu refreshes now share a short-lived runtime snapshot instead of repeating the same SteamVR/OpenXR/OVRService/GPU probes.
- Tray menu status refresh and Headset trust-banner refresh now run expensive probes in the background so opening the menu or page stays responsive.
- ADB commands are serialized through one queue, including screenshot capture, so watcher/status/custom/headset actions cannot collide on `adb.exe`.
- High-churn Quest Link registry edits debounce settings writes and flush pending changes on exit.

### Fixed
- A stuck but verified same-exe session helper can now be repaired from the Advanced page without using Task Manager.
- Screenshot capture validates the PNG signature before reporting success and deletes corrupt output if ADB returned text/errors instead of image bytes.

## [1.1.24] - 2026-09-02

### Fixed
- Session-helper mode now skips the tray owner's shutdown cleanup, so quitting the helper cannot run normal tray exit work or save default settings over the user's configuration.
- Tray exit and startup cleanup now uses bounded helper pipe replies, a recorded helper owner, and same-exe child fallback; the helper also exits when its tray parent disappears, preventing an unresponsive helper from leaving the next launch stuck hidden.

## [1.1.23] - 2026-09-02

### Fixed
- Update cleanup now only terminates packaged `adb.exe` processes under this app's install folder, preserving external Android SDK / SideQuest / PATH ADB processes even when the bundled copy is unavailable.
- Developer command-line build instructions now use the locked `win-x64` restore + no-restore build/test flow that CI uses.
- Deleting all profiles now persists as an intentional empty profile list instead of restoring old profiles from backup on the next launch.
- Elevated URI fallback launches now use Explorer directly instead of `cmd /c start`, so Donate, VR Tools, and Steam URI fallbacks are not parsed as shell commands.
- Log redaction now covers `Wi-Fi` / `Wi‑Fi` SSID labels and quoted SSID values with spaces.
- VR Tools web links now require a valid absolute `http://` or `https://` URL instead of accepting any string that starts with `http`.
- Timer-driven SteamVR/session probes now dispose `Process` handles after `GetProcessesByName` checks, avoiding slow handle growth during long tray runs.
- `powercfg.exe` and `sc.exe` runners now read output asynchronously and honor timeouts instead of blocking indefinitely before the timeout check.
- Startup scheduled-task queries and updates now have bounded `schtasks.exe` waits and output reads.
- Failed library launches now keep the original launch error visible even if the armed-profile cleanup restore also fails.
- Wireless ADB host parsing now revalidates embedded ports and rejects host text that would split into extra ADB arguments.
- Restarting `OVRService` now preserves failed stop errors instead of reporting a misleading “already running” start result.
- Hotkey startup now only reports voice push-to-talk conflicts when voice push-to-talk is actually enabled and mapped.

## [1.1.22] - 2026-08-29

### Fixed
- Exiting the tray now requests the session helper to shut down, waits for it to exit, and safely terminates it if it remains stuck so a later launch is not blocked.

## [1.1.21] - 2026-08-29

### Added
- A manually runnable and weekly scheduled workflow to retain the five newest runs per workflow while skipping active runs.

### Fixed
- CI and release builds now restore the solution with the `win-x64` runtime before locked-mode build and test steps.

## [1.1.20] - 2026-08-29

### Fixed
- A stale session-helper process no longer blocks the tray after an unclean exit. A genuine second tray launch now displays the owning process ID and clear recovery instructions.
- Custom ADB commands now honor the trusted-headset requirement, and profile editing is transactional when cancelled.
- ODT / ADB failures now report timeouts and non-zero exit codes instead of false success.
- Audio and power watchers restore captured desktop state when disabled or stopped; PreventDashLaunch preserves the optional SteamVR-exit preference.
- Updates verify the exact GitHub installer asset, size, and published SHA-256 digest before launch.
- Installer cleanup no longer terminates unrelated ADB clients and removes this app's startup registrations on uninstall.

## [1.1.19] - 2026-08-28

### Added
- Expanded headset announcements with game/profile launch details, profile apply/restore outcomes, action/audio/headset/recovery results, and an opt-in experimental-result toggle.
- Experimental MSFS 2024 VR launch now prepares the selected PCVR path, supports configurable launch arguments and VR hotkeys, and verifies the target process window before sending input.

### Fixed
- Stale MSFS VR toggles are cancelled when another launch starts, and PCVR preparation failures no longer continue into game launch automation.
- Profile launches are blocked from replacing an already-active game profile, preventing a failed second launch from restoring the wrong global settings.
- Local profile executables must be relative `.exe` files inside the configured install directory; session-helper launch fields are encoded safely across the named pipe.
- Headset TTS reload and shutdown now retire synthesizers only after active playback releases them, and voice confirmations fall back when headset delivery is unavailable.
- OpenXR write failures are reported as failures in spoken action summaries.

## [1.1.18] - 2026-08-25

### Added
- Headset connect announcements wait for Link audio (~2.2s) and explain what happens next: **“Connected. Air Link. Now starting SteamVR.”** on PreventDash path, or **“Meta Horizon will load.”** when Dash is allowed.
- Duplicate “Please wait. Starting SteamVR.” is skipped when the connect line already covered auto-start.

### Fixed
- PCVR Ready / Status judge OpenXR against your **setup path** (PreventDash → SteamVR vs Meta Link / Dash), not a stale saved Meta preference — plus a **PCVR setup** chip on Status.

## [1.1.17] - 2026-08-25

### Added
- New neon VR headset icon and logo — larger, higher-contrast tray icon (16–256px) plus refreshed About dialog and settings sidebar branding. Master artwork lives in `assets/`; run `scripts/build-icons.ps1` to regenerate `App.ico`.

### Fixed
- Better crash diagnosis: log intentional exits (update, elevation handoff), exit codes, and fatal/unhandled background exceptions in `app.log`.

## [1.1.16] - 2026-08-25

### Fixed
- After a sudden power loss or forced restart, a half-written `settings.json` / `profiles.json` no longer silently resets everything — and re-checking options now actually saves again.
- Settings/profile writes flush to disk (write-through), keep `.bak` + `.bak2`, refuse to promote a truncated file over a healthy backup, auto-restore from backup when the primary looks corrupt/empty, and show a warning if a restore happened.

## [1.1.15] - 2026-08-25

### Fixed
- Headset TTS (“Speak status in headset”) works again when Audio has no VR playback device saved: announcements target Meta/Oculus Virtual Audio while Link/SteamVR is live, retry briefly after connect, and no longer log a false success when speech was skipped.
- Audio auto-switch no longer flaps desktop ↔ headset every ~10s when VR devices were unset (that loop also silenced announcements). Disconnect phrases speak before speakers are restored.

## [1.1.14] - 2026-08-23

### Added
- Tray **Headset (ADB)** menu: **VR headsets only** toggle (on = drop phone/TV wireless ADB; off = allow any device), plus **Pause ADB until I resume** / **Pause ADB for 2 hours** / **Resume** so other ADB gadgets work without quitting the tray.

### Fixed
- Timed ADB pause now restarts the watcher when it expires (reading pause status no longer clears the flag without SyncWatch).
- Tray menu sync no longer fires spurious save/balloon events when opening Headset checks.
- Tray tooltip refreshes when ADB pause ends; in-flight polls and manual wireless connect no longer sweep phones/TVs while ADB is paused.

## [1.1.13] - 2026-08-15

### Added
- Headset announcements cover the waits: **“Please wait. Starting SteamVR.”** when Link connects, and **“SteamVR closed. Stopping Meta service for 10 seconds.”** spoken in the Quest **before** OVRService stops (the old exit line ran after audio had already left the headset).

## [1.1.12] - 2026-08-15

### Fixed
- v1.1.11 could crash or hang as soon as it started (session helper `CreateProcessWithTokenW` used a bad STARTUPINFO layout). The settings window and tray menu open again. Starting the helper no longer blocks the UI or launches a second copy via Explorer.

## [1.1.11] - 2026-08-15

### Fixed
- Air Link no longer shows as Steam Link when leftover SteamVR processes are on the PC. A live DeviceCache Link stream wins, and PreventDash relaunches SteamVR so it attaches to this connect.
- Exiting SteamVR fully **stops** OVRService, holds it down **at least 10 seconds** so Link drops to Quest Home, then starts it again (a quick restart kept Link up and bounced SteamVR).
- SteamVR, Steam games, Horizon Link, Debug Tool, and other user launches go through a same-exe **session helper** (normal user). If Steam is already running as Administrator, SteamVR / steam:// skip the helper so they match that Steam instance.

### Added
- Headset announcements have a **spoken voice** picker. Auto prefers an English female Windows TTS voice; pick any installed voice. Voice-command confirmations use the same choice.

## [1.1.10] - 2026-08-15

### Added
- Start SteamVR from the tray, Status, Service, Quest Link, **Ctrl+Shift+Num 0**, and voice (“start steam v r” / “launch steam v r”) without PreventDashLaunch. The headset speaks “Starting SteamVR.”

## [1.1.9] - 2026-08-15

### Fixed
- PreventDashLaunch notices Air Link / Quest Link within seconds and starts SteamVR (the delayed launch no longer cancels a real connect). When SteamVR exits, OVRService is held down so Link drops and Quest Home can return.
- Auto SteamVR no longer bounces back during that OVR drop: keep the idle latch while the service is down, require several idle polls, and cancel the restart if the tray exits.
- EnumHmd, ADB, and OVRService waits no longer freeze the UI. Hung `adb.exe` is killed after a timeout.
- The in-app updater stops the headset ADB watcher, waits until `adb.exe` is gone, then starts Setup.
- Library Launch keeps the game profile armed until that process exits (Steam spawn delay included).
- A corrupt `settings.json` is left on disk (try `.bak`) instead of being overwritten with defaults; saves are serialized under a lock.
- DeviceCache must report exact `connected` (not a `connect` substring). A fresh `RemoteDesktopCompanion` process no longer auto-starts SteamVR while the Quest is charging.

### Added
- Headset-only wireless ADB (on by default): drops phones/tablets that appear over the network; uncheck on the Headset page if you want other wireless ADB devices to stay connected. Quest tweaks still never run on non-headsets.

### Docs
- Quest Link vs Steam Link: full tweaks need Link / Air Link; Steam Link app is ADB-only for headset props; SteamVR over Link uses PreventDashLaunch (wiki + README + in-app hints).

## [1.1.8] - 2026-08-14

### Docs
- Note that SideQuest running on the headset can open a wireless ADB port for Connect / auto-reconnect.

### Fixed
- Status no longer shows Air Link / PCVR session Active while the Quest is off or charging (ignore leftover RemoteDesktopCompanion; ignore sticky DeviceCache `alternate` / `isUsingAirLink` ghosts).

## [1.1.7] - 2026-08-14

### Added
- Changelog shown on GitHub Releases, in Setup before install, and in the in-app update prompt so you can review changes before updating.

## [1.1.6] - 2026-08-14

### Fixed
- Exiting SteamVR under PreventDashLaunch no longer leaves a black void: exit watch arms for manual SteamVR starts during Link, clears zombie `vrserver`, and holds OVRService stopped briefly so Air Link drops and Quest Home can return.

## [1.1.5] - 2026-08-14

### Fixed
- Zombie / invisible SteamVR (`vrserver` without compositor) is restarted instead of reporting “already running.”
- PreventDashLaunch auto-starts SteamVR on real Air Link connects (connection state, EnumHmd, `RemoteDesktopCompanion`) instead of waiting forever for headset audio.

## [1.1.4] - 2026-08-14

### Fixed
- Link audio alone no longer misclassifies Steam Link / Virtual Desktop as Meta Link.
- SteamVR-exit → OVR restart only arms from Dash→SteamVR (not unrelated SteamVR).
- Audio and power auto-switch gate on live PCVR streams.
- PreferPreventDashLaunch only latches after a successful registry write; settings import/reset reloads watchers; watchers dispose before OVR stop on exit.

### Docs
- Meta Quest setup URL corrected; headset announcements documented in voice/hotkeys guide.

## [1.1.3] - 2026-08-14

### Fixed
- False “Link session ended” toast after PC wake (resume quiet window + confirm polls).

### Docs
- User-guide wiki source and walkthrough video link.

## [1.1.2] - 2026-08-14

### Added
- Headset status announcements (optional TTS in the Quest).
- Expanded voice commands (recover PCVR, audio, OpenXR, overlays, GPU preset).

### Fixed
- Tighter Meta Link streaming detection before PreventDashLaunch auto-starts SteamVR.

## [1.1.1] - 2026-08-13

### Fixed
- OVRService Manual-at-boot handling improvements.

## [1.1.0] - 2026-08-13

### Added
- PreventDashLaunch → SteamVR over Link workflow (registry only; no Meta process killing).
- Optional CoreChannel (`LIVE` / `PublicTest` / `NO_UPDATES`).
- Restart OVRService when SteamVR exits (return toward Quest Home without Dash).

[Unreleased]: https://github.com/Eliminater74/MetaQuestTrayTool/compare/v1.2.0-beta.1...HEAD
[1.2.0-beta.1]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.2.0-beta.1
[1.1.37]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.37
[1.1.36]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.36
[1.1.35]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.35
[1.1.34]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.34
[1.1.33]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.33
[1.1.32]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.32
[1.1.31]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.31
[1.1.30]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.30
[1.1.29]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.29
[1.1.28]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.28
[1.1.27]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.27
[1.1.26]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.26
[1.1.25]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.25
[1.1.24]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.24
[1.1.23]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.23
[1.1.22]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.22
[1.1.21]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.21
[1.1.20]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.20
[1.1.19]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.19
[1.1.18]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.18
[1.1.17]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.17
[1.1.16]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.16
[1.1.15]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.15
[1.1.14]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.14
[1.1.13]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.13
[1.1.12]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.12
[1.1.11]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.11
[1.1.10]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.10
[1.1.9]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.9
[1.1.8]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.8
[1.1.7]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.7
[1.1.6]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.6
[1.1.5]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.5
[1.1.4]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.4
[1.1.3]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.3
[1.1.2]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.2
[1.1.1]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.1
[1.1.0]: https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.1.0
