# VERDANT ENT — authored chibi-ent body, raised grove ceiling, formation, and the Wild Swarm bake

## 1. Objective & intended behavior
- Replace the hand-built procedural tree-ent with the **authored chibi-ent GLB** (owner: "your ents look soo bad").
- Its baked **SKIP** is the walk. Hits are the **procedural arm chop, strictly ALTERNATING** L/R.
- **Idle = arms only**: standing ents keep swinging their arms and their legs stay planted.
- Raise the grove ceiling **12 → ~20**, cheapened first so it costs less at 20 than it used to at 12.
- Ents must **not stand inside each other**, at her side AND when swarming a foe.
- **Wild Swarm (ult) uses the new body too**, without losing its one-draw-call design.

## 2. Current status — builds `0 Warning(s) 0 Error(s)`
- Authored body, alternating chop, idle leg-pin, grounding, formation, separation: **DONE, scenario-verified**.
- Wild Swarm posed skinned bake + pack dust: **DONE**, `wild_swarm` passes (`verts=19396`).
- Ent ceiling on a `StatCurve` (knee 8 raw → limit 16 ⇒ **MaxEnts 20**): DONE.
- **NOT DONE:** slope behaviour unmeasured (§6); ent nameplates crowd the frame at 20.

## 3. Constraints & decisions (durable — the "why")
- **The chibi rig IS the Meshy biped rig** (`LeftArm`/`RightArm`/`LeftShoulder`/`Hips`/`Spine01` identical to
  goblin/zombie/skeleton), so `Creature.AuthoredBiped` drives it with **no new machinery**.
- **Only ONE of the four GLBs is committed.** Identified the skip *without Blender* by parsing each file's glTF JSON
  and measuring hip vertical travel: `019ff808` = **11.17u vs the plain walk's 2.07** (5.4×). The Running GLB was NOT
  committed — a 2nd 27.8MB file for one frame reads badly against halving terrain textures for repo size.
- **THE TWO-CLIP TRAP (bit twice).** Meshy custom generations export the real clip *and* an empty ~0.07s
  `Armature|clip0|baselayer` stub. Neither name is recognised, so **both canonicalise to `"walk"`**, and
  `RegisterBipedClips` was first-wins → a coin flip on a frozen body. Now **longest wins**. `Stampede.BakePosedEnt`
  seeks the **longest** clip for the same reason — seeking the stub yields the bind pose, i.e. a T-posed herd.
- **ADD TO TREE, THEN `Build()`.** `AuthoredBiped` grounds by reading `_gobSkel.GlobalTransform`/`GlobalPosition`,
  invalid outside the tree. Building first (copying `Creature.cs:1274`, which is fine for *procedural* kinds) spammed
  `!is_inside_tree()`, left every ent ungrounded, and the run **died with an allocation fault**.
- **Thornling origin IS the ground; Enemy origin is Radius ABOVE its feet.** `AuthoredBiped` grounds for the *Enemy*
  convention (feet at Creature-local −Radius), so the Creature is parented at `+EntBodyRadius` or the ent is buried to
  the waist. `Stampede` depends on the same contract (`:321` "the ent body's origin is its feet"), which is why
  `SkinToStatic` offsets by `−minY` and normalises to `CritHeight`.
- **Idle is a MODIFIER, not a slower clip.** The skip's bounce is *hip translation* (11u), so slowing it just skips
  slowly, and zeroing the animation would T-pose it and throw away the arm swing. `EntIdleMod` runs after the
  AnimationPlayer and writes hips/legs/feet/toes back toward **rest — rotation AND position** — leaving arms animating.
- **Formation = golden angle over a DISC** (`sqrt` on the index = sunflower), not a ring: density stays flat as the
  herd grows. The disc widens with the count. Slots alone are not enough — a moving witch drags everyone down one
  corridor — so there is also a per-frame shoulder-barge separation pass.
- **Combat goal is the ent's OWN SLOT, not the foe.** The old code set `goal = _tgt.GlobalPosition` for every ent and
  used `stop` as both "reached my slot" and "in attack range". Those are now split, and the body **faces the foe**
  while fighting (otherwise an ent sidestepping into position swings at nothing while looking away).
- **The stampede must stay ONE MultiMesh / one draw call** (its header records the old per-node version tanking the
  framerate). A skinned GLB cannot go through `Bake()` — that flattens node transforms and a skinned mesh's shape
  lives in its skeleton. Hence CPU-skinning a mid-stride frame ONCE into static geometry.
- **Mid-stride specifically**: the herd's own motion is a hop + lean, not a leg cycle, so the frozen frame must
  already read as running. Clip midpoint = legs at full extension.
- **Godot `Skin` holds inverse bind poses per BIND index**, which vertex bone indices address — NOT skeleton bone ids.
  Mapped through `GetBindBone`, never assumed equal.
