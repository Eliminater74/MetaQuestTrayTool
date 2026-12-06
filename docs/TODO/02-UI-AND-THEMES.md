# 02 — UI and themes

Scope: WPF shell, pages, dialogs, theme resources (`App.xaml`, `Services/ThemeService.cs`), notification windows, tray menu renderer.

Design constraints: keep the OTT-style shell and the Pure Black / Dark / Light palettes. Use `DynamicResource App*Brush` keys; do not hardcode colors. Experimental features stay opt-in.

---

### UI-001 · Advanced & Experimental Options readable and discoverable
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED (in-app visual check at multiple DPI pending, see UI-005)
- **Category:** Theme defect
- **Description:** Headset page expander renamed from "Experimental headset rendering" to **Advanced & Experimental Options** with a description. A themed implicit `Expander` style makes the whole header row the toggle and keeps the chevron visible. Hover, pressed, keyboard-focus, and disabled states are distinct.
- **Motivation:** AUD-001; users could not find GPU level 7 in Pure Black.
- **Implementation:** `App.xaml` Expander style; `HeadsetPage.xaml` header.
- **Compatibility / safety:** No defaults changed; section starts collapsed; opt-in check boxes untouched.
- **Acceptance:** Header and inner labels ≥ 4.5:1 contrast in all three themes; chevron ≥ 3:1; header spans full width; collapsing hides only content.
- **Tests:** `ThemeResourceTests.ExpanderHeaderAndExpandedLabelsAreReadable`, `ExpanderHoverAndPressedStatesStayReadable`, `HeadsetAdvancedSectionIsDiscoverableAndStaysOptIn`.
- **Files:** `src/MetaQuestTrayTool/App.xaml`, `Views/Pages/HeadsetPage.xaml`
- **Commit:** `b744f3c`

### UI-002 · Themed scroll bars
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED
- **Description:** Implicit `ScrollBar` style plus `AppScrollThumbBrush` / `AppScrollThumbHoverBrush` in every palette.
- **Acceptance:** Thumb ≥ 3:1 against Background, Surface, Sidebar, and Field brushes in each theme; rendered thumb uses the theme brush; width ≤ 14 px.
- **Tests:** `ThemeResourceTests.ScrollBarsUseTheThemeInsteadOfTheLightSystemStyle`, `EveryThemedBrushUsedByXamlIsSetByEveryTheme`, `AppXamlDefaultsMatchThePureBlackPalette`.
- **Files:** `App.xaml`, `Services/ThemeService.cs`
- **Commit:** `b744f3c`

### UI-003 · Controls clipped at default or minimum window width
- **Priority / Status:** P2 · AUTOMATED TESTS PASSED
- **Description:** Headset (CPU/GPU, FFR, apply/proximity/guardian), Service & Startup (OVRService row, CoreChannel row, status text), Game Settings (apply row), Advanced (update text), Power Options (plan text), the Capture FPS label, and long check box labels (template change in `7171689`) now wrap.
- **Acceptance:** No interactive control or label extends past the content width at 658 px (default 980 px window) or 538 px (860 px minimum).
- **Tests:** `FixedWidthHeadsetLabelsWrapInsteadOfClipping`; the full-page scan is not yet a committed test (UI-006).
- **Commit:** `b744f3c`, `7171689`

### UI-004 · Remaining system-styled controls
- **Priority / Status:** P3 · PLANNED
- **Description:** The Voice Commands `Slider` and the `ScrollViewer` corner rectangle (visible only when both bars show) still use system colors. Default `ListBoxItem` selection uses the system highlight.
- **Implementation:** Implicit `Slider` style (track `AppBorderBrush`, thumb `AppAccentBrush`); ScrollViewer corner via an implicit ScrollViewer template or `ScrollViewer` resources; themed `ListBoxItem` template like `ThemedListViewItemStyle`.
- **Acceptance:** Contrast checks like UI-002; no change to GridView ScrollViewer style used by `ThemedListViewStyle`.
- **Tests:** Extend `ThemeResourceTests`.
- **Files:** `App.xaml`, `Views/VoiceCommandsWindow.xaml`

