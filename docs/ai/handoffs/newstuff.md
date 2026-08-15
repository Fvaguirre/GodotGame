# NEWSTUFF — Fae element + FaeSkip finisher · pickup fix · Phoenix sear line · glow A/B

## 1. Objective & intended behavior
Add a **new damage school (Fae)** and its first ability, the **FaeSkip** finisher: a sparkling faelight skips
across the ground in 3 arcs, passes THROUGH foes (damage + tag per hop), drops a slowing/mana-feeding fae
field at each bounce, then on the last bounce drags every tagged foe in and erupts a pillar of faelight.
Follow-on owner asks handled in the same session: register all of it in the VFX lab, rebalance it against its
peer finisher, fix world pickups being uncollectable, give Phoenix Ascendant a trailing searing line + correct
co-op credit, ground the Updraft tornado, and add a reversible A/B for every emissive in the game.

## 2. Current status — all builds 0 Warning(s) 0 Error(s)
- **FaeSkip** — VALIDATED via the new `faeskip` scenario (7 runs, 15 captures each, inspected adversarially).
- **DamageType.Fae** — live: colour, Sfx cast/chime tones, auto-registered in the lab + affinity system.
- **3 authored shaders** — `fae_orb`, `fae_column`, `fae_burst`. No SHADER ERROR in the log.
- **VFX lab** — 5 FaeSkip slots authorable (2 came free from the enum loops).
- **Pickup fix** — potions/arcane bomb were NEVER collectable; fixed, **unverified in play**.
- **Phoenix sear line + owner-peer credit** — built, **unverified** (no Phoenix scenario exists).
- **Updraft tornado grounded** — built, **unverified**.
- **Glow A/B** (`Vis.Glow`, `glow` dev cmd) — default **Rich**; changes ~195 emissive call sites, only seen in
  one biome for 15 frames.
- **Exported build** at `build/` (807 MB) for owner perf testing.
- NOTE: the working tree also carries substantial unrelated in-flight work (73 files, +5685/-943) from prior
  sessions — see the other handoffs. Do not assume everything uncommitted belongs to this feature.

## 3. Constraints & decisions (durable — the "why")
- **`DamageType.Fae` is APPENDED, never inserted.** The enum is cast to `int` and sent over the wire
  (`BroadcastField`), so inserting mid-list renumbers every element and desyncs an older client.
- **The bounce path is SOLVED AT CAST TIME**, not stepped per frame. `Blockers` are rebuilt per-chunk around
  each machine's OWN player, so a distant ally may have no geometry loaded — a re-simulated path would diverge
  and the ghost's nova would erupt somewhere the real one didn't. Solve once, broadcast the polyline.
- **Walls STEER, they do not mirror.** Only near-vertical geometry deflects; terrain never does (landing on it
  is the point, and its heightfield gradient makes a terrible normal). Turn clamped to ±100° total per hop so
  it can never carom back into the caster. Colliders are approximations of the art, so the failure mode of a
  bad one must be "it flew straight", never pinball. Trees under 1.5u radius are passed through — the grove is
  dense enough that deflecting off saplings destroyed readability.
- **Hops BEND, they don't shorten.** Every hop travels its full length even when deflected, so fields can never
  bunch together. This replaced a planned "minimum hop length" guard and made it unnecessary.
- **Hop = 13u** so the 5u-radius fields leave a ~3u gap (owner explicitly rejected touching edges at 9u).
  Hop rides `SpellArea` so the whole pattern scales together and the gap survives upgrades.
- **Drag speed scales to the FARTHEST tagged foe**, or foes struck on bounce 1 are stranded outside the blast
  they were supposedly dragged into and the yank is decoration.
