# Hidden routes as mechanics — Crimson's blood economy, and how a route communicates itself

Branch `stone-of-unweaving`, last commit `d9e81db`. **Everything below is UNCOMMITTED.** Build `0 Warning(s) 0 Error(s)`.
Companion handoff: `lunar-routes-and-ice-wall.md` (Lunar routes + the authored ice wall).

## 1. Objective & intended behavior

Rewrite each witch's three HIDDEN perk-tree routes from stat bundles into MECHANICS — they are the hardest content in
the tree to find, so discovering one should change what she can DO. Lunar, Divine and **Crimson** are done; six
witches remain. Along the way, fix what the design review turned up in Crimson's base kit, and establish how an
unlocked route tells the player it exists.

## 2. Current status

**CRIMSON — all three routes built, asserted, unplayed.**
- *Bloodletter* — her lash had applied Bleed through **no path at all** (every bleed source was optional gear). Now
  every landed hit opens a wound, and the wound **deepens**: +1s per hit, +2s on a crit, capped at
  `Enemy.BleedStackCap = 10f`. Duration stacks; dps stays best-of (`Base()*0.30`, `*0.45` on a crit).
- *Sanguine Lord* — crossing INTO max Blood Stacks grants a red armor charge and fires a **free full-charge Crimson
  Tide**. No HP price, no stacks spent.
- *Crimson God* — every 50 Combo, an X of blood down her aim line: 30u (`× SpellRange`), always crits, pierces
  everything in its path, opens a wound in each victim.

**CRIMSON BLOOD-STACK DUMP — reworked.** Four fixes in `ConsumeBloodStacks`/`AddBloodStack`: a tap no longer drains
the bank (gated at `DumpCharge = 0.5f`); spend scales with the CAP rather than a hard-coded 6 (over half a full bank
was unspendable, and `BloodStackBonus` made that worse); overflow at the cap mends instead of being voided; the nova
joined the stat system (it was a raw `en.Hurt` — no `HurtCredit`, no crit, no lifesteal, alone among her bursts).

**BLOOD AURA — retinted.** Was a `Vis.Torus` at emission 1.4 burning at constant full strength ("kinda ugly"). Now
`soft_ring.gdshader` on a `Game.ConformDisc`, brightness driven by **occupancy**: faint stain when empty, lit
boundary in proportion to foes inside, flare on each aura kill.

**ROUTE COMMUNICATION — built (see §3).** No banners; chips; a Grimoire page; four per-route tells.

## 3. Constraints & decisions (the "why")

**HOW A ROUTE COMMUNICATES ITSELF — user directive, applies to all six remaining witches:**
- **No HUD banners for witch mechanics.** Top-centre is for WORLD events/objectives only. "BLOOD BRIMS OVER" was
  removed; the tell is the Blood meter itself flaring (`Player.BrimFlash`).
- **Combo-gated routes ARE cantrips** — they charge off the same combo counter a minor does, so they draw as chips in
  the minor row with a live progress fill, wearing a GOLD frame to read as "found in the tree".
- **The TAB sheet explains what a found path DID** — `HIDDEN PATHS n/3` in the Grimoire.
- **A route's UI exists only while that route is on.**

**Crimson specifics.** A dump of 12 settles at 1, not 0 (the release path re-banks one stack on a full charge). Kills
refund stacks mid-assertion, so assert the spend in an EMPTY arena. The brim deliberately does not consume the bank
(auto-dumping would undo the tap/hold split) and fires only on the TRANSITION into the cap. `FireCrimsonTide(1f)`
also runs `ApplyChargedMods`, so the free cast delivers her equipped modifier.

**Bleed.** Best-of by default; stacking is **opt-in per call** (`Bleed(..., stack: true)`, network flag bit 4) — every
other bleed in the game shares that method and Blood Rot would become permanent. The stack is
`Max(_bleedT, Min(_bleedT + dur, cap))`: the outer `Max` is NOT redundant, or a single stacking hit would CUT a 14s
Blood Rot to the 10s cap. Ticks cannot crit (`HurtFrom(..., crit:false)`). **No blood/bleed damage stat exists
anywhere** — Blood is the only element whose DoT has no multiplier. A bleeding foe **already ruptures on death**
(`_bleedDps * 1.2` in 5u), which is why stacking DURATION matters more than intensity.

**Rendering.** The aura/reach rings are NOT children of the player — `ConformDisc` bakes terrain height per vertex.
Rebuild on a throttle (>1u moved), never per frame. Additive output past ~1.2 is smeared by `Glow.Rich`. **Never tint
an additive ring with `DamageTypes.Col(Holy)`** — it is a pale near-white and clips to flat white; use a saturated
sibling. **An X fired directly away from the camera cannot read as an X** (it foreshortens to a dot at the
crosshair) — the blades face the caster and the X travels. `Rotation.z` rotates about GLOBAL Z, not the travel axis.

**Combo-gated routes charge like MINORS** (superseded the original rule). They accumulate combo *gain* via
`Player.RouteCharge` and zero on firing, exactly as `TickMinors` does. Keying on the live `Combo` counter crossing a
multiple — which is what shipped first — quietly required 50 hits in ONE UNBROKEN chain, because `Combo` resets to 0
when the window lapses. Nothing else presented as a cantrip behaves that way. Assert it by charging partway, BREAKING
the chain, and proving the banked progress survives.

