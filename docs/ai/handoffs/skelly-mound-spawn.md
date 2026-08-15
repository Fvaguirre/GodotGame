# RISEN SKELETONS — burrow-emerge spawn (mound → pop-up), plus the VFX/palette work around it

## 1. Objective & intended behavior
- **1/3 of the ordinary spawn stream inside an active Haunt arrives as SKELETONS**, which claw out of the ground
  instead of walking in. Size scaling and elite/affix rolls still apply to them.
- The arrival: a **mound of earth heaves**, then the skeleton **hauls itself out**, the mound collapses, clods are
  thrown, dust blows off. **It cannot be damaged, moved, or CC'd until it is fully out.**
- **The sorceress's raise uses the same arrival.** Host AND client both play the whole thing.
- (Same session, adjacent) Ring of Fire rebuilt on a textured shader; Haunt rim/ground-wind reworked; several
  neon colours toned; WindRush's stray tornado fixed; Dance of the Butterfly auto-crits + heals + is immune.

## 2. Current status — builds `0 Warning(s) 0 Error(s)` (`--no-incremental`)
- Emerge: DONE and **scenario-verified** (`risen`, passes). Mound + clods + dirt spray + collapse + throw + sparks.
- Invuln / AI-freeze / knockback+fling immunity: DONE, asserted by the scenario.
- MP: `BroadcastEnemyEmerge` + a pending queue. **Built, never exercised** — harness is single-process.
- **NO ARM.** The "arm punches through first" beat was attempted three ways and cut by the owner. See §7.

## 3. Constraints & decisions (durable — the "why")
### The emerge
- **Invulnerable-while-rising is a design requirement, not politeness.** A foe killable mid-animation turns its own
  telegraph into a liability and makes spawn-camping correct play. `Invuln` already bounces hits with a "blocked"
  spark rather than a damage number, so it reads as protected, not missed.
- `Invuln` only gates `Hurt`. **`Knockback` and `Fling` needed their own guards** — an AoE would otherwise launch a
  half-buried skeleton out of its hole. `_Process` early-returns during the emerge to freeze AI, which also stops the
  horde separation pass shoving it.
- **`_creature.Animate` lives inside the AI section that early-return skips**, so anything pose-driven during the
  emerge must tick it explicitly or the body slides up frozen.
- **Specials are exempt** from the 1/3 conversion (taker/phalanx/sorceress/marksman/totem/boss): swapping one would
  silently eat the director's special budget, and those units are the pacing.
- Type is chosen **before `Configure`** so the skeleton gets skeleton stats and the elite/affix rolls then run on it.
- **`SpawnMinionAt` used to always `SpawnPoof`** — a purple materialization cloud on top of the burrow, two
  contradictory arrivals at once. Now `poof: false` for raised skeletons.
- MP: the emerge RPC **almost always arrives before the client has a proxy** (proxies are built by the next enemy
  snapshot), so `Net._pendingEmerge` parks the id and the snapshot starts it. Without that, clients would essentially
  never see an emerge. Self-prunes past 4s.
- **NO EXPANDING RING at the finish.** Tried soil explosion → smoke ring → tiny smoke ring; all read as distracting
  because an expanding ring is *telegraph vocabulary* in this game (nova/shockwave/warning). The finish is sparks plus
  the physically-motivated motion already there. `fx_risen` slot stays wired for a lab-authored replacement.
- Mound is **lit, never emissive** — at foot height an emissive heap competes with the elite/mark/status rings.

### Harness lessons (cost several wrong verdicts)
- **Never pace captures by frame count.** The harness runs well under 60fps while writing PNGs; 58 "frames" blew past
  a 1.4s animation. Use `Enemy.EmergeFrac`.
- A check that reads its result N frames after acting can **straddle the end of the window** — the knockback test
  measured a skeleton that had finished and started walking, and blamed the guard.