- **Specials ARE yanked; bosses and minibosses are not** (owner's call, matches existing fling immunity).
- **A light colour cannot be used as a StandardMaterial3D EMISSIVE.** Above ~energy 1.0 all channels clip and
  filmic tonemapping lands on flat white — this ate the faelight's pink three times. Fixes, in order of quality:
  author a shader (no energy multiplier, no ceiling), or counter-saturate the colour first. See
  `Game.GlowEmission` and the memory note `emissive-light-colors-clip-white`.
- **An opaque emissive cylinder reads as a solid slab.** Volumes want low emission + very low albedo alpha +
  `cull_disabled` — the recipe already documented on GroundField's moonbeam shaft in `Field.cs`.
- **`Vis.Painterly` CANNOT replace `ToonEmissive`.** Its emission is masked to veins/patches by design
  ("never full-surface"), so a glowing bolt would render dark and blotchy. VFX never migrating was structural,
  not inertia. Recorded here because it will be asked again.
- **`ToonEmissive`/`Emissive` must keep returning `StandardMaterial3D`.** ~40 call sites post-mutate the result
  (`.Transparency`, `.AlbedoColor`, `.CullMode`, `.ShadingMode`). Returning a `ShaderMaterial` broke the build
  outright — that return type is a real contract.
- **Both glow paths stay LIVE, not commented out.** 195 call sites cannot be maintained as two parallel copies;
  the dead one rots the first time anything else changes. Reversibility = a runtime toggle.
- **A subsystem must never sit behind an unrelated subsystem's early-out.** `UpdateNewPickups()` was the last
  line of `UpdateMagnets()`, below `if (Magnets.Count == 0) return;` — lodestones are rare, so potions and
  bombs were never once proximity-tested. Same shape as the post-boss lull hang.
- **Ally mana does NOT stack across overlapping fields** — fields bid a rate, the player grants the highest
  once per frame (`Player.BidFieldMana`). Standing in the overlap must not pay 3x a build's whole mana income.
  Mana is otherwise earned per-hit only (`S.ManaGain 0.2`, `ManaMax 2`), so 0.2/s is a large number here.
- **FaeSkip damage was set before its kit existed.** At 2.2/4.0 it out-damaged Fireball (its peer finisher at
  the same rarities) at every tier WHILE also carrying 3 fields, a 70% slow, a 30u gather and the only mana
  regen in the game. Cut to 1.6/2.8; utility left alone because the utility IS the ability.
- **Phoenix's `floorflash` is a GROUND decal** on an alpha-*threshold* shader (hard cut, no falloff). Cast
  mid-air, Updraft played its stack at the player and the plane floated as a harsh square. Fixed by placing the
  stack on the ground, NOT by editing the shared VFX asset.
- **Godot 4.7 has no frame generation.** It ships upscaling only (`Scaling3DModeEnum` Bilinear/FSR1/FSR2, all
  already wired). Frame gen is external (Lossless Scaling app, driver-level). Do not add a fake toggle.

## 4. Files & major symbols
- `FaeSkip.cs` (NEW): `SolvePath` (public static, reusable by future bouncing abilities), `Obstructed`,
  `HitBlockers`, `HitDeck` (yawed-box normal), `ClampTurn`, `PassThrough`, `Land`, `BeginDrag`, `DragTagged`,
  `Nova`, `SpawnBounceVfx`, `SpawnNovaVfx`, `Hot`, `Dbg*` harness state.
- `shaders/fae_orb.gdshader`, `fae_column.gdshader` (height-fade into skybox), `fae_burst.gdshader`
  (Smash-style blast: core + shockwave + spokes + 4 star spikes, iridescent fringe).
- `DamageType.cs:Fae`; `Sfx.cs:TypeFreq`/`BuildElement`; `Finisher.cs:FinType.FaeSkip` + meta.
- `Player.cs`: `FinFaeSkip`, `_skOrigin`/`_skHeading` + `DevFaeSkipAt` (harness lane override),
  `BidFieldMana`, `FinUpdraft` (`_finFxAt` grounding).
- `Field.cs:GroundField.AllyMana`; `Upgrade.cs` FaeSkip paths + FinCard; `Net.cs`: `BroadcastFaeSkip`,
  `FaeSkipPull`/`ReqFaeSkipPull`/`ApplyFaeSkipPull`, VFX kind 74.
- `Game.cs`: `GlowEmission`, `UpdateMagnets` (pickup ordering fix), `SpawnPhoenixDive(..., ownerPeer)`.
- `VisualCore.cs:Vis.GlowStyle`/`Vis.Glow`; `DevConsole.cs:"glow"`.
- `PhoenixDive.cs`: `_owner`, `BeginSear`/`EndSear`, credit paths; `EmberTrail.cs`: `BuffAllies`, `Held`,
  `SetLength`; `Net.cs:ReqPhoenixDive(..., owner)`.
- `VfxLab.cs` + `VfxPlay.cs`: slots `fx_faeskip` (ATTACHED), `fx_faeskip_bounce`, `fx_faeskip_nova` +
  Nominal sizes. `fin_FaeSkip` and `field_Fae` register automatically from the enum loops.
- `dev/ai/AiTestRunner.cs:FaeSkipScenario` (+ `{ "faeskip", 1 }` and its Dispatch case).

## 5. Tests / validation performed
- `dotnet build -v quiet -nologo` → **0/0** after every change.
- `./tools/run-ai-scenario.ps1 -Scenario faeskip` ×7, all `passed`, every capture opened. Asserts: hop spacing
  **13.0/13.0u**, wall solve **1 deflection / forward-dot 0.39** (turn clamp holds), 3 bounces, 6 tagged, 1 nova,
  **5/5** lane foes damaged, special dragged **32.5u → 0.5u from the nova**, miniboss NOT dragged, field
  r5.0/dur6.0/slow0.30/mana0.20, witch gained **0.167 vs 0.168 predicted**. `godot.log` grepped for SHADER ERROR
  each run (clean).
- `./tools/build-exe.ps1` → `build/WardensOfTheMoonlitGrove.exe` (622 MB pck + 104 MB exe, 807 MB total).
- Bugs the captures caught that a `passed` status hid: unusable framing; stale fields polluting the lane; the
  nova as an opaque slab; the faelight as a white ball (×3); `modulate:a` tweened on a Node3D (silent no-op);
  `Fx.Sparks` at 20/sec starving the shared pool.

## 6. Current failures / uncertainties
- **Yawed-box deflection is UNPROVEN.** The scenario injects a synthetic cylinder `Blocker`; the `HitDeck` yaw
  sign convention is guessed (`EnbolBolt.HitsDeck` sidesteps rotation entirely). If mirrored, structures deflect
  the wrong way. Needs a cast into a real ruin.
- **Pickup fix, Phoenix sear line, Updraft grounding, glow A/B: all built, none playtested.**
- **A client's Phoenix still never crits** — both crit rolls are gated on `_caster != null`, and the host has no
  Player for a remote client. Needs crit chance/mult sent through the RPC. Separate from the credit fix (done).
- **Phoenix's sear ghost appears completed, not drawing** — final length is unknowable until the dive ends.
  In co-op the caster is usually a client, so the caster sees the completed version.
- **Glow A/B blast radius**: pale colours (Lunar/Holy) shift most, saturated (Blood/Frost) barely. Unassessed.
- MP untested throughout — the harness is single-process.

## 7. Briefly-rejected approaches
- Commenting out the old look at 195 call sites for reversibility — unmaintainable; used a runtime toggle.
- Routing `ToonEmissive` to a `ShaderMaterial` — broke ~40 post-mutating call sites (see §3).
- Routing emissives through `Vis.Painterly` — its emission is masked by design (see §3).
- True mirror reflection off geometry — sends the faelight back through the caster's face.
- Per-frame trail segments for Phoenix's line — each would apply its own `AddBurn`, multiplying the DoT.
- Editing the shared tornado VFX asset/shader to fix the square — placement was the actual bug.
- A saturated `Hot` colour as the general emissive fix — owner disliked it on sight; shader is the real answer.

## 8. Next 3 concrete actions
1. Playtest the exported build: confirm potions/bomb are collectable, Phoenix's line trails then persists, and
   the Updraft tornado no longer floats a square. These are the three unverified owner-reported fixes.
2. Judge the `glow` A/B in game (`glow legacy` / `glow rich`, restart the run between) across Ember/Frost/Holy,
   then either keep Rich as default or revert `Vis.Glow`.
3. Fire FaeSkip into a real ruin wall to exercise the yawed-box deflection path — the one piece of the trace
   the scenario cannot reach.
