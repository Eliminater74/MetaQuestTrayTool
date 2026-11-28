# PureFusion VR — research sources

Research date for every row: **2026-11-28**. Repository facts were read through the GitHub and GitLab APIs (licence,
last push, archived flag, latest release); documentation facts from the pages themselves. Evidence classes:
**Official**, **Source**, **Researched**, **Community**, **Hypothesis** (see [README](README.md)). An open-source
project's existence does not mean its architecture can be reused without significant work.

## Valve and Steam

| Source | Version / activity | Licence | Verified | Class |
| --- | --- | --- | --- | --- |
| https://github.com/ValveSoftware/openvr (`headers/openvr.h`) | SDK v2.15.6 (2026-03-27) | BSD-3-Clause | `CreateDashboardOverlay`, `IsDashboardVisible`, `k_unMaxOverlayCount = 128`, `ComputeOverlayIntersection`, `VROverlayFlags_MultiCursor` (secondary laser, `cursorIndex` 0/1), `VROverlayInputMethod_Mouse` | Source |
| https://github.com/ValveSoftware/openvr/wiki/IVROverlay_Overview | wiki | — | Dashboard overlays add a dashboard tab; simulated mouse events reach the app | Official |
| https://partner.steamgames.com/steamdirect | page read 2026-11-28 | — | US$100 per product, recoupable after US$1,000 AGR; 15–30 day verification; 1–5 day review; 21-day wait; 2-week coming-soon page | Official |

## Meta

| Source | Version / activity | Licence | Verified | Class |
| --- | --- | --- | --- | --- |
| https://developers.meta.com/horizon/documentation/unity/os-openxr-vrapi/ | page read 2026-11-28 | — | OpenXR is the only supported API for new development; LibOVR remains only for PC VR apps targeting Rift hardware; VrApi ended 2022-08-31 | Official |
| https://developers.meta.com/horizon/resources/publish-upload-rift/ and "Create apps" / "Lifecycle of a VR app" (updated 2026-07 / 2026-10, per search) | — | — | "Link PC-VR Store (formerly Rift Store)"; new apps can target Link PC VR; review required; VRC.PC.* | Official (via search summary; pages not opened individually) |
| UploadVR reports on Meta's Unity/Unreal OpenXR integrations (2025-02 / 2025-03) | — | — | Meta now recommends engines' built-in OpenXR support | Researched |

## OpenXR

| Source | Version / activity | Licence | Verified | Class |
| --- | --- | --- | --- | --- |
| https://github.com/KhronosGroup/OpenXR-SDK-Source | push 2026-11-18 | Apache-2.0 | Loader and SDK active | Source |
| https://github.khronos.org/OpenXR-Inventory/runtime_extension_support.html | — | — | `XR_EXTX_overlay` listed for Monado (Windows, Linux, Android), PICO, Snapdragon Spaces | Researched (search summary of the inventory) |
| Phoronix (2020) and an EyeTrackVR overlay PR (2026-10) | — | — | Monado implements `XR_EXTX_overlay` as a service; SteamVR does not support it | Researched / Community |
| https://registry.khronos.org/OpenXR/ | — | — | Full specification page too large to fetch in this session; extension text not re-read | — |

## Open-source projects

| Project | Activity | Licence | Notes | Class |
| --- | --- | --- | --- | --- |
| https://github.com/elvissteinjr/DesktopPlus | v3.7, 2026-11-18 | GPL-3.0 | OpenVR desktop overlay | Source (API) |
| https://github.com/alvr-org/ALVR | push 2026-11-23; release v20.14.1 (2025-07-14) | MIT | SteamVR driver based | Source (API) / Researched |
| https://github.com/JMS1717/Quest3-Pyrowave | push 2026-10-09 | MIT | Research streaming project | Source (API) |
| https://gitlab.com/znixian/OpenOVR (OpenComposite) | activity 2026-11-22 | GPL-3.0+ | OpenVR → OpenXR | Source (API) |
| https://github.com/LibreVR/Revive | release 3.2.0 (2023-03-20), push 2024-02-18 | MIT (LICENSE file) | Low maintenance | Source (API) |
| https://github.com/BnuuySolutions/OculusKiller | **archived**, push 2025-11-27 | Unlicense | The tray's code comment cites the earlier DevOculus-Meta-Quest fork; the tray uses only the PreventDashLaunch registry value | Source (API) |
| https://gitlab.freedesktop.org/monado/monado | activity 2026-11-28 | BSL-1.0 core (REUSE; other permissive licences in parts) | OpenXR runtime | Source (API) |

## Windows and performance

| Source | Activity | Licence | Notes | Class |
| --- | --- | --- | --- | --- |
| https://github.com/GameTechDev/PresentMon | push 2026-11-23 | MIT | Frame-time capture for PFVR-009 | Source (API) |
| https://github.com/GPUOpen-LibrariesAndSDKs/AMF | push 2026-10-16 | MIT-style with codec patent notice | Encoder SDK | Source (LICENSE.txt) |
| https://github.com/intel/libvpl (oneapi-src/oneVPL redirects here) | push 2026-11-19 | MIT | Intel video processing | Source (API) |
| https://developer.nvidia.com/video-codec-sdk | — | Proprietary SDK licence | Not re-verified in this session | — |
| Windows Graphics Capture, DXGI Desktop Duplication, Direct3D, Windows audio endpoint documentation (learn.microsoft.com) | — | — | Not re-read in this session; facts stated in the plan are general platform knowledge to verify before design | Hypothesis until verified |
