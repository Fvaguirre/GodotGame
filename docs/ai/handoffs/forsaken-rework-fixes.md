# forsaken-rework-fixes

Follow-on to `forsaken-witch-rework.md` (still valid for the Doom bank/fuse/execute core — read it
first). This covers the playtest-driven corrections **plus** three unrelated features that landed in the
same tree: the Haunt lull, the objective system, and an Illuminated HUD restyle. Branch `main`,
uncommitted, in a tree that also carries older in-flight work (boss phase 2, collider editor, authored
enemies). **Scope any diff carefully.**

## 1. Objective & intended behavior

Make the Forsaken actually *feel* right in play, and give the run a pressure/release rhythm.

- **Her charged release is now a ground-aimed DOOM CLOUD**, not the voodoo crush. The crush spent a bank
  the fuse would cash in free five seconds later, and needed pinpoint aim on a walking target. The cloud
  **builds** instead of spending, and a volume forgives aim.
- **Turning foes on each other is the ULT's alone.** The cloud only applies Doom; what it turns is what
  it *kills* (see §3). Danse Macabre keeps turning but is hard-capped well under the ult.
- **Breaking a Haunt buys a lull** — a stretch of genuine quiet with somewhere to go.
- **Objectives** give the lull a destination: two standing asks, one shared/explore, one personal/combat.

## 2. Current status

Everything below builds **0 Warning(s) 0 Error(s)**. `forsaken_doom` and `world_task` last passed
BEFORE the ult-charge/targeting/perk/HUD work — **nothing since is validated in-engine.**

Done: doom-walker removed · cloud + rise · Hex Circle rework · Danse cap · lull + skip · objectives with
calibration · ult-charge routing · perk audit · type-scoped ladder cards · kill-payout fix · HUD audit +
Illuminated primitives.

## 3. Constraints & decisions (durable)

- **The doom-walker was CUT.** It needed five invisible conditions to line up, so it read as random no
  matter what the code did. A trigger the player cannot evaluate mid-fight *is* random.
- **What replaced it is gated on one visible thing**: a foe killed by Doom **inside her cloud** rises and
  fights for ~4s. The cloud is something she placed and can see.
- **A risen corpse must READ as dead**: no health bar (an ashen rise-countdown instead), the death pop
  fires at the moment of death, ashen dim body, kill credited immediately.
- **Turning is the ult's identity.** The cloud used to flat-possess everything inside it, which left the
  ult as "the same thing, bigger" — the weakest kind of ult. Hex Circle now takes the whole ring for the
  full duration and **detonates every bank at once when it ends** (the finale is her agency).
- **The finale has NO distance gate** — a possessed crowd chases each other and drifts out of the ring;
  a radius check at the end skipped every foe it had just taken. Membership in `_hexHeld` is the test.
- **Damage that never touches `OnHitCore` still has to count.** Her whole kit deals damage via
  detonations; without `AwardIndirectDamage` her ult charged off nothing.
- **Ladder cards are type-scoped for real.** "+N% Curse damage" used to raise global `S.Atk` — the label
  was a lie. `ElementDmgMul` is applied in `Enemy.Hurt`, one point covering every source.
