# Stone of Unweaving

Post-boss respec interactable + the weaver spider that performs it. Branch `main`, **nothing committed**.

## 1. Objective & intended behavior

A carved stone rises where the world boss died. For **60 seconds** it projects one damage-type sigil per equipped
special, each webbed to the rock by energy filaments; the weaver sits on its crown. Press E → chooser → pick one and
she walks down to that mark, takes its thread in her mouth, carries it back to her seat, turns to the player, rears
and works it while the mark shakes — then the mark **bursts** and the level-up opens (+0.5s) with every level
invested in that ability. **NOT single use:** unweave as many as you can fit in the window.

## 2. Current status

`dotnet build -v quiet -nologo` → **0/0**.

- **`respec_max` PASSES.** 8 grooves (5 combos + 3 modifiers at the caps), 8 distinct elements, all 8 unwoven back to
  back, `lit` steps 8→0, `thread taut 0.00→1.00` on every one.
- **`respec_flow` PASSED** as of the burst rework (walk / carry / present / burst, with debris assertions).
- **`respec_stone` FAILS — see §6.1. This is the blocker.** Refund maths, groove count and the clock all still pass
  inside it; the ceremony never ends.

## 3. Scenarios — use the right one

- **`respec_max`** — the widest row + every element + multi-use. Captures 3 shots of the lit row and the chooser, then
  runs live. The only thing that exercises more than one unweave.
- **`respec_live`** — the performance at shipping speed, no captures, no slow motion. For judging punch.
- **`respec_flow`** — the flip-book: `TimeScale 0.12` through the pop so ~22 frames land inside a 0.85s beat.
- **`respec_stone`** — the contract: refund arithmetic, arm→confirm gate, slot bookkeeping, clock.

## 4. Hard-won facts — do NOT re-derive

**A SENTINEL MUST NOT BE A LEGAL VALUE.** `_glyph = new int[n]` zero-initialises and `DamageType.Lunar == 0`, so
`SetGlyph`'s "already showing this type" guard fired on the first call and **never bound `sigil_tex`**. An unbound
`sampler2D` reads as **opaque white** → a fully-lit quad → a flawless white circle (the radial cut-off shaped it),
about 2x the emblem. It survived a saturation floor, an adaptive tint and a bloom cap because it was never a colour
problem. Cost four attempts. Now initialised to -1.

**THE BLOOM BUDGET.** The grove renders with `Glow.Rich`: anything much over **1.0** additive is smeared by the post
chain into a soft ball several times its own size. Every additive shader here caps under 1.0 and lets the glow do the
widening (`energy_trail` 0.42, `burst_ring`, `burst_shard`, `sigil_projection`). A 1.7 cap on the burst produced a
cartoon poof cloud with the shock ring reading as an outline drawn around a blob. **The giant-spider boss inherits
this rule.**

**LOCAL vs WORLD UNITS.** `_face` is scaled by `StoneH/1.30` (=3.5 on the 4.55 stone). The thread's slack read
`1 - len/(StoneH*0.55)` — a **local** length against a **world** constant — so it never fell below ~0.76 and the
thread never went taut, ever. Now measured against the mark→seat span (`Weaver.SeatPos`), and normalised over the
range she can actually cover: the mark floats `ProjDist` in FRONT of the face and she crawls ON it, so the run never
shortens past ~58% of the span — anchoring slack=1 to the distance she *starts* at is what gives the beat its range.

**FRAMES ARE NOT TIME.** Writing a PNG costs ~0.26s of real time and `dt` here is real. A captured run is a
flip-book (3 frames inside a 0.85s burst); an uncaptured one runs 30x faster, so frame-counted waits that work with
captures on cover a fraction of the same beat with them off. Every wait around the ceremony must key off an EVENT.

**Rig** (verified 3 ways). `assets/models/props/weaver_spider.glb`, no clips; all motion is code.
```
Left  (x<0), front->back: { 24, 39, 30, 12, 18 }     hip Bone_0NN -> knee NN-1 -> foot NN-2
Right (x>0), front->back: { 27, 36, 33, 15, 21 }
NOT legs: Bone_003 = abdomen;  Bone_006, Bone_009 = PEDIPALPS
mean L1 0.9247 · L2 0.8131 · reach 1.7378 · rest extension 0.745 · rest pose is a FLAT SPLAY
```
Scale by the **largest AABB axis** (1.70 tall vs 4.51 legspan). Cadence scales **1/√(leg length)** (Froude).
`LookAtFromPosition` is GLOBAL space. `Vis.Painterly` returns **cached shared** materials — never mutate one.
`render_mode unshaded` outputs ALBEDO and **ignores EMISSION** (renders black, compiles clean).
`source_color` uniforms need a **Color**, not a Vector3. Array uniforms of vector types don't marshal — use `float[]`.
On a **convex** rock a straight leg is a chord through the stone; `StanceIn = 0.82` fixed burial + over-extension.
**Turn-gate deadlock:** a hard gate fired `Speed=0` every frame on a cone. Translate along the BEARING, face along the
heading — a spider crabs. **Two authors, one transform:** `PresentToPlayer()` snaps the Basis; calling it every frame
while `Tick` also writes Basis spun her ~50x on the spot. Call it ONCE.

