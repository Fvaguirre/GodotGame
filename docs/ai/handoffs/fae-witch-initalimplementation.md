# FAE WITCH — initial implementation (supersedes `fae-witch.md`, which was the pre-build spec)

## 1. Objective & intended behavior
Ship **The Fae Witch** (witch index 9, `DamageType.Fae`) as a playable speedster.
- **Primary** — `FaeBoomerang`: flies out ~18u, flips, returns to her LIVE position, piercing both legs.
- **Secondary** — charged summon of orbiting **fae guardians** (rows of 6; base 12, game max 20).
- **Passive — Wild Magic** — 15% of Fae damage instances apply a random debuff.
- **Ults** — Dance of the Butterfly / Glamour / Heartbloom.
Renames done first: `Stellar` → **Fae**, `Starskip` → **Fae Skip**, all 5 upgrade paths re-themed to folklore.

## 2. Current status — builds `0 Warning(s) 0 Error(s)`; owner-playtested iteratively
Everything below is IN and confirmed by the owner in play unless marked otherwise.
- Kit: boomerang, guardian ring + batching, full-charge mod delivery, Wild Magic (owner: VFX "soooo goooood").
- All 3 ults live. Dance validated by the owner after 4 rounds of fixes.
- HUD `DrawFaeGuardians`: one pip per orbit SLOT in rows of 6, next-to-expire pips pulse, bar drains that batch.
- Card integration: Overcharge → guardian damage, Spell Duration → guardian lifetime, Pierce hidden from her.
- Ally buffs: Dance = ×1.5 move to wardens+minions (not area-gated); Heartbloom = +20% resist inside (caster too).
- MP ghost sync for both ults (see §3). **Untested — the harness is single-process.**
- NOT built: her affinity cards + the +max-guardian card ladder (owner deferred, "lets do that later").

## 3. Constraints & decisions (durable — the "why")
### Guardians
- **Per-orb collision, never a shared aura.** Owner vetoed a shared per-foe cooldown outright: the fantasy is dancing
  through the horde with individual orbs connecting. It self-limits because a foe only touches the orbs whose arc
  sweeps it, so DPS = orbit speed × row count × HER MOVEMENT.
- One hit per foe per guardian per ~0.5s. Batch lifetime (6s × `SpellDur`), evict-oldest at cap, slots held for life
  (no reflow — owner: "they simply vanish from where they were"), slot order `0,3,1,4,2,5` so partial rows spread.
- **A MultiMesh/instanced rewrite was BUILT AND REVERTED — do not retry it.** It fixed the fps but destroyed the look
  the owner had approved. The 8-11 fps cost was never the node count; it was, in order: `Enemies.ToArray()` PER ORB
  PER FRAME (20 copies of the enemy list, 60×/s, all garbage), 40 per-orb ShaderMaterials re-uploading uniforms, and
  6 OmniLights. Fixed invisibly via `Player.FaeNear` (one shared filtered list), shared static materials, one light.
- **Spell Area scales the WHOLE ring**: orbit radius, orb size AND hit radius. Radius-only made +area *worse* — 6 orbs
  on a bigger circle leave bigger gaps. Read from one `Area` accessor so nothing double-applies.

### Rendering (bit us repeatedly)
- **`render_mode unshaded` outputs `ALBEDO`, NOT `EMISSION`.** `fae_wing` shipped writing EMISSION with black albedo →
  additive black → INVISIBLE. Build was clean and the log had no SHADER ERROR; the only symptom was "the guardians
  look like spheres", because the core was all that drew.
