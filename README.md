# Grawlix Utility

Grawlix Utility is a Windows desktop app for saving and restoring window layouts, opening webpages as Chrome app windows, and controlling microphone mute with a global Scroll Lock shortcut.

Press **Ctrl + Scroll Lock** to switch Windows playback and calls to active speakers without toggling the microphone. This works from the tray even when the microphone shortcut is disabled. The shortcut skips VB-Audio and Virtual Cable endpoints. Automatic headphone switching on unmute still follows your settings.

## Colors

Select **Pick screen color** from **Colors** or the tray menu. Optionally enable **Color picker** in **Hotkeys** for Ctrl + Alt + C. Move the pointer to inspect magnified pixels. Left-click or press Enter to copy the center pixel as HEX. Right-click or press Esc to cancel. Click an RGB or HEX value to copy it. The last 12 distinct colors are available until exit. Clicking a recent swatch copies its HEX value.

## Clipboard

On **Clipboard**, select **Keep history** and click **Apply**. Only new copies are captured. Enable **Paste popup** for **Ctrl + Alt + V** (customizable in **Hotkeys**). In another app, search, use the arrows and press Enter to paste or Esc to cancel. The selected plain text or bitmap replaces the Windows clipboard. The popup checks focus before sending Ctrl + V.

Double-click a row to copy it. Pin items to keep them through expiry or use **Create shortcut** to open a Text Expander draft for text up to 4,096 characters. Saving that shortcut makes it part of your settings and backups.

History stays in memory while running, including in the tray. Disabling history or exiting clears it, including pins. Clearing history leaves the Windows clipboard untouched. Unpinned items expire after an hour by default. History holds up to 100 items and 64 MiB of estimated data, with a limit of 262,144 characters per text item. If pins fill the limit, unpin or delete items to resume capture.

Enter excluded executable names separated by commas or semicolons. Exclusions also block the popup in those apps. Some apps copy secrets without marking them as private. Exclusions and Windows clipboard privacy flags cannot identify every secret. History is excluded from backups and importing preferences turns capture off.

## Hotkeys

Open **Hotkeys** to enable, disable or reassign global actions. Pick modifiers and a key, then click **Apply**. The defaults are Scroll Lock for microphone mute, Ctrl + Scroll Lock for speakers, Ctrl + Space for Quick Insert and Ctrl + Alt + G for showing Grawlix. Quick Insert and Show Grawlix are opt-in. **Restore default keys** keeps the saved enable switches and takes effect on **Apply**.

Use Ctrl or Alt with letters, digits and Space. F1–F11 and Scroll Lock can be used alone. Duplicate enabled combinations are rejected. Standard shortcuts are registered through Windows. Scroll Lock combinations use the existing keyboard hook to preserve the microphone indicator, so conflicts with other keyboard hooks may not be detected. The microphone action requires active controls on the Microphone tab. All assignments are included in backups.

## Text Expander

1. Open **Text Expander**, check **Enable Text Expander** and click **Apply**.
2. Enter `email` as the shortcut name and your email address as the replacement. Click **Save shortcut**.
3. Type `%email` in another app. Grawlix skips its own windows so you can edit shortcuts.

Use **New folder** to organize shortcuts. Filter the list on the left or choose **All shortcuts**. To move a shortcut, select it, choose a **Folder** on the right and click **Save shortcut**. Removing a folder moves its shortcuts to **Unfiled**. All folders remain active regardless of the filter.

Shortcuts are case-sensitive. Use **Expand only after Space** if one shortcut starts with another. The space triggers the replacement and is consumed. Change the prefix or enter comma-separated process names such as `notepad.exe, chrome.exe` under excluded apps, then click **Apply**. Use `{date}` and `{time}` for the current local date and time.

