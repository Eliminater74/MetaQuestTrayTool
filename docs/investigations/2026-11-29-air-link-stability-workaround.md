# Air Link Stability (Workaround) preset

Date: 2026-11-29. Tracking: ENC-006 (implementation), HW-030 (hardware acceptance).

## Background (reported, not reproduced here)

- **System:** Meta Quest 3, Meta Horizon Link 210.0.0.99.541, NVIDIA driver 621.40, Air Link.
- **Symptom:** severe shaking and juddering under Air Link. Steam Link on the same system stayed smooth.
- **Recovery that worked on that system:** fully exit Meta Quest Tray Tool, open Oculus Debug Tool (ODT) as administrator, apply the known-good encoding settings, restart OVRService, reconnect Air Link. The shaking stopped. Applying the tray's previous global configuration (Balanced) brought it back; repeating the recovery removed it again.
- **Not established:** which individual setting matters, and whether any one of them caused the original shaking. Nothing here shows that Meta Quest Tray Tool caused the original shaking. The preset is a tested combined configuration, not a diagnosed fix.

## Observed registry state

After the known-good state was restored with elevated ODT, `HKCU\Software\Oculus\RemoteHeadset` was read once, read-only, from this session (DWORD values only; subkeys such as Air Link pairing data were not opened):

| Value | DWORD | ODT setting it corresponds to |
| --- | --- | --- |
| `EncodeWidth` | 2912 | Encode Resolution Width 2912 |
| `EncodeResolutionWidth` | 2912 | Legacy alias, same width |
| `HEVC` | **0** | Video Codec H.264 |
| `NumSlices` | **5** | Sliced Encoding On |
| `DistortionCurve` | 0 | Distortion Curvature Low |
| `DBR` | 1 | Dynamic Bitrate Enabled |
| `DBRMax` | 150 | Dynamic Bitrate Max 150 |
| `LinkSharpeningEnabled` | 2 | Link Sharpening Normal |
| `BitrateMbps`, `DBROffsetMbps`, `MobileASWMode`, `LocalDimming` | absent | Encode Bitrate 0, offset 0, Local Dimming at its default |

`HEVC=0` and `NumSlices=5` are values this tray had never written (it only wrote `HEVC=1`, `NumSlices=1`, or deleted them). They therefore came from ODT. The inferred mapping on this Meta version is **H.264 → `HEVC=0`** and **Sliced Encoding On → `NumSlices=5`**. Reopening ODT to confirm it displays these two values as H.264 and On was not repeated in this session; it is part of HW-030. Other Meta versions may differ.

Before this change the tray could not reproduce that state: its "H.264" deleted `HEVC` (which ODT shows as Default, leaving the codec to Meta), and it had no sliced-encoding On value.

## Why ODT changes appeared to revert

Confirmed from source, not by a timed reproduction:

- The tray writes its **saved** global Link settings, deleting every override they leave unset, at tray start (`ApplyLinkSettingsOnStart`, on by default), when ADB sees the headset (`ApplyGlobalWhenHeadsetConnects`), when a personal-profile game exits (`RestoreGlobalDefaults`), and on Recover PCVR.
- Balanced's saved Link settings are `BitrateMbps=200` and sharpening Normal, with everything else unset. Each of those events deleted `HEVC`, `NumSlices`, `DBR`, `DBRMax`, `DistortionCurve` and `EncodeWidth` and wrote `BitrateMbps=200`.
- So any ODT change that was not also saved in the tray was overwritten at the next of those events, however ODT was started. That explains the apparent reverts. It says nothing about the cause of the shaking.
- **Global defaults → Apply preset** saved the Link part of a global preset but did not write the registry; the next event above did. Choosing a preset therefore showed no immediate registry change.

On elevation: the Link values are per-user (HKCU). An elevated process under the same Windows account writes the same hive as a non-elevated one, and the investigation of issue #4 saw non-elevated ODT persist `BitrateMbps`. The observation that non-elevated ODT changes reverted is consistent with the tray re-applying its baseline; whether non-elevated ODT itself failed to persist on this system was not tested. If a standard user elevates with a *different* administrator account, the elevated process sees that account's HKCU instead, so ODT and the tray must run under the same account.

## The preset