**Harness.** A scenario that KILLS things opens the level-up screen, which takes the game out of `GameState.Playing`
and stops `Player.Combat` entirely — call `Game.DebugClearLevelUp()` before any input-driven section that follows
kills, and again before a capture. A red VFX cannot be judged from behind Crimson (robe + aura + crit numbers are all
the same red); fire, THEN swing the camera 80°, and re-aim afterwards or the next test misreads a miss as a failure
to fire. Route descriptions must be ≤ ~50 chars for the perk panel, and WRAP in the Grimoire (narrower column).

## 4. Files & major symbols

- `Player.cs` — `Bloodletter`/`SanguineLord`/`CrimsonGod`/`SunCleric`/`BulwarkSaint`/`Archon` + `SilverReaper`;
  `ConsumeBloodStacks`, `AddBloodStack`, `DumpCharge`, `BloodBrim`, `BrimFlash`, `BrimCount`, `FireBloodLashing`,
  `BloodLashVfx`, `UpdateAura`, `FlashAura`, `UpdateArchonReach`, `ArchonReach`, `LiveCrescents`, `RouteMeters`,
  `SanctuaryResistPct`, `InterventionCap`, `DebugMarkRoutesDone`/`DebugResetComboRoutes`/`DebugAddCombo`
- `Enemy.cs` — `Bleed(..., stack)`, `BleedStackCap`, `BleedRemaining`
- `Hud.cs` — `DrawBloodStacks` (spend preview, brim flare, `+14*u` label), `DrawMinors` (route chips),
  `DrawFoePips` (wound-depth vessel fill), Grimoire `HIDDEN PATHS`
- `Status.cs` — `StatusId.Sanctuary`; `Bleeding` now reports depth · `PerkTree.cs` — `CrimsonRoutes`
- `dev/ai/AiTestRunner.cs` — `blood_dump`, `lunar_routes`, `divine_routes`

## 5. Tests / validation performed

- `dotnet build -v quiet -nologo` → **0/0** after every change.
- `blood_dump` → passed. Tap `12 → 12`; full hold `12 → 1`; preview `12 of 12`; armed dump `5 → 0` foes; overflow
  heals. Bloodletter off `bleeding=False` / on `bleeding=True` (same swing, same foe); wound `1.74 → 7.42s`;
  25 stacking hits → `10.00s`; a stacking hit on a 14s rot leaves `14.00s`. Brim: `12/12` unspent, `armor 0 → 1`,
  ring `264.5 → 183.5 hp`, `brims 1 → 1` at the cap. Lashing: `4/4` struck and bled, foe past 30u and foe off-line
  both untouched, fires on crossing 50 not at 49.
- `lunar_routes` → passed. Tapped primaries `0` recallable; one full-charge sweep `1`, chip reports `1`; recall
  `1 → 0`. ORB `frac 0.64` at combo 32; crossing 50 fires the orb.
- `divine_routes` → passed. Archon's ring renders gold + terrain-conforming on Divine, fully absent once cleared.
  SUNMOTE `frac 0.60` at combo 18; crossing 30 fires the great mote.
- `perk_audit` → all six route-description clip warnings cleared. (The 5 "dead Forsaken perks" once reported here
  were a HARNESS blind spot, not a tree bug — see `hidden-routes-verdant-gale-frost.md` §5. Audit is clean now.)
- Inspected by eye: aura idle/occupied/flare, the pip row at 4K, the LASH/ORB/BLADES chips, `HIDDEN PATHS`, both
  bleed pips side by side, the lashing X from the side, and the Archon ring on/off.

## 6. Current failures / uncertainties

1. **Nothing here is playtested.** The tap/hold dump split is the biggest feel change in Crimson's kit.
2. **The Archon ring's MP gating has never fired** — a solo run cannot down an ally, so `divine_routes` forces it via
   `DebugForceReachRing`. Geometry/colour/fade proven; `NearestDownedAlly` untested. Needs two peers.
3. **MP untested broadly** — warded armor sync, per-peer respec stone, wall Decks, and now the stacking-bleed net
   flag. A real two-client pass is overdue.
4. **Bleed VFX density unjudged** — every bleeding foe flicks a slash every 0.3s, and a 10s cap keeps them lit far
   longer than the old 1s. Nothing looked cluttered, but the user has cut a VFX before for firing too often.
5. **The lashing X reads from the SIDE, not from the caster's own view** (anything fired away from the camera
   foreshortens). A screen-facing flash near the reticle would fix it if it matters.
6. **Archon's ring also requires `Interventions > 0`** — my addition, not asked for. Showing a reach she cannot use
   would be a lie, but it is worth confirming.
7. ~~5 dead perks in Forsaken's tree~~ — RESOLVED: a harness blind spot, not a tree bug. `perk_audit` reports 0 dead.

## 7. Briefly-rejected approaches

A HUD banner for a witch mechanic (top-centre is world events). Auto-dumping the bank at the cap (undoes the tap/hold
split). Making `Bleed` stack globally (Blood Rot becomes permanent). An X whose CROSS-SECTION is the X (foreshortens
to a dot). A thin depth bar along the pip's bottom edge in the keyword's own colour (indistinguishable from the pip's
own frame). Asserting the brim via `ArmorCount` (foes break charges, so a net decrease hides a re-fire).

## 8. Next 3 concrete actions

1. Play the three Crimson routes + the tap/hold dump split; tune `DumpCharge` (0.5 is a guess) and the bleed density.
2. Do the six remaining witches' routes (Verdant, Gale, Frost, Forsaken, Ember, Arcane, Fae + the generics), applying
   §3's communication rules as each is built.
3. Commit. The tree is very large and uncommitted on top of `d9e81db`, and the user is actively playing it.