### UI-005 · In-app verification at DPI scaling and resize
- **Priority / Status:** P2 · PLANNED (manual) — not performed in Phase 2: the developer's installed tray was running and the single-instance guard (kept on purpose) blocks a second instance; scaling cannot be changed per process here. Use `METAQUESTTRAYTOOL_DATA_DIR` with the installed tray closed for a safe manual run (HW-009).
- **Description:** The app is `PerMonitorV2`. Verify every page at 100/125/150/200 % scaling, at the minimum window size, and after live theme switching, including the tray menu and the custom notification windows.
- **Hardware:** Windows PC only; a monitor that can run 150–200 %.
- **Acceptance:** Screenshots per theme and scale attached to the PR; no clipped text, unreadable states, or blank brushes.

### UI-006 · Committed layout-overflow regression test for all pages
- **Priority / Status:** P2 · READY FOR IMPLEMENTATION
- **Description:** Promote the audit's offscreen scan (parse each page XAML, convert `StaticResource` styles to `DynamicResource`, lay out at 658 and 538 px, report controls past the right edge) into a committed test.
- **Implementation note:** `StatusPage.xaml` uses `BasedOn="{StaticResource …}"` in local resources; load App resources into the parser context (e.g. merged dictionary injected into the root `Resources`) instead of string replacement.
- **Acceptance:** Test fails if any `Button`, `ComboBox`, `CheckBox`, `TextBox`, or non-templated `TextBlock` extends past the width on any page.
- **Files:** new `tests/MetaQuestTrayTool.Tests/PageLayoutTests.cs`

### UI-007 · Live theme switch coverage
- **Priority / Status:** P3 · PLANNED
- **Description:** `ThemeService.Apply` mutates brush colors in place. Confirm windows created before a switch (notification windows, Profiles, HotKeys) repaint, and that `ThemedToolStripRenderer` picks up `MenuPalette` after a switch.
- **Tests:** STA test that applies Black → Light → Dark to a resource dictionary and checks a rendered control's resolved brush each time.

### UI-008 · Disabled-state readability
- **Priority / Status:** P3 · PLANNED
- **Description:** Buttons, check boxes, and combo boxes use `Opacity 0.45` when disabled. On the Light theme, the accent button text at 45 % may drop below 3:1.
- **Acceptance:** Disabled text ≥ 3:1 against its background in all themes (WCAG does not require it; this is a readability goal).

### UI-009 · Capability-driven Headset page
- **Priority / Status:** P2 · IN PROGRESS (Phase 2: Rift notice, live CPU/GPU watch status, Quest-only pins enforced in code)
- **Description:** Show, disable, or label controls from the detected headset capability report instead of a fixed list: local dimming only for Quest Pro, level 7 only for Quest 3, a "requires PC-connected Rift" notice for Rift, and so on. Refresh options are already model-filtered.
- **Dependencies:** CAP-001, LEG-001.
- **Acceptance:** Unsupported controls are never enabled for a detected model; unknown models show device-default-only choices.

### UI-010 · Accessibility pass
- **Priority / Status:** P3 · PLANNED
- **Description:** `AutomationProperties.Name` for controls whose visible label is separate (combo boxes beside a label TextBlock), keyboard tab order on long pages, and focus visuals on custom-templated buttons.
- **Acceptance:** Narrator reads each Headset and Quest Link control with its label; every control reachable by Tab.

### UI-011 · Sidebar entries consistent and never partially visible
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED (installed-build visual check by the owner pending, see UI-005)
- **Category:** Regression (2026-12-06, local `experimental`)
- **Description:** The sidebar entries that open a companion window (Update Recovery Center, and the PCVR Game Library
  entry removed under UI-012) used `GhostButtonStyle` with their own margin, so they were sized, padded, aligned and
  hovered differently from the page entries. The sidebar's physical scrolling stopped at any pixel, so entries were
  drawn cut off at the top or bottom edge. Every entry now takes its padding, margin and corner radius from the shared
  `NavItemPadding`, `NavItemMargin` and `NavItemCornerRadius` resources (`NavButtonStyle` for pages,
  `NavActionButtonStyle` for companion windows, same metrics and hover). `WholeRowScrolling` snaps wheel, scroll bar and
  keyboard scrolling to whole entries, adds only the trailing space needed to reach the last entry, and does not draw an
  entry (opacity 0, not hit-testable, still keyboard-focusable) unless it is wholly inside the viewport.
