# Lunar hidden routes, authored ice wall, and combat fixes

Branch `stone-of-unweaving`, last commit `d9e81db`. **Everything below is UNCOMMITTED.** Build `0 Warning(s) 0 Error(s)`.

## 1. Objective & intended behavior

Two threads. **(a)** Make the Frost Wall / Glacial Vise ice look like Mei's freeze wall and behave like a real
barrier. **(b)** Rewrite the perk tree's HIDDEN capstone routes from stat bundles into MECHANICS — they are the
hardest content in the tree to find, so discovering one should change what a witch can DO, not hand her a number.
Lunar is done as the pilot; the other nine witches are designed but unbuilt (§7 of this file, and the proposals in
the session log).

## 2. Current status

**AUTHORED ICE — done and validated.** Nine procedural rebuilds failed; the user supplied four Meshy ice pillars and
those landed immediately. `IceWall.Build` lays them in a line with a second, shorter, half-step-offset rank behind.
`ice_wall` scenario passes, no `SHADER ERROR`.

**WALL COLLIDERS — done, asserted.** `respec`-style Deck registration makes the wall standable, solid, bolt-blocking
and sight-blocking. Measured: `6 decks · terrain before -0.6 · standable top 3.8 · rise 4.5u`, and standing at the
crest finds the wall underfoot.

**LUNAR ROUTES — done, unplayed.** All three are mechanics now (§3). Eclipse's own numbers retuned alongside.

**DIVINE ROUTES — done, unplayed.** Also mechanics now, to the user's own spec:
- *Sun Cleric* — every 30 Combo the primary fires a GREAT MOTE at the cursor: Fae-boomerang-sized, pierces everything
  (`pierce: 999`), hits for 5 motes' worth, and on touching an ally Blesses them and mends for half its damage
  (0.25s per-ally throttle so a piercing mote cannot chain-heal on one pass).
- *Bulwark Saint* — your SHIELD BREAKING erupts in a Holy nova (`Base()*1.6` in `6.5 * SpellArea`) and drops a
  sanctuary `GroundField` that mends allies and grants 12% damage reduction, lingering 2s after you leave it
  (`Field.Sanctuary` stamps `Player.SanctuaryT`). Scales with Area AND Duration.
- *Archon* — an Intervention RESURRECTS instead of saving: 3s of true immunity, a nova that Flings the pack off
  her, and it reaches downed allies from 15u instead of arm's length.

**ALSO DONE, UNPLAYED:** Glacial Vise fires at the caster's altitude (+ a vertical damage bound — it was an infinite
column); all three charge paths refuse an unaffordable hold and cancel mid-charge; Arcane Blink travels in full 3D;
stun interrupts casts; the azure draught waives Crimson's blood price; 6 glossary keywords added.

## 3. Constraints & decisions (the "why")

**Procedural ice could not reach the reference.** Confirmed over nine rebuilds and seven adversarial reviews (scores
3→4.5→5.5→5→5.5→3.5→5→4.5, oscillating, not climbing). The reference's look needs *anisotropic planar* internal
fracture and reflections containing something OTHER than the ice; isotropic value noise cannot make either. Authored
maps supply both. **Do not restart the procedural path** — `RoundBlock` survives only as a fallback and as the
generator for Sunder spears / the Frost Elemental, which have no authored mesh.

**Shader spaces.** `VERTEX/NORMAL/VIEW` are VIEW space; `MODEL_MATRIX * VERTEX` is WORLD. An early build dotted a
world normal against view-space `VIEW`, which killed *every* view-dependent term (fresnel, reflection, both specular
lobes) — six art passes tuned palettes against dead maths. All view maths is now world space, converted once.

**Textures 4096² → 1024², 86MB → 10.5MB.** Same call the terrain textures already went through. `Ka` stripped from
the MTLs: Godot's PBR importer ignores it but warns every import, and the scenario runner treats any stderr as a
failure.

**Pillar spacing `0.22 × height`.** A pillar is ~`0.52 × height` across, so they interpenetrate by over half their
width. Touching is NOT enough — two pillars whose widest points meet still show daylight above and below. Scale may
only widen, never narrow, or a squashed pillar re-opens the seam.

