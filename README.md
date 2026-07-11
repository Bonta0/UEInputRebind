# UEInputRebind

Rebinds Unreal Engine games' default keyboard binds to your physical keyboard layout.

Modern UE games ship their default binds as virtual key *names* chosen on a US-QWERTY
keyboard. On AZERTY (and every other layout) those defaults land on the wrong physical
keys, and many games neither expose all binds in their rebinding UI nor honor `Input.ini`
overrides. This tool translates every default bind from the developer's layout to yours
by matching **scancodes** (physical key positions) through the Windows keyboard layout
APIs — the way it should have shipped — then generates game-specific artifacts to apply
the result.

Nothing is installed automatically: artifacts are generated into `Out/<Game>/` and the
tool prints where to copy them.

## Download

Grab the latest `UEInputRebind-win-x64.zip` from the
[Releases](../../releases) page and unzip it. It's a single self-contained `.exe`
(Windows 64-bit) plus `config.example.json` — no .NET install required.

## Usage

```
UEInputRebind grounded2 [config]           generate keybind override lines for Grounded 2
UEInputRebind palworld [config]            generate a DefaultInput.ini + DT_UIInputAction mod pak for Palworld
```

Copy `config.example.json` to `config.json` (next to the exe) and adjust the paths. The
config path argument is optional: it defaults to `config.json` in the working directory,
then next to the executable.

## Configuration

| Field | Meaning |
| --- | --- |
| `SourceCulture` | Layout the game's defaults were designed on (usually `en-US`) |
| `TargetCulture` | Your layout (e.g. `fr-FR`); defaults to the current input language |
| `OutputDir` | Where artifacts are generated, relative to the config file |
| `OodleDll` | Path to `oo2core_*_win64.dll`, required to read Oodle-compressed pak entries. It ships with Unreal Engine (`Engine/Binaries/ThirdParty/Oodle/Win64/`); point this at your copy, or drop the dll next to the tool's exe. Games like Palworld statically link Oodle and ship no copy of their own |
| `Usmap` | Optional path to a `.usmap` reflection dump; with one, Palworld's UI keybind changes are reported per action instead of per key. For Palworld, [RE-UE4SS (Okaetsu's build)](https://github.com/Okaetsu/RE-UE4SS/releases/tag/experimental-palworld) dumps one |
| `PreTranslationRebinds` | Optional physical rebinds applied *before* the layout translation, in source-layout key names — e.g. rotate WASD onto ESDF |
| `PostTranslationRebinds` | Optional rebinds applied *after* the translation, in target-layout key names |

Key names are Unreal `EKeys` names (`W`, `SpaceBar`, `LeftShift`, `Comma`,
`E_AccentAigu`, ...). The Palworld command reads everything it needs straight from the
game pak; the Grounded 2 command needs its `DefaultInput.ini` (and, optionally, the
Enhanced Input assets) extracted first, e.g. with [FModel](https://fmodel.app/).

## Games

### Grounded 2

Reads the extracted `DefaultInput.ini` plus optional FModel JSON exports of the
Enhanced Input assets (mapping contexts and input actions), and generates the
`Removed*/Added*KeyBinds` override lines the game persists in its user settings.
The lines are written to `Out/Grounded2/KeyBinds.txt`.

### Palworld

Palworld ignores `Input.ini` and hard-codes most binds, so the fix is a mod pak that
overrides the game's built-in defaults.

1. Run `UEInputRebind palworld`. It writes the mod pak to `Out/Palworld/` (default
   name `InputRebind_P.pak`).
2. **Close Palworld**, then copy that `.pak` into
   `…/Palworld/Pal/Content/Paks/~mods/` (create the `~mods` folder if it isn't there).
3. Launch Palworld, open the keybindings menu, and **reset keybindings to default**.
   Keys you changed before are saved in your options and would otherwise hide the new
   layout; resetting makes the game fall back to the mod's translated defaults.

To uninstall, delete the `.pak` — no game files are touched. After a game update, just
re-run the command to regenerate the pak.

> On-screen key prompt icons come from separate assets and may still show the old keys;
> the binds themselves work.

<details>
<summary>How it works</summary>

The pak overrides two things: `Pal/Config/DefaultInput.ini` (the legacy action/axis
mappings) and the `DT_UIInputAction` DataTable (the CommonUI table behind the
hard-coded UI/prompt keys — interact, teleport, menus). Both are read straight out of
the game's pak. For the DataTable only the `.uasset` name table is rewritten (key
FNames are shared string entries, so renaming one re-keys every reference); the package
summary and export offsets are fixed up for the size change, the two saved name hashes
are recomputed, and the unchanged `.uexp` is bundled so the pair loads together.

In `~mods/` the pak mounts after the main pak (the folder sorts last and the `_P`
suffix raises priority), so its files shadow the shipped ones. Before generating, the
writer probes the game's own `Pal-Windows.pak` to confirm its reading of the pak v11
format, re-parses the rewritten DataTable to re-verify every name hash, and re-probes
the finished pak as a self-check.
</details>

## Project layout

| File | Purpose |
| --- | --- |
| `UnrealKeyMap.cs` | Culture → scancode → UE key name maps via Win32 |
| `KeyTranslator.cs` | Composes pre-rebinds, layout translation, post-rebinds |
| `UnrealInputImport.cs` | Parses `DefaultInput.ini` and Enhanced Input JSON exports |
| `PakArchive.cs` | UE pak v11 index reader, format prober, entry extractor (Zlib/Oodle), and mod-pak writer |
| `UAssetNames.cs` | Renames name-table entries in a cooked `.uasset`, fixing offsets and the two FName hashes |
| `UsmapFile.cs` | Parses `.usmap` reflection dumps (struct/class property schemas) |
| `UnversionedReader.cs` | Decodes cooked unversioned property data (DataTable rows) using a `.usmap`, byte-exactness verified |

## Building

Needs the .NET 9 SDK. `dotnet run -- palworld` for a normal debug run, or produce the
downloadable release bundle (self-contained single-file exe + config + docs, zipped
into `Out/release/`) with:

```
pwsh ./pack.ps1
```

Pushing a `v*` tag runs [`.github/workflows/release.yml`](.github/workflows/release.yml),
which packs the same bundle and publishes it as a GitHub Release.

## Acknowledgements

- [RE-UE4SS — Okaetsu's `experimental-palworld` build](https://github.com/Okaetsu/RE-UE4SS/releases/tag/experimental-palworld)
  dumps the Palworld `.usmap` used to decode the UI keybind table.

## License

[MIT](LICENSE)
