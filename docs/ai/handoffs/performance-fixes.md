# Performance fixes (4K/120 push)

## 1. Objective & intended behavior
Find and remove the real CPU/GPU costs behind "100→70 fps, drops to high 50s when using abilities"
at 4K on a 4080 (secondary target: 3060 Ti @ 1440p/80). Measure first, fix what the measurement
names — no speculative optimization. Look must not change without an explicit ask.

## 2. Current status
Build **0/0**. Measured at 3840x2160 across repeated runs:

| | before | now |
|---|---|---|
| Living Bomb whole-pack cascade | **142.9 ms** (7 fps) | **9.3 ms**, ≈ +0 ms over quiet |
| worst-case combat | 32–40 ms | **29–31 ms** |
| worst case, authored VFX off | 27–31 ms | **20.8 ms** |
| idle + 40 foes | 11.4–11.9 ms | **10.0–10.6 ms** |
| empty world, camera still | — | **8.5 ms / 117 fps** |

Shipped: Ember cascade cost fix · authored-VFX instance pool · shared primitive-mesh cache (325
sites) · minimap fog baked to one mesh · damage-popup cap+dedupe · creature graft cache · harness
measurement fixes · `perf_ember` / `perf_hold` scenarios.

## 3. Constraints & decisions (durable)
- **Living Bomb STACKS and detonates once per stack on death** (user, explicit). Every detonation and
  all its damage is preserved; only the per-blast *visual* degrades under cascade pressure
  (`Game.EmberRichBursts` = 3 full-fat blasts per 0.4 s window, rest skip embers + dynamic light).
- **Draw calls are NOT the bottleneck.** `drawcall_audit` @4K: hiding the *entire* World moved fps
  117→116. Do not spend effort here. (Its per-subsystem deltas are INVALID — its own baseline drifted
  1099→911; only the inventory and the outline test are trustworthy.)
- **The game is no longer mostly fill-rate bound at 4K** — revises the older perf-audit memo. After
  these fixes render scale does matter again (worst case GPU 20.2→9.2 ms at rs 0.5).
- **Enemies are cheap**: 40 foes ≈ 3 ms. Enemy AI/animation is not a target.
- `Vis.Sphere/Box/Cylinder/Torus` return the **base `Mesh` on purpose** so the compiler forbids
  mutating a shared resource. It already caught `Game.CometMesh` writing `.Material` onto the mesh —
  that site is deliberately left unshared. Helper defaults mirror Godot's own (sphere 64x32) so a
  caching pass never silently changes tessellation. Cache bounded (512) — most sites size from a
  variable, so an unbounded cache is a slow leak.
- **VFX pool only recycles light-STRIPPED instances.** Stripping removes nodes, so a stripped
  instance must never return where lights were expected; the first few blasts keep lights and take
  the untouched path, so a single explosion looks unchanged. Never pool `orient 3` (adds a
  VfxFaceCam child per spawn) or `fitBudget` (multiplies SpeedScale). `Kick` must not re-apply
  VfxDensity on reuse — it multiplies `Amount` and would shrink the effect away.
- **Pooled/parked nodes must be freed on exit** (`Game._ExitTree` → `VfxScenes.ClearPool`) or the
  engine logs a wall of "RID leaked at exit", which destroys the log as an error signal.
- **Never allocate/destroy a GPU resource per frame from C#.** GC-timed finalization of a mesh still
  referenced by an in-flight draw command caused a real `VK_ERROR_DEVICE_LOST` (see §6).

## 4. Files & major symbols
- `EmberDeathBurst.cs:Detonate` — reused `_hits` scratch (was `Enemies.ToArray()` per blast),
  squared-distance compare, ground ring drawn only on the first blast.
- `Game.cs:SpawnEmberBurst` — `_emberBallMesh`/`_emberBitMesh` statics, `EmberRichBursts`,
  `_emberBurstWin` (ticked in `_Process`); `Game.cs:_ExitTree`; `Game.cs:DiscoveredCount`.
- `VfxLib.cs` — `VfxScenes._pool`, `PoolKey`, `Rent`, `Release`, `ClearPool`, `ArmLifetime`,
  `Kick(..., applyDensity)`, `PoolCap 48`.
