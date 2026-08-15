# masterySpellUpgrade · peer-based credit · Arcane nerf · new specials/pickups

## 1. Objective & intended behavior
One long session spanning several owner requests: two new SPECIAL enemies (Sorceress + Marksman), the
boss-cycle loop, a rebuilt Tab grimoire, ability MASTERY (post-cap upgrades), correct per-warden kill/damage
CREDIT for achievements + the future end-run screen, an Arcane rebalance, and four world pickups.

## 2. Current status — all builds 0 Warning(s) 0 Error(s); NOTHING playtested
- **Sorceress** (`sorceress` + `skelly` adds) — VALIDATED via `sorceress` scenario (10 captures inspected).
- **Marksman** (`marksman`) — built + scenario written, **never run**. Bow attaches via `BowHoldMod`.
- **Boss cycle** — breath → restock → step-up; `BossKills` synced; souls chests.
- **Grimoire (Tab)** — VALIDATED via `grimoire` scenario at 4K, incl. a max-slot stress pass.
- **Mastery** — VALIDATED: fully-maxed build offers 35 mastery cards (was 0); Volley 5→8 bolts at mastery 3.
- **Kill/damage credit** — 37 damage sites + `StormForce` now credit an owner PEER. Unverified in play.
- **Arcane nerf** — chain cap+falloff, crit-heal→crit-mana, bolt intercept removed. Unverified.
- **Pickups** — 3 potions + arcane bomb, drop rules wired. Unverified.

## 3. Constraints & decisions (durable — the "why")
- **Mastery rides the three STAT paths** (`SVal(i) => Stat[i] + Mastery`), NOT a per-ability table: each ability's
  stats already encode what its numbers mean, so one accessor scales 57 formula sites correctly. Deliberately
  NOT applied to the 2 evolutions — those are unlock-then-amplify gates; past cap they could re-trigger a spawn.