- **Compatibility / safety:** The fixed footer (Donate, About, author, version) is unchanged and pinned by a markup and
  style snapshot. Page entry sizes are unchanged.
- **Acceptance:** At client heights from 560 to 1080 px, including fractional heights, every drawn entry is wholly
  inside the viewport after wheel scrolling, scroll-bar dragging, keyboard focus and resizing; all entries share height,
  width, left edge and text start; the footer does not move at any scroll position.
- **Tests:** `MainShellNavigationTests` (`FooterXamlIsExactlyTheApprovedFooterAndStaysOutsideTheScrollingNavigation`,
  `FooterButtonStylesAreUnchanged`, `EveryNavigationEntryUsesTheSharedNavigationStylesWithoutLocalOverrides`,
  `NavigationStylesShareEveryMetricAndTheSameHoverState`, `RenderedEntriesAreIdenticalInSizePositionAndTextAlignment`,
  `NoNavigationRowIsEverPartiallyVisibleWhileScrollingByWheel`, `ScrollBarDraggingHidesPartialRowsAndSnapsWhenReleased`,
  `KeyboardFocusBringsAHiddenRowFullyIntoView`, `ResizingKeepsWholeRowsAndTheFooterFixed`,
  `FooterKeepsItsRenderedLayoutAtEveryScrollPosition`). With whole-row scrolling disabled the wheel test fails on the
  original defect ("'VR Tools' is drawn while only partly visible"). Screenshots: `VisualEvidenceCaptureTests`.
- **Files:** `App.xaml`, `Views/MainShellWindow.xaml`, `Views/WholeRowLayout.cs`, `Views/WholeRowScrolling.cs`

### UI-012 · Original Steam & Meta library (Show Games) restored on the shared inventory
- **Priority / Status:** P0 · AUTOMATED TESTS PASSED (installed-build visual check by the owner pending; live launch
  stays under PFVR-024)
