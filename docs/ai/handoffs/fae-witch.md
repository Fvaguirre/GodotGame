> **SUPERSEDED** by `fae-witch-initalimplementation.md`. This file is the PRE-BUILD SPEC, kept for the reasoning
> behind the design decisions. For current state, files and open items, read the newer handoff.

# FAE WITCH — the 10th playable witch (SPEC — no code written yet)

## 1. Objective & intended behavior
Add **The Fae Witch** (witch index 9, `DamageType.Fae`) as a playable speedster.
- **Primary** — a boomerang faelight: flies out along her aim ~18u, flips, returns to her LIVE position,
  piercing and damaging everything on both legs (each foe hit once outbound, once inbound).
- **Secondary (charged right-click)** — summons **fae guardians**: spirit orbs that orbit her in rows of 6,
  damaging foes they physically touch. Tap = 1, full charge = max. Base max 12 (2 rows), game max 20.
- **Passive (Wild Magic)** — every Fae damage instance has a 15% chance to apply a random debuff.
- **Ults** — Dance of the Butterfly / Glamour / Heartbloom (§3).

## 2. Current status — CORE KIT BUILT, 0 Warning(s) 0 Error(s) (full `--no-incremental` rebuild), UNPLAYTESTED
- **Built:** `FaeBoomerang.cs` (primary), `FaeGuardian.cs` + `FaeBatch` (secondary), Wild Magic passive,
  charged-mod delivery, and witch 9 registered across every index surface (selectable in CharSelect + `witch fae`).
- **Ults BUILT:** `ButterflyDance.cs`, `FaeGlamour.cs`, `Heartbloom.cs` + `UltKind.ButterflyDanceUlt/Glamour/
  Heartbloom`, `ActivateUlt` cases, `UltChoiceSet`, `UltName`/`UltPitch`/`UltDesc`, HUD duration meter. UNPLAYTESTED.
- **HUD:** `Hud.DrawFaeGuardians` — one pip per orbit SLOT in rows of 6 mirroring the real ring, pips of the
  next-expiring batch pulse, bar drains that batch's clock. Fed by `Player.FaeSlotLeft()` (per-slot seconds, 0=empty).
- **NOT built yet:** the +max-guardian cards, her affinity cards, ally ghost rendering of guardians/ults.
- **`UltActiveT` is an explicit ALLOW-LIST**, not a generic countdown — an ult missing from it shows a duration meter
  that never drains. The Fae ults tick their own entry but never flip `UltActive` there; their NODES own the end.
- **Dance makes `_cam.TopLevel = true`** so the lens stops inheriting her 28 u/s zigzag. Every exit path MUST reach
  `EndButterflyDance()` or the camera stays detached above an empty ring — a softlock. Guarded on Downed + invalid
  Caster + duration. `Player.Move()` early-outs for the whole ult; Dance sets her position directly.
- Prerequisites already shipped: `DamageType.Fae`, `FaeSkip.cs` (universal finisher), the three `fae_*` shaders.
- **Bug found and fixed while wiring:** `Game.cs:StartScenarioRun` clamped the witch index to `0..8`, which would
  have silently snapped Fae back to Arcane with no error. Now `0..9`.
- **Warning trap:** `dotnet build -v quiet` reported 0/0 while `--no-incremental` surfaced 2 real CS0108 warnings
  (`Owner` hides `Node.Owner`). Fields renamed to `Caster` (the `Guardian.cs` idiom). VERIFY WITH A FULL REBUILD.
- **`render_mode unshaded` OUTPUTS `ALBEDO`, NOT `EMISSION`.** `fae_wing.gdshader` shipped with `ALBEDO = vec3(0.0)`
  and all its colour in EMISSION → every wing/petal rendered pure black, and with `blend_add` black is INVISIBLE. The
  build was clean and the log had no SHADER ERROR; the only symptom was "the guardians look like spheres" — because
  the core was all that drew. Match `fae_orb`: write ALBEDO.
- **NO SPHERES.** `VISUAL_DIRECTION.md` forbids "every effect is a glowing sphere" / "particle systems without
  authored shapes". Both effects were `Vis.Sphere` + a trail. Replaced with authored `fae_star.gdshader` bodies
  (billboarded N-point star) + `fae_wing.gdshader` petals. Check this BEFORE writing VFX, not after.
