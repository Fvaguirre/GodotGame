# CHANGES-MP-TEST — status keyword system, Hades-style cards, and the MP fixes found testing with a partner

## 1. Objective & intended behavior
- **Audit and NORMALIZE** every effect a warden puts on an enemy or ally. Full inventory + findings live in
  **`docs/ai/architecture/status-effects.md`** — read that first; this file only tracks what was BUILT.
- Give the game a **keyword vocabulary** (Hades-2 style): coloured keywords in card text, hover → definition panel.
- Make every effect declare **how it shows** — foe pip row, ally chip strip, plate counts, health-bar overlays.
- Fix what co-op play exposed: statuses invisible to clients, ally buffs not reaching allies, oversized VFX,
  and a boss kill that never actually reset the horde.

## 2. Current status — builds `0 Warning(s) 0 Error(s)`
- **Registry + both HUD surfaces + card keywords + element seals: DONE, scenario-verified.**
- **Stun rename, reclaimed MP bits, Blessed cleanse, roll novelty bias, VFX warning spam: DONE, verified.**
- **Boss-kill horde sweep: DONE, verified.** Ally-mana/cleanse over the wire + duplicate-ghost fix: DONE (built,
  NOT yet played in a real 2-peer session — that is the open item).
- A release zip is at `build/WardensOfTheMoonlitGrove-win64.zip` (616 MB) and is current with all of the above.

## 3. Constraints & decisions (durable — the "why")
- **THE CONTROL LADDER IS FOUR DISTINCT STATES** and the code already matched the owner's spec:
  Slowed (moves slower, acts) → Rooted (held, **STILL ATTACKS AND CASTS**) → Stunned (held, no actions) →
  Frozen (Stunned + ice, shatterable). `Enemy.cs` action gate excludes `RootT` deliberately; do not add it.
- **`ShockT` → `StunT`.** It was a stun wearing another name, with one producer, no MP route and no tell.
- **Reachability ≠ existence.** `AbilityUpg.IsFin(t) => Fins.ContainsKey(t)` is the gate. 7 finishers and 2 mods
  are unobtainable; their code is dead. The curse TETHER is dead (only `FinHexChains` fed it) — its `StatusMask`
  bits 28-30 were reclaimed for Stunned/Poisoned/Routed, which had no bit and were invisible in co-op.
  **Mark is NOT dead** — only the global `Stats.MarkAmp` is (its writer `ModType.HexMark` is unobtainable).
- **Definitions are GENERATED, never retyped.** `StatusDef.Define()` reads the same constants gameplay does, and
  Wild Magic's outcome list is built from `Player.WildWeights`/`WildNames` with a static-ctor mismatch guard.
  A keyword panel is a huge surface for desc/code drift; this codebase has already had to fix that class twice.
- **Keywords match by EXACT NAME, case-sensitively — no markup.** `Frozen` lights up, "frozen" in prose does not.
  Zero migration of the 158 card strings, and renaming in the registry updates every card.
- **Element seals are DRAWN, not font glyphs.** The glyph audit showed 23 of 24 keyword symbols are absent from the
  game font and only survive via an OS fallback that may differ on another machine. Vector primitives are portable.
- **Novelty bias must never touch rarity.** Rarity is rolled first; the bias only SUBSTITUTES a less-seen card of the
  *same final rarity*. Two leaks were measured and closed: (a) weighting which def is ATTEMPTED raised the rejection
  rate (unseen defs are disproportionately rejected) and every rejection re-rolled a Common-dominated rarity;
  (b) found mods are re-stamped `Rarity.Common` after selection, so a substitution could change final rarity.
- **Blessed is a continuous full cleanse**, not a Venom special case. Deliberately does NOT clear a Taker GRAB —
  Lunar Light's one-shot may, but clearing it every frame would delete the Taker as a threat for the Divine kit.
- **`Enemy.Vanish()` pays nothing and fires no on-death fan-out.** Routing 70 bodies through `Die()` on a boss kill
  would dump a fortune in souls AND chain every rot/Doom/Living-Bomb at once — the MP-freeze cascade in DEV_HANDOFF.

## 4. Files & major symbols
- **`Status.cs` (NEW)** — `StatusId`, `StatusCat`, `StatusSlot`, `StatusRead`, `StatusDef`, `StatusReg.All/Get/
  ByName/FoeIn/AllyIn`, `WildMagicText()`. 24 keywords; `Synced` flags a status with no `StatusMask` bit.
- `Enemy.cs`: `StunT`/`Stun()` (was `ShockT`/`Shock`), `Bleeding`, `BleedingRot`, `FreezeBaseDur`, **`Vanish()`**;
  `StatusMask` bits 28/29/30 = Stunned/Poisoned/Routed; `SetRemoteStatus` unpacks them; `Heal()` now routes.
- `Net.cs`: `ReportStatus` kinds **14 = Stun, 15 = Heal**; `BroadcastField`/`ReceiveField` gained
  `allyMana` + `cleanse`.