**Global defaults → Global preset → Air Link Stability (Workaround)**. Optional; it is listed after the existing presets, Balanced stays first, and nothing selects it automatically. No saved settings are migrated.

| Setting | Preset value | How the tray applies it | Persistence | Becomes effective |
| --- | --- | --- | --- | --- |
| Super Sampling | 1.0 | `OculusDebugToolCLI` | Runtime only; lost when OVRService restarts | Immediately; the tray re-applies after its restart, at tray start, and when a profiled game exits |
| ASW | Disabled (`AswMode.Off`) | `OculusDebugToolCLI` | Runtime only | As above |
| FOV horizontal / vertical | 1.00 / 1.00 | `OculusDebugToolCLI` | Runtime only | As above |
| OpenXR runtime | Meta / Oculus | Saved preference; HKLM `ActiveRuntime` switch at tray start (when enabled) and after a profiled game exits | Persistent; switching needs Administrator | Next OpenXR app |
| Video codec | H.264 explicit | `HEVC=0` | Persistent registry | Stream start (see below) |
| Sliced encoding | On | `NumSlices=5` | Persistent registry | Stream start |
| Encode width | 2912 | `EncodeWidth=2912`, `EncodeResolutionWidth=2912` | Persistent registry | Stream start |
| Dynamic bitrate | Enabled | `DBR=1` | Persistent registry | Stream start |
| Dynamic bitrate max | 150 Mbps | `DBRMax=150` | Persistent registry | Stream start |
| Encode bitrate override | 0 (automatic) | `BitrateMbps` deleted | Persistent registry | Stream start |
| Dynamic bitrate offset | 0 | `DBROffsetMbps` deleted | Persistent registry | Stream start |
| Distortion curvature | Low | `DistortionCurve=0` | Persistent registry | Stream start |
| Link sharpening | Normal | `LinkSharpeningEnabled=2` | Persistent registry | Stream start |
| Local dimming | Enabled | Not written | — | The known-good state had no `LocalDimming` value; the tray does not manage it (ODT labels it Quest Pro) |
| Mobile ASW | (not in the preset) | `MobileASWMode` deleted, as for every global apply | Persistent registry | Stream start |

**Restart and reconnect.** Which registry values need an Air Link reconnect and which need an OVRService restart has not been isolated per setting. The working recovery used both, so the preset offers both: an explicit OVRService restart, then the user reconnects Air Link. This is operational guidance, not a verified per-field requirement.

**Zero bitrate.** An encode bitrate override of 0 means automatic. The preset is built explicitly rather than through the catalog's `Global()` helper, whose bitrate parameter defaults to 200 Mbps. Settings load, startup preflight and profile overlay keep 0, and the global apply deletes `BitrateMbps`, which matches the known-good state.

## What applying it does

1. Shows the description, the tested-system tooltip and the persistent/runtime split, and asks for confirmation (default No).
2. Saves the global configuration (SS / ASW / FOV, Link settings, OpenXR preference).
3. Applies the runtime-only Debug Tool values, unless a personal profile is active or Steam Link / Virtual Desktop owns the session.
4. Writes the Link settings with global-defaults semantics and reads every write and deletion back. It reports success only on a full match; a mismatch lists the requested and observed values, and an access failure is reported as a failure.
5. If the read-back matched, offers **Restart OVRService now?** (default No). The offer appears only when no VR session of any kind is active, no personal profile is active, no other OVRService operation is running, and the tray is elevated; otherwise it explains why and leaves the service alone. **Restart OVRService…** in the same window offers the same guarded restart later.
6. After a restart, waits 3 s (operational settle time, not a Meta requirement), reads the registry back again against the saved settings, re-applies the runtime Debug Tool values, and tells the user to reconnect Air Link. A restart counts only when the service reported no failure, cancellation or skip and is running afterwards.

From then on every automatic path (tray start, headset connect, game exit, Recover PCVR) writes the newly saved globals, so the Balanced values do not return. PCVR Ready no longer marks GPU presets as "needs fixing" while the workaround is selected, so **Fix all** cannot replace it. To go back, choose another global preset.

Precedence is unchanged: a personal profile's Link overrides (bitrate, encode width, sharpening) still win while its game runs. During that time the preset saves only, and the game-exit restore writes the new globals. Global defaults edits no longer push their Debug Tool values over an active profile either, matching the existing global-baseline rule.