**Deck colliders are a ROW of small AXIS-ALIGNED boxes**, not one rotated box: `Bolt` and `SightBlocked` both ignore
the `Yaw` field (only the player's `SurfaceHeight` honours it), so an oriented deck would collide as the wrong shape.
Registered in BOTH `Decks` (read this frame) and `PersistentDecks` (survives chunk streaming). Removing them on
shatter is what drops anyone standing on the wall — no special case needed.

**Lunar routes are mechanics with a small stat rider** so the reward still reads as an upgrade at a glance.

**Eclipse Warden's permanent nova fires only from a FULL-CHARGE crescent**, where the ult's version fires on any
Lunar hit. Otherwise the route is strictly better than the ultimate it derives from.

**Lunar Colossus charges like a MINOR** — it accumulates combo *gain* and zeroes on firing (`Player.RouteCharge`,
mirroring `TickMinors`). It originally keyed on the live `Combo` counter crossing a multiple of 50, which silently
demanded 50 hits in one UNBROKEN chain (`Combo` resets to 0 the moment the window lapses) — no real cantrip works
that way, and these routes are drawn in the minor row as cantrips. Its field takes duration from `SpellDur`, damage
from `Base()`/`LunarBonus`, radius from `SpellArea` — a hidden capstone that ignored the player's cards would be a
dead end.

**Keyword tooltips were never broken** — the machinery existed. The gap was (a) unregistered mechanics and (b) the
matcher being case-sensitive by design ("capitalisation is the author's opt-in"), so `fling` in a card was prose.

## 4. Files & major symbols

- `IceWall.cs` (UNTRACKED) — `Pillars()`, `Build()` (authored path + procedural fallback), `RoundBlock` (superellipsoid,
  arc-length rings), `Mat`/`Shard`, `Chunk`
- `shaders/glacial_ice.gdshader` (UNTRACKED) — world-space view basis, Beer-Lambert via baked `COLOR.r`, fake env +
  two specular lobes, `thick_override`, `albedo_mix`
- `assets/models/props/ice/ice_pillar_{1..4}.{obj,mtl,png}` (UNTRACKED)
- `FrostWall.cs` — `WallH` (const, NOT a field), `RegisterObstacle`/`UnregisterObstacle` (Decks), shatter melt
- `Player.cs` — `SilverReaper`/`EclipseDashPermanent`/`EclipseFullChargeNova`/`LunarColossus`, `RecallCrescents`,
  `FireColossusOrb`, `EclipseBlinkVfx`, `EclipseSpeedMul`/`EclipseJumpMul`, `FreeCasts`, `CanAffordCharge`,
  `FinArcaneBlink`, `SpawnFrostWalls`, `SpawnFrostWallMod`
- `Bolt.cs` — `Recalled`, `RecallTo`
- `Enemy.cs` — `UpdateCastAnim` (stun interrupt + snipe cancel), Eclipse-Warden nova hook
- `Status.cs` — `Fling`, `BloodStacks`, `Shatter`, `Combo`, `Weave`, `Execute`
- `Hud.cs` — `LayoutKeywordRuns` plural fallback · `PerkTree.cs` — `LunarRoutes`
- `dev/ai/AiTestRunner.cs` — `ice_wall` scenario

## 5. Tests / validation performed

- `dotnet build -v quiet -nologo` → **0/0** after every change.
- `ice_wall` scenario → passed; `godot.log` clean of `SHADER ERROR`; collider + standing assertions pass.
- **NOTHING in §2's "also done" list has been playtested**, and no scenario covers the Lunar routes.
- `Weaver.cs` shows a ~3000-line diff that is **pure line-ending noise** (`git diff -w` → 0 content lines; the
  content is already at HEAD). Do not "fix" it; stage normally and let `core.autocrlf` normalise.

## 6. Current failures / uncertainties

1. **Lunar routes are unplayed.** Colossus's field is 45% slow for 5s base every 50 combo — possibly oppressive;
   `SlowMul` is the dial. Silver Reaper's recall is capped at 12 blades.
2. **Live 3D char-select ability panel is OWED and unstarted** — user confirmed live 3D + base damage numbers.
   One precedent for a `SubViewport` in the project (the ult-cast PiP).
3. **Seven witches of hidden routes still to design/build** (Crimson, Verdant, Gale, Frost, Forsaken, Ember, Arcane,
   Fae + 3 generic). Proposals exist in the session log; none are implemented.
7. **Archon revives at 55%, not the 50% specified** — 55% is the BASE Intervention revive, so 50% would have made
   the hidden capstone strictly worse than not having it. Flagged rather than applied.
8. **`Interventions` cap was a hard-coded 2** in four places while two perk nodes hand out charges — a bought charge
   could silently not exist. Now `Player.InterventionCap = 10` everywhere.
4. **MP untested throughout** — warded armor sync, ally shield-break cue, per-peer respec stone, and now the wall
   Decks (registered locally on each peer, never verified with 2 peers). `Net.cs` kind 84 client path still untested.
5. `respec_stone` still fails (ceremony can hang, stranding a refund) — see `stone-of-unweaving.md` §6.1.
6. The Vise's clapping slabs now use the authored pillars too; not yet eyeballed.

## 7. Briefly-rejected approaches

Procedural ice: boxes in a row (masonry), tapered capped cylinders (columns/phallic), thin rotated plates (paper
darts), near-cubic boxes (dice), sheared prisms and cones (traffic cones), jittered hexahedra (sharp rubble),
smooth ellipsoids (inflatable rubber), a solid box "skirt" to close base gaps (a visible primitive), `fog_disabled`
(popped like a foreign asset). Also: one rotated Deck for the wall (Yaw is ignored by two of three consumers);
`WallHeight` as a field written by `Build()` (read as 0 by `RegisterObstacle` — colliders sat flat at terrain).

## 8. Next 3 concrete actions

1. Play the Lunar + Divine routes; tune Colossus's slow, Silver Reaper's recall, and the great mote's 30-Combo pace.
2. Live 3D preview in char select (the text/damage panel is done; the SubViewport preview is still owed).
3. Commit. This is a very large uncommitted tree on top of `d9e81db` and the user is actively playing it.