- **Her primary must call `OnHitDirectNormal`, not `OnHitDirect`.** `OnHitDirect` registers as a CHARGED hit and pays
  no `S.ManaGain`, so her left-click returned zero mana while every other witch's primary funds their next charge.
  The guardians deliberately KEEP `OnHitDirect` (charged) — 20 orbs paying mana-per-hit would be a mana fountain.

## 3. Constraints & decisions (durable — the "why")

### Guardians
- **Collision is PER-GUARDIAN, never a shared aura.** Owner rejected a shared per-foe cooldown outright:
  the fantasy is dancing through the horde with individual orbs connecting. *"the space the fae guardian sits
  on needs to physically collide with an enemy otherwise what's the point of making it look this way."*
- **Re-hit: one hit per foe per guardian per ~0.5s sweep.** This is naturally bounded WITHOUT a shared
  cooldown, because a foe only touches the orbs whose arc physically sweeps it — not all 20. DPS is a
  function of orbit speed × row count × HER MOVEMENT, which is the point.
- **Rows of 6, alternating radius + counter-rotation** so stacks read as distinct rings. A partial row
  (e.g. the 2 at max 20) spaces its members EVENLY around the ring, not adjacent, or it looks broken.
- **Lifetime is PER-BATCH, 6s base**, started at that batch's cast. Older batches expire while newer ones
  persist; a guardian simply vanishes from where it sits. This is intended, not a bug.
- **At cap, a new cast EVICTS the oldest batch.** A tap must never feel dead.
- **Charge → count is linear 1→max at a FLAT mana cost**, so full charge is always the efficient play.
- **Full charge only: the first guardian of that batch to connect fires ALL equipped mods** at that foe —
  the same payload a normal charged right-click delivers, just delivered by the orb instead of directly.
  Tap-cast guardians carry no mod.
- **MP: do NOT sync 20 orbs/player as transforms.** 4 players × 20 = 80 entities, and the 30-foe snapshot
  cap already bit us once. Orbit position is deterministic from (batch spawn time, index, row, player pos),
  so allies reconstruct ghosts from a compact per-player batch list. Damage stays owner-side via `HurtCredit`.
- `CrescentOrb.cs` is the closest precedent: persistent orbiting damage + per-foe `_hitCd` dictionary +
  owner-simulated/ghost-synced. Read it before writing the orbit.

### Passive (Wild Magic)
- **15% per Fae damage instance, with a ~1.5s PER-ENEMY internal cooldown.** Without the ICD, a piercing
  double-hit primary plus 20 persistent orbs produces dozens of procs/sec — a slot machine and an MP RPC storm.
- **Weighted, not uniform.** `flung` / `knocked back` weighted DOWN — they yank foes out of an ally's melee
  and are anti-social in co-op. `heal the enemy 10%` stays rare (it is a deliberate wild-magic downside).
- **Exclusions:** `heal the enemy` and `puppeted+friendly` never apply to bosses/minibosses (owner's call on
  the heal; puppet extends it because `PuppetTgt` retargeting a boss is a mess). Note `Enemy` already makes
  warded archers immune to fling.
- **Table (~18):** burn, chill-slow, frozen, rooted, stunned, 10% max-HP doom, puppeted+friendly 2s, poisoned,
  arcane marked, flung, knocked back, living bombed, heal-enemy 10%, **bleed, sunder, damage-amp mark (`MarkT`),
  hex tether** — the last four added because they already exist in `Enemy.cs`/`ModType` and sell "wild magic".

### Ults (3, matching every other witch; `UltKind` goes 27 → 30)
- **Dance of the Butterfly** (10s) — a large ground field with pink butterfly particles. She transforms into a
  streaking flash of pink energy that zigzags the field laying crossed/uncrossed slashes.
  - **Each slash is a REAL damage instance along its line**, and her flash body damages on contact — so the
    passive rolls per slash. Slash rate is the DPS knob. (Rejected: slashes as pure VFX over a field tick.)
  - **Camera: fixed OVERHEAD looking down**, the whole ring readable. WASD slowly slides THE FIELD, not her.
    This is a new camera mode — `tp3` pulled up and tilted was rejected as letting the far edge leave frame.
  - Full immunity for the duration — reuse the existing `Player.FullyImmune`.
