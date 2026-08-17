# Harvest Moon + the Doom kit rework

Branch: `stone-of-unweaving`. Everything below is uncommitted work sitting on top of `1592a7f`.

## 1. Objective & intended behavior

Two threads that ran together:

- **Forsaken's Doom kit** — finish Cortège (was Curtain Call), and replace the two weak Curse charged-release
  modifiers with mechanics that hold up next to it.
- **Lunar** — audit Divine/Lunar/Crimson, retire the dead `Crescendo`, and build a new Lunar finisher
  (`HarvestMoon`) around a slow flat crescent with a mid-flight retrigger blink.

## 2. Current status

Working and asserted:

- **Cortège** (`FinType.Cortege`, renamed from `CurtainCall`) — a rolled orb spending a Doom pool by proximity.
  Card text, all 5 upgrade paths, and the `fin_Cortege` VFX key renamed with it.
- **Pincushion** (`ModType.Pincushion`) — replaces Turncoat. Radial voodoo-pin volley; each foe pierced raises
  the Doom the following pins bank; each pin rolls its own crit; pins stay planted 6s at their entry angle.
- **Dust Devil** (`ModType.DustDevil`) — replaces Fray. Stationary cursed whirl, 8u circle, flings only what
  enters the inner eye. Instances the pack's cursed-violet tornado, squashed.
- **Harvest Moon** (`FinType.HarvestMoon`) — flat crescent at 46 rad/s, 10u base drift, pierces + Slows, then
  settles into a **6u-radius sphere** of churn with a true 3D hit test. Finisher key becomes its RETRIGGER
  (blink to the blade, settle it there). One at a time.
- **Doom is a hoverable keyword**; `Phasing` shows as the Fae-Glamour energy outline and syncs to allies.
- All three Doom entities + Harvest Moon replicate to other peers as visual-only copies.

Retired (kept for save compat, no card Def / no path row so no roll path can grant them):
`Turncoat`, `Fray`, `Crescendo`.

## 3. Constraints & decisions

- **Tier by the floor, not the ceiling.** Unchanged from earlier work.
- **Legendaries only ENHANCE.** Drove the Last Rites fix (seed *then* detonate) and Effigy's lifetime payout.
- **`AbilityUpg.IsFin/IsMod` gate every roll on `ContainsKey`** — a missing path row is how an ability is
  retired. Six Curse abilities and `Crescendo` are dead this way; see §6.
- **Invariants belong on the ability, not the input path.** `FinHarvestMoon` enforces one-at-a-time itself,
  because `DevCastFinisher`/dev console reach `Execute()` directly.
- **VFX palette:** a pale element colour (Lunar is `0.91,0.89,1.00`) needs contrast from **black**, not from a
  second hue — indigo read as arcane. Black silhouette + black churn, moonlight as the only colour.
- **Anything the player stands inside must not cross the camera** (Phase Walker shell, storm blades).
- Full VFX-pack remap procedure lives in `docs/ai/architecture/vfx-pack-remap.md`.

## 4. Files & major symbols

- `DoomOrb.cs` (new) — Cortège's orb; `Seed`, `TryBounce`, `Remote`.
- `PinFall.cs` (new) — `Jab` (pierce ramp + per-pin crit), `Plant` (re-parents spent pins to the world).
- `DustDevil.cs` (new) — `_Process` tick, eye vs rim, `Collapse`.
- `HarvestMoon.cs` (new) — `Live`, `Retrigger`, `Settle`, `BuildBlade`, `BuildStorm`, `Ribbon`, `TickGhosts`.
- `Player.cs` — `FinCortege`, `FinHarvestMoon`, `FireFinisher` (retrigger hook), `RouteMeters` (`REAP` chip),
  `ApplyChargedMods` cases, `ApplyPhaseSkin`, `FirstPersonView`, `EffigyBanked`, `DoomSpreadMul`.
- `VisualCore.cs` — `Vis.PackSwirl` / `SwirlRamp` / `FlatTex` (shared pack-swirl recipe).
- `Status.cs` — `StatusId.Doom` glossary keyword. `Hud.cs:Bare` now strips a leading `+`.
- `Net.cs` — vitals bit 12 (Phasing); BroadcastVfx kinds 85/86/87 (Doom trio), 88/89 (Harvest Moon).
- `WitchModel.cs:SetPhased`, `RemoteAvatar` bit-12 read.
- `dev/ai/AiTestRunner.cs` — scenarios `doom_mods`, `harvest_moon`; `doom_orb` beauty leg.

## 5. Tests / validation performed

`dotnet build -v quiet -nologo` → `0 Warning(s) 0 Error(s)` (DLL timestamp verified against source).

- `harvest_moon` — passes 6 assertions: one-at-a-time (1 live after two casts), flight pierces, retrigger moves
  her ~3u and lands 0.0u from the blade with `orbiting=True`, orbit keeps cutting (5 → 9).
- `doom_mods` — `PINS: 10 landed, 17 pierces, 1 crit`; `DUST DEVIL: banked 13.1, 3 flung, outside foe 0.0`.
- `doom_orb`, `arcane_routes`, `card_pool_audit`, `keyword_cards` — all pass. `godot.log` grepped clean.

## 6. Current failures / uncertainties

- **`doom_mods` is flaky.** One run in ~5 reported `banked 0.0` and failed: a frame hitch right after spawn can
  push `_t` past the 6s lifetime in one delta and collapse the devil before it ticks. Arguably a real
  robustness bug, not just harness noise.
- **Six Curse abilities are silently unobtainable** — `Hex Pulse`, `Soul Reap`, `Hex Chains`, `Doom Sigil`,
  `Hex Mark`, `Cursefield`. Execution code exists; no path row, no card Def. Not yet decided: revive or retire.
- **Mending Grove text contradiction** — its base desc already says it sears, but the Epic `Consecrated`
  evolution sells "foes inside take searing damage".
- Harvest Moon's spin/jitter/ghosting can only be judged in motion; stills can't confirm it.
- Divine has no resource and 4 evolutions across the 3 schools are "+1 of the same thing" — audit only, unbuilt.

## 7. Briefly-rejected approaches

- Instancing the pack tornado inside Cortège's orb — the authored funnel is ground-anchored and its base ring
  hung under the orb. Rebuilt from the pack's recipe instead. (Dust Devil *does* instance it: shape matches.)
- Additive (`blend_add`) layering for the orb and blade — cannot draw a dark fringe and clips to white.
- Sphere-chain crescents — visible scalloping at any density; replaced by a generated ribbon slab.
- Hiding the Phase Walker shell in first person — replaced the shell entirely with a model outline.
- Indigo as the blade's contrast colour — read as arcane; black does the same job hue-free.

## 8. Next 3 concrete actions

1. Play Harvest Moon and Cortège in-engine — spin/jitter/ghost feel, and the sphere from inside after the blink.
2. Decide the six dead Curse abilities: revive (path row + card Def) or mark retired like `Crescendo`.
3. Fix the `doom_mods` flake — clamp the per-frame delta used for field lifetimes so a hitch can't kill a field.
