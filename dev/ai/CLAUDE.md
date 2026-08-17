# Rules: AI visual-test harness (`dev/ai/`)

Full guide: `docs/ai/architecture/ai-test-harness.md`. Inspection standard: `VISUAL_VALIDATION.md`.

- Harness is **dev-only** and inert unless launched with `-- --scenario <name>`. Don't let it affect
  the live game.
- Add a scenario in `AiTestRunner.cs`: register `{ "name", witchIdx }`, add a `case` in `Dispatch`,
  write the `async Task`. Map the witch in `ScenarioWitch`.
- Nodes expose state by joining the `ai_observable` group + implementing `IAiObservable.GetAiDebugState()`.
- **PROVE THE BUILD SUCCEEDED BEFORE TRUSTING A CAPTURE.** Godot loads the last good
  `.godot/mono/temp/bin/Debug/GroveGodot.dll`, so a FAILED build does not fail the scenario — it silently
  reruns the previous code. Symptoms: a new scenario leg produces no capture, or an edit "has no effect".
  - Never pipe `dotnet build` through `tail -n` / `Select-Object -Last n`. The error lines sit ABOVE the
    summary, so those filters hide them and leave only a reassuring "Time Elapsed". Filter on the errors
    instead: `dotnet build -v quiet -nologo 2>&1 | grep -E ": error|Error\(s\)"`.
  - A build that reports ~0.6s did nothing. A real compile of this project takes ~2.5s.
  - When a result looks impossible, compare timestamps before theorising:
    `(Get-Item .godot\mono\temp\bin\Debug\GroveGodot.dll).LastWriteTime` vs the `.cs` you just edited.
  - This has cost multiple debugging rounds: visuals were "fixed" and re-judged against a stale DLL, and the
    conclusions drawn from those screenshots were all wrong.
- After a visual change, RUN the scenario and INSPECT: open every screenshot, read `result.json` +
  `latest_state.json`, skim `godot.log`, scan each frame **adversarially** ("what is wrong here?").
  Rerun after a fix; report which captures you inspected. `status: passed` ≠ visually correct.
- `godot.log` also carries RUNTIME errors that never reach `result.json` — a bad `AddSurfaceFromArrays`, a
  failed resource load, a shader that would not compile. `status: passed` with a broken effect on screen
  almost always means an error is sitting in the log unread. Grep it.
- The harness **clears `artifacts/ai/captures/` each run** — copy anything you need to keep first.
- Prefer close, clean framing so captures are judgeable (see `FloatingAvatarShowcase`).
