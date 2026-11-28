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
