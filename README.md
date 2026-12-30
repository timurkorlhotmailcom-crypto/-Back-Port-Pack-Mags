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