**`u` vs `cu` in the chooser.** `RespecU()` shrinks the cards when the widest row won't fit; anything drawn INSIDE a
card must use `cu`. `DrawCardPanel` was passed full-size `u`, so contents overran the shrunken frame — that was the
reported text clipping. Rarity shrink-to-fit must leave a margin or "LEGENDARY" prints as "LEGENDAR".

## 5. Architecture that must not regress

**The ceremony is EVENT DRIVEN.** `Unweave` starts a callback chain:
`Bite(grab) —done→ GoHome —arrived→ Bite(rear) —done→ BURST`. Her speed derives from leg length and cadence from
Froude scaling, so **every hard-coded duration is correct at exactly one size** — proven twice. The only durations
left are the burst (0.85s) and the 0.5s post-roll, both genuinely VFX lengths.

**Chooser row → groove goes through `RespecShrine.GrooveFor`,** which walks the same skip-untied loop `RefreshSlots`
does. The equipped list COMPACTS on dissolve; the grooves do not. Positional mapping is right exactly once — the
second unweave then threads a corpse and bursts the wrong mark.

**The refund must never be strandable.** Three separate deadlocks have been found here (see §6.1); all had the shape
"a display/animation gate holds a clock the level-up waits on".

## 6. Current failures / uncertainties

**6.1 BLOCKER — `respec_stone`: the ceremony never ends.** After a clean commit (`pending 0 -> 11`, `ceremony 2.78s`)
the run never leaves `GameState.Respec`, so the level-up never opens and 11 banked levels are unspendable with the
ability already dissolved. The weaver logs `extension 3.67–4.11 of reach · moving True` — her walk is not converging,
so `Arrived` never becomes true. Three fixes attempted, **none landed**: bounding `Performing` with a settle tail;
letting `_cerCarryT > 12` satisfy `sheIsDone`; a hard 1.5s backstop on the burst clock. All three live inside
`if (_cerBursting)`, which points at the real answer: **the chain probably never reaches the burst at all** — if
`GoHome`'s arrival callback never fires, only the **12s** carry watchdog can start it, and `respec_stone` waits 1200
FRAMES which at its uncaptured frame rate is likely only 3–5 SECONDS. Next step: log `_cerBursting`/`_cerCarryT`
during that wait to confirm, then either make the watchdog time-sane or make the wait time-based. **Unverified.**

**6.2** Not known whether 6.1 predates this session — `respec_stone` was last run at the previous checkpoint.
**6.3** The 60s clock is nearly theatre: 8 ceremonies cost the stone **2.7s** (it holds in the chooser, through every
ceremony, and through the level-up in solo). Design call, unchanged.
**6.4** `respec_max`'s "debris travelled ≥1.5 glyph radii" assertion is near-tautological — thread fragments start
~8.6 radii out by construction.
**6.5** `assets/models/structures/unweaving_stone.glb` + textures (~20MB) are ORPHANED, zero refs, safe to delete.
**6.6 NEVER RUN A 2-PEER SESSION** — `Net.cs` kind 84 client path still untested.

## 7. Briefly-rejected approaches

Meshy boulder with a baked-in hat; carved rune grooves ("matchboxes glued to a boulder"); glyphs from emissive boxes;
`Game.AddBeacon`; the earlier procedural spider (behind `ShowSpider`, off); the floating ability card + arc shards
(`SpawnSigil`, still in-file, unused); teleporting her to the seat when the climb stalled; the thread's `dissolve`
retract (a thread being put away, not snapped); the five warp-thread rules drawn over the armed card (they arrive ON
TOP of a drawn card, so they read as lines being ADDED).

## 8. Next 3 concrete actions

1. **Fix 6.1.** Instrument `_cerBursting` / `_cerCarryT` through `respec_stone`'s wait, confirm the watchdog-never-
   fires hypothesis, then fix the watchdog and/or the wait. Nothing ships until the refund cannot be stranded.
2. Re-run all four scenarios; `respec_stone` must pass before this is called done.
3. Then: tighten 6.4, and decide 6.3.

## 9. THE WALKER IS A REUSABLE SYSTEM — a giant spider BOSS is coming

**Generalises:** every locomotion constant is derived from the measured rig; binding is by bone name + chain rule, so
a rescaled copy re-binds for free. **Does NOT yet:** (1) the surface source is hard-wired to the rock's sampled 64x40
silhouette shell — a roaming boss needs a terrain-backed source behind the same interface; (2) per-frame cost is
unbounded (10 legs x surface sample + IK every frame) — LOD or fixed-rate solve first; (3) no body pitch/roll on
slopes; (4) MP — drive the gait from replicated velocity as garnish, never let it feed back into simulation.
**And carry §4's bloom budget across** — a boss's VFX will hit it immediately.