- The run starts the witch **in a pond**; the scenario relocates *her* to flat dry ground facing the subject (there is
  no harness hook to turn her, so a spot found off-axis is dry and invisible behind the HUD). Framing is asserted.

## 4. Files & major symbols
- `Enemy.cs`: `BeginEmerge` / `TickEmerge` / `FinishEmerge` / `BuildMound`, `Emerging`, `EmergeFrac`,
  `EmergeArm`(0.55) `EmergeRise`(0.85), `_mound` `_clods` `_moundDust`; guards in `Knockback`/`Fling`; emerge branch
  at the top of `_Process`; `SummonSkeletons` passes `poof:false` + `BeginEmerge`.
- `Game.cs`: `SpawnEnemy` (the 1/3 roll + `risen` skips the poof), `SpawnMinionAt(type,pos,poof=true)`.
- `Net.cs`: `BroadcastEnemyEmerge` / `ReceiveEnemyEmerge` / `_pendingEmerge`, drained in the snapshot proxy-build.
- `dev/ai/AiTestRunner.cs`: `RisenScenario`, registry `{ "risen", 0 }`.
- `VfxLab.cs` + `VfxPlay.Nominal`: `fx_risen` slot (nominal 1.7).

## 5. Tests / validation performed
- `dotnet build -v quiet -nologo --no-incremental` → **0/0** after every change.
- `./tools/run-ai-scenario.ps1 -Scenario risen` — **passes**. Asserts: invuln survives a 9999 hit mid-rise; knockback
  + fling move it **0.00u**; damageable immediately after; 3/3 sorceress skeletons emerge; framing 4.5u / 0° / dry.
- Captures inspected across the arrival; the poof, the hexagonal-plate mound and the oversized ring were all found
  this way and fixed.

## 6. Current failures / uncertainties
- **MP entirely unexercised** — the pending-emerge queue carries nearly every client-side emerge and has never run.
- Mound is a smooth painterly dome; reads as earth but has no texture variation.
- The skeleton's own body material is still `Game.ToonEmissive(..., 0.045f)` — i.e. **toon with an ink outline**, like
  every enemy (`Enemy.cs` ~1706). Owner wants off toon; that one line changes the whole roster.
- Unverified in engine (this session, not scenario-covered): fire ring rework, Haunt rim/ground wind, tree/prop storm
  sway, Frost/Holy recolour, foot-ring + XP-orb toning, WindRush attach, Dance crit/heal/immunity.

## 7. Briefly-rejected approaches
- **The arm through the mound — CUT by the owner after three attempts. Do not retry without a plan for the below.**
  - A procedural bone prop: worked, but read "toony" + carried a dark rim (that rim was `Game.Toon`'s *outline*
    parameter, not shading).
  - Posing the rig via a `RiseArmMod : SkeletonModifier3D`: **a 106° rotation on `LeftArm`/`RightArm` moved the hand
    ~4cm on all four candidate axes** — that bone is not the limb this rig swings from. The real fix would have been
    dumping the bone list, not more axis guesses.
  - Burying the creature **inverted** so its arms point up: geometrically impossible — upside-down the *feet* are the
    highest point and the hands sit below them, so hiding the feet hides the hands.
  - Root cause worth keeping: on an **unposed** skeleton the top is always a whole-body extremity (head or feet),
    never a hand. Only an authored overhead pose makes the hand the highest point.
- Soil explosion / smoke ring at the finish (§3).
- Retuning `Col()` globally instead of splitting `Surface()` (thins every additive VFX).

## 8. Next 3 concrete actions
1. **MP test with 2 clients**: does a client see the emerge at all (pending queue), does the mound/clod/dust set play
   remotely, and is there any double-damage or early-damage window.
2. Run/author a scenario for the untested visual work in §6 — the fire ring and Haunt wind are the biggest unknowns.
3. Decide the toon question: `Enemy.cs`'s creature material still passes an ink-outline width; moving the roster to
   `Vis.Painterly` is one line but touches every enemy in the game.