- `VisualCore.cs` — `Vis.Sphere/Torus/Box/Cylinder/Quad`, `Vis._meshes`, `MeshCacheCap`.
- `Hud.cs` — `_fogBuf` (double-buffered `ArrayMesh`), `_fogIdx`, `_fogHas`, `BakeFog`, `DrawMinimap`
  (single `DrawMesh`); `Pop.Base`, `PopCap 14`, `PopRefFont`, `AddKill` (dedupe + measure-once).
- `Creature.cs` — `_graftCache`, `_bipedPath`, `RegisterBipedClips` (cached "act" AnimationLibrary).
- `dev/ai/AiTestRunner.cs` — `PerfEmber` (`perf_ember`), `PerfHold` (`perf_hold`), `Sample` (30-frame
  settle + unsmoothed `GetProcessDeltaTime`).
- `PerfHud.cs` — `frametime`/`ft` overlay (from the prior session).
- Backup of the 23 pre-mesh-cache files: session scratchpad `meshcache_backup/`.

## 5. Tests / validation performed
- `dotnet build -v quiet -nologo` → 0/0 after every change.
- `perf_ember` @3840x2160 run ~6 times (numbers above); `godot.log` 0 errors.
- `drawcall_audit` @4K — see §3.
- **CPU profile**: `dotnet-trace collect -p <pid> --profile dotnet-sampled-thread-time --format
  speedscope` against `perf_hold`; parsed with scratchpad `parse_trace.py`. Named `Hud._Draw` at
  **48.8%** of the main thread (DrawMinimap 28.5%, DrawCircle 27.7%, DrawPops 12.4%),
  `Node.AddChild` 17.9%, authored VFX 16.3%, creature spawn ~13%.
- `graft_retarget` → clips 10/10, 0 errors. `witch_locomotion` → 0 errors.
- Screenshots inspected: cascade/eruption/sustained-bombs still render correctly; popups now ~14 and
  readable; minimap fog renders as a coherent explored region.

## 6. Current failures / uncertainties
- **`VK_ERROR_DEVICE_LOST` during play** (breadcrumb `UI_PASS`, frame ~7169, overworld walking).
  Caused by the first minimap version allocating a new `ArrayMesh` per rebuild and letting the C# GC
  destroy the old one mid-flight. Now two persistent buffers updated in place and alternated.
  **NOT reproduced under the fix, but not disproven either** — no scenario replicates 2 min of 4K
  overworld walking. If it recurs, REVERT the minimap optimization (isolated to `BakeFog` + the one
  `DrawMesh` in `DrawMinimap`); it costs only that win.
- The harness measurement fix landed in the same build as the HUD fixes, so those magnitudes are
  approximate; the cascade result is the clean one.
- `Performance.Monitor.TimeProcess` is unreliable here (reports 220 ms inside an 11.9 ms frame) —
  the `script` column in `perf_ember` output must not be trusted in absolute terms.
- The shared mesh cache showed **no measurable frame win** on its own — kept as allocation/safety
  hygiene, not claimed as a perf fix.
- Untouched, known-bad: **Ember Fervor draws a screen-filling opaque octagon** (shipped effect, not
  authored — visible with `vfxlive off`); user is blind for its duration.

## 7. Briefly-rejected approaches
- Attacking the ~1100–1900 draw calls — measured to buy nothing (§3).
- Lowering primitive tessellation during the mesh-caching pass — a look change smuggled into a perf
  change; helper defaults match Godot's instead.
- Coarser mesh-cache quantization to bound the key space — would alter sizes; capped the cache instead.
- Caching only the fog *screen positions* — the cost is the per-frame `DrawCircle` calls themselves.

## 8. Next 3 concrete actions
1. **Play a real 4K session and watch for `fence_wait`/`VkResult -4`.** That is the only remaining
   proof for the device-lost fix. Revert the minimap change if it recurs.
2. Fix Ember Fervor's screen-filling octagon (shrink the aura so the fight stays visible).
3. Re-profile with `perf_hold` + dotnet-trace now that the HUD is cheap — the next hotspot should be
   `Node.AddChild` churn (17.9%) and the creature spawn path; confirm the graft cache moved it.
