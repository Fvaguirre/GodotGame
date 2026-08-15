# FAE WITCH — core kit polish (primary + guardians) & the palette / re-tint work around it

Kit build-out and durable Fae decisions live in `fae-witch-initalimplementation.md` — READ THAT FIRST; it is not
repeated here. This covers one session on top of it: impact feedback, world interaction, the element palette, and a
game-wide VFX re-tint bug found on the way.

## 1. Objective & intended behavior
- Her **primary** (`FaeBoomerang`) and **guardians** (`FaeGuardian`) leave a custom **impact decal** on foes AND on
  surfaces/colliders, and both play an **impact effect**.
- Both must interact with the world like every other witch's primary does: **break breakables** (pumpkins) and
  **ripple water**.
- Element colours across the game read **softer but still saturated** — Verdant should be dark sage, not neon mint.
- (Separate thread, same session) the **Arcane Nuke** now plays the lab-authored composition, and the arcane bomb is a
  smaller copy of it.

## 2. Current status — builds `0 Warning(s) 0 Error(s)` (`--no-incremental`)
- Impact decal + burst: DONE (`Game.FaeImpact` / `SpawnFaeMark` / `FaeMarkTex`), wired into boomerang and guardians.
- Surface hits: DONE for terrain, walls, decks AND trees (see §3 — trees were a real miss, owner caught it).
- Breakables + water: DONE for both sources.
- Palette: `DamageTypes.Surface()` added and routed to models/props/bolt cores.
- Arcane Nuke: rebuilt on the authored composition; re-tint bug fixed and validated by scenario.
- **NOT validated in-engine:** everything Fae in this session. No scenario has been run for it (owner's standing rule
  is to ask first, and the ask is still outstanding).

## 3. Constraints & decisions (durable — the "why")
### The re-tint bug (game-wide, cost most of the session)
- **`VfxLib.Spawn` must `Retint` BEFORE `parent.AddChild(n)`.** `AddChild` starts the scene's autoplay
  `AnimationPlayer`, which CACHES its track resolution — including the resolved material behind every
  `…:material_override:shader_parameter/x` track. Retinting after swaps `MaterialOverride` for a duplicate, so the
  animation drives the OLD material while the mesh renders the NEW one, **frozen at keyframe zero**. The effect does
  not lose colour, it loses ANIMATION, and only the AnimationPlayer-driven parts — `VFX_Explosion_C`'s stem/disc/
  shockwave died while its GPU particles played on. Hit EVERY authored slot with `rt > 0`. Memory: `[[vfx-retint-before-addchild]]`.
- The `amt >= 0.999` saturation cliff in `TintKeepHdr` is **removed**, for a DIFFERENT reason than first claimed: a
  clean 0.99-vs-1.00 A/B showed 0.99 keeping the blast's striations and white-hot streaks while 1.00 flattened to pale
  lavender. These layers are **ADDITIVE, so brightness IS opacity** — the saturation it forced cost density.
- Corollary, learned twice: **never "enrich" an additive effect by darkening its tint.** It reads as MORE see-through.
- `TintRamp` returned `ramp as GradientTexture1D`, i.e. **null** for a `GradientTexture2D`/`ImageTexture`, and the
  caller assigned that onto `ColorRamp`, wiping colour AND alpha. Fixed. Real latent bug; was NOT the reported one.
- **Ruled out by measurement, do not re-investigate:** instance-id reuse poisoning `_tintCache`/`_meshTintCache`
  (bypassed both, identical breakage).
- **Scenario legs must not overlap.** Layers spawn with `life = 3s`; a 35-frame gap left the previous blast on screen
  and produced a confident, completely wrong diagnosis twice. `Gap = 200` frames.

### Palette
- `Col()` is one colour doing three jobs: HUD/popups (want brightness), emissive VFX/lights (bloom to white if pale),
  and **lit surfaces** (where a bloom-tuned value reads as neon plastic). Owner chose to split rather than retune
  `Col()`, because softening `Col()` thins every additive effect in the game.
- **Rule: soften the surface, never the glow.** `Bolt` shows the pattern — its solid core takes `Surface(DType)`
  while its bright head, light and comet trail keep `Tint`.
- `RemoteAvatar` and `FloatingAvatar` deliberately UNCHANGED: the former's `_col` drives ally silhouette/tag/minimap
  (identification affordances, not cloth), the latter's dress is already `grey.Lerp(_col, 0.12f)`.

### Fae impact + world
- The mark is an authored **six-petal rosette with filaments**, not a round scorch (`VISUAL_DIRECTION.md`).
- A Decal projects along local **−Y**, so `SpawnFaeMark` builds a basis with **+Y along the surface normal** — that is
  what lets it land on a wall/slope/deck underside instead of smearing down world Y. Random roll about the normal.