- `Field.cs`: the self-announce at `_announced` now carries `AllyMana`/`Cleanse`.
- `Player.cs`: `CleanseWhileBlessed()`, `WildWeights`/`WildNames`/`WildHealRoll` (public, table-driven),
  `ApplyWildMagic(noHeal)` now only ever true for Wyrd; wild-magic roll 4 is a real `Stun`.
- `Hud.cs`: `DrawFoePips`, `_chipBuf`-driven `DrawBuffs`, `LayoutKeywordRuns`, `DrawKeywordText`,
  `DrawKeywordPanel`, `ElementSeal`/`ElementMark`, `CardRect` (proportional stacked rows), `BanBtnRect`/
  `ActionStrip`, `DebugKwRect`/`DebugKwHovered`/`DebugMouse`/`DebugBodyFont`.
- `Upgrade.cs`: `NoveltyTries`, `Fresher`, `_shown`/`NoteShown`/`ShownCount`/`ResetNovelty`/`NoveltyBias`,
  `RerollStreak`; `RollThree.TryMake(Rarity)` and `RollFinisher.TryFin(Rarity)` hold the rarity fixed.
- `Game.cs`: `OnWorldBossDefeated` sweeps the horde; `DebugBossCleared`, `DebugSpawnTarget`, `DebugCredits`.
- `VfxLib.cs:StripLights` — `RemoveChild` before `QueueFree`. `WindOrb.cs:VisualScale = 0.40f`.
- `VfxPlay.cs:AllIds()`. `data/vfx_choices.json` — `VFX_Shield_blue_w_pyramid` layer removed from `mod_FrostWall`
  and `fx_deep_freeze` (121 recipes intact).
- Scenarios (`dev/ai/AiTestRunner.cs`): `keyword_cards`, `status_tells`, `roll_bias`, `vfx_tracks`, `boss_reset`.

## 5. Tests / validation performed
- `dotnet build -v quiet -nologo` → **0/0** after every change.
- `keyword_cards` **passed** — 24 keywords, 0 without a slot, 15/15 Wild Magic outcomes named; hover resolved
  `Frozen` (probe) and `Hasted` (Wisp Road's real shipped desc); all 10 element seals inspected across 3 captures.
- `status_tells` **passed** — pips 1 / 4 / 8; **wire round-trip `mask=0xF000000F`, all 8 statuses survive**;
  ally chips 4; Blessed cleanse `stun 29.8→0 · snare 30→0 · venom 29.4→0 · snakeRoot 1234→0`.
- `roll_bias` **passed** — rarity shift ≤1.0pp on every tier (Legendary 1.1/0.9/1.1%); distinct-in-40-rolls
  59→61→69; rolls-to-75%-coverage 99→85→**63** at reroll-streak 6.
- `vfx_tracks` **passed** — 363 compositions across all 121 slots; `godot.log` has **zero** warnings.
- `boss_reset` **passed** — 24 foes → 0, tier 1.01 → 1.01, spawnTarget/credits 0, ramp armed, 21.8s lull.

## 6. Current failures / uncertainties
- **NOTHING HERE HAS RUN IN A REAL 2-PEER SESSION.** The wire round-trip is a single-process proxy for co-op.
  The highest-value manual test: client-cast Wild Magic (esp. the heal roll), client-visible Stunned/Poisoned/
  Routed pips, and an ally standing in a Fae Skip ring actually gaining mana.
- **The field RPC signature changed** — host and client MUST run the same build.
- Foe pips read as colour + count at combat distance; the ~7px glyphs are marginal and 23 of 24 depend on an OS
  font fallback. Baking them into the game font is the durable fix.
- Frozen foes still render nature-green: `Freeze()` sets `RootT`, and the tint chain's Root branch wins under the ice.
- `Mark`/curse-profile are still last-writer-wins on STRENGTH (audit F1/F2); `Knockback`/`Fling` still bypass MP
  (F3); `SpellDur` still touches no debuff duration while the card says "+X% spell duration" (F4).
- Dead-code cleanup (tether machinery, 7 unobtainable finishers, 2 mods) is deferred by owner request.

## 7. Briefly-rejected approaches
- A generic timed-status container — burn stacks, curse groups, the Doom bank and the arcane owner-set are
  genuinely different shapes; flattening costs more than the duplication.
- Markup (`{Frozen}`) in card text — would have meant migrating 158 strings, and `$"..."` makes `{` painful.
- `Font.HasChar` as a glyph-coverage TEST — it reports only the primary font, so it flagged all 24 as missing
  while they visibly rendered through Godot's fallback chain. Kept as a portability WARNING, not an error.
- Widening `SpellDur` to cover CC duration — with no diminishing returns (audit F7) that is the dangerous
  combination; narrowing the card copy is the recommendation instead.

## 8. Next 3 concrete actions
1. **Play a real 2-peer session** against the current zip and check the three items in §6.
2. Fix audit **F1/F2** (best-of on `MarkAmp`/`MarkJumps` and the curse profile) — small, contained, and it is a
   live damage loss today. Then **F3** (route `Knockback`/`Fling`).
3. Decide **F4**: narrow the "+X% spell duration" card copy, or widen the stat — and give Frozen its own tint
   branch so it stops rendering as Rooted.