Steam Link and Virtual Desktop sessions never receive these Meta registry writes. The settings are saved for the next Meta Link / Air Link session.

The other global presets keep their existing behavior. Their Link settings are saved and written by the next global apply, with no immediate write and no restart offer.

## Code changes

- `LinkCodecMode.H264Explicit = 3` writes `HEVC=0`; `SlicedEncodingMode.Enabled = 2` writes `NumSlices=5`. Read-back maps `HEVC=0` to H.264 explicit and `NumSlices=5` to On; absent and unobserved values stay Default. The existing `H264` (delete) and `Disabled` (`NumSlices=1`) modes, their saved names and their numbers are unchanged. The Quest Link page, Link window and tray menu list the new modes.
- `ProfilePresetCatalog`: the preset, its tested Link values, and `IsAirLinkStabilityLink`.
- `GlobalPresetApplier`: the Link write decision (Steam Link isolation, profile precedence, failures), the OVRService restart guard, the restart success rule, and the persistence description.
- `LinkSettingsService.VerifyStored`: read-only comparison of the registry with saved settings, reusing the write rules.
- `App`: `ApplyGlobalPresetLink`, `AssessOvrServiceRestart`, `RestartOvrServiceAndVerifyGlobals`, with flight-recorder entries.
- `GlobalDefaultsWindow`: confirmation, status line, guarded **Restart OVRService…**, preset hover text, and the saved preset shown on open.
- `PcvrReadyService`, `PersistentOverrideReport`: recognize the workaround and the new modes.

## Limits

- No stream was measured: codec actually negotiated, slice count used, frame pacing.
- Whether OVRService rewrites RemoteHeadset values when it starts is unknown. The post-restart read-back reports it if it does.
- The `HEVC=0` and `NumSlices=5` mapping is from one Meta Horizon Link version.
- **Downgrade:** builds before this change do not know the saved names `H264Explicit` and `Enabled`. With them in `settings.json`, an older build fails to parse the file and falls back to its backups or defaults. Choose another global preset before installing an older build.

## Hardware result (2026-11-29)

On the owner's system (Meta Quest 3, RTX 4070 SUPER, NVIDIA 621.40, Meta Horizon Link 210.0.0.99.541, Windows 11 Insider Beta build 26320.10022), the development build applied the preset with a verified read-back, restarted OVRService, and read the registry back unchanged after the restart. The owner then reported that Air Link ran without the earlier shaking while the tray was running. The registry still held the expected values after the tray was force-closed.

Two observations from that run's log:

- `OculusDebugToolCLI` exited with `0xC0000409` on every apply that day, with this build and with v1.2.0-beta.1. So the preset's SS 1.0 / ASW off / FOV 1.0 were **not** applied by the tray during the successful test; the Link encoding settings and the OVRService restart were. That narrows the candidates to the registry values (and the restart), but does not isolate a single setting.
- The log shows no detected Air Link stream after the preset was applied, only Meta DeviceCache auto-connect / not-streaming states. The Air Link result therefore rests on the owner's report.

Details and the remaining HW-030 steps: [HARDWARE-ACCEPTANCE.md](../research/HARDWARE-ACCEPTANCE.md#hw-030-results).

## Validation

- `AirLinkStabilityPresetTests` (new) covers preset availability and values, application and persistence, the observed known-good registry state, zero bitrate, H.264 and sliced encoding, existing preset compatibility, the PCVR Ready guard, personal profile precedence, privilege and write failures, read-back mismatches, post-restart verification, restart safeguards, Steam Link / Virtual Desktop isolation, and serialization and migration. It uses an in-memory registry only.
- `LinkSettingsTests.HevcReadBackDistinguishesAbsentObservedZeroAndUnknownValues` replaces the earlier test that encoded "HEVC=0 was never observed".
- Full suite 970/970; Debug and Release builds with 0 warnings and 0 errors.
- Hardware acceptance: HW-030 in [19-TESTING-AND-HARDWARE-VALIDATION.md](../TODO/19-TESTING-AND-HARDWARE-VALIDATION.md) and [HARDWARE-ACCEPTANCE.md](../research/HARDWARE-ACCEPTANCE.md).
