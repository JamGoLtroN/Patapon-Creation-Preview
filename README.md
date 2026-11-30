# Patapon Creation Preview

Animated unit creation preview for **PATAPON 1 in PATAPON 1+2 REPLAY (Windows PC)**.

[Русская документация](README_RU.md)

**Status:** v0.4.47 Beta — release files pending upload.

## Features

- Original game models, idle animations and equipment previews at the Tree of Life.
- Preview of creation costs and reconstructed combat statistics before spending materials.
- English and Russian panel labels; unit and equipment names follow the game localization.
- No intentional changes to inventory or birth mechanics.

## Compatibility

PATAPON 1 only. Requires compatible BepInEx Unity IL2CPP and generated interop assemblies. Tested game binary SHA-256: `5b81b400377bf18e5fcaac8018fedbf953ea0aa061e96083094dcaf977922137`. Other builds, including the Steam edition, have not been independently verified.

## Installation (once a release is available)

1. Back up your saves and install compatible BepInEx IL2CPP. Run the game once.
2. Close the game and place `PataponCreationPreview.dll` in `BepInEx/plugins/`. Remove older copies of this plugin.
3. Launch the game and open the Tree of Life creation menu.

To uninstall, close the game and remove the plugin DLL. The optional configuration file is `BepInEx/config/patapon.creation.preview.cfg`.

## Language

Set `Language = Auto`, `English` or `Russian` in the configuration file while the game is closed. Auto detects Russian localized names and otherwise uses English. A Russian translation patch is optional and is not included.

## Known limitations

Occasional weapon flicker; slight Kibapon horizontal offset after reopening the Tree of Life; not all late-game variants and combat mechanics verified. Stats are reconstructed, not a guarantee of actual battle results. A fully unmodified English installation remains untested.

## Reporting issues

Provide the plugin version, game build, BepInEx version, reproduction steps and relevant log excerpts. Remove personal information. Do not upload proprietary game binaries.

## Rights

Unofficial fan project, not affiliated with the game publisher. Game names and assets belong to their respective owners. Original plugin code and project-generated decorative artwork are offered under the MIT license (see LICENSE). The artwork was generated for this project; third-party game assets are not licensed by this project. No game binaries are distributed here.

## Build from source

Use `Build.ps1` with your own game installation and generated BepInEx interop assemblies. Requires .NET SDK 6 or 8 and PowerShell.

## Downloads

[GitHub Releases](https://github.com/JamGoLtroN/Patapon-Creation-Preview/releases)