The feature is off by default. It runs locally and uses simulated keyboard input without modifying the clipboard. Some applications, elevated windows and nonstandard editors may ignore this input or handle line breaks differently. Snippets are stored as plain text in the local settings and backup. Avoid passwords and other secrets. Detection of password fields is limited to standard Windows edit controls.

### Quick Insert

On the **Hotkeys** tab, check **Quick Insert**, choose a hotkey and click **Apply**. Quick Insert is off by default and works independently of automatic expansion. You can also enable it on the Text Expander tab. A registered shortcut takes precedence over application shortcuts such as IDE completion.

In another app, focus an editor and press **Ctrl + Space** (the default). Search shortcut names, folders or replacement text, including partial matches. Use **↑ / ↓** to select a result and **Enter**, **Tab** or a click to insert it. **Esc** returns to the editor without inserting. Clicking elsewhere dismisses the picker. Recent selections appear first for the current session.

The picker uses the Windows caret when available and otherwise opens near the mouse. It respects the excluded apps list and skips standard password edit controls. Custom editors may not expose password fields or individual caret positions. Windows can prevent insertion into elevated applications. Quick Insert uses the same simulated Unicode input as automatic expansion and leaves the clipboard unchanged.

## Requirements

- Windows 10 or Windows 11
- .NET 11 SDK to build and run from source
- Google Chrome for the Web Apps tab

## Run

```powershell
dotnet run --project GrawlixUtility.csproj
```

Microphone control runs inside Grawlix Utility. When upgrading, exit the previous Grawlix instance and any standalone MicToggle tray app before enabling the shortcut.

## Features

### Layouts

- Add `.exe`, `.bat`, `.cmd`, and `.lnk` applications, or drag them into the app.
- Organize applications into profiles.
- Save the positions and sizes of open application windows, then restore them later.
- Optionally close other windows before restoring a layout.

### Web Apps

- Select a Chrome executable and add webpage URLs or drop `.url` shortcuts.
- Run a webpage in a dedicated Chrome `--app` window.
- Page titles and favicons are fetched from sites and cached locally when available.

### Microphone

- Toggle microphone mute with Scroll Lock, the Microphone tab or the Grawlix tray menu.
- Controls Windows default and communications capture devices together.
- Lights the Scroll Lock LED when at least one default microphone is unmuted. This indicates mute state, not whether an app is recording.
- The tray badge is green when unmuted, red with a white bar when muted, and amber when the two defaults disagree. An amber exclamation mark flags a problem. No badge means the shortcut is disabled or no microphone is available.
- Re-detects devices after headset or microphone changes.

### If the microphone is silent

The LED and tray report Windows default endpoint mute state. A green badge cannot prove that a call app receives sound. Grawlix never opens a recording stream.

After a toggle, Grawlix checks the default device identities and mute flags again at approximately 150 ms, 650 ms and 2 seconds. It warns if a change fails, a device is replaced, or an unmuted input has zero level. A new press cancels previous checks. Verification never repeats an unmute. A 20-second refresh while enabled reconnects endpoint notifications after missed events or audio service restarts.

1. While the issue is happening, select **Save microphone diagnostics** from the tray menu before toggling again. This logs the displayed status and freshly queried mute flags, input levels and default role mapping without changing settings. Check the Microphone tab for a warning and the names of both Windows defaults. Use **Reconnect microphone controls** in the tray menu to refresh connections and clear the last warning without toggling mute.
2. Open **Sound settings** and check the Recording tab meter while speaking. If the meter moves, check the calling app's selected device, in-app mute, permissions and any virtual audio routing. If it stays flat, check the input level, hardware controls, USB connection and audio driver.
3. For an intermittent failure, note the time and check `%LOCALAPPDATA%\GrawlixUtility\microphone.log`. Failed verification warnings are timestamped and rotated at 64 KiB with one previous copy. No audio is stored.

### Settings