- **NO SPHERES.** `VISUAL_DIRECTION.md` forbids "every effect is a glowing sphere". Bodies are authored `fae_star`
  billboards; wings/petals/leaves are `fae_wing` (a bare quad on a painterly material renders as a RECTANGLE — that is
  what made Heartbloom's first leaves look wrong).
- **Ground fields must not be flat quads** — terrain slices them. `GroundField` already used a `Decal`.
  `SpawnGroundSigil` / `SpawnGroundSigilLinger` / `SpawnBurnMark` converted to Decals.
- **But a Decal was WRONG for the Fae fields**: its emission is not masked by the texture alpha, so it lit the whole
  projection box as a **bright square**. Dance/Heartbloom use ONE layer instead: a terrain-conforming mesh
  (`Game.ConformDisc`) running `fae_mist`. Conforms like a decal, animates like a shader, no corners to glow.

### Balance / systems
- Primary must call **`OnHitDirectNormal`**, not `OnHitDirect` — the latter registers as CHARGED and pays no
  `S.ManaGain`, so her left-click returned zero mana. Guardians deliberately keep `OnHitDirect` (20 orbs paying
  mana-per-hit is a fountain). FaeSkip field mana halved 0.2 → **0.10**.
- Wild Magic: the ICD is checked BEFORE the dice and stamped only ON SUCCESS — stamping on every attempt would turn
  the rate into a ceiling and the passive would feel dead. Weighted (fling/knockback down, they yank foes out of an
  ally's melee); heal + puppet never on bosses; `_wildCd` pruned every 4s or it leaks one entry per foe ever hit.
- **`S.Pierce` is completely dead for her** — the boomerang pierces by design and ignores the stat. Its only other
  reader is `FinFull`, which belongs to the **RETIRED, unobtainable** Witching Hour. She is now in `FiresBolts`.
- **DURATION MISMATCH, fixed game-wide.** Meters drain at `dt/DurMul`, so a node handed a RAW duration ends while the
  HUD still shows time left. Nodes now get `dur * DurMul` (Fae ×3, Cyclone, Blizzard, FrostElemental, DeepFreeze,
  ArcaneStorm; Barkskin's `_barkT` too — its bar was promising immunity that had already expired). GroveGuardian and
  WildSwarm went the OTHER way: animation-driven, so their meters now drain raw. GroundField ults untouched —
  `Field.cs` already scales `Dur` by `SpellDur`, and scaling here too would double-apply.

### Dance of the Butterfly
- Owner spec: "basically Psylocke's ult" — no hands, no casting of anything, WASD steers the ring from overhead.
- `_cam.TopLevel = true`. **Mouse look writes the camera in `_Input`, not `_Process`** — it had to be guarded there or
  the first mouse movement rips the camera off the overhead look and nothing can win it back.
- Input is blocked at FOUR entry points: primary/charge, finisher keybinds, gamepad slots, and **minors** (which fire
  on their own timer and were going off unprompted mid-ult). `SetPrimitiveFpVisible(false)` hides the body AND both
  glove arms — `_bodyModel.Hide()` alone left her hands on screen.
- `_Ready` must NOT read `GlobalPosition`: Player does `AddChild` THEN sets position, so `_Ready` runs at the WORLD
  ORIGIN — the first waypoint was picked there and she streaked out of the ring. Deferred to first `_Process`, plus a
  hard containment clamp at 94% radius.
- One wave at a time: re-arming the floor pulse on every slash (5/sec) strobed instead of travelling.

### Multiplayer
- **A ghost is the MECHANISM, not decoration**: speed/resist are simulated on each warden's own machine, so an ally
  can only receive a buff from THEIR copy of the ult. `GrantMana`/haste sit above the `if (Remote) return;`, damage below.
- Dance **streams per tick** (`Net.DanceState`, beside `GuardianState`) because it slides with WASD; its ghost frees
  itself after 1.2s without an update. Heartbloom is anchored → one-shot `BroadcastVfx` kind **75**.
- Ghosts skip building the streak — it is positioned from `Caster.GlobalPosition`, which a ghost lacks, so it would
  render at the world origin.

### Identity
- No model work: `WitchModel` is procedural, tinted by `WitchColor`. `WitchKeys` MUST stay roster-length or
  `KeyFor(9)` returns null and `ModelAssets.Has(null)` **throws on Confirm** (now null-guarded too).
- Fastest flat speed (10.4) + 3rd jump; Gale keeps the extra dash, guard window and airborne bonus. `ManaMax = 3`.

## 4. Files & major symbols
- NEW: `FaeBoomerang.cs`, `FaeGuardian.cs` (+`FaeBatch`), `ButterflyDance.cs`, `FaeGlamour.cs`, `Heartbloom.cs`.
- NEW shaders: `fae_star`, `fae_wing`, `fae_stem`, `fae_mist` (+ pre-existing `fae_orb`/`column`/`burst`).
- `Player.cs`: `FaeWitch`, `WitchIndex`, `JumpsMax`, `CastFaeGuardians`, `FireFaeBoomerang`, `WildMagic`/
  `ApplyWildMagic`/`PruneWildMagic`, `FaeNear`, `FaeSlotLeft`, `GrantResistBonus`, `Dance`/`Glam`/`Bloom`,
  `BeginButterflyDance`/`End*`, `UpdateDanceCamera`, `FiresBolts`.
- `Game.cs`: `ConfigureWitch` case 9, `ConformDisc`, `FaeFieldTex`/`FaeWaveTex`, decal conversions, `StartScenarioRun`
  clamp 0..9. `Hud.cs:DrawFaeGuardians` + ult names/descs. `Net.cs:DanceState`, VFX kind 75.
- `FloatingAvatar.cs`: held orb REMOVED, `PlayArm` (FP cast poses mirrored to tp3 hands), `MakeIllusion`.
- `Thornling.cs:GrantHaste`. `Finisher.cs`/`Player.FinFull`: Witching Hour marked RETIRED at every contact point.

## 5. Tests / validation performed
- `dotnet build -v quiet -nologo --no-incremental` → **0/0** after every change. **Use `--no-incremental`**: the plain
  command reported 0/0 while hiding two real CS0108 warnings, because incremental builds only warn on recompiled files.
- **No AI scenario was run** — owner's standing rule is to ask first, and they playtested each round themselves.
- Owner-confirmed working: guardian + boomerang VFX, Dance (after 4 rounds), the guardian HUD, mana-on-hit.

## 6. Current failures / uncertainties
- **MP entirely untested.** Ghost timeout (1.2s) under packet loss is a guess.
- Heartbloom's rebuilt flower (stem/whorls/3-phase bloom) and the ConformDisc ground layer are UNSEEN by the owner.
- Glamour: 6 illusions × 4 `Remote` guardians = 24 extra orbs at max tier, on top of her own 20. Owner has not judged
  it; the cheap lever is dropping trails on Remote orbs.
- `_specter` is documented "cannot act" but still lets finishers and minors fire — same bug class as Dance had.
- The affinity-card harness check WILL fail for witch 9 until her cards exist.

## 7. Briefly-rejected approaches
- Shared per-foe cooldown across the ring (owner: "what's the point if it's just an aura").
- MultiMesh/instanced guardians — fixed fps, destroyed the look; reverted (see §3).
- Decal under the Fae field shaders — bright square; removed.
- A flat quad ground disc — clips through terrain.
- Real (damaging) guardians on Glamour illusions — far more expensive than the fields they were meant to relieve.
- Authoring a GLB for her — unnecessary, the procedural body IS the shared model.

## 8. Next 3 concrete actions
1. Playtest MP with 2 clients: Dance haste + Heartbloom shelter reaching an ally, ghost lifetimes, no double damage.
2. Her cards: the +max-guardian ladder 12 → 20 (level-up + purple effigy) and ≥3 low-rarity affinity cards.
3. Judge Glamour at max tier (6 illusions) for perf and for whether the Fae Skip cadence reads as spam.
