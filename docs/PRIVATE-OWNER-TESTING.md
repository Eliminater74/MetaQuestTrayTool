# Meta Quest Tray Tool private owner testing

This installer contains the current Experimental tray, its privileged bridge, the Update Recovery Center, and the PureFusion VR SteamVR dashboard with the shared Game Library and VR Desktop workspaces. The version in **About** includes a private build identifier. The installer is unsigned. Compare its SHA-256 against the companion checksum before running it.

## Install over your current copy

1. Keep the installer for the exact version you have now. If it is the published Experimental build, use the [original v1.3.0-experimental.1 release](https://github.com/Eliminater74/MetaQuestTrayTool/releases/tag/v1.3.0-experimental.1).
2. Finish any VR session and let game-profile restoration and recovery work finish. The tray can stay open while you start Setup.
3. Copy `%APPDATA%\MetaQuestTrayTool` to a dated backup outside the installation folder. It holds settings, profiles, library data, workspace layouts and the game power-plan journal. If you use a custom tray data directory, back up that directory instead. Back up `%LOCALAPPDATA%\MetaQuestTrayTool\recovery` separately if present. For a snapshot of the most recent settings, exit the tray before copying.
4. Run the private Setup with the same Windows account, install scope and directory as your current copy. Keep the existing all-users Program Files location if you use administrator features. The installer reuses the existing app identity and leaves the data directories in place.
5. Leave **Launch Meta Quest Tray Tool** selected to reopen the tray after Setup. Open **About** to confirm the private build identifier. Check that your update channel and settings are present.

Setup requests a graceful exit and waits for the tray and its companions to release their files. A running older build without the installer-specific shutdown path must have a verifiably safe saved state, including **Stop OVRService and close Meta Horizon Link when this app exits** being off. If Setup cannot establish a safe exit, follow the wizard's instruction and retry. Before exiting an older tray yourself, check that setting if you need Meta Horizon Link to stay running.

If Setup reports that the tray or a file is in use, close the matching app and retry. If the bundled ADB server remains locked, cancel Setup and try again after a normal Windows restart. Exit the tray again if it starts at sign-in. Avoid skipping a locked file because the tray and companions need to come from the same build.

## Use it in a normal VR session

- Start Steam and SteamVR in your normal Windows session. In the tray's main window, choose **Performance → Start PureFusion VR** or use the start button on **VR Desktop**. Open the SteamVR dashboard in your headset and select **PureFusion VR**. Open its **Performance** page for available telemetry.
- Open **Game Settings → Steam & Meta library** in the tray (the separate PCVR Game Library sidebar entry was merged into it) or **Game Library** in the headset. Check that every game shows its cover art and real name. Select an installed Steam title whose details show that it can launch, then select **Launch**. For a Meta title, use Meta Horizon Link to launch it. Some Steam titles need cached Steam VR launch information or the right active OpenXR runtime before Launch is available.
- To try an optional power plan, start the tray unelevated, turn off global automatic power switching in **Power Options**, and keep the PureFusion VR companion running. Edit a personal profile and set **Game session power plan**. Select the game in the PC library, choose the profile and **Ask before applying** or **Apply automatically**, then select **Save association**. New associations start at **Never apply**. When a session ends, the tray restores the prior plan when it can verify it is safe to do so. Leave the journal in place if restoration shows as pending.
- To see a window, open **Desktop** in the headset. On the PC, open **VR Desktop**, refresh **Windows**, select an eligible app and choose **Add Window**. Use an ordinary unelevated window. To try controller actions, select that panel on the PC, choose **Allow Controller**, and bring the chosen app to the foreground. Action support depends on the Windows control under the pointer.
- To use the keyboard, point at a writable non-password text field in the authorized window and open **Keyboard** in the headset. Focus or panel changes can revoke authorization. Select **View Only** on the PC to revoke it yourself.
- To build a workspace, enter a name, choose the available slots and select **Create Workspace**. Add up to four windows and monitors within the slot and resource limits. Choose a layout and capture quality and select **Save Layout**. Reopen sources with fresh consent after loading a saved layout.
- To see a monitor, refresh **Monitors**, choose the exact display, select **Add Monitor** and confirm the full-display prompt. Monitor panels are view only. Their contents can include notifications and other open apps.
- To stop capture, use **Hide All** to keep the panel layout or **Close All Panels** to remove the panels. Leaving or hiding the headset Desktop stops live viewing. **Stop PureFusion VR** on the PC also shuts down the dashboard companion.
- Open **Update Recovery Center** from the tray sidebar to review Meta Horizon Link diagnostics, history, and export a report. Release builds provide diagnostics and guidance. Live REC-001 repair and Debug-only rehearsal are unavailable.

SteamVR supplies its native OpenVR runtime DLL. Windows provides Windows Graphics Capture and Direct3D. The installer includes the tray and companion runtimes and their managed bindings. Desktop capture requires Windows 10 version 1903 or later, compatible Windows capture support and hardware Direct3D 11 on the SteamVR compositor's adapter. Protected windows, password fields and elevated target apps may be unavailable. The tray does not opt you into capture, controller input, or new game-profile automation.

Two generated-window capture checks failed in the qualification session and reproduced on an earlier build. Application-window colors and multi-window frame delivery need confirmation on the headset. The bundled .NET 8.0.34 runtime is Microsoft's final servicing patch for .NET 8, which reached end of support on November 10, 2026. [Microsoft .NET 8 releases](https://github.com/dotnet/core/blob/main/release-notes/8.0/README.md)

## Updates, diagnostics and rollback

Your selected update channel stays in effect. The updater compares the base release version and offers eligible public builds only when they are strictly newer. The older public v1.2.2 and the same-version public v1.3.0-experimental.1 are not offered over this candidate. A later eligible public build may be offered for your approval. To keep testing this build, decline that offer.

If something fails, note the last control you used and what the headset or tray showed. Open **Info → Export support ZIP** in the main window. For Meta update issues, export the Recovery Center report as well. If the tray cannot start, preserve `app.log` and any Setup log. Inno Setup can write an install log when launched with `/LOG`.

To go back, finish any active game-profile restoration, close the tray, and make a second copy of the current tray data and any Recovery Center journals. Uninstall the candidate in **Windows Settings → Apps → Installed apps**. Uninstall removes tracked app files and matching startup entries, and keeps the app data. If Windows requests a restart to remove locked files, complete the restart before reinstalling. A leftover install folder can contain files owned by an older Setup or files you placed there. Inspect it before using it again.

Reinstall the saved previous Setup in the same scope. Before first launch, restore the pre-upgrade data folder if the previous version cannot read candidate data or you want the exact pre-upgrade configuration. Keep the candidate-era backup separately. An older version may not understand new fields and may drop them when saving. Never discard a pending recovery journal to make a rollback proceed. Review **Service & Startup** after reinstalling if you previously used **Start with Windows**.

If Setup was interrupted, leave the data folder in place and finish any required restart. With the tray closed, rerun the same verified Setup in the same scope and directory to repair the payload. If that fails, follow the rollback above and keep the Setup log.