- **Category:** Regression (2026-12-06, local `experimental`)
- **Description:** The PCVR Game Library work (`d8446d5`) rewrote the original library window in place: the list no
  longer loaded cover art (only the selected game's), and Steam games whose manifest has no name showed as
  `appid_<number>`. A second sidebar entry opened the same window as "PCVR Game Library". The original window is back
  (cover art beside each game, name, "Steam · process" line, search, platform filter, Launch / Add selected / Cancel)
  with the shared library's favorites, recently played sort, profile association, automatic profile behavior and
  session history beneath the list. Names come from Steam's manifest, then SteamVR's app list, then the installation
  folder. Cover art comes from Steam's local library cache, Meta store assets or the game's icon, read off the UI
  thread; missing Steam covers are fetched only while no game session is active. Steam runtime components are not
  listed, and the headset library offers only verified SteamVR titles, Meta titles and custom entries. The process
  name (used by **Add selected**) comes from a bounded breadth-first walk (4 levels, 256 folders, no junctions) that
  skips crash reporters and installers; the window opens at 800 px (capped to the work area) so the list shows six
  whole games like the original 780×620 window.
- **Compatibility / safety:** Favorites, associations and history are keyed by provider identity (`steam:<id>`,
  `meta:<id>`), so corrected names keep them. One inventory (`PcvrGameLibrary`) serves the desktop window and the
  SteamVR dashboard. The sidebar entry was removed because it duplicated the window; the window opens from
  **Game Settings** and **Advanced**.
- **Profile box (2026-12-06, owner-approved):** The association list shows saved personal profiles only. The owner
  expected the profile editor's 19 built-in presets there (3 templates and 16 game presets); a read-only check found
  their 3 saved profiles intact. The box's tooltip now says what it lists and where the presets are, wraps inside the
  400 px tooltip style, and shows while the box is disabled.
- **Desktop Steam launch (restored 2026-12-06, owner-approved):** The original library launched any Steam game with
  `steam://run`; `d8446d5` limited Launch to verified SteamVR titles. A Steam title without a verified VR launch mode
  (`PcvrLaunchProviders.IsDesktopSteamTitle`) launches again with `steam://run/<id>`, through the same
  `SteamClientLaunch` checks as VR titles (Valve signature, unelevated same-user Steam peers, strictly unelevated
  start) instead of the original shell execute, which could start Steam elevated from an elevated tray. It is refused
  while a managed session or restoration is pending, re-reads Steam's VR list before dispatch, and is not a game
  session (no session profile, power plan or history).
- **Tests:** `LibraryWindowLayoutTests.ProfileBoxSaysItListsSavedProfilesAndWhereTheBuiltInPresetsAre`, `PcvrLaunchProviderTests` (desktop run request, VR titles never use it, revalidation, fail-closed
  client checks, canonical app IDs), `GameLibraryRegressionTests`, `LibraryWindowLayoutTests` (shipped XAML rendered with fixture art at
  720×581, 820×681, 820×761 and 1100×900; six whole games at the default size), `VisualEvidenceCaptureTests`
  (original `0c55a6f`, `76e26e1` and corrected renders).
- **Limitations:** Meta Horizon Link titles keep the name derived from their package name (for example
  "inc google earth vr"): Meta's local manifests carry no display name, and most executables carry no product name.
  Steam titles that SteamVR registers only as dashboard overlays (Touring Karts on the owner's PC) are labeled
  "SteamVR overlay" and are not offered in the headset.
- **Files:** `Services/SteamAppMetadata.cs`, `Services/SteamLibraryService.cs`, `Services/SteamVrLibraryManifest.cs`,
  `Services/PcvrLaunchProviders.cs`, `Services/SteamClientLaunch.cs`,
  `Services/LibraryArtworkService.cs`, `Services/GameLibraryPresentation.cs`, `Services/PcvrGameLibrary.cs`,
  `Views/LibraryPickerWindow.xaml(.cs)`, `Views/LibraryRow.cs`, `Views/ProfilesWindow.xaml.cs`

### UI-013 · Long tooltips wrap instead of being cut off
- **Priority / Status:** P1 · AUTOMATED TESTS PASSED (installed-build visual check by the owner pending)
- **Category:** Defect (since v1.0.10, found 2026-12-06)
- **Description:** The shared `ToolTip` style (App.xaml) limited tooltips to 380 px from v1.0.10 (`6734bf7`) and to
  400 px from `6b5ce38`, but neither WPF's default template nor the style's own template wrapped text. A tooltip longer
  than one line therefore showed only its first line, cut off at the right edge: 191 of the 250 text tooltips in v1.0.10
  and 317 of 387 on `experimental` on 2026-12-06. These included the Headset page's GPU-level safety notes and the
  sidebar footer's version details. The template's `ContentPresenter` now gives text a wrapping `TextBlock` style, as
  the `CheckBox` template already does (owner-approved 2026-12-06).
- **Compatibility / safety:** Colors, font, size, padding, border, corner radius and the 400 px maximum width are
  unchanged, and short tooltips keep their size. Tooltips whose content is an element keep that element's own
  settings. Only tooltip popups change: the sidebar, main window, Game Settings and library evidence images are
  pixel-identical to the previous candidate.
- **Acceptance:** Every literal string tooltip in the shipped XAML, plus the code-behind version and **Add selected**
  tooltips, lays out inside the panel in the shipped style.
- **Tests:** `TooltipWrappingTests` (`EveryShippedStringTooltipWrapsInsideTheTooltipPanel`, `CodeBehindTooltipsWrapToo`,
  `WrappingKeepsTheTooltipLookAndShortTipsCompact`). Without the wrapping style, the first two fail (317 of 387
  tooltips); against the v1.0.10 source, 191 of 250 fail. `LibraryWindowLayoutTests.ProfileBoxSaysItListsSavedProfilesAndWhereTheBuiltInPresetsAre`
  now lays the Profile box tooltip out in the shipped style. Screenshots:
  `VisualEvidenceCaptureTests.CaptureRepresentativeTooltips`.
- **Files:** `App.xaml`