- **Enemy bars deliberately skip the new `Meter`** — up to ~70 a frame.
- Owner rules: **ask before running any AI scenario** (they're often at work); no unrequested cutting.

## 4. Files & major symbols

- `DoomCloud.cs` (new) — visual + bookkeeping only; `Init`, `Tick`, `OwnerPeer` (NOT `Owner` — hides
  `Node.Owner`). Application lives in `Player.UpdateDoomClouds`.
- `Player.cs` — `FireDoomCloud`, `CloudRadius/CloudLife`, `ShowCurseAimRing`, `CloudCovers`,
  `ClearCloudsForTest`, `UpdateHexCircle` + `HexFinale`/`_hexHeld`/`HexFinalePopped`,
  `DanseBaseDancers`, `NearestFoeTo` (prefers un-turned), `CreditIndirectDamage`, `ElementBonus`/
  `ElementDmgMul`, `DoomSplashBonus`.
- `Enemy.cs` — `PayDeathRewards`/`_deathPaid`, cloud-rise (`_risen`, `RiseTime`, `NearestRiseTarget`),
  `PuppetDmgMul`/`PuppetDmgHpFrac`, `_puppetRig`/`ShowsPuppetRig`, `_effigyBeam`, `TypeName`,
  `_doomSplashBonus`, `ElementDmgMul` hook in `Hurt`.
- `Game.cs` — `LullT`/`Lulled`/`LullDur`/`EndLull`, `QueueHauntCollapse`/`UpdateHauntCollapse`,
  `HauntGoalBase`, `ObjWorld`/`ObjSelf`/`RefillObjectives`/`UpdateObjective`/`ObjCandidates`,
  `AwardIndirectDamage`, `NoteKill`, `DebugObjPool`/`DebugForceObjective`/`DebugBreakHaunt`.
- `Objective.cs` (new) — `ObjKind`, `ObjFamily`, feasibility/calibration split.
- `Hud.cs` — `GradRect`/`Frame`/`Slab`/`Meter`/`Vines` + Illuminated palette; `DrawLull`,
  `DrawObjective`; enemy-bar Doom segment + risen countdown.
- `shaders/doom_pall.gdshader`, `shaders/puppet_strand.gdshader` (new).
- `Net.cs` — lull end, objective mirror, `SendIndirectDamage`.

## 5. Tests / validation performed

- `dotnet build -v quiet -nologo` → **0/0** after every step.
- `forsaken_doom` (last green run): cloud `bank 9.9 → 53.5`, **LIVING foes turned 0**, `Danse turned=3`,
  `HEX possessed 8/8`, `finale popped=5, bank → 0.0`, `strands 3/3`, execute fired. Log clean.
- `world_task` (last green run): explore pool `[SmashPumpkins, OpenChests, ClaimEffigies, CompleteRite,
  Travel]`, combat pool held **no** calibrated entry at t=0, 12 casts unlocked `FinisherDamage:427`,
  smash paid `souls 0→12 · gold +30`, zero-pumpkin pool dropped the smash ask.
- HUD restyle + kill-payout fix + ult charge + targeting + perks: **NOT RUN.**

## 6. Current failures / uncertainties

- **Nothing since the ult-charge change has run.** Highest-value next action.
- **The cloud-rise path has no test** — the cloud leg uses 60k-HP brutes so nothing dies inside a cloud.
- Pall shader is **too subtle** after an over-correction; strand colour + risen countdown bar unverified
  visually. Judging VFX at gameplay distance doesn't work — needs a close-framed `doom_vfx` scenario.
- The Forsaken's tp3 model renders as a **flat magenta silhouette** — pre-existing, not from this work.
- `_waveGap` is never decremented: "NEXT WAVE IN 30S" is dead UI from the replaced wave system.
- MP unvalidated throughout. `RunStats` is per-machine, exchanged at game over.
- HUD still flat: enemy bars, shop/scroll rows, stats/element screens, pause, toasts, minimap ring.

## 7. Briefly-rejected approaches

- Making the walker universal ("every Doom kill rises") — predictable, but a permanent corpse parade.
- Replacing Danse Macabre with a synchronised fuse and Turncoat with "Contagion" — offered when turning
  went ult-only; owner kept both and capped Danse instead.
- Occult-Glass / Woodcut / Bone-&-Bronze HUD directions — owner chose **Illuminated** (see the artifact).
- A `Panel` method name — collides with the existing static background `Color`; it is `Slab`.

## 8. Next 3 concrete actions

1. Run `forsaken_doom` + `world_task` (ASK FIRST) to validate ult charge, targeting, perks and the HUD.
2. Add a cloud-rise leg: normal-HP shades under a cloud → assert some rise, carry strands, show no
   health bar, and that kills/XP/souls land immediately.
3. Build the close-framed `doom_vfx` scenario and finish the pall + strands.