- **Glamour** (13s assumed) — fairy-dust puffs spawn **2 illusions** of the witch (tier → max 6). They run
  randomly inside a 20u circle centered on her and each fires a Legendary FaeSkip at the largest enemy cluster
  in range every 2.5s (tier → 2.0s), **staggered**. Passive applies to their damage; kills/XP credit her.
  - **Both evos active (Merry Dance + Changeling) BUT the stagger HARD-CAPS concurrency at 2 live FaeSkip
    instances = 8 fields** (owner's number). Uncapped this is ~35 casts × 4 fields ≈ 120 live `GroundField`s —
    straight past the AoE fan-out budget rule that froze MP. The cap is enforced by the stagger itself: an
    illusion whose turn comes up while 2 instances are live simply waits. NOTE: fields outlive the flight that
    laid them, so "2 instances" is counted as **2 in-flight FaeSkips**, with a total illusion-field ceiling
    (oldest evicted) so the world can't accumulate past ~8-12. Counting fields inside the cap instead would
    throttle so hard the 6-illusion / 2.0s tier upgrades would buy almost nothing — flag if that's wanted.
  - Illusions are non-colliding, un-targetable, draw no aggro. She keeps normal control.
- **Heartbloom** (13s assumed) — a flower unfurls in front of her, shedding shimmering pink mist into a large
  circle. **Anchored where cast** (a placed zone the team fights around), not following her.
  - Allies + self regen **0.75 mana/sec base → 1.5 at tier**. Owner kept this deliberately: **the Fae witch
    carries a 3-mana bar** (`ManaMax = 3f`, like Divine), so 0.75/s fills HER bar in ~4s rather than the 2.7s a
    default 2-bar would take. Allies on a 2-bar still fill in 2.7s — intended. FaeSkip's field gives 0.2/s.
  - Every 1s, enemies inside take **5% max HP** Fae damage and are **guaranteed** a passive proc.
    - **Bosses/minibosses capped at 1.5%/s** — 5% for 13s is 65% of a boss's bar. Matches the cap precedent
      Arcane Storm already set.
    - **Guaranteed procs exclude the heal-enemy roll** (a support ult that heals the boss every second is a
      trap) and are capped at ~8 foes per tick under the fan-out budget rule. Random 15% procs keep the full table.

### Identity / stats
- **No model work needed.** `WitchModel` is PROCEDURAL (primitives tinted by `WitchColor(idx)`); the authored
  GLB is an optional swap and only Lunar has one. She needs a `WitchColor` case → Fae pink. Owner confirmed:
  *"The model is the same for all of em now… the third person is just the dress with the colored hair."*
- **Fastest flat speed + an extra jump, but Gale keeps her agility.** Fae `Speed = 10.4` (Gale 10.1) and
  `JumpsMax + 1`; Gale retains her extra DASH charge, post-dash guard window, and airborne damage bonus.
  Fae is *fast*, Gale is *agile* — otherwise Fae eats Gale's identity wholesale.
- Proposed line: `MaxHp 95`, `DmgResist 0.10`, `DamageMul 0.95`, **`ManaMax 3f`** (owner: her kit and Heartbloom
  are balanced around a 3-mana bar). Bars: Dmg 3 / Move 5 / Resil 2 / Sustain 2.

### Starting numbers (chosen by Claude, TUNABLE — owner will tune in play, not on paper)
All damage expressed against `Base()`, the same scale FaeSkip uses (its pass-through is `Base() * 1.6`).
- **Boomerang** — 18u out, 34 u/s outbound / 40 u/s return (snappier coming back), 0.9u hit radius,
  `0.55 * Base()` per hit → ~1.1 Base total on a foe caught both ways.
- **Guardians** — orb visual radius 0.35u, collision 0.6u (generous so touches actually register).
  Rows at **2.6 / 3.6 / 4.6 / 5.6u**, counter-rotating per row, one revolution ≈ 2.2s (~1.6 rad/s).
  `0.30 * Base()` per touch, 0.5s per-foe-per-guardian ICD, 6s batch life.
  A foe parked in one row's path eats ~2.7 hits/sec from that row — stacking rows widens coverage, and
  moving through the ring is what actually multiplies hits.
- **Dance of the Butterfly** — field radius 14u, 10s, zigzag ~28 u/s, WASD slides the field ~3 u/s.
  ~5 slashes/sec, each an 8u line ~1.4u wide at `0.5 * Base()`; flash-body contact `0.35 * Base()` on a
  0.4s per-foe ICD.
- **Glamour** — **13s**, 2→6 illusions, 2.5→2.0s cadence, 20u circle.
- **Heartbloom** — **13s**, radius 12u, 0.75→1.5 mana/s, 5%/s max-HP (1.5%/s bosses+minibosses).

## 4. Files & major symbols (all NEW work unless noted)
- `FaeRing.cs` (NEW): ALL guardians as ONE node. **A per-orb node cost 8-11 fps at a full ring** — not the orbs, the
  per-orb architecture, every part of it x20: 20 `_Process` hops, ~120 draw calls, 20 GpuParticles3D trails, 6
  OmniLights, 40 ShaderMaterials re-uploading uniforms, and `Enemies.ToArray()` PER ORB PER FRAME (20 copies of the
  whole enemy list, 60x/sec, all garbage). Rewritten on the repo's own scatter convention (TreeField/PropField):
  orbs are structs, 2 MultiMeshes draw bodies+wings, ONE light, and the enemy list is filtered to the ring's
  neighbourhood ONCE per frame before any orb is tested — O(orbs x allEnemies) becomes O(allEnemies + orbs x nearby).
  **Per-orb collision is preserved** (own body, own per-foe cooldown) because that was the explicit requirement.
  Unused slots are scaled to ZERO rather than removed — resizing a MultiMesh reallocates its buffer.
- `FaeBoomerang.cs` (NEW): out-and-back piercing projectile; per-foe hit set that RESETS on the flip.
- `ButterflyDance.cs`, `Glamour.cs`, `Heartbloom.cs` (NEW): the three ults.
- `Player.cs`: `FaeWitch` bool; `WitchIndex` (add `FaeWitch ? 9 :`); `WitchDamage` (`9 => DamageType.Fae`);
  `JumpsMax` (`(GaleWitch || FaeWitch) ? 1 : 0`); guardian batch list + orbit tick; `WildMagicProc`.
- `Game.cs:ConfigureWitch` — `case 9` (speed/HP/resist/DamageMul, `FaeWitch = true`).
- `CharSelect.cs:Witches` — 10th roster entry. `RunStats.WitchName`, `WitchModel.WitchColor`,
  `DevConsole.Witches`, `PerkTree.WitchCount` (9 → 10, point her at `GenericRoutes` initially).
- `Player.UltKind` +3; `Hud.UltName`; the ult Legendary/Epic card pools in `Upgrade.cs`.
- `Net.cs`: guardian batch sync (compact, NOT per-orb), boomerang broadcast, 3 ult ghost states.

## 5. Validation plan
- `dotnet build -v quiet -nologo` → 0/0 after each step.
- **Owner must approve any scenario before it runs** (standing rule) — propose a `fae_witch` scenario covering:
  boomerang double-hit accounting, guardian row layout at 6/12/20, per-guardian re-hit spacing, batch expiry
  order, evict-at-cap, mod delivery firing once, passive ICD honored, and each ult's damage cadence + caps.
- The existing perk/affinity-card harness asserts every witch has ≥3 low-rarity affinity cards — adding a 10th
  witch WILL fail that check until her cards exist (see §6).

## 6. Open / deferred
- **Affinity cards + "fae fantasy" +max-guardian cards DEFERRED** by owner ("lets do that later"). The
  level-up and purple-effigy pools need the guardian-cap ladder 12 → 20. Harness will fail until then.
- Glamour's cap counts **in-flight** FaeSkips, not their fields (see §3) — confirm if fields should count too.
- Every number in §3's "Starting numbers" is a first guess to be tuned in play, NOT a balanced value.
- Perk tree for witch 9 is a generic stub; the data-driven perk rewrite is still pending elsewhere.
- MP untested throughout — the harness is single-process.

## 7. Briefly-rejected approaches
- Shared per-foe cooldown across the whole orbit — bounded the damage but made the ring an aura (owner vetoed).
- Slashes as pure VFX over a field tick in Dance — cheaper, but the slashes stop meaning anything.
- `tp3` pulled up and tilted for Dance's camera — the far edge of the circle leaves frame.
- Heartbloom following the witch — a speedster dragging the safe zone away from her team.
- Illusions mirroring the player's actual FaeSkip build — wildly variable, unbalanceable.
- Authoring a new GLB for her — unnecessary; the procedural body is the shared model (owner corrected me).

## 8. Next 3 concrete actions
1. **Playtest the core kit** (`witch fae`): guardian orbit readability at 1/12/20, whether the boomerang's return
   leg reads, whether Wild Magic procs feel like texture or noise. Every number in §3 is a first guess.
2. Build the three ults in order Dance → Glamour → Heartbloom (Dance needs the new overhead camera mode;
   Glamour and Heartbloom are mostly compositions of existing systems).
3. Her cards: the +max-guardian ladder 12 → 20 for the level-up + purple-effigy pools, and the ≥3 low-rarity
   affinity cards the harness demands.
