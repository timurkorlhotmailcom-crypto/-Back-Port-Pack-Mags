# Ammo Loading Animations — SPT 5.0 (UNTAR Control backport)

First-person magazine loading/unloading animations for Escape from Tarkov, ported to **SPT 5.0**
(BepInEx 6 / IL2CPP / .NET 10) with the official Tarkov **1.4.0.0 (UNTAR Control)** clips.

Current version: **2.8.3** (SPT 5.0.x / EFT 1.3.5.1).

Based on the SPT 5.0 port by **Peppper74** (`ManimalAmmoLoadingAnimations-PPR`) and the 3.1.0
UNTAR Control backport by **danauraborealis** (`ManimalAmmoLoadingAnimations`).

## What it does

- Loading a magazine from the inventory plays the official Tarkov 1.4.0.0 (BSG) loading animation.
  The ppr50 controller's `reload_start` / `reload_loop1` / `reload_loop2` / `reload_end` clips are
  replaced at runtime with the UNTAR Control clips through an `AnimatorOverrideController`.
- Unloading a magazine in the inventory plays the official unloading animation.
- **Real magazine models for every family.** The magazine and the cartridges shown in the hands are
  the game's own models (`ObjectsFactory.CreateItem` + `MagazineInHandsVisualController` /
  `SpringMagazineVisual` slots), seated on the animation bones using the per-family data from 3.1.0
  (`Motion/LiveMagVisual.cs`). AK, Glock, MP5, P90, drums, rifles, SMGs, pistols — all of them show
  their real magazine with real rounds instead of the placeholder baked STANAG mesh. If a real model
  cannot be attached, the plugin falls back to the baked mesh.
- **Inventory stays playable.** Closing (or reopening) the inventory during loading/unloading no
  longer aborts the process — the character can walk around while the animation plays.
- **Sprint cancels loading.** Running (sprint) aborts the load/unload process and returns the weapon,
  keeping the rounds that were already loaded.
- **Quick access ammo (like Tarkov 1.4.0.0):**
  - bind an ammo stack to a quick access slot: drag the ammo stack onto a quick access slot in the
    inventory, or hover the ammo stack and press **Alt+4..0**;
  - **press and hold** the slot key in raid: the magazine selector opens (the game's own selector
    strip under the hotbar when the raid quick-access panel is available; otherwise the selection is
    silent). Scroll the **mouse wheel** to choose the magazine you want to fill (click / confirm /
    cancel in the strip works too);
  - release the slot key: the chosen magazine is loaded first, then the remaining carried magazines
    (tactical rig, pockets, backpack, secure container) one after another with the chained swap
    animation, until the ammo stack is depleted (or sprint to cancel). The loading is the game's own
    per-round process (`LoadMagazineProcess`), so the animation plays and rounds go in one by one;
  - while loading, keep holding the slot key and scroll to choose which magazine is loaded next;
  - the quick slot tile of a bound ammo stack shows the **total number of rounds of that ammo type
    carried in the inventory** (all stacks in rig, pockets, backpack and secure container), in white,
    updated live while loading;
  - no popups or notifications — everything is logged to `BepInEx/LogOutput.log`.
- Loading/unloading works for every magazine mapped in `Motion/BsgClipData.cs` (the full Tarkov
  magazine table, 21 clip families: `stanag`, `ak`, `ak60`, `akrpk`, `aka16`, `ar10`, `cmag`, `d60`,
  `glock`, `m82`, `mp5drum`, `mp9`, `p90`, `powermag`, `ppsh`, `saiga`, `saigadrum`, `sf60`, `x25`,
  `x47`, `xfal`).

## Requirements

- SPT 5.0.x (EFT 1.3.5.1, BepInEx 6 IL2CPP, .NET 10)
- No WTT / UnityToolkit / Fika dependencies; the hidden bundle item is registered through SPT's
  native `CustomItemService` and the bundle is served by SPT's bundle loader.
- Optional soft dependency: `ozen.ContinuousLoadAmmo` (detected automatically, not required)

## Installation

Extract the archive into your SPT folder (the one containing `EscapeFromTarkov.exe`):

```
BepInEx/plugins/LoadAmmoAnim/LoadAmmoAnimClient.dll
SPT_Runtime/user/mods/LoadAmmoAnimServer/LoadAmmoAnimServer.dll
SPT_Runtime/user/mods/LoadAmmoAnimServer/bundles.json
SPT_Runtime/user/mods/LoadAmmoAnimServer/bundles/manimal/stanags_container.bundle
```

Uninstall: delete the two folders `BepInEx/plugins/LoadAmmoAnim` and
`SPT_Runtime/user/mods/LoadAmmoAnimServer`, plus `BepInEx/config/com.manimal.loadammoanim.cfg`.

## Configuration

`BepInEx/config/com.manimal.loadammoanim.cfg`