- **On foes the rosette stamps the GROUND under the impact**, not the body: a Decal is world-space and would smear
  across the terrain as the enemy walks.
- **`FaeSkip.Obstructed` is the BOUNCE test and skips trees** (`MinDeflectRadius 1.5`, `WallMinY 1.8`) — correct for
  deflection, wrong for marking. Added `FaeSkip.Touching` (same walk, thresholds parameterised to 0) rather than
  loosening `Obstructed`, which would have changed FaeSkip's gameplay to fix a cosmetic bug.
- Boomerang **flight is unchanged** — it still pierces; making it carom was not asked for.
- No rosette where the ground is below `World.WaterLevel` (that is a pond bed) — the ripple is the water interaction.
- **Why the world hooks were missing at all:** every other witch's primary is a `Bolt`, and `Bolt.cs:367` calls
  `DamageWorld`/`WaterTouch`/`GlowFlowersNear`. She is the one witch outside `FiresBolts`, so she inherited none.
- Budgets (CLAUDE.md fan-out rule): `Game.FaeMarkCap = 20` live decals; guardian marks are **`net:false`** (20 orbs
  × 2/s would flood the wire); guardian world-probes throttle at `0.2f + Slot*0.011f` — **staggered**, because twenty
  orbs each walking a world list every frame is the exact shape that cost 8-11 fps before.

## 4. Files & major symbols
- `DamageType.cs`: `DamageTypes.Surface(DamageType)` (approved table), `DamageTypes.Soften(Color, amt)`.
- `WitchModel.cs`: `WitchSurface(idx)`; robe+trim now use it. `Bolt.cs`: core → `Surface(DType)`.
  `Effigy.cs`: runes/ring softened (orb/light/beacon stay bright — discoverability). `Firefly.cs`: mote+light softened,
  **energy unchanged**.
- `Game.cs`: `FaeMarkTex`, `SpawnFaeMark`, `FaeImpact`, `FaeImpactFlash`, `FaeMarkCap`.
- `FaeBoomerang.cs`: `SweepSurfaces`, `SweepWorld`, `Travel`, `_markedWall`. `FaeGuardian.cs`: `_worldT` block.
- `FaeSkip.cs`: `Obstructed` now public, `Touching` added, `HitBlockers`/`HitDeck` take thresholds.
- `VfxLib.cs`: retint moved above `AddChild`; cliff removed; `TintRamp` returns `Texture2D`; `UseTintCache` flag.
- `ArcaneNuke.cs`: now just plays `fx_arcane_nuke` + the wipe (procedural cloud DELETED). `Game.ArcaneBombFx`: `Size=18`.
- `Net.cs`: VFX kind **83** = Fae mark (76 was taken; range runs to 82). `VfxLab.cs`: `fx_fae_impact` slot,
  `fx_arcane_nuke` base preview. `dev/ai/AiTestRunner.cs`: `arcane_nuke` scenario.

## 5. Tests / validation performed
- `dotnet build -v quiet -nologo --no-incremental` → **0/0** after every change.
- `./tools/run-ai-scenario.ps1 -Scenario arcane_nuke` run 7×; final pass 30 captures, 0 errors. Inspected untinted /
  0.99 / 1.00 / node-unicorn / node-bomb plates. Arcane Nuke re-tint CONFIRMED fixed and owner-approved ("looked good").
- **Nothing Fae in this session has been run.** Nor the palette change.

## 6. Current failures / uncertainties
- Fae impact decals, tree/wall/slope orientation, pumpkin breaking and water ripples are all UNSEEN in engine.
- Palette change unseen; Verdant sage is the one to judge first.
- Guardian ripples spawn from every live orb — more simultaneous water disturb sources than anything else in the game.
  First thing to check if pond perf dips.
- `data/vfx_choices.json` still has `keep:false` on `fx_arcane_nuke` (stale, harmless — `Add` is additive).
- MP still untested for the whole Fae kit (carried over).

## 7. Briefly-rejected approaches
- Retuning `Col()` globally (thins every additive VFX, dims HUD).
- Loosening `FaeSkip.Obstructed` to catch trees (would change bounce gameplay).
- Parenting the impact decal to the enemy (world-space Decal smears as it walks).
- Making the boomerang carom off geometry (unrequested gameplay change).
- Networking guardian impact marks (wire flood).

## 8. Next 3 concrete actions
1. **Ask, then run** a `fae_impact` scenario: primary into tree / wall / slope / pack, guardians grinding a pack and a
   pumpkin, and wading water. Check rosette orientation per surface, the cap, and that trees now mark.
2. Run a `palette` scenario: all 10 witch bodies, the 5 effigies, a fan of primaries — confirm Verdant reads sage and
   no bolt went thin.
3. Sweep the authored VFX library for slots whose look was tuned AROUND the broken re-tint (40 layers / 27 slots sat
   at `rt >= 0.999`); they all render differently now.
