# VFX integration + general features and fixes

## 1. Objective & intended behavior
Take the imported VFX packs (`assets/vfx/scenes`, 127 authored scenes) from "authorable in the lab"
to **actually playing in the real game**, on every finisher, modifier, entity, lingering field and
world object — then iterate on them from live play. Alongside that, fix the gameplay/perf problems
that surfaced while playing with them on.

The contract is unchanged: a slot with **no** composition changes nothing; deleting a composition
reverts that effect instantly; `vfxlive off` kills all authored VFX at once.

## 2. Current status
Build **0 Warning(s) 0 Error(s)**. `data/vfx_choices.json` holds **120 compositions**:
27 `fin_`, 20 `mod_`, 9 `field_`, 47 `fx_`, 17 core. Every `fx_` slot has a real runtime hook and a
`VfxPlay.Nominal` entry (verified by script). **The user's original 19 compositions are untouched
except `air_column` and `wind`, both changed at their explicit request.**

Shipped this session:
- **Runtime hooks**: `fin_*` (Player.Execute), `mod_*` (ApplyChargedMods), `field_<Element>`
  (one hook in `Field.cs` covering all 30 GroundField spawn sites), 14 world slots, `fx_lance`/
  `fx_lance_land`, `fx_firewall_eat`, `fx_arrow_volley` (had NO call site at all).
- **A/B compare** in VfxLab on `E` (view-only, never saved).
- **Perf**: MSAA option (project shipped 4x, now default off), Performance Presets, `frametime`/`ft`
  GPU-vs-CPU overlay, Effect Density (authored scenes previously ignored ParticleScale entirely),
  VFX light budget + no shadow-casting VFX lights, burst/attach caps, cached retint results.
- **Gameplay**: boss defeat now re-seeds the lair instead of opening the jungle portal; Mending
  Grove Wellspring fixed; upgrade cards that were identical across rarities now scale; sentinel
  armor core placed from real mesh bounds.

## 3. Constraints & decisions (durable)
- **Never edit the user's authored compositions** without an explicit ask. Two exceptions are
  recorded above. A backup of every pre-session composition is in the session scratchpad.
- **VfxLab.Save() must MERGE, not overwrite.** It once destroyed 52 compositions written externally.
  It now re-reads the file and, if the mtime changed, reloads before writing (keeping only the slot
  being edited). Both halves were needed — merging alone still resurrected *deleted* slots twice.
- **Tint**: below 100% keeps the source's saturation so an explosion keeps its hot core; **exactly
  100%** deliberately reverts to the old flat behaviour as an override. A cliff, not a ramp.
- **Timing must match gameplay.** A VFX fires when the DAMAGE lands, not when the entity is created;
  a lasting effect holds for the real duration; an instantaneous one is 1-shot.
- **Fan-out must be capped** (CLAUDE.md rule): scene stacks 4 starts/150ms, attach 8 live, VFX
  lights 8 global, and persistent layers get their lights stripped entirely.
- World fixtures are authored **faint** (α 0.30–0.45) — they are up for minutes and you must see
  enemies through them. Deliberate floor to tune up from.
- Readability beats spectacle: the arrow-volley telegraph is intentionally near-invisible.

## 4. Files & major symbols
- `VfxPlay.cs` — `Take/Add/Attach`, `Suppress` (lab base row), `BudgetOk`, `AttachCap`, `Nominal`,
  `FamilyNominal`, `forceDur`.
- `VfxLib.cs` — `VfxScenes.Spawn` (`stripLights`, `fitBudget`), `Kick`, `Retint`, `TintKeepHdr`,
  `_tintCache`/`_meshTintCache`, `LightBudget`, `NoLightShadows`, `VfxFaceCam` (orient 3).
- `VfxRecipe.cs` — `Clone()` (Scaled(1f) returned `this`, so per-call writes corrupted the store).
- `VfxLab.cs` — `Ab` enum + `E` binding, `Save()` merge/reload, `SpawnWorldPreview`,
  `SpawnFieldPreview`, groups: World & spectacle, Lingering fields.
- `PerfHud.cs` (NEW) — `frametime`/`ft`; real per-viewport GPU/CPU ms + bound verdict.
- `Game.cs` — `Msaa`/`SetMsaa`, `PerfPreset`/`SetPerfPreset`, `VfxDensity`, `MaxFps` (was 60),
  `OnWorldBossDefeated`, light-shaft energies (Field/LightPillar/RitualCircle).
- `Player.cs` — `_finFxAt`/`_finFxDur`/`FinFxAt`/`FinFxFor`, `_modFxDur`/`ModFxFor`, `AttachFinFx`,
  `FrenzyPeak`, `FinHeal` (`Src = this`), `Lance` (tip attach).
- `Enemy.cs` — `VisualBounds`, `_sentinelCore` placement.
- `Upgrade.cs` — Full Heal 25/50/80/100%+wards, Wind Step 1–5, Piercing Sigil, 4 witch cards,
  3 unlock cards given rarity kickers.

## 5. Tests / validation performed
- `dotnet build -v quiet -nologo` → **0/0** after every change.
- Scripted audits (re-run after each edit): every `fx_` composition has a live call site; every
  `fx_` has a nominal; no slot id mismatches vs the enums; the user's 19 compositions byte-identical.
- Upgrade audit: **zero** multi-rarity cards remain whose effect ignores rarity.
- **NO in-engine visual validation.** The user reviews in-game and reports back; per their standing
  instruction, do NOT run AI scenarios without describing and clearing them first.

## 6. Current failures / uncertainties
- **Perf is unresolved.** 4080 @ 4K: 70–100 fps on Balanced, dipping to high 50s **when casting**.
  Whether that is GPU overdraw or a CPU spike from instantiating 15-node scenes mid-fight is
  **unmeasured** — waiting on `ft` numbers (GPU ms / CPU ms / bound line). If CPU-bound the fix is
  scene pooling, and Effect Density will barely help.
- Secondary target: 3060 Ti @ 1440p/80 consistent — untested.
- `ember_burst` (user's, 6 layers, `keep=true`) fires once per Living Bomb stack and is the real
  cost there; turning its `keep` off is the next lever but it is the user's composition.
- Many authored looks are unreviewed; the user is working through them slot by slot.

## 7. Briefly-rejected approaches
- Fit-to-budget on *every* one-shot — would have compressed a 3s nuke to a blink. Made opt-in via a
  pinned Life instead.
- Changing `orient 2` to billboard continuously — the user's `air_column`/`sigil` rely on it; added
  mode 3 instead.
- Restricting binary unlock cards to one rarity — shrinks the pool; gave them scaled kickers instead.
- Reusing the user's Ring of Fire as the lingering-field template — it is a bespoke annulus that eats
  projectiles (`Game.FireRings`), not a field. Corrected by the user.

## 8. Next 3 concrete actions
1. Get `ft` readings during an ability-heavy fight; decide GPU (more fill-rate cuts) vs CPU (pool
   authored scenes) before tuning anything else.
2. Continue the user's slot-by-slot review; apply fixes as reported.
3. Consider budgeting the sentinel core's `OmniLight3D` like the VFX lights, and offer `ember_burst`
   `keep=false` as the Living Bomb cost fix.