- **Dust hides the planted feet.** Two puffs per tick — one at the running front, one anywhere UNDER the herd;
  fronting it alone left the middle looking static. Routed through the pack (`VfxPlay.Take`) with the old procedural
  puff as fallback.
- Ents were also moved **off toon onto `Vis.Painterly`** (owner: "we were steering away from toon"). The old body's
  materials passed an ink-**outline** width as `ToonEmissive`'s 3rd arg.

## 4. Files & major symbols
- `assets/models/ent.glb` (27.8MB, the skip clip) + `ent_texture_0.png`.
- `Creature.cs`: `CreatureKind.Ent`, `EntGlb`, `AuthoredEnt`, `AuthoredBiped(… alternateArms:)`, `_gobAlternate`,
  `_idleMod`/`SetIdlePin`, `DebugWalkLen`; **longest-wins** in `RegisterBipedClips`.
- `EntIdleMod.cs` (NEW): pins `Still[]` (hips + both legs/feet/toes) toward rest by a 0..1 `Idle` scalar.
- `Thornling.cs`: `_ent`, `EntBodyRadius`, `AuthoredBody`, `DebugWalkLen`, `DebugStrike`, `IdleSwing`, `SepDist`,
  `FormationGoal`; shared static materials + `Vis` mesh cache; ent light through `Game.DynLightRoom` + `_ExitTree`.
- `Stampede.cs`: `BakePosedEnt`, `SkinToStatic`, `FindSkinnedMesh`, `CritHeight`, `DebugCritVerts`; 2-puff `SpawnDust`
  via `fx_stampede_dust`.
- `Stats.cs`: `StatCurve`, `WitchCap.Ents` (knee 8 → limit 16). `Player.cs:MaxEnts` (RoundToInt, not Floor).
- `dev/ai/AiTestRunner.cs`: `GroveEnts` scenario (`{ "grove_ents", 3 }`); `wild_swarm` assertion now vertex-count.
- `Game.cs:DynLightsUsed`; `Player.cs:DebugSummonEnt`.

## 5. Tests / validation performed
- `dotnet build -v quiet -nologo` → **0/0** after every change.
- `grove_ents` → **passed**. Curve `40→20 80→20`; `20/20 ents on the GLB · walk clip 3.03s`;
  dedup **840→320 mesh instances, 21→6 distinct meshes**; lights `20/26` up, `0/26` after teardown;
  formation **idle 1.74u / swarm-on-one-foe 2.21u** closest pair (was ~0); empty 83 vs grove 78 fps.
- `wild_swarm` → **passed**, `surfaces=1 verts=19396` (1 surface is now CORRECT — the GLB is one textured mesh).
- Captures inspected: `02_grove_close`, `02b_chop_a`, `02d_formation_idle`, `02e_formation_swarm`,
  `03_grove_in_haunt`, `04_grove_haunt_combat`, `wild_swarm_03_charge_close`.

## 6. Current failures / uncertainties
- **Slope conforming is UNMEASURED.** Code-wise the herd *does* follow terrain vertically (`Stampede.cs:317` samples
  `SurfaceHeight` per critter, `:321` places at `GY + hop`). But: **no tilt to the ground normal**, and height is
  resampled only **~5×/s** — at 16u/s that is ~3u between samples, so a sharp lip could pop. `wild_swarm` stages on
  flat ground so the captures prove nothing. Needs a cross-slope run asserting worst `|instanceY − SurfaceHeight|`.
- `PERF grove + haunt + 40 foes` in `grove_ents` is **noise** (`min=1`, and the grove is dead by then) — ignore it.
- The floating "Ent" nameplates crowd the frame badly at 20 ents.
- MP untested for any of this.

## 7. Briefly-rejected approaches
- Committing the Running GLB for one pose (+27.8MB) — the skip's midpoint is already a genuine mid-stride.
- Bind-pose bake (cheap, but a T-posed sliding herd) and dropping the MultiMesh cap for real animated bodies
  (re-introduces the exact regression `Stampede`'s header records).
- Slowing the skip for an idle — see §3, it just skips slowly.
- Sharing the HP-bar FILL material: `UpdateHpBar` writes `AlbedoColor` on it per frame, so one shared instance would
  repaint every bar in the grove. Backdrop shared, fill deliberately per-instance.

## 8. Next 3 concrete actions
1. Cross-slope `wild_swarm` variant: assert worst `|instanceY − SurfaceHeight|` across live critters, and decide
   whether the ~5×/s stagger and the missing slope tilt are acceptable.
2. Thin the ent nameplates at high counts (distance/count fade) — they now dominate the frame more than the bodies.
3. Author `fx_stampede_dust` from the pack in the VFX lab (the slot is registered and currently plays the fallback).