- **Kill credit is PEER-based, and drives `Game.AttackerPeer`** — the mechanism `Enemy.Hurt` already reads for
  souls, Doom, and the kill tally. Fields never set it, so every field/summon banked kills+souls against whoever
  swung last (on a client's tornado: the HOST). Fixing it through the existing global fixed four systems at once.
- **A placed effect only damages on its owner's machine**, so `HurtCredit(…, Player src)` maps to `LocalPeer`.
  The exception is `StormForce`, which routes a client's field to the host — hence the owner rides that RPC.
- **`EmberDeathBurst` uses `Enemy._burnOwner`**, not `Game.I.Player`: it spawns host-side from `Die`, so the
  local-player shortcut would credit the host for a client's Living Bomb.
- **`BossVortex` is deliberately uncredited** — that's the boss's damage, not a warden's.
- **Spell Duration uses two levers, not 100 call sites**: `GroundField.Dur` owner-side (mirrors the existing
  `SpellArea` radius scaling) and ult timers DRAIN slower (`UltActiveT -= dt / DurMul`), which covers ~27 ults
  and keeps the HUD meter (`UltActiveT/UltMax`) reading correctly.
- **Arcane's problem was REPLICATION, not her numbers** (DamageMul 0.95, 105 HP are below average). A full
  charge is Base×6.72 and the chain paid it in full to every uncapped mark → ~67× Base at 10 marks.
  Cap 6 + 0.82 falloff. Only the marks actually CHAINED burn off, or the cap would delete the overflow for free.
- **"2x crit chance" on marked endpoints is wrong** — it's two rolls, `1-(1-p)²`: ~1.95× at 5%, 1.5× at 30%.
  Self-limiting; left in place, comment corrected.
- **Charged release = flat 0.5 mana, no refunds.** It used to cost 1 and refund 0.5 on connect + 0.5 on kill
  (and +1 at full charge on Forsaken's two paths), so a killing charged cast was FREE and Forsaken's was net
  POSITIVE. Same net cost on a connect; a whiff is cheaper, a kill is no longer a refund.
- **Specials are weighted** (`Enemy.SpecialWeight`): Sorceress/Marksman = 0.5, Taker/Phalanx = 1.0. The global
  `SpecialLoad()` gate must sit ABOVE the per-type caps (`WardenCount + 1`) or it silently overrides them.
- **A timer must tick in every state that can set it** — the post-boss lull hung the run because `LullT` only
  decremented inside `if (!HauntActive)`, and a Haunt is usually up when the boss dies.
- Meshy merges: strip the Camera/Cube/Icosphere/Light (`FindMesh` takes the FIRST mesh) AND drop unchosen
  actions (a 1-frame `Armature|clip0|baselayer` stub falls through `CanonName` to "walk").
- Windows MAX_PATH: Meshy filenames exceed 260 chars — copy to short names before Blender.

## 4. Files & major symbols
- Assets: `assets/models/enemies/{sorceress,skeleton,marksman,marksman_bow}.glb` (merge script pattern in
  session scratchpad `merge.py` / `bow_build.py`).
- `Creature.cs`: `CreatureKind.{Sorceress,Skeleton,Marksman}`, `AuthoredSorceress/Skeleton/Marksman`,
  `AttachBow`, `BellyPoint`, `PreCanon += idle/summon/aim`, `_bIdle` loco hysteresis.
- `BowHoldMod.cs` (NEW): builds the bow basis from forearm→hand POSITIONS (the rig's hand-bone axes are
  unknown; `BossGestureMod` sidesteps the same problem the same way).
- `Enemy.cs`: `EBehav.{Summoner,Sniper}`, `MoveSummoner`/`SummonSkeletons`, `MoveSniper`/`LooseArrow`/
  `ShowSnipeLaser`/`UpdateSnipeLaser` (track→lock, `SnipeLockWindow = 0.75f`), `SpecialWeight`, `SVal` reads.
- `Player.cs`: `UltWorking`, `DurMul`, `ArcaneChainMax/Falloff`, `ArcaneCritMana(Bonus)`, `HasteT`/`InfManaT`,
  `MasterMod/MasterFin`, `ModMaxed/FinMaxed`, `DebugFireFinisher`.
- `Game.cs`: `HurtCredit` (2 overloads), `CreditKill`/`CreditObjectiveKill`/`CreditDamage`/`FlushDamageCredit`,
  `NoteKillTyped`, `BossKills`/`CycleStatMul`/`CycleSpecialBonus`/`PostBossCapMul`, `RestockWorld`,
  `SoulChestCost`, `RunSorceressDirector`/`RunMarksmanDirector`, `SpawnPotion`/`SpawnArcaneBomb`.
- `Potion.cs`, `ArcaneBomb.cs` (NEW). `Upgrade.cs`: mastery cards + "Lingering Weave". `Stats.cs: SpellDur`.
- `Net.cs`: `BroadcastSnipeAim`, `BroadcastPickupSpawn/Taken`, `CreditRemoteKill/Damage`, `BroadcastLull`.
- `Hud.cs`: `DrawStats` rebuilt (3 columns, `Ability()` rank pips), `UltModInfo`.

## 5. Tests / validation performed
- `dotnet build -v quiet -nologo` → **0/0** after every change.
- `sorceress` scenario @4K → passed; captures inspected adversarially (bug found + fixed: `NoSpawn` blocked
  minion spawns; test flaw: baseline sampled after she'd already raised).
- `grimoire` @4K ×4 → passed. Captures caught THREE bugs a passing status did not: left-column values
  overwriting the middle column (`HorizontalAlignment.Right` with width −1 does not right-align), label/value
  collision, and the live HUD reading through the sheet at 0.92 alpha. Max-slot stress caught right-column
  overflow → JOURNEY moved to the left column.
- Mastery proof: Volley **5 bolts @ mastery 0 → 8 @ mastery 3**, via the real `Execute` path.

## 6. Current failures / uncertainties
- **Marksman never run.** Bow orientation, laser track→lock, last-frame loose and pierce are all unproven.
- **Kill/damage credit unverified** — highest-consequence change here; it mutates a global per hit and
  underpins souls/Doom/tally/end-run stats. A client's field kill has never been observed landing correctly.
- **Post-boss lull hang** and **rite objective** fixes have no regression test; both need specific setups
  (Haunt live at boss death; a rite run to completion).
- **Arcane took 3 nerfs + the mana change in one sitting** — may have overshot into weak.
- Still single-sourced in `OnHitCore`: `Healing`, `Flings`, `Highlight`, `DamageTaken`, `Revives`, `BestCombo`.
  `Healing` from a Holy Ground field is the obvious next gap of the same shape.
- Grimoire hover tooltips unverified (harness has no mouse). Co-op: a client's field kill credit is wired but
  never exercised over a real wire — the harness is single-process.

## 7. Briefly-rejected approaches
- Authoring 59 bespoke mastery stats — the stat paths already encode each ability's meaning.
- Scaling the ~27 ult duration assignments for Spell Duration — dividing the decay covers all of them.
- Nerfing Arcane's `DamageMul`/HP — would gut her single-target and leave the replication runaway intact.
- A second credit system beside `AttackerPeer` — driving the existing global fixed four systems at once.
- Per-tick RPCs for remote damage credit — batched at 2 Hz instead (a field ticks several times/sec/foe).
- `BoneAttachment3D` + a tuned rotation for the bow — nothing established the hand bone's axis convention.

## 8. Next 3 concrete actions
1. Run `marksman` (bow in hand, track→lock→freeze timing, last-frame loose, pierce) and inspect the captures.
2. Playtest Arcane end-to-end: chain cap, crit-mana at 0.22, no intercept, flat 0.5 charged cost.
3. Build the co-op credit check — a client's Cyclone kill must tick THEIR "kill N during your ult"; this is the
   last unproven link in the stats chain the end-run screen and achievements will rest on.
