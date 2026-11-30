# Patapon Creation Preview

An animated unit creation preview for **PATAPON 1 in PATAPON 1+2 REPLAY (Windows PC)**. See the prospective unit, its equipment, creation cost and reconstructed combat statistics before spending materials at the Tree of Life.

**[Download v0.4.47 Beta](https://github.com/JamGoLtroN/Patapon-Creation-Preview/releases/download/v0.4.47-beta/PataponCreationPreview-v0.4.47-beta.zip)** · [Release notes](https://github.com/JamGoLtroN/Patapon-Creation-Preview/releases/tag/v0.4.47-beta) · [Русская документация](README_RU.md)

![Animated creation preview — English interface](screenshots/preview-en.gif)

[Russian interface screenshot](screenshots/preview-ru.jpg)

## Features

- Original game models and idle animations, including rare variants.
- Preview updates when choosing classes and birth materials.
- Health, damage, attack interval, movement, combat effects and damage protection.
- English and Russian panel labels; unit and equipment names follow the game's localization.
- Preview is hidden while selecting materials. No intentional changes to inventory or birth mechanics.

## Compatibility

Experimental beta. Supports PATAPON 1 only. Requires BepInEx Unity IL2CPP with compatible game interop assemblies. The native hooks are build-specific: the tested GameAssembly.dll SHA-256 is `5b81b400377bf18e5fcaac8018fedbf953ea0aa061e96083094dcaf977922137`. Other builds are not supported or verified. The plugin checks this fingerprint before installing hooks. Steam edition compatibility has not been independently tested.

## Installation

1. Back up your saves. Install a compatible BepInEx IL2CPP distribution for the game and run the game once to generate interop assemblies.
2. Close the game. Place `PataponCreationPreview.dll` in `BepInEx/plugins/`. Remove older copies of the same plugin.
3. Launch the game and open the Tree of Life creation menu.

Download and extract the [release ZIP](https://github.com/JamGoLtroN/Patapon-Creation-Preview/releases/download/v0.4.47-beta/PataponCreationPreview-v0.4.47-beta.zip). The source archive does not include a compiled DLL or BepInEx. Do not copy game DLLs from another installation.

## Build locally

Requires the .NET SDK (6 or 8), PowerShell and your own game installation with generated BepInEx interop assemblies. Run `powershell -ExecutionPolicy Bypass -File .\Build.ps1 -GameDir "C:\\Games\\Patapon"` from the extracted source directory. The output is `bin/Release/net6.0/PataponCreationPreview.dll`. Alternatively use the development Manager if available; it is not required for end users.

## Configuration

After first launch, edit `BepInEx/config/patapon.creation.preview.cfg` while the game is closed:

```ini
[General]
Enabled = true
Language = Auto
```

`Auto` detects Russian localized unit names and otherwise uses English labels. `English` and `Russian` override panel labels, not game item names. A Russian translation patch is optional and not included. Restart after changing settings. Diagnostic options are off by default for new configurations; existing settings are retained.

## Uninstall

Close the game and remove `PataponCreationPreview.dll` from `BepInEx/plugins/`. Optionally remove its configuration file. Leave other plugins and BepInEx intact.

## Known limitations

- Occasional weapon flicker and slight Kibapon horizontal offset after reopening the Tree of Life.
- Not every late-game variant or combat mechanic has been verified. Stats are reconstructed, not a guarantee of actual battle results.
- Native hook compatibility is limited to the tested binary. Stop using the plugin if crashes occur.
- English labels were tested with a Russian game translation installed; a fully unmodified English installation remains untested.

## Reporting issues

Include the plugin version, game build/fingerprint, BepInEx version, steps to reproduce and relevant portions of `BepInEx/LogOutput.log`. A short video helps with rendering issues. Remove personal information before uploading logs. Do not upload proprietary game binaries.

## Rights

Unofficial fan project, not affiliated with the game publisher. Game names and assets belong to their respective owners. Original plugin code and project-generated decorative artwork are offered under the MIT license (see LICENSE). Third-party game assets are excluded. No permission to redistribute game files is implied.