| Key | Default | Meaning |
|---|---|---|
| `General/Enabled` | `true` | Master switch for the animations and quick ammo |
| `General/AnimationStyle` | `BSG` | Loading clip set: `BSG` = official 1.4.0.0 clips, `ABI` = original ppr50 clips |
| `General/AnimateUnloading` | `true` | Play the BSG unloading animation |
| `General/UseRealModels` | `true` | Use the game's own magazine and cartridge models (off = baked bundle meshes) |
| `General/QuickLoad` | `true` | Ammo hotkey loading (press slot key / hold + wheel) |
| `General/QuickBind` | `true` | Allow binding ammo stacks to quick access slots |
| `General/GuardComplexLateUpdate` | `true` | Skip `Player.ComplexLateUpdate` for AI players without a `ProceduralWeaponAnimation` |
| `Debug/ProbeComplexLateUpdate` | `false` | Diagnostic logging of player state each call |

## Building

The repository builds client and server with `build.py` (Roslyn `csc.dll`, no .NET 10 SDK needed —
only the .NET 10 runtime and the .NET 8 SDK/compiler; references come from the SPT install):

```
py -3.11 build.py            # build client + server into build\
py -3.11 build.py --deploy   # build and copy into C:\SPT (or set SPT_ROOT)
```

`build.py` embeds `LoadAmmoAnimClient\Motion\BsgClips.bundle` into the client DLL as
`Manimal.LoadAmmoAnim.BsgClips` and generates `BuildInfo.g.cs` for both assemblies. A regular SDK-style
build (`dotnet build LoadAmmoAnimClient.csproj` / `LoadAmmoAnimServer.csproj` with .NET 10 SDK) works
as well; `Directory.Build.props` holds the version and template ids.

## Layout

```
LoadAmmoAnimClient/       BepInEx plugin (client)
  Motion/BsgClips.bundle    official Tarkov 1.4.0.0 clips (168 clips: 21 families x fill/unload x start/loop/end/swap)
  Motion/BsgClipData.cs     template id -> clip family + seat data
  Motion/BakedClips.cs      embedded bundle loader + AnimatorOverrideController clip swap
  Motion/LiveMagVisual.cs   real magazine / cartridge models on the animation bones
  Motion/MagazineRoundStack.cs  round stack shown by the live visual
  Driver.cs                 animation state machine (load, unload, chained swap, sprint cancel)
  QuickLoad.cs              quick access ammo binding / hotkey loader / wheel magazine selection
  Patches/                  Harmony patches (load/unload detect, first-round delays, keep-alive, quick ammo)
LoadAmmoAnimServer/       SPT server mod: registers the hidden bundle item via CustomItemService
ServerModFiles/           bundles.json + the animation bundle shipped with the mod
build.py                  Roslyn build + deploy script
GITHUB.md                 how to publish the repository and make a release
dist/                     current release archives (zip)      [git-ignored]
backups/                  archives of every previous version  [git-ignored]
```

## Fika / multiplayer

Fika is not required and not referenced. The animations and quick-access loading work for the local
player; remote players keep vanilla behaviour (the mod does not send Fika sync packets).

## Version history

- 2.8.3 — total rounds of the bound ammo type in the inventory on the quick slot tile (white text, live)
- 2.8.1 — quick loading back to the vanilla `LoadAmmoByType` flow, direct `LoadMagazine` as fallback
- 2.7.0 — clears `PlayerInventoryController._nextProcessLocked` so loading can start with the inventory closed
- 2.6.0 — quick loading via the game's per-round `LoadMagazineProcess` (rounds go in one by one with animation)
- 2.5.0 — hold slot key + wheel selector strip (game's own `AmmoSelector`), release to load the chosen magazine
- 2.4.0 — sprint cancels loading; real-model system from 3.1.0 ported; UI "Load ammo" path
- 2.3.0 — real magazine/cartridge models for every family (`LiveMagVisual`), no HUD notifications
- 2.2.0 — inventory can be closed/reopened while loading; quick-access ammo bind + hotkey loading
- 2.1.x — SPT 5.0 port of ppr50 + official 1.4.0.0 clips (`BsgClips.bundle`, `AnimatorOverrideController`)

## Publishing

See [GITHUB.md](GITHUB.md) for GitHub repository / release setup. Release archives are in `dist/`,
older versions are kept in `backups/`.

## Known limitations

- The selector strip is the game's own `AmmoSelector` from the raid quick-access panel. If that
  panel is not active in the current scene the selection still works (hold + wheel + release) but
  without the on-screen strip; the chosen magazine is remembered per ammo stack.
- The 3.1.0 bundle's `swap_<templateId>` dummy-round cut-out meshes are not part of the ppr50 bundle,
  so magazines with modelled dummy rounds (some drums) show them next to the live rounds.
- Baked fallback meshes of the 2022.3-era bundle need runtime shader repair (Unity 6 removed the
  original shaders); real models use the game's own materials and are not affected.
- Magazine hotkeys use the game's quick-slot input (`4..0` by default). The "hold + wheel" check
  reads the default `4..0` key codes.

## Credits

- **Manimal** — original mod, animation bundle and driver
- **Peppper74** — SPT 5.0 port
- **danauraborealis** — 3.1.0 UNTAR Control backport (BSG clip data, real-model system)
- **Battlestate Games** — official 1.4.0.0 (UNTAR Control) animation clips

Licensed under the terms in [LICENSE](LICENSE).
