# Fortnite Graphics Master Utility

**By EDMIRE from Admiration Studios**

A native Windows utility for switching Fortnite rendering modes, adjusting graphics quality, comparing edits, and restoring backups. Optional Windows and NVIDIA optimizations have a separate preview and undo workflow.

[Installer](https://github.com/EDMIRE2k/FortniteGraphicsMasterUtility/releases/download/v3.3.1/FortniteGraphicsMasterUtility-SETUP.exe) | [Standalone app](https://github.com/EDMIRE2k/FortniteGraphicsMasterUtility/releases/download/v3.3.1/FortniteGraphicsMasterUtility-STANDALONE.exe) | [9-second preview](Screenshots/graphics-utility.mp4) | [SHA-256 checksums](https://github.com/EDMIRE2k/FortniteGraphicsMasterUtility/releases/download/v3.3.1/SHA256SUMS.txt)

![Graphics view](Screenshots/app-preview.png)

## What's new in version 3.3.1

- **Dropdowns work across the entire field.** Click the text, empty space, or arrow to open presets, FPS limits, individual quality levels, and backup history.
- **Updates** checks for new stable releases and lets you update and restart the utility without visiting a download page.

## Graphics and recovery

- **Read Only** is now on Graphics, directly below the preset. Default cinematic and Photography automatically require it. The file is not changed until you select **Apply settings**.
- **Quality settings** has a searchable list of 15 controls. Search by name or INI key, show only changed fields, or use the undo arrow to reset a single value.
- **Changes** compares saved and pending values side by side. Switch to **INI text** to review or copy only the lines that will change.
- **File & recovery** lets you select an older backup. Restoring also backs up the current file first.
- **Appearance** includes Windows Glass, Mica, or Solid backgrounds, adjustable tint, six accent colors, light and dark themes, and two row sizes. Animations can be Normal, Snappy, or Off.

[Light theme](Screenshots/app-light.png) | [Quality settings](Screenshots/quality.png) | [Changes](Screenshots/changes.png) | [Appearance](Screenshots/appearance.png) | [Updates](Screenshots/updates.png)

## Quick start

1. Close Fortnite and open the utility. It looks for `%LOCALAPPDATA%\FortniteGame\Saved\Config\WindowsClient\GameUserSettings.ini`. If it is missing, launch Fortnite once or use **File & recovery > Choose file**.
2. Select **DirectX 12** or **Performance**, then pick a preset or edit individual settings. For the full cinematic effects use DirectX 12.
3. Check **Read Only** and review **Changes**. Read Only protects the entire file, so Fortnite also cannot save unrelated settings while locked.
4. Select **Apply settings**, then launch Fortnite. **Discard** reloads the saved values without writing anything.

### Updating the utility

Coming from 3.3.0 or earlier? Install 3.3.1 once or replace your standalone EXE. From then on, the utility checks [GitHub Releases](https://github.com/EDMIRE2k/FortniteGraphicsMasterUtility/releases) on launch and every 12 hours while open. You can turn off automatic checks in **Updates** and still use **Check for updates**. These checks do not send your INI, logs, or hardware details.

When **New** appears beside **Updates**, apply or discard pending graphics edits, then select **Update and restart**. The download starts only after confirmation. You can cancel during the download. The utility checks the file size, GitHub's SHA-256 digest, and the app's product and version before starting the update.

The installed app updates in its existing folder. The standalone app keeps its filename, saves the previous version alongside it with a `.previous` suffix, and needs a writable folder. Run the utility as a normal user. Updates leave game settings and backups alone. If an update fails, use **Release notes** to get the correct file manually.

### Checking a Fortnite update

Launch Fortnite after updating, close the game, then select **File & recovery > Check build**. The report reads the saved file, not pending edits. It checks for the 15 quality fields, Nanite, ray tracing and two renderer fields. For the standard configuration path it also reads up to 6 MiB from the beginning and end of the latest local `FortniteGame.log`. No logs are uploaded or copied into backups. A manually selected nonstandard file gets an INI-only check.

The last logged build may predate a new installation. Quality can vary by mode, and a session may predate your saved edits. A missing key or a different log value is a reason to review, not a command to change it. A `Cine` section is a named engine tier, not proof that every field supports numeric value 5.

### Frame rate and motion

Gameplay FPS targets range from 30 to 360 plus Unlimited (`FrameRateLimit=0.000000`). The utility leaves `FrontendFrameRateLimit`, resolution, upscaling, and frame generation alone. V-Sync may limit FPS to your display refresh rate. Test a cap in a match, not the lobby. [Epic's frame-rate guidance](https://www.epicgames.com/help/c-34254770/c-38015632/a17266354?lang=en-US).

**Competitive** sets view distance to 2, textures and anti-aliasing to 1, and other available quality tiers to 0. It turns off Nanite and ray tracing. It does not force Performance Mode, change the FPS cap, or modify Windows. Performance Mode still excludes full-renderer lighting fields. Lumen Fix excludes frame and motion edits.

## Native Windows interface

The Apply button, status and GPU warning stay visible while settings scroll. **Ctrl+F** opens quality search. **Esc** clears the search. Scrolling over a closed dropdown scrolls the page without changing the selected value.

Appearance preferences are stored separately from the game in `%LOCALAPPDATA%\FortniteGraphicsMasterUtility\appearance.json`. The app follows Windows transparency, contrast, and animation preferences. **Reset appearance** restores the app defaults without touching the game.

## Fortnite optimizer

![Fortnite optimizer](Screenshots/optimizer-preview.png)

The optimizer is optional. Close Fortnite, open **Fortnite optimizer**, choose options, and select **Scan**. Review the current and proposed values before selecting **Back up & optimize**. Windows may ask for administrator approval for this same app; no separate tools are opened or installed. Approve using the same Windows account.

| Option | Exact change | Default |
| --- | --- | --- |
| Windows power plan | Switch an active built-in Balanced or Power saver plan to an existing High Performance plan, on AC power only. Custom/advanced plans and unsupported systems are skipped. No plans are created or edited. | On |
| Pause Downloaded Maps Manager | Stop `MapsBroker` if running. Pauses offline map downloads; does not change its startup type. | On |
| Pause SysMain | Stop `SysMain` if running. May reduce preloading work but can slow app launches; does not change its startup type. | Off |
| NVIDIA maximum performance | Set Fortnite's **Power management mode** to **Prefer maximum performance**, public driver setting `0x1057EB71 = 1`. | On |
| NVIDIA texture filtering | Set Fortnite's **Texture filtering - Quality** to **High performance**, public driver setting `0x00CE2691 = 20`. Can reduce visual quality; support varies by renderer and driver. | Off |

NVIDIA changes use the installed driver's public NVAPI profile interface. These are the same profile settings shown by NVIDIA Profile Inspector, not a separate collection of hidden tweaks. Only a recognized, built-in Fortnite profile is eligible; global driver settings are not changed. Missing NVIDIA drivers, unavailable profiles, and unsupported options are reported and skipped. Windows options remain usable on other GPU brands.

**Microsoft Store, Xbox, Game Bar, Windows Update, Defender, networking, and audio services are not disabled or reconfigured.** No apps are removed. The optimizer does not change security settings, boot options, CPU affinity, timer settings, or Windows service startup types. The only services it can stop are the two listed above.

Performance is workload-dependent. Fewer background tasks do not guarantee higher FPS or CPU performance. High Performance and NVIDIA maximum-performance settings can increase heat and power consumption. Windows can restart paused services; power-plan and NVIDIA changes persist until changed or undone. Nothing runs in the background to reapply tweaks.

### Optional Performance Mode / lowest settings

**Also enable Performance Mode and lowest settings** is unchecked by default. With it off, the optimizer neither writes `GameUserSettings.ini` nor applies staged Graphics edits.

With it on, the exact preview includes `PreferredRHI=dx12`, `PreferredFeatureLevel=es31`, all 15 exposed numeric quality fields set to `0`, and Nanite and ray tracing turned off. This lowest/off target is separate from the Graphics tab's named 1-5 presets. Resolution, upscaling, and unrelated INI fields stay unchanged. Apply or discard pending Graphics edits first. Fortnite may clamp or ignore unsupported configuration values.

### Optimizer backup and undo

Original Windows/NVIDIA values are saved **before** the first write, and each change is verified. **Undo / restore** restores them, including whether a NVIDIA setting originally inherited its value instead of using a Fortnite override. An unsuccessful apply attempts rollback; unresolved recovery entries are retained. A new run cannot overwrite a pending backup.

The optional Fortnite edit has its own exact-file backup and restores the original read-only state. If settings changed outside the optimizer, undo leaves conflicting values untouched and reports them rather than overwriting newer edits. Windows/NVIDIA and Fortnite recovery are handled independently.

Backups and the last apply/undo log are stored in `%LOCALAPPDATA%\FortniteGraphicsMasterUtility\Optimizer`. Keep this folder until you have undone any changes. The Windows/NVIDIA backup belongs to the current PC and Windows account; it is not a full Windows image or system restore point. Undo before uninstalling or moving to a different PC.

## Rendering modes

| Mode | Configuration | Behavior |
| --- | --- | --- |
| DirectX 12 | `PreferredRHI=dx12`, `PreferredFeatureLevel=sm6` | Full rendering, with Nanite, Lumen and ray tracing controls. |
| Performance | `PreferredRHI=dx12`, `PreferredFeatureLevel=es31` | Lightweight DX12 rendering. Nanite and ray tracing are turned off, and Lumen quality edits are excluded. |

Close Fortnite, choose a mode, then select **Apply settings**. The change takes effect the next time Fortnite starts. Switching modes alone preserves unrelated quality settings.

Performance here means the DX12 Performance renderer. Epic Launcher rendering arguments can override the INI. If the mode does not stick, check the launcher's additional command-line arguments. [Epic's rendering mode guidance](https://www.epicgames.com/help/c-34254770/c-Trending_0/a22616652?lang=en-US).

## Quality and presets

Adjust view distance, anti-aliasing, shadows, global illumination, reflections, post processing, textures, effects, foliage, shading, landscape, and the exposed Lumen quality fields.

The utility uses **0 Minimum/off, 1 Low, 2 Medium, 3 High, 4 Epic, 5 Cinematic**. These are utility labels, not guaranteed in-game equivalents. Fortnite may interpret or clamp them differently between versions.

Presets include Low, Medium, High, Epic, Default cinematic, Photography, and Competitive. Default cinematic uses value 5 except for view distance, anti-aliasing, textures, and effects, which use 3. Photography requests 5 for every available quality value and should be used only for screenshots: certain outfits can cause severe visual glitches and large performance drops.

**Default cinematic and Photography require Read Only.** Selecting either preset automatically turns it on and locks the switch. Returning to a regular preset makes it optional again. Selecting **Custom / current** from a preset reloads saved quality and lighting values without discarding separate FPS or motion edits.

## Lumen Fix

Lumen Fix is exclusive. Apply normal DirectX 12 first, then enable the fix. It excludes renderer changes, presets, Nanite, reflection settings, and other manual quality edits, and writes only:

```ini
[/Script/FortniteGame.FortGameUserSettings]
DesiredGlobalIlluminationQuality=3
PreNaniteGlobalIlluminationQuality=3
bRayTracing=True

[ScalabilityGroups]
sg.GlobalIlluminationQuality=3
```

It requests lighting settings through the configuration file; it cannot add hardware support or guarantee that Fortnite will honor the values.

## Installation and use

Run the x64 installer or standalone executable from the Releases folder. No separate .NET installation is required. Windows 11 is recommended for Glass and Mica. The app falls back to a solid background when transparency is unavailable.

## Backups and protection

A timestamped backup is made beside the INI before every apply. In **File & recovery > Backup history**, choose a timestamp and select **Restore**. Restoring replaces the whole INI and saves the current copy first. Older utility backups are recognized.

A restored Cinematic or Photography configuration stays read-only. Other restored files are writable. If the utility finds an existing unprotected Cinematic or Photography configuration, it stages protection without changing the file on launch. Select **Apply settings** to protect it.

To unlock a protected preset, choose a different preset, turn off **Read Only**, then apply. For ordinary locked configurations, **Unlock file now** is also available in File & recovery. Read Only helps prevent resets; it cannot force the game to support an unavailable setting.

The app preserves file encoding, line endings, comments, and unrelated settings. It blocks applying while Fortnite is running and asks you to reload if the file changed outside the app.

## GPU requirements

Cinematic and Photography settings can be extremely demanding. DLSS or another supported upscaler is recommended, especially below RTX 4090 / 5090 class hardware. Actual performance depends on resolution, hardware, scene complexity, and Fortnite version.

Graphics edits affect the local configuration file; the optional optimizer changes only the Windows/NVIDIA targets documented above. The utility is not affiliated with or endorsed by Epic Games or NVIDIA.

## Building

Install the .NET 10 SDK and Inno Setup 6, then run:

```powershell
.\build-release.ps1
```

The build produces the standalone app under `publish/`, the installer under `release/`, and a ready-to-upload set in `release/GitHubAssets/`.

### Publishing an update

Keep the project, app manifest, and Inno Setup versions in sync. For this build, publish a stable GitHub Release tagged `v3.3.1` in [EDMIRE2k/FortniteGraphicsMasterUtility](https://github.com/EDMIRE2k/FortniteGraphicsMasterUtility). Attach these three files from `release/GitHubAssets/` without renaming them:

- `FortniteGraphicsMasterUtility-SETUP.exe`
- `FortniteGraphicsMasterUtility-STANDALONE.exe`
- `SHA256SUMS.txt`

Mark the release as latest. A repository commit or ZIP alone will not trigger the updater. Future releases need a higher three-part version, such as `v3.3.2`. Drafts and prereleases are excluded.

### Tests

The build tests settings, optimizer apply/undo, release selection, download verification, cancellation, and portable rollback with temporary fixtures. Optional native UI checks:

```powershell
dotnet run --project tests/FortniteCinematicSettings.Tests -c Release -- --ui release/ui-verification
```

These checks cover session log comparisons, custom frame limits, renderer switching, backups, Lumen and optimizer isolation, rollback, undo conflicts, mandatory preset protection, backup history, search and reset, rapid navigation, light and dark dropdowns, and pinned footers at multiple window sizes and simulated 150% and 200% scaling. They do not launch Fortnite or change your real configuration or system settings.

Optional `--portable-probe` exercises replacement of a running copy of the test host. `--update-probe` downloads the two latest published packages into temporary storage for verification without executing them.

An optional `--build-probe` reads the standard INI and latest local game log, prints a restricted graphics report and compares the two INI loading paths over 100 iterations. This measures utility work, not game FPS.

For an optional read-only native power/service/NVIDIA probe, add `--optimizer-probe` after `--`. To also exercise the read-only scan UI, use `--optimizer-ui-probe --ui release/ui-verification`. Native system writes and UAC approval are not automated by the test suite.