- Start Grawlix Utility when you sign in to Windows.
- For an earlier launch, enable **Start sooner at sign-in using Task Scheduler** under automatic startup. This replaces the regular startup entry with a task for your Windows account with no configured delay. Clear the option to restore regular startup. Turn off automatic startup before deleting the app to remove its registration.
- Enable the microphone shortcut automatically when Grawlix Utility opens.

## Data and settings

Profiles, webpage links, Chrome location, startup options, and window bounds are stored at:

`%LOCALAPPDATA%\GrawlixUtility\profiles.json`

On first launch, settings from `%LOCALAPPDATA%\PersistentWindows\profiles.json` are migrated to the Grawlix Utility folder. Favicon and page title caches are also stored under `%LOCALAPPDATA%\GrawlixUtility`.

## Backup and restore

Open **Settings → Backup and restore → Export backup** to save one JSON file with current preferences, profiles and window positions, Web2App links, Text Expander folders, shortcuts and Quick Insert settings. Save any edits in the shortcut editor first. The backup contains plain text, including replacement text and URLs. Keep it private.

Choose **Import backup** to review the counts and confirm a full replacement. Grawlix validates the file, saves a copy of the previous configuration under `%LOCALAPPDATA%\GrawlixUtility\before-import-*.json` and restarts. To undo an import, import that previous copy. If the current settings are unreadable, Grawlix preserves the damaged files instead.

Only import trusted files. Backups contain application paths and startup preferences. The scheduled startup task uses the local Grawlix executable. Application files, browser installations, Windows audio defaults, caches and logs are not bundled. On another computer, check the saved application paths before restoring a layout. The backup size limit is 32 MiB.

## Recovery and restore behavior

Settings are written atomically. After a replacement, the previous version is kept in `profiles.json.bak`. If the primary file cannot be read, Grawlix tries the backup and preserves the damaged file on the next save. If neither copy is usable, saving is disabled for that session. Restore a valid file and restart the app.

If the settings file changes outside Grawlix, the next conflicting save is refused. Restart Grawlix to load the external changes. Close the app before manually editing or replacing its settings.

Saving a layout keeps the previous positions of applications with no matching windows. Restore uses a snapshot of the selected profile. Close all requires a nonempty profile with accessible application files. It still requests closure of other visible windows, so save your work first.

Restores launch up to four entries concurrently and share a 12-second window detection timeout after launch. When several shortcuts share an executable, matching uses window titles and the number of saved windows. Indistinguishable windows can be assigned in desktop enumeration order.

Enabling the shortcut preserves current microphone mute states. If the defaults disagree, the first press mutes both. Disabling the shortcut or exiting restores the original Scroll Lock state and leaves microphone mute unchanged. The shortcut remains available while Grawlix is hidden in the tray.

Web metadata is refreshed on access after seven days. Title extraction reads up to 128 KiB and icons are limited to 512 KiB. Diagnostics use .NET Trace.

## Regression checks

Run `dotnet run --project Tests/GrawlixUtility.Tests.csproj` on Windows. The checks use temporary profiles and do not close or reposition desktop windows.

Append `--` followed by any of these flags.

- `--devices` checks the audio selectors against the current Windows defaults.
- `--audio` checks Core Audio notifications and reads microphone states without changing them.
- `--expander-smoke` registers, updates and disposes the Text Expander hooks with an empty shortcut list.
- `--quick-insert` briefly registers Ctrl + Alt + Shift + F10 in hidden test windows to verify dispatch, conflict handling and release. Run it when this hotkey is free.
- Run `--quick-editor` separately to open a disposable WPF editor and check search, focus restoration and Unicode insertion. Leave the test windows focused until they close.
- `--allocations` reports managed bytes allocated on the calling thread per operation, averaged over 50 iterations after five warmups. It uses a 4 KiB in-memory icon, 100 synthetic window matches and an unchanged settings file with 250 shortcuts. Compare runs with the same build configuration and runtime.

## Build

```powershell
dotnet build GrawlixUtility.csproj
```
