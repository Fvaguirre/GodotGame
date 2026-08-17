using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace Grove.Dev.Ai
{
    // DEV-ONLY visual-test runner. Activated ONLY when the game is launched with `-- --scenario <name>` (TryBoot, called at the
    // end of Game._Ready). It boots a deterministic run, drives scripted INPUT ACTIONS (the real player path — no OS automation),
    // captures screenshots + structured state at state-driven checkpoints, writes a machine-readable result, and quits with a
    // nonzero exit code on failure. Artifacts land in <project>/artifacts/ai/. Nothing here runs during normal play.
    public partial class AiTestRunner : Node
    {
        // scenario -> witch index (0 Lunar … 8 Arcane). Only authored witches are meaningful for visual checks.
        private static readonly Dictionary<string, int> ScenarioWitch = new()
        {
            { "witch_cast_jump", 1 },   // Divine — exercises multi-mesh (body+hat+gown) + the jump/filter fix
            { "witch_locomotion", 1 },  // Divine — directional strafe blends + gown at speed
            { "goblin_showcase", 1 },   // authored goblin: walk + procedural slash (L/R)
            { "enemy_affix_showcase", 1 },  // goblin/orc/archer + affixes/elite — verify types/affixes/names still work
            { "prop_preview", 0 },      // lineup of the authored Meshy Grove props/structures — eyeball look/grounding/scale
            { "grove_showcase", 0 },    // props/structures scattered IN-WORLD via the real placement path (DebugGrovePatch)
            { "structure_stress", 0 },  // walk up the climbable keep + fps sampling + pedestal/effigy & ritual grounding checks
            { "collision_audit", 0 },   // line up all structures with the collision viz ON — audit solid/deck/ramp vs the models
            { "pause_menu", 1 },        // ESC pause menu (Options/Quit Run/Restart Run + rebinder) → Options overlay over the paused game
            { "collider_editor", 0 },   // in-engine collider authoring: model lineup, spawn a collider via the palette, move it, save to res://data
            { "zombie_showcase", 1 },   // authored zombie-goblin GLB: walk + the TWO-arm chop (both hands at once)
            { "ogre_showcase", 1 },     // authored buffoon-ogre GLB (Orc kind): walk + single-arm slash (like the plain goblin)
            { "taker_showcase", 1 },    // authored taker GLB (Taker kind): walk/run/grab-reach/climb/fall/wall-slam/stand-up action set
            { "biped_fling", 1 },       // REAL runtime paths: fling a biped through the arc→land→get-up, and peel a climbing one off a wall
            { "graft_retarget", 1 },    // force the grafted taker action clips onto the SMALL goblin + swarmer rigs — verify no mesh deform (retargeted translations)
            { "perf_haunt", 3 },        // PERF AUDIT: haunt + med/max enemies + firing spells, uncapped fps, sweep each graphics setting to find what eats frames
            { "conduit_check", 7 },     // verify the new cross-witch conduit state: MarkConduit → ArcaneMarked, then self-expires
            { "flyer_showcase", 1 },    // flyer/diver (Mosquito) — new translucent veined wing membranes + antennae + segmented body
            { "floating_avatar", 0 },   // PROTOTYPE: disembodied floating hat+eyes+hands+boots witch avatar (front lineup / walking / behind / FP)
            { "avatar_parts", 0 },      // preview the raw Meshy-authored avatar pieces (hat/hand/robe) one at a time to judge shape/orientation/quality
            { "fp_hands", 0 },          // FIRST-PERSON viewmodel: the unified authored glove hands (same asset as tp3) — idle + charge
            { "nerf_shrine", 0 },       // NERFER: single random shrine, escalating soul toll, and the Summoning's stand-in-the-circle countdown gate
            { "divine_routes", 1 },     // DIVINE: Archon's 15u reach ring judged on HER (not on Crimson, whose blood aura sat on top of it) + the Sun Cleric chip
            { "lunar_routes", 0 },      // LUNAR: Silver Reaper's live-blade count (real crescents in the air, then the recall), and Lunar Colossus's 50-Combo orb + its route chip
            { "verdant_routes", 3 },    // VERDANT: Grovekeeper's rolled thorn plating (1-3, bursts), Ancient Warden's damage share + tether, Worldtree's full poison + needler ents
            { "gale_routes", 4 },       // GALE: Duelist's airborne auto-crit + its ALOFT chip, Skydancer's pass-through dash cut, Storm Sovereign's launch + jump reset
            { "frost_routes", 5 },      // FROST: Frozen Sniper's distance scaling, Frost Fortress's rime plating, Absolute Zero's 10u intercept → frozen shot → area freeze
            { "harvest_moon", 0 },     // LUNAR: the reaping crescent — one-at-a-time, the slow pierce, and the retrigger blink
            { "doom_mods", 6 },        // FORSAKEN: the two REPLACEMENT charged-release mods — Pincushion's pierce ramp + per-pin crits, and the Dust Devil's doom circle / flinging eye
            { "doom_orb", 6 },          // FORSAKEN: Curtain Call reworked into a slow piercing hex orb — the stall on contact, the distance-banded seeding, and the budget cap
            { "fae_routes", 9 },        // FAE: Ringmistress's outward volley on revel end, Fatespinner's 60-combo random finisher, Thornrunner's longer dash + briar trail
            { "forsaken_routes", 6 },   // FORSAKEN: Hexer's Doom inheritance on death, Soul Eater's wraith, Doom Herald's passive aura
            { "ember_routes", 7 },      // EMBER: Firestarter's spread, Skyfire's meteor rain, Cataclysm's 75-combo hunting firenado
            { "arcane_routes", 8 },     // ARCANE: Spellblade's 25-combo sword + mark, Phase Walker's immunity/cancel, Singularity's collapse
            { "blood_dump", 2 },        // CRIMSON: the reworked Blood-Stack dump — a tap must NOT drain the bank, a full hold cashes ALL of it, the HUD previews the spend, and overflow at cap mends instead of voiding
            { "crimson_rite", 0 },      // NERFER Sacrifice: blood sigils → pentagram draws over the boss → horde cut down + spawn silence
            { "hollow_man", 1 },        // THE HOLLOW MOON: authored GLB + every attack's wind-up clip/gesture/hand-glow + the 20%-HP charge
            { "hollow_phase2", 1 },     // …his PHASE 2: fake death -> laugh -> rise -> arcane aura, triple charge, vortex-to-stomp
            { "withered_caster", 1 },   // THE WITHERED KING body on caster/stunner/healer/empowerer + the mage cast grafted onto the ogre-bodied bolt throwers
            { "boss_reset", 9 },        // BOSS CYCLE: killing the boss must WIPE the horde and restart its count, while difficulty keeps climbing
            { "vfx_tracks", 9 },        // VFX LOG HYGIENE: fire every authored slot past the light budget; no "couldn't resolve track" spam
            { "roll_bias", 9 },         // NOVELTY BIAS: proves rarity/luck odds are UNCHANGED while unseen-card coverage improves
            { "status_tells", 9 },      // STATUS TELLS: the registry-driven foe PIP ROW and ally CHIP STRIP actually on screen
            { "keyword_cards", 9 },     // KEYWORDS: StatusReg drives card text — colouring, case-sensitivity, punctuation, multi-word, and the hover definition panel
            { "grimoire", 7 },          // TAB PAGE: the rebuilt sheet — ult + tier pips, every combo/modifier with its live upgrade tree, minors, journey
            { "marksman", 1 },          // THE MARKSMAN special: bow-aimed walk, the laser-sighted draw, the loose on the LAST frame, and the PIERCING arrow
            { "faeskip", 1 },          // FAESKIP (Fae finisher): the solved bounce path, fields + spacing, pass-through, the yank, the nova, and wall DEFLECTION
            { "sorceress", 1 },         // THE SORCERESS special: her own GLB (idle/walk/summon/cast4), the raise → 3 skeletons, the 10-minion budget cap, and the skeletons' L/R chop
            { "risen", 0 },             // RISEN skeletons: the burrow-emerge read frame by frame, and the invulnerable/frozen/unshovable window while it climbs
            { "wild_swarm", 3 },        // Verdant's Wild Swarm ult — the stampede critters must BE her tree-ents (baked ent body), not brown capsules
            { "grove_ents", 3 },        // VERDANT: the raised ent ceiling (12 -> ~20) — mesh/material dedup + the light budget PROVEN as counts, then fps at each load, then the look inside the Haunt
            { "perk_audit", 0 },        // every perk node + hidden route on all 9 witches: applies cleanly AND actually changes a stat (no dead nodes)
            { "card_conditions", 0 },   // the situational card bonuses: each one is OFF until its condition holds, and ON when it does
            { "card_pool_audit", 0 },   // every witch must actually HAVE her affinity cards + the Coven ladder — no witch left thin
            { "perf_cpu", 0 },          // CPU-vs-GPU split + per-enemy main-thread cost. Answers "are we CPU-bound?" — which perf_haunt can't
            { "perf_ember", 7 },        // PERF: Ember's kit costed one effect at a time (finishers/mods/3 ults/Living Bombs) + the authored-VFX-on-vs-off A/B
            { "perf_hold", 7 },         // PERF: NO phases, NO captures — just holds the worst-case combat load steady so an external CPU profiler can sample it
            { "drawcall_audit", 0 },    // WHERE do the ~1200 empty-world draw calls come from? Inventory by subsystem, then hide each and measure the real delta
            { "haunt_storm", 0 },       // Haunt lightning: purple/red telegraph reads, the bolt lands, and it hurts+stuns foes AND the witch
            { "haunt_vfx", 0 },         // the Haunt's own dressing up close: authored leaves, soft wisps (no cards), the phantoms' silhouette
            { "forsaken_doom", 6 },     // FORSAKEN REWORK: the Doom bank/fuse/execute loop, Focus across a target switch, charge-to-detonate, Danse Macabre + Rout, and the walking corpse
            { "haunt_lull", 0 },        // THE BREATH: the break's collapse (inside dies, outside + miniboss live), the lull actually stopping the stream, and the hold-to-skip
            { "world_task", 0 },        // THE ASK: feasibility gating (both directions), calibration locking then unlocking a measured objective, progress → reward, and the HUD
            { "arcane_nuke", 0 },       // the shared detonation bloom across its whole life at 3 hues — does a 100% re-tint keep the core→body→smoke structure? — plus the small copy the arcane bomb uses
            { "respec_flow", 9 },       // JUST the unweaving performance: stone + weaver spawn, one respec, and a dense strip of captures through the walk / grab / carry / present / burst. No maths, no gates, no clock.
            { "respec_live", 9 },       // THE SAME PERFORMANCE, FOR A HUMAN: real time, no captures, no slow motion — the burst is 0.85s and every capture-based look at it is a flip-book. Watch it, then use respec_flow to pick it apart.
            { "ice_wall", 5 },          // THE GLACIAL ICE LOOK: a Frost Wall barrier + a Glacial Vise clap, close/far/behind, plus the shatter — is it ice, or is it blue perspex?
            { "respec_max", 9 },        // A FULL KIT, LIVE: 5 combos + 3 modifiers at the slot caps, every one a DIFFERENT damage type (8 distinct sigils), then unwoven back to back inside the stone's 60s window
            { "respec_stone", 9 },      // THE UNWEAVING STONE: the refund math, the dynamic groove count, the arm→confirm gate, the ceremony, the freed slot, single-use, and the 60s clock (incl. that it HOLDS while you decide)
            { "unweaving_stone_showcase", 0 },   // THE UNWEAVING STONE, visual bench: the procedural boulder + hat + carved grooves at 3/5/8 capacity, then idle → spider → thread → unravel → dead groove — NOT the respec_stone gameplay scenario
        };

        private string _scenario = "witch_cast_jump";
        private readonly Godot.Collections.Array<string> _errors = new();
        private readonly Godot.Collections.Array<string> _warnings = new();
        private int _capturesWritten;
        private int _frame;
        private ulong _startMs;
        private const int GlobalTimeoutFrames = 40000;   // raised: vfx_gallery pages through 127 effects   // hard cap so a hang can never wedge the run (raised: forsaken_doom now has 10 legs)

        public const long DefaultScenarioSeed = 733;   // a known map that frames well at spawn; override with `-- --seed <n>`

        // Fixed world seed for deterministic scenario framing (null if not a scenario launch). Read at Game._Ready BEFORE BuildWorld.
        public static long? ScenarioWorldSeed()
        {
            var args = OS.GetCmdlineUserArgs();
            bool scenario = false; long seed = DefaultScenarioSeed;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--scenario") scenario = true;
                else if (args[i] == "--seed" && i + 1 < args.Length && long.TryParse(args[i + 1], out var s)) seed = s;
            }
            return scenario ? seed : (long?)null;
        }

        // Parse the launch args; if a scenario was requested, boot it and attach the runner. Returns true if it took over boot.
        public static bool TryBoot(Game game)
        {
            string scenario = null;
            var args = OS.GetCmdlineUserArgs();   // args after the `--` separator
            for (int i = 0; i < args.Length; i++)
                if (args[i] == "--scenario" && i + 1 < args.Length) { scenario = args[i + 1]; break; }
            if (scenario == null) return false;

            int witch = ScenarioWitch.TryGetValue(scenario, out var w) ? w : 0;
            GD.Print($"[AiTestRunner] booting scenario '{scenario}' (witch {witch})");
            game.StartScenarioRun(witch);

            var runner = new AiTestRunner { _scenario = scenario, Name = "AiTestRunner" };
            game.AddChild(runner);
            return true;
        }

        private static string ArtifactsDir => Path.Combine(ProjectSettings.GlobalizePath("res://"), "artifacts", "ai");
        private static string CapturesDir => Path.Combine(ArtifactsDir, "captures");

        public override async void _Ready()
        {
            _startMs = Time.GetTicksMsec();
            try
            {
                Directory.CreateDirectory(CapturesDir);
                await Dispatch();
            }
            catch (Exception e)
            {
                _errors.Add($"unhandled: {e}");
                CrashLogger.LogFile($"[AiTestRunner] unhandled: {e}");
            }
            finally
            {
                ReleaseAllInputs();
                Finish();
            }
        }

        private async Task Dispatch()
        {
            // The weaver's rig self-audit is silent in normal play and LOUD here, which is the right way round: those
            // warnings exist to catch a regression in the gait/IK, and a scenario log is where someone is actually
            // reading them. See Weaver.Diagnostics.
            Weaver.Diagnostics = true;
            switch (_scenario)
            {
                case "witch_cast_jump": await WitchCastJump(); break;
                case "witch_locomotion": await WitchLocomotion(); break;
                case "goblin_showcase": await GoblinShowcase(); break;
                case "enemy_affix_showcase": await EnemyAffixShowcase(); break;
                case "prop_preview": await PropPreview(); break;
                case "grove_showcase": await GroveShowcase(); break;
                case "structure_stress": await StructureStress(); break;
                case "collision_audit": await CollisionAudit(); break;
                case "pause_menu": await PauseMenu(); break;
                case "collider_editor": await ColliderEditorScenario(); break;
                case "vfx_gallery": await VfxGalleryScenario(); break;
                case "zombie_showcase": await ZombieShowcase(); break;
                case "ogre_showcase": await OgreShowcase(); break;
                case "taker_showcase": await TakerShowcase(); break;
                case "biped_fling": await BipedFling(); break;
                case "graft_retarget": await GraftRetarget(); break;
                case "perf_haunt": await PerfHaunt(); break;
                case "perf_ember": await PerfEmber(); break;
                case "perf_hold": await PerfHold(); break;
                case "conduit_check": await ConduitCheck(); break;
                case "flyer_showcase": await FlyerShowcase(); break;
                case "floating_avatar": await FloatingAvatarShowcase(); break;
                case "avatar_parts": await AvatarParts(); break;
                case "fp_hands": await FpHands(); break;
                case "nerf_shrine": await NerfShrineScenario(); break;
                case "divine_routes": await DivineRoutesScenario(); break;
                case "lunar_routes": await LunarRoutesScenario(); break;
                case "verdant_routes": await VerdantRoutesScenario(); break;
                case "harvest_moon": await HarvestMoonScenario(); break;
                case "doom_mods": await DoomModsScenario(); break;
                case "doom_orb": await DoomOrbScenario(); break;
                case "fae_routes": await FaeRoutesScenario(); break;
                case "forsaken_routes": await ForsakenRoutesScenario(); break;
                case "ember_routes": await EmberRoutesScenario(); break;
                case "arcane_routes": await ArcaneRoutesScenario(); break;
                case "gale_routes": await GaleRoutesScenario(); break;
                case "frost_routes": await FrostRoutesScenario(); break;
                case "blood_dump": await BloodDumpScenario(); break;
                case "crimson_rite": await CrimsonRiteScenario(); break;
                case "hollow_man": await HollowMoonScenario(); break;
                case "hollow_phase2": await HollowPhase2Scenario(); break;
                case "withered_caster": await WitheredCasterScenario(); break;
                case "sorceress": await SorceressScenario(); break;
                case "risen": await RisenScenario(); break;
                case "marksman": await MarksmanScenario(); break;
                case "faeskip": await FaeSkipScenario(); break;
                case "boss_reset": await BossReset(); break;
                case "vfx_tracks": await VfxTracks(); break;
                case "roll_bias": await RollBias(); break;
                case "status_tells": await StatusTells(); break;
                case "keyword_cards": await KeywordCards(); break;
                case "grimoire": await GrimoireScenario(); break;
                case "wild_swarm": await WildSwarmScenario(); break;
                case "perk_audit": await PerkAudit(); break;
                case "card_conditions": await CardConditions(); break;
                case "card_pool_audit": await CardPoolAudit(); break;
                case "perf_cpu": await PerfCpu(); break;
                case "drawcall_audit": await DrawCallAudit(); break;
                case "haunt_storm": await HauntStorm(); break;
                case "haunt_vfx": await HauntVfx(); break;
                case "grove_ents": await GroveEnts(); break;
                case "forsaken_doom": await ForsakenDoom(); break;
                case "haunt_lull": await HauntLull(); break;
                case "world_task": await WorldTask(); break;
                case "arcane_nuke": await ArcaneNukeScenario(); break;
                case "respec_flow": await RespecFlowScenario(); break;
                case "respec_live": await RespecFlowScenario(true); break;
                case "ice_wall": await IceWallScenario(); break;
                case "respec_max": await RespecMaxScenario(); break;
                case "respec_stone": await RespecStoneScenario(); break;
                case "unweaving_stone_showcase": await UnweavingStoneShowcase(); break;
                default: _errors.Add($"unknown scenario '{_scenario}'"); break;
            }
        }

        // Directional locomotion: hold each move direction long enough for the 2D blend to settle (and to actually travel), and
        // capture the strafe pose. The per-capture state records tp3_puppet.blend so the blend vector is inspectable too.
        private async Task WitchLocomotion()
        {
            var p = Game.I?.Player;
            if (p == null) { _errors.Add("no Player"); return; }

            await WaitFrames(30);
            p.ToggleThirdPersonPlay();
            await WaitFrames(60);          // let grounding + the post-spawn structure-settle relocate her onto open ground first
            await Capture("00_idle");

            // hold each direction long enough to reach RUN speed and actually travel (clear ground now), so the blend hits the
            // run ring (~2), not a stuck walk. State JSON records tp3_puppet.blend so the reached radius is inspectable.
            await Hold("move_forward", 90, "01_run_forward");
            await Hold("move_left",    80, "02_strafe_left");
            await Hold("move_right",   80, "03_strafe_right");
            await Hold("move_back",    80, "04_back");
        }

        // Authored goblin: spawn one in front, PINNED in frame (its AI drift is overridden), and capture idle / walk-in-place /
        // each-arm slash. It faces the player via the normal AI facing even while pinned.
        private async Task GoblinShowcase()
        {
            var p = Game.I?.Player; if (p == null) { _errors.Add("no Player"); return; }
            Game.I.NoSpawn = true; Game.I.ClearEnemies();
            await WaitFrames(20);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            Vector3 pin = p.GlobalPosition + fwd * 7f;
            Game.I.SpawnEnemyForTest("shade", pin);
            await WaitFrames(40);
            var gob = FindGoblin();
            if (gob == null) { _errors.Add("no authored goblin spawned"); return; }

            gob.DebugWalk(0f);                                     // idle shuffle
            await PinHold(gob, pin, 20); await Capture("00_idle");
            gob.DebugWalk(1f);                                     // full walk cycle, in place
            await PinHold(gob, pin, 30); await Capture("01_walk");
            gob.DebugWalk(0f); gob.DebugSlash(true);
            await PinHold(gob, pin, 3);  await Capture("02_slash_left");
            await PinHold(gob, pin, 12);
            gob.DebugSlash(false);
            await PinHold(gob, pin, 3);  await Capture("03_slash_right");
        }

        // Authored zombie-goblin: spawn a swarmer (→ CreatureKind.Zombie → the rigged zombie GLB), pin it, capture idle / walk /
        // the TWO-arm chop (both hands swing together — the differentiator from the goblin's single random arm).
        private async Task ZombieShowcase()
        {
            var p = Game.I?.Player; if (p == null) { _errors.Add("no Player"); return; }
            Game.I.NoSpawn = true; Game.I.ClearEnemies();
            await WaitFrames(20);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            Vector3 pin = p.GlobalPosition + fwd * 7f;
            Game.I.SpawnEnemyForTest("swarmer", pin);
            await WaitFrames(40);
            var z = FindGoblin();   // returns any authored biped — the swarmer is the only enemy here
            if (z == null) { _errors.Add("no authored zombie spawned"); return; }

            z.DebugWalk(0f); await PinHold(z, pin, 20); await Capture("00_idle");
            z.DebugWalk(1f); await PinHold(z, pin, 30); await Capture("01_walk");
            z.DebugWalk(0f); z.DebugSlash(true);              // two-arm chop (bothArms ignores the side)
            await PinHold(z, pin, 3);  await Capture("02_chop_windup");
            await PinHold(z, pin, 6);  await Capture("03_chop_impact");
            await PinHold(z, pin, 10); await Capture("04_after");
        }

        // Authored buffoon-ogre: spawn a brute (→ CreatureKind.Orc → the rigged ogre GLB), pin it further back (it's a big enemy),
        // capture idle / walk / the SINGLE-arm slash (same procedural swing as the plain goblin — the differentiator is just scale).
        private async Task OgreShowcase()
        {
            var p = Game.I?.Player; if (p == null) { _errors.Add("no Player"); return; }
            Game.I.NoSpawn = true; Game.I.ClearEnemies();
            await WaitFrames(20);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            Vector3 pin = p.GlobalPosition + fwd * 11f;      // step back — the ogre is much larger than a goblin
            Game.I.SpawnEnemyForTest("brute", pin);
            await WaitFrames(40);
            var o = FindGoblin();   // any authored biped — the brute (ogre) is the only enemy here
            if (o == null) { _errors.Add("no authored ogre spawned"); return; }

            o.DebugWalk(0f); await PinHold(o, pin, 20); await Capture("00_idle");
            o.DebugWalk(1f); await PinHold(o, pin, 30); await Capture("01_walk");
            o.DebugWalk(0f); o.DebugSlash(true);             // single-arm slash (left)
            await PinHold(o, pin, 3);  await Capture("02_slash_left");
            await PinHold(o, pin, 12);
            o.DebugSlash(false);                             // slash (right)
            await PinHold(o, pin, 3);  await Capture("03_slash_right");
            await PinHold(o, pin, 10); await Capture("04_after");
        }

        // Authored taker: spawn a taker (→ CreatureKind.Taker → the taker GLB with the full merged action set), then FORCE each
        // action clip via the harness debug-hold and capture it: walk / run / grab-arms reach / climb / airborne fall / wall-slam
        // → stand-up. Verifies the 10-clip merge resolved AND each state reads on the model. Logs the resolved clip count.
        private async Task TakerShowcase()
        {
            var p = Game.I?.Player; if (p == null) { _errors.Add("no Player"); return; }
            Game.I.NoSpawn = true; Game.I.ClearEnemies();
            await WaitFrames(20);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            Vector3 pin = p.GlobalPosition + fwd * 11f;      // step back — the taker is a big enemy
            Game.I.SpawnEnemyForTest("taker", pin);
            await WaitFrames(40);
            var t = FindGoblin();   // any authored biped — the taker is the only enemy here
            if (t == null) { _errors.Add("no authored taker spawned"); return; }
            _warnings.Add($"TAKER CLIPS resolved={t.DebugClipCount} (expect 10: walk/run/fall1/fall3/falldown/climb/climbfall/climbfall4/standup2/standup4)");
            if (t.DebugClipCount < 10) _errors.Add($"taker only resolved {t.DebugClipCount}/10 action clips — clip merge/graft failed");

            t.DebugBiped("walk");  await PinHold(t, pin, 24); await Capture("00_walk");
            t.DebugBiped("run");   await PinHold(t, pin, 24); await Capture("01_run");
            t.DebugBiped("reach"); await PinHold(t, pin, 30); await Capture("02_grab_reach");   // both arms forward telegraph
            t.DebugBiped("climb"); await PinHold(t, pin, 30); await Capture("03_climb");
            t.DebugBipedStart("fall"); await PinHold(t, pin, 20); await Capture("04_fall_air");
            t.DebugBipedStart("walldown"); await PinHold(t, pin, 10); await Capture("05_wall_slam");
            t.DebugBipedStart("standup");  await PinHold(t, pin, 6);  await Capture("06_standup_start");
            await PinHold(t, pin, 30); await Capture("07_standup_end");
            // one-arm melee punch (same slash the goblins use)
            t.DebugBiped("walk"); await PinHold(t, pin, 4);
            t.DebugSlash(true);
            await PinHold(t, pin, 4); await Capture("08_punch");

            // hurt flinch variants — trigger then capture near the impulse peak (it decays in ~0.25s)
            t.DebugWince(0); await PinHold(t, pin, 2); await Capture("09_wince_back");
            await PinHold(t, pin, 18);
            t.DebugWince(1); await PinHold(t, pin, 2); await Capture("10_wince_left");
            await PinHold(t, pin, 18);
            t.DebugWince(3); await PinHold(t, pin, 2); await Capture("11_wince_hunch");
        }

        // REAL runtime paths (not forced clips): (A) fling a biped as a wind ult would — arc → land → the AuthBiped get-up clip —
        // and (B) peel a CLIMBING biped off a wall (crit/knock) → PeelOffWall → Fling(fromClimb) → climb-slip fall → get-up. Uses
        // the durable taker (260 HP) so the repeated fall damage doesn't kill it; the Fling/land/get-up path is shared by every biped.
        private async Task BipedFling()
        {
            var p = Game.I?.Player; if (p == null) { _errors.Add("no Player"); return; }
            Game.I.NoSpawn = true; Game.I.ClearEnemies();
            await WaitFrames(20);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            Vector3 spot = p.GlobalPosition + fwd * 12f; spot.Y = Game.I.SurfaceHeight(spot, 1e9f);
            Game.I.SpawnEnemyForTest("taker", spot);
            await WaitFrames(40);
            var e = FindGoblin();
            if (e == null) { _errors.Add("no biped spawned"); return; }

            async Task WaitWhile(System.Func<bool> cond, int cap) { int g = 0; while (e != null && GodotObject.IsInstanceValid(e) && cond() && g++ < cap) { await NextFrame(); _frame++; } }

            // ---- (A) real fling → arc → land → get-up ----
            e.DebugFling(-fwd * 3.5f + Vector3.Up * 11f);   // up + toward the camera so it stays framed
            _warnings.Add($"FLING: thrown={e.DebugThrown}");
            await WaitFrames(8);  await Capture("00_fling_rise");
            await WaitFrames(10); await Capture("01_fling_apex");
            await WaitFrames(12); await Capture("02_fling_descend");
            await WaitWhile(() => e.DebugThrown, 200);
            _warnings.Add($"LANDED: thrown={(e != null && e.DebugThrown)} gettingUp={(e != null && e.DebugGettingUp)}");
            await WaitFrames(3);  await Capture("03_land_getup");
            await WaitFrames(22); await Capture("04_getup_mid");
            await WaitWhile(() => e.DebugGettingUp, 200);
            _warnings.Add($"RECOVERED: gettingUp={(e != null && e.DebugGettingUp)}");
            await WaitFrames(10); await Capture("05_recovered");

            // ---- (B) peel a climbing biped off a wall → climb-slip fall → get-up ----
            if (e != null && GodotObject.IsInstanceValid(e))
            {
                e.GlobalPosition = spot; await WaitFrames(6);
                e.DebugClimbPeel(-fwd * 3f);
                _warnings.Add($"CLIMB-PEEL: thrown={e.DebugThrown}");
                await WaitFrames(8);  await Capture("06_peel_slip");
                await WaitFrames(12); await Capture("07_peel_fall");
                await WaitWhile(() => e.DebugThrown, 200);
                await WaitFrames(3);  await Capture("08_peel_land_getup");
                await WaitWhile(() => e.DebugGettingUp, 200);
                await WaitFrames(10); await Capture("09_peel_recovered");
                _warnings.Add($"PEEL DONE: alive={(e != null && GodotObject.IsInstanceValid(e) && !e.Dead)}");
            }
        }

        // Hold an enemy pinned at (pos.X,pos.Z) for `frames` (overriding its AI drift), keeping Y so it stays grounded.
        // THE HOLLOW MOON. Spawns the real boss (authored GLB + his 13-clip library), then drives EVERY attack through the real
        // BeginBossCharge → telegraph → FireBossPattern path and captures each wind-up at its readable moment plus the release.
        // Also exercises the new 20%-HP head-down charge end to end. Captures are paced off ChargeFrac (the wind-up's own
        // progress), never frame counts — this scene swings 40–110fps, so fixed waits land in the wrong part of a wind-up.
        private async Task HollowMoonScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(20);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            // He's ~14u tall. 26u away he's a thumbnail you can't judge; 15u fills the frame from feet to antlers, which is
            // what the inspection standard needs (VISUAL_VALIDATION.md — close, clean framing).
            Vector3 pin = p.GlobalPosition + fwd * 15f;
            var b = g.SpawnEnemyForTest("boss", pin);
            await WaitFrames(45);
            if (b == null || !GodotObject.IsInstanceValid(b)) { _errors.Add("no boss spawned"); return; }

            _warnings.Add($"CLIPS resolved={b.DebugClipCount} (expect 13: walk/run/cast1/cast6/gripthrow/stomp/charge/death/standup/4 walk variants)");
            if (b.DebugClipCount < 13) _errors.Add($"hollow man resolved only {b.DebugClipCount}/13 clips — the merged GLB didn't register");
            if (!b.IsAuthoredGoblin) _errors.Add("boss did NOT load the authored GLB (fell back to the procedural half-orc body)");

            // hold him in place and keep him aimed at the camera for every capture
            async Task Hold(int n) { for (int i = 0; i < n; i++) { if (GodotObject.IsInstanceValid(b)) b.GlobalPosition = new Vector3(pin.X, b.GlobalPosition.Y, pin.Z); await NextFrame(); _frame++; } }
            // hold until the current wind-up passes `frac` of the way through (or we run out of patience)
            async Task Until(float frac, int cap = 400)
            { int i = 0; while (GodotObject.IsInstanceValid(b) && b.DebugBossWinding && b.DebugBossChargeFrac < frac && i++ < cap) await Hold(1); }

            await Hold(25); await Capture("00_idle_walk");

            // --- each attack: mid wind-up (clip + gesture + hand glow all readable) then the release ---
            (int pat, string tag, float dur)[] atk =
            {
                (0, "volley_cast6",    1.6f),
                (1, "radial_cast1",    1.6f),
                (4, "pestilence_grip", 2.0f),
                (5, "stomp",           2.0f),
                (6, "rockthrow_grip",  2.4f),
                (7, "mines_proc",      2.4f),
            };
            int n2 = 1;
            foreach (var a in atk)
            {
                b.DebugBossPattern(a.pat, a.dur);
                await Until(0.55f);
                // prove the CLIP is what's posing him mid-wind-up, not just the VFX firing over an idle walk
                string clip = b.DebugBossClipState;
                _warnings.Add($"ANIM {a.tag}: {clip}");
                if (a.pat != 7 && clip.StartsWith("walk")) _errors.Add($"{a.tag} never left the walk clip — its attack animation did not play");
                await Capture($"{n2:00}_{a.tag}_windup"); n2++;
                await Until(0.99f);
                await Hold(6);
                await Capture($"{n2:00}_{a.tag}_release"); n2++;
                await Hold(40);   // let the follow-through finish and the glow fade before the next one
            }

            // --- close NOVA: the reworked VFX, captured right on the burst ---
            b.DebugBossPattern(3, 0.9f);
            await Until(0.99f);
            await Hold(3); await Capture($"{n2:00}_nova_burst"); n2++;
            await Hold(45);

            // --- the 20%-HP head-down charge: real damage → threshold → wind-up → 30u dash ---
            // A queued charge does NOT interrupt an attack already telegraphing (that would be unfair — the lanes are
            // already drawn), so let whatever he's doing finish before asserting the charge is what comes next.
            int guard = 0;
            while (GodotObject.IsInstanceValid(b) && b.DebugBossWinding && guard++ < 500) await Hold(1);
            // push him back so the whole 30u dash stays in frame instead of running past the camera
            Vector3 far = p.GlobalPosition + fwd * 34f;
            b.GlobalPosition = new Vector3(far.X, b.GlobalPosition.Y, far.Z);
            await Hold(20);
            float hp0 = b.Hp;
            b.Hurt(b.MaxHp * 0.21f, DamageType.Lunar);   // strip past the first 20% boundary
            guard = 0;
            while (GodotObject.IsInstanceValid(b) && !b.DebugBossWinding && guard++ < 300) await Hold(1);
            _warnings.Add($"CHARGE ARM: hp {hp0:0}→{b.Hp:0} of {b.MaxHp:0}, winding={b.DebugBossWinding}, pat={b.BossAttackName}");
            if (!b.DebugBossWinding) _errors.Add("crossing 20% max HP did NOT arm the head-down charge");
            else if (b.BossAttackName != "CHARGE") _errors.Add($"threshold armed the wrong attack: {b.BossAttackName}");
            await Until(0.6f); await Capture($"{n2:00}_charge_windup"); n2++;

            // let the dash actually run — do NOT pin him, the whole point is that he travels
            Vector3 from = b.GlobalPosition;
            guard = 0; while (GodotObject.IsInstanceValid(b) && !b.DebugBossDashing && guard++ < 300) { await NextFrame(); _frame++; }
            await WaitFrames(14); await Capture($"{n2:00}_charge_dash"); n2++;
            guard = 0; while (GodotObject.IsInstanceValid(b) && b.DebugBossDashing && guard++ < 300) { await NextFrame(); _frame++; }
            float travelled = GodotObject.IsInstanceValid(b) ? new Vector2(b.GlobalPosition.X - from.X, b.GlobalPosition.Z - from.Z).Length() : 0f;
            float pushed = GodotObject.IsInstanceValid(b) ? b.DebugDashPushed : 0f;
            // `pushed` is the dash's own motion; `travelled` is net displacement, which is legitimately shorter when the
            // world's terrain/structure resolve stops him against something. Assert on the dash, report the gap.
            _warnings.Add($"CHARGE DASH: pushed {pushed:0.0}u, net displacement {travelled:0.0}u (DashDist={Enemy.DashDist:0})");
            if (pushed < Enemy.DashDist * 0.97f) _errors.Add($"charge dash only applied {pushed:0.0}u of {Enemy.DashDist:0}");
            else if (travelled < Enemy.DashDist * 0.8f) _warnings.Add($"NOTE: net travel {travelled:0.0}u < pushed {pushed:0.0}u — terrain/structure stopped him partway (expected on broken ground)");
            await WaitFrames(12); await Capture($"{n2:00}_charge_end"); n2++;

            // --- death: the fall-forward clip. Sampled EARLY (the sequence frees him ~2.7s in), and he's pinned back in
            //     frame first because the charge left him wherever it ended.
            if (GodotObject.IsInstanceValid(b))
            {
                b.GlobalPosition = new Vector3(pin.X, b.GlobalPosition.Y, pin.Z);
                await Hold(24);
                b.Hurt(b.MaxHp * 4f, DamageType.Lunar);
                await WaitFrames(6);  await Capture($"{n2:00}_death_pitch"); n2++;
                await WaitFrames(22); await Capture($"{n2:00}_death_falling"); n2++;
                await WaitFrames(34); await Capture($"{n2:00}_death_down");
                _warnings.Add($"DEATH: boss node still alive at ~1s = {GodotObject.IsInstanceValid(b)} (the fall clip runs ~2.7s before QueueFree)");
            }
        }

        // PHASE 2. Kills him once and then walks the whole second-phase contract: the fake death (no orbs, no payout),
        // the prone laugh, the stand-up, the untouchable laughing advance, the arcane aura, a three-charge set, the
        // vortex-to-stomp at 66%, and finally a real death that DOES end the fight.
        private async Task HollowPhase2Scenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(20);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            Vector3 pin = p.GlobalPosition + fwd * 17f;
            var b = g.SpawnEnemyForTest("boss", pin);
            await WaitFrames(45);
            if (b == null || !GodotObject.IsInstanceValid(b)) { _errors.Add("no boss spawned"); return; }

            async Task Hold(int n) { for (int i = 0; i < n; i++) { if (GodotObject.IsInstanceValid(b)) b.GlobalPosition = new Vector3(pin.X, b.GlobalPosition.Y, pin.Z); await NextFrame(); _frame++; } }
            async Task Until(System.Func<bool> c, int cap) { int i = 0; while (GodotObject.IsInstanceValid(b) && !c() && i++ < cap) await Hold(1); }
            bool Alive() => b != null && GodotObject.IsInstanceValid(b);

            float p1Max = b.MaxHp;
            int orbs0 = g.Orbs != null ? g.Orbs.Count : 0;
            await Hold(15); await Capture("00_phase1");

            // ---- (1) kill phase 1: he must NOT actually die ----
            b.Hurt(p1Max * 4f, DamageType.Lunar);
            await Hold(5);
            _warnings.Add($"AFTER 'KILL': phase={b.BossPhase} dead={b.Dead} hp={b.Hp:0}/{b.MaxHp:0} (phase-1 max was {p1Max:0}) invuln={b.BossInvuln} stage={b.DebugP2Stage}");
            if (b.BossPhase != 2) _errors.Add("killing him did not enter phase 2");
            if (b.Dead) _errors.Add("he actually DIED on the phase-1 kill");
            if (Mathf.Abs(b.MaxHp - p1Max * Enemy.P2HpFrac) > 1f) _errors.Add($"phase-2 pool is {b.MaxHp:0}, expected {p1Max * Enemy.P2HpFrac:0} (half the phase-1 max)");
            if (!b.BossInvuln) _errors.Add("he is not untouchable during the revival");
            int orbs1 = g.Orbs != null ? g.Orbs.Count : 0;
            if (orbs1 > orbs0) _errors.Add($"the fake death dropped {orbs1 - orbs0} XP orbs — it must drop none");
            await Capture("01_fallen");

            // untouchable check: damage while prone must not move the bar
            float hpBefore = b.Hp;
            b.Hurt(b.MaxHp * 0.5f, DamageType.Lunar);
            await Hold(3);
            if (b.Hp < hpBefore - 0.5f) _errors.Add($"took damage while invulnerable ({hpBefore:0} -> {b.Hp:0})");
            _warnings.Add($"INVULN CHECK (prone): {hpBefore:0} -> {b.Hp:0} (expect unchanged)");

            await Until(() => b.DebugP2Stage != 1, 900);
            await Hold(2); await Capture("02_standing_up");
            await Until(() => b.DebugP2Stage == 3, 900);
            await Hold(10); await Capture("03_laughing_advance");
            _warnings.Add($"ADVANCE: stage={b.DebugP2Stage} invuln={b.BossInvuln} (expect 3 / True)");
            if (!b.BossInvuln) _errors.Add("not invulnerable during the laughing advance");

            // ---- (2) revival ends -> straight into the first three-charge set ----
            await Until(() => !b.BossInvuln, 900);
            // NOTE: don't assert ==3 here — he starts the first charge on the very next tick, so this legitimately
            // reads 2 by the time we look. The real proof is the dash COUNT below.
            _warnings.Add($"RISEN: invuln={b.BossInvuln} tripleLeft={b.DebugTripleLeft} (expect False / 3 or 2)");
            if (b.DebugTripleLeft <= 0) _errors.Add($"standing up did not arm the 3x charge (tripleLeft={b.DebugTripleLeft})");
            await Hold(6); await Capture("04_risen_aura");

            // let all three charges run — he is NOT pinned here, he has to travel
            int seen = 0; int guard = 0;
            while (Alive() && seen < 3 && guard++ < 1800)
            {
                if (b.DebugBossDashing) { seen++; while (Alive() && b.DebugBossDashing && guard++ < 1800) { await NextFrame(); _frame++; } if (seen == 1) await Capture("05_triple_charge"); }
                await NextFrame(); _frame++;
            }
            _warnings.Add($"TRIPLE CHARGE: dashes observed={seen} (expect 3), tripleLeft={(Alive() ? b.DebugTripleLeft : -1)}");
            if (seen < 3) _errors.Add($"only {seen}/3 charges ran in the set");
            if (!Alive()) { _errors.Add("boss vanished during the charge set"); return; }

            // ---- (3) drop him past 66% -> the vortex ----
            // Reset the arena first: three charges shoved the witch across the map (she ended up outside the 50u pull
            // entirely) and left her near death, which would make both the pull and the stomp measurements meaningless.
            b.GlobalPosition = new Vector3(pin.X, b.GlobalPosition.Y, pin.Z);
            Vector3 stand = b.GlobalPosition - fwd * 28f;
            p.GlobalPosition = new Vector3(stand.X, g.SurfaceHeight(stand, 1e9f) + 0.2f, stand.Z);
            p.Heal(9999f);
            await Hold(10);
            b.Hurt(b.MaxHp * 0.36f, DamageType.Lunar);   // crosses the first 1/3 threshold
            await Hold(4);
            _warnings.Add($"SPIN ARM: hp={b.Hp:0}/{b.MaxHp:0} pending={b.DebugSpinPending} invuln={b.BossInvuln} (expect pending/invuln True)");
            if (!b.BossInvuln) _errors.Add("crossing the 1/3 threshold did not make him untouchable immediately");
            await Until(() => b.BossSpinning, 900);
            if (!b.BossSpinning) { _errors.Add("the vortex never started"); return; }
            if (!b.DebugVortexUp) _errors.Add("spinning but no BossVortex node exists");
            await Hold(20); await Capture("06_vortex");

            // the pull must actually drag the witch in — stand still and measure
            float d0 = new Vector2(p.GlobalPosition.X - b.GlobalPosition.X, p.GlobalPosition.Z - b.GlobalPosition.Z).Length();
            await Hold(90);
            float d1 = new Vector2(p.GlobalPosition.X - b.GlobalPosition.X, p.GlobalPosition.Z - b.GlobalPosition.Z).Length();
            _warnings.Add($"VORTEX PULL: {d0:0.0}u -> {d1:0.0}u while standing still (expect measurably closer)");
            if (d1 >= d0 - 1f) _errors.Add($"the vortex did not pull the witch in ({d0:0.0} -> {d1:0.0})");
            await Capture("07_pulled_in");

            // ride it out to the finishing stomp, sampling the grind so a silent no-op can't pass as "she dodged it"
            // Measure HP+SHIELD: the grind chews the shield first, so watching bare HP reports "no damage" for the
            // several seconds it takes to strip it — a false failure that hides whether the tick is landing at all.
            float poolBefore = p.Hp + p.Shield, hpBeforeStomp = p.Hp;
            float poolMid = poolBefore, distMid = 0f;
            int gi = 0;
            while (Alive() && b.BossSpinning && gi++ < 1400)
            {
                await Hold(1);
                if (gi == 150) { poolMid = p.Hp + p.Shield; distMid = new Vector2(p.GlobalPosition.X - b.GlobalPosition.X, p.GlobalPosition.Z - b.GlobalPosition.Z).Length(); }
            }
            float distEnd = new Vector2(p.GlobalPosition.X - b.GlobalPosition.X, p.GlobalPosition.Z - b.GlobalPosition.Z).Length();
            _warnings.Add($"GRIND: hp+shield {poolBefore:0} -> {poolMid:0} @ {distMid:0.0}u -> {p.Hp + p.Shield:0}; final dist {distEnd:0.0}u (stomp reaches {BossVortex.StompRange:0}u)");
            if (poolMid >= poolBefore) _errors.Add("the vortex dealt NO grind damage while she was inside it");
            await WaitFrames(3); await Capture("08_stomp");
            _warnings.Add($"STOMP: witch hp {hpBeforeStomp:0} -> {p.Hp:0} of {p.S.MaxHp:0} (expect a big flat hit if she was inside {BossVortex.StompRange:0}u)");
            if (distEnd < BossVortex.StompRange && p.Hp >= hpBeforeStomp - 1f) _errors.Add($"she was {distEnd:0.0}u from the eye but the finishing stomp did nothing");
            await WaitFrames(20);
            _warnings.Add($"POST-SPIN: invuln={b.BossInvuln} (expect False — vulnerable again once the spin ends)");
            if (b.BossInvuln) _errors.Add("still untouchable after the spin ended");
            await Capture("09_after_spin");

            // ---- (4) the REAL death ----
            b.GlobalPosition = new Vector3(pin.X, b.GlobalPosition.Y, pin.Z);
            await Hold(10);
            b.Hurt(b.MaxHp * 4f, DamageType.Lunar);
            await WaitFrames(10);
            _warnings.Add($"REAL DEATH: phase={b.BossPhase} dead={(GodotObject.IsInstanceValid(b) ? b.Dead.ToString() : "freed")}");
            if (GodotObject.IsInstanceValid(b) && !b.Dead) _errors.Add("the phase-2 kill did not actually kill him");
            await WaitFrames(24); await Capture("10_final_death");
        }

        // THE WITHERED KING body on the grove's spellcasters, plus the mage cast grafted onto the ogre-bodied bolt
        // throwers. For each one: prove it loaded the authored GLB, prove the RIGHT clip is what's posing it while the
        // ability winds up (not the walk cycle with VFX over the top), and capture the wind-up and the release.
        private async Task WitheredCasterScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(20);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            int n = 0;

            // The witch boots into the river shallows, where a 3u caster stands waist-deep in water and can't be judged.
            // Walk outward until the ground is comfortably above the waterline and stage every probe on that dry spot.
            Vector3 stage = p.GlobalPosition;
            for (float r = 10f; r <= 90f && stage == p.GlobalPosition; r += 8f)
                for (int i = 0; i < 12; i++)
                {
                    float a = i * Mathf.Tau / 12f;
                    var q = p.GlobalPosition + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * r;
                    float y = g.SurfaceHeight(q, 1e9f);
                    if (y >= World.WaterLevel + 1.2f) { stage = new Vector3(q.X, y, q.Z); break; }
                }
            _warnings.Add($"STAGE: {stage.X:0}, {stage.Y:0.0}, {stage.Z:0} (water level {World.WaterLevel:0.0})");

            // Put the foe on the dry stage and the witch `dist` behind it along her own facing, so it frames dead ahead.
            // `dist` is chosen per body size — these read at ~a third of frame height, which is what judging them needs.
            async Task Probe(string type, float dist, string wantClip, string tag, bool ally, int cap)
            {
                g.ClearEnemies();
                await WaitFrames(12);
                Vector3 pin = stage;
                Vector3 back = stage - fwd * dist;
                p.GlobalPosition = new Vector3(back.X, g.SurfaceHeight(back, 1e9f) + 0.2f, back.Z);
                p.Heal(9999f);
                await WaitFrames(6);
                var e = g.SpawnEnemyForTest(type, pin);
                Enemy pal = null;
                if (ally)   // the healer only mends a WOUNDED ally, so give it one
                {
                    pal = g.SpawnEnemyForTest("shade", pin + fwd.Rotated(Vector3.Up, 1.2f) * 4f);
                    await WaitFrames(10);
                    if (GodotObject.IsInstanceValid(pal)) pal.Hurt(pal.MaxHp * 0.6f, DamageType.Lunar);
                }
                await WaitFrames(35);
                if (e == null || !GodotObject.IsInstanceValid(e)) { _errors.Add($"{tag}: nothing spawned"); return; }

                bool authored = e.IsAuthoredGoblin;
                _warnings.Add($"{tag}: authored={authored} clips={e.DebugClipCount} has[{wantClip}]={e.DebugHasClip(wantClip)}");
                if (!authored) _errors.Add($"{tag}: did not load an authored biped GLB (fell back to the procedural body)");
                if (!e.DebugHasClip(wantClip)) _errors.Add($"{tag}: rig has no '{wantClip}' clip — the merge/graft did not register it");

                bool wound = true;   // keep the healer's ally hurt so it keeps casting; switched off before the release check
                async Task Hold(int k)
                {
                    for (int i = 0; i < k; i++)
                    {
                        if (GodotObject.IsInstanceValid(e)) e.GlobalPosition = new Vector3(pin.X, e.GlobalPosition.Y, pin.Z);
                        if (wound && GodotObject.IsInstanceValid(pal)) pal.Hp = Mathf.Min(pal.Hp, pal.MaxHp * 0.6f);
                        p.Heal(9999f);   // these foes really do shoot at her — don't let the probe end in a death
                        await NextFrame(); _frame++;
                    }
                }

                await Hold(10);
                float gapIdle = e.DebugFootGap;
                await Capture($"{n:00}_{tag}_idle"); n++;

                int guard = 0;
                while (GodotObject.IsInstanceValid(e) && !e.DebugCasting && guard++ < cap) await Hold(1);
                // The behavior switch starts the cast AFTER that frame's animation step, so the new clip isn't on the
                // AnimationPlayer until the next tick — read the pose a few frames in, not on the frame it was requested.
                await Hold(4);
                string state = GodotObject.IsInstanceValid(e) ? e.DebugBossClipState : "freed";
                _warnings.Add($"{tag}: casting={GodotObject.IsInstanceValid(e) && e.DebugCasting} after {guard}f — {state}");
                if (guard >= cap) _errors.Add($"{tag}: never started a cast clip within {cap} frames");
                else if (!state.StartsWith(wantClip + "@")) _errors.Add($"{tag}: winding up on '{state}' instead of the '{wantClip}' clip");
                // GROUNDING: a grafted clip carries the SOURCE rig's hip translations. If the retarget onto this body's
                // proportions is off, the cast pose floats or sinks — measure it instead of squinting at the capture.
                float gapCast = GodotObject.IsInstanceValid(e) ? e.DebugFootGap : 0f;
                _warnings.Add($"{tag}: foot gap idle {gapIdle:0.00}R -> cast {gapCast:0.00}R (0 = planted; radii)");
                if (Mathf.Abs(gapCast) > 0.35f) _errors.Add($"{tag}: the cast pose leaves its feet {gapCast:0.00} radii off the ground");
                await Capture($"{n:00}_{tag}_cast"); n++;

                // …and hold through the release so the follow-through and the return to the walk are both visible.
                // Stop giving it a reason to cast first: a healer whose ally is permanently wounded re-casts on the very
                // frame the last clip ends, so "still casting" would never be observably false.
                wound = false;
                if (GodotObject.IsInstanceValid(pal)) pal.Heal(pal.MaxHp);
                guard = 0;
                while (GodotObject.IsInstanceValid(e) && e.DebugCasting && guard++ < cap) await Hold(1);
                // Latch the verdict HERE. The totem and the healer cast on a duty cycle, so by the time the capture
                // below has run its frames they are legitimately mid-NEXT-cast — re-reading the flag then reports a
                // stuck body that isn't one.
                bool released = GodotObject.IsInstanceValid(e) && !e.DebugCasting;
                if (!released) _errors.Add($"{tag}: the cast clip never released — {e.DebugBossClipState} / {e.DebugCastState}");
                await Hold(3); await Capture($"{n:00}_{tag}_release"); n++;
            }

            await Probe("caster",    7f, "cast4",      "caster",    false, 420);
            await Probe("zapper",    7f, "castcharge", "stunner",   false, 500);
            await Probe("healer",    7f, "cast",       "healer",    true,  420);
            await Probe("totem",     8f, "cast",       "empowerer", false, 300);
            await Probe("hexer",     7f, "cast",       "hexer",     false, 500);
            await Probe("wardbane",  7f, "cast",       "dispeller", false, 500);
            await Probe("sieger",   11f, "cast4",      "sieger",    false, 500);
            await Probe("miniboss", 15f, "cast4",      "miniboss",  false, 600);

            // ---- MULTIPLAYER: the client-side proxy path ----
            // The harness is one process, so this drives exactly what the RPC drives: flag the foe as a client proxy
            // (host-driven position, no local AI) and hand it the same RemoteCast that ReceiveEnemyCast calls. What it
            // proves: the wire's clip index maps back to the right clip, the proxy's per-frame BipedLoco doesn't stomp
            // it, and UpdateCastAnim runs on the Remote branch so the proxy returns to its walk instead of freezing.
            async Task ProxyProbe(string type, int clipIdx, string wantClip, string tag)
            {
                g.ClearEnemies();
                await WaitFrames(12);
                Vector3 pin = stage;
                Vector3 back = stage - fwd * 7f;
                p.GlobalPosition = new Vector3(back.X, g.SurfaceHeight(back, 1e9f) + 0.2f, back.Z);
                var e = g.SpawnEnemyForTest(type, pin);
                if (e == null || !GodotObject.IsInstanceValid(e)) { _errors.Add($"proxy {tag}: nothing spawned"); return; }
                e.Remote = true;   // from here on it behaves like a client's copy: the host owns its position and its AI
                async Task Hold(int k)
                {
                    for (int i = 0; i < k; i++)
                    {
                        if (GodotObject.IsInstanceValid(e)) e.SetRemoteTarget(pin);   // the position stream a real client would get
                        await NextFrame(); _frame++;
                    }
                }
                await Hold(25);
                if (e.DebugCasting) { _errors.Add($"proxy {tag}: already casting before the host said anything"); return; }

                e.RemoteCast(clipIdx, 0.9f, 2.0f);   // ← exactly what Net.ReceiveEnemyCast does on a client
                await Hold(5);
                string state = e.DebugBossClipState;
                _warnings.Add($"proxy {tag}: clip idx {clipIdx} -> {state}, foot gap {e.DebugFootGap:0.00}R");
                if (!state.StartsWith(wantClip + "@")) _errors.Add($"proxy {tag}: idx {clipIdx} posed '{state}', expected the '{wantClip}' clip");
                await Capture($"{n:00}_proxy_{tag}_cast"); n++;

                int guard = 0;
                while (GodotObject.IsInstanceValid(e) && e.DebugCasting && guard++ < 300) await Hold(1);
                if (guard >= 300) _errors.Add($"proxy {tag}: the cast never released on the proxy — UpdateCastAnim isn't running on the Remote branch");
                else _warnings.Add($"proxy {tag}: released after {guard}f, back on {e.DebugBossClipState}");
                await Hold(4); await Capture($"{n:00}_proxy_{tag}_walk"); n++;
            }

            await ProxyProbe("caster", 1, "cast4",      "caster");
            await ProxyProbe("healer", 0, "cast",       "healer");
            await ProxyProbe("zapper", 2, "castcharge", "stunner");
        }

        // Verdant's Wild Swarm ult. The point of the scenario is a LIKENESS check: the stampede critters are supposed to be the
        // same cute tree-ents she summons, and a perf pass had quietly swapped them for bare brown capsules. So it stages a live
        // Thornling as the reference, then runs the herd head-on past that exact ent and side-on across the view.
        // Progress is gated on how far the herd has actually run (DebugLead), never on a frame count — the headless framerate
        // varies and the stampede advances on real delta.
        private async Task WildSwarmScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(25);
            if (!p.VerdantWitch) _warnings.Add("player is not the Verdant witch — ent tinting may differ");
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            Vector3 right = p.GlobalTransform.Basis.X; right.Y = 0f; right = right.Normalized();

            // she boots into the river shallows — find dry ground so the little guys aren't knee-deep in water
            Vector3 stage = p.GlobalPosition;
            for (float r = 10f; r <= 90f && stage == p.GlobalPosition; r += 8f)
                for (int i = 0; i < 12; i++)
                {
                    float a = i * Mathf.Tau / 12f;
                    var q = p.GlobalPosition + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * r;
                    float y = g.SurfaceHeight(q, 1e9f);
                    if (y >= World.WaterLevel + 1.2f) { stage = new Vector3(q.X, y, q.Z); break; }
                }
            p.GlobalPosition = new Vector3(stage.X, g.SurfaceHeight(stage, 1e9f) + 0.2f, stage.Z);
            await WaitFrames(10);
            _warnings.Add($"STAGE: {stage.X:0}, {stage.Y:0.0}, {stage.Z:0} (water level {World.WaterLevel:0.0})");

            Thornling Ent(Vector3 at)
            {
                var t = new Thornling { Caster = p, Slot = p.Ents.Count };
                g.AddChild(t);
                t.GlobalPosition = new Vector3(at.X, g.SurfaceHeight(at, 1e9f), at.Z);
                p.Ents.Add(t);
                return t;
            }
            // with no foes alive an ent walks back to the witch's side, which drags it out of frame — hold the staged
            // ones on their marks every frame
            Vector3 refSpot = stage + fwd * 4.5f + right * 1.6f, markSpot = stage + fwd * 13f + right * 3f;
            Thornling refEnt = null, markEnt = null;
            void PinEnts()
            {
                if (GodotObject.IsInstanceValid(refEnt)) refEnt.GlobalPosition = new Vector3(refSpot.X, refEnt.GlobalPosition.Y, refSpot.Z);
                if (GodotObject.IsInstanceValid(markEnt)) markEnt.GlobalPosition = new Vector3(markSpot.X, markEnt.GlobalPosition.Y, markSpot.Z);
            }
            async Task PinFrames(int n) { for (int i = 0; i < n; i++) { PinEnts(); await NextFrame(); _frame++; } }

            // 00 — the REFERENCE: one of her real summoned tree-ents, close enough to read the face/tuft/arms
            refEnt = Ent(refSpot);
            await PinFrames(45);
            await Capture("00_ent_reference");

            // the ent the herd will run straight past, for a same-frame side-by-side
            markEnt = Ent(markSpot);

            Stampede Launch(Vector3 origin, Vector3 dir, float width, float dur)
            {
                var s = new Stampede();
                g.AddChild(s);
                s.Init(p, new Vector3(origin.X, g.SurfaceHeight(origin, 1e9f), origin.Z), dir, width, 0f, dur, false);
                return s;
            }
            async Task Run(Stampede s, float lead, string tag, int cap = 900)
            {
                int f = 0;
                while (f++ < cap && GodotObject.IsInstanceValid(s) && s.DebugLead < lead) { PinEnts(); await NextFrame(); _frame++; }
                if (f >= cap) _errors.Add($"{tag}: the herd never reached lead {lead} (stampede stalled or freed early)");
                await Capture(tag);
            }

            // ---- head-on: the herd charges from 48u out straight back at the camera, past markEnt at 13u ----
            var head = Launch(stage + fwd * 48f, -fwd, 9f, 9f);
            await WaitFrames(20);
            _warnings.Add($"HEAD-ON: surfaces={head.DebugSurfaces} verts={head.DebugCritVerts} live={head.DebugLive}");
            // The critters must be a REAL ent body, not the bare-capsule regression. Surface count used to prove that
            // (the hand-built body baked one surface per material) but the authored GLB is one textured mesh and
            // legitimately bakes to a single surface — so the check is now vertex count, which a capsule cannot fake.
            if (head.DebugCritVerts < 500) _errors.Add($"critter mesh has only {head.DebugCritVerts} verts — that's a blob, not the posed ent body");
            if (head.DebugLive <= 0) _errors.Add("no critters spawned");

            await Run(head, 20f, "01_charge_far");            // front of the herd ~28u out
            await Run(head, 33f, "02_alongside_ent");         // front is level with markEnt — compare herd vs ent in ONE frame
            await Run(head, 42f, "03_charge_close");          // front ~6u out
            await Run(head, 46f, "04_charge_faceoff");        // front ~2u out — a critter at full size, next to the reference ent
            if (GodotObject.IsInstanceValid(head)) head.QueueFree();
            await WaitFrames(20);

            // ---- side-on: the herd crosses the view 22u ahead so the running silhouette + hop read in profile ----
            var side = Launch(stage + fwd * 22f + right * 38f, -right, 9f, 8f);
            await Run(side, 38f, "05_side_profile");
            await Run(side, 46f, "06_side_profile_b");
            if (GodotObject.IsInstanceValid(side)) side.QueueFree();
        }

        // Data audit for the coven perk trees. Walks all 9 witches × 36 nodes × 3 hidden routes and, for each, resets the
        // player to a known baseline, fingerprints every stat the trees can touch, applies the node, and fingerprints again.
        // A node that moves NOTHING is either a typo or a knob that doesn't exist — exactly the class of bug that made
        // "Blink Step" a move-speed perk. Also catches a mis-sized def table (Perks.Nodes throws / logs) and empty text.
        private async Task PerkAudit()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(20);

            // every field any perk node is allowed to move, weighted so two offsetting changes can't cancel out
            double Fingerprint()
            {
                var s = p.S; double v = 0; int k = 1;
                void Add(double x) { v += x * k++; }
                Add(s.Atk); Add(s.FireCd); Add(s.Speed); Add(s.ChargeSpeed); Add(s.MaxCharge); Add(s.Pierce);
                Add(s.MaxHp); Add(s.Lifesteal); Add(s.DmgResist); Add(s.JumpMul); Add(s.PickupRange);
                Add(s.ComboPow); Add(s.ComboCap); Add(s.ComboWindow);
                Add(s.DashDist); Add(s.DashCd); Add(s.DashCharges); Add(s.ManaMax); Add(s.ManaGain);
                Add(s.CritChance); Add(s.CritDamage); Add(s.SpellRange); Add(s.SpellArea); Add(s.ProjSpeed); Add(s.Luck);
                Add(s.ShieldPct); Add(s.ShieldDelay); Add(s.ShieldRegen);
                Add(p.CrescentPierceBonus); Add(p.CrescentSizeMul); Add(p.LunarBonus); Add(p.UltChargeMul);
                Add(p.BlessBonus); Add(p.MoteFork); Add(p.Interventions);
                // (CRIMSON) BloodStackBonus is NEW and run-scoped — her stack ceiling used to be a const, so nothing
                // could leak. It can now, which is exactly what this enumeration exists to catch.
                Add(p.AuraBonusR); Add(p.AuraHealMul); Add(p.FinHpCost); Add(p.MaxArmor); Add(p.BloodStackBonus);
                Add(p.GroveEvery); Add(p.GroveBonusEnts); Add(p.MinionDmgMul); Add(p.PoisonMul);
                Add(p.GustPower);
                Add(p.FreezeRate); Add(p.FrostDurBonus); Add(p.FreezeThreshMul); Add(p.ShatterPowerMul); Add(p.ShatterFreezeStacks);
                Add(p.MaxLinks); Add(p.CurseRate); Add(p.CurseShareFrac); Add(p.CurseSpreadRange);
                Add(p.CurseBonusMul); Add(p.CurseStackCap); Add(p.CurseBeamLifesteal);
                // (DOOM) The three knobs her rework introduced were never added here, so every perk whose ONLY effect
                // was one of them audited as "changed NOTHING — dead perk": Farhex, Anathema, Sympathy, Grim Chorus
                // and Deep Hex. All five are live in game — DoomPower feeds her beam, cloud, minors, mods, finishers
                // and ult, and the other two reach the enemy through CasterProfile. The audit was blind, not the tree.
                Add(p.DoomPower); Add(p.DoomSpreadRadius); Add(p.DoomSplashBonus); Add(p.DoomFocus); Add(p.DoomRate);
                // (ELEMENT) every per-element slot, not just her native one. This enumeration is what the reset
                // round-trip checks against, and element scaling was never in it — so a missed clear of any of the
                // eleven slots would have leaked across a restart completely unseen.
                foreach (var eb in p.ElemBonus) Add(eb);
                Add(p.EmberBurnMul); Add(p.FlameReachMul); Add(p.LivingBombMul);
                Add(p.ArcanePowerMul); Add(p.ArcaneCritManaBonus); Add(p.ArcaneMarkDur);
                // (FAE) her ring cap and both Wild Magic knobs — a tree column and a card ladder BOTH feed these, so
                // they need to be in the independent enumeration or her nodes read as "changed NOTHING" and the reset
                // round-trip stops covering the one field that used to compound across runs (MaxFaeGuardians).
                Add(p.MaxFaeGuardians); Add(p.WildMagicBonus); Add(p.WildMagicIcdMul); Add(p.WildMagicPower);
                // the run-scoped legendary gates a restart must also drop
                Add(p.MinionChain ? 1 : 0); Add(p.GravityWell ? 1 : 0); Add(p.Bloodbath ? 1 : 0); Add(p.SanguineFrenzy ? 1 : 0);
                Add(p.Hemoclast ? 1 : 0); Add(p.MartyrGrace ? 1 : 0); Add(p.RadiantMote ? 1 : 0); Add(p.GuardianAegis ? 1 : 0);
                Add(p.CrimsonFrenzy ? 1 : 0); Add(p.AncientGrove ? 1 : 0); Add(p.VerdantVitality ? 1 : 0);
                Add(p.TempestHeart ? 1 : 0); Add(p.Cloudfeather ? 1 : 0); Add(p.Downburst ? 1 : 0); Add(p.Jetstream ? 1 : 0);
                Add(p.ShatterCascade ? 1 : 0); Add(p.DeepWinter ? 1 : 0); Add(p.GlacialImpaler ? 1 : 0);
                Add(p.SoulTether ? 1 : 0); Add(p.WitheringPresence ? 1 : 0); Add(p.CurseBonusType2);
                Add(p.EmberInferno ? 1 : 0); Add(p.FervorWildfire); Add(p.FervorPhoenix);
                Add(p.ArcaneChainReaction ? 1 : 0); Add(p.ArcanePersistMarks ? 1 : 0); Add(p.ArcaneLiving ? 1 : 0);
                Add(p.EndlessRevel ? 1 : 0); Add(p.Wyrd ? 1 : 0);
                Add(p.EntElementChosen ? 1 : 0); Add((int)p.EntElement); Add((int)p.CurseBonusType);
                // (CARDS) the situational bonuses + on-hit behaviours a restart must also drop
                Add(p.SitNight); Add(p.SitAirborne); Add(p.SitLowHp); Add(p.SitHighHp); Add(p.SitComboCap);
                Add(p.SitPostDash); Add(p.SitGrove); Add(p.SitStill); Add(p.SitFullMana);
                Add(p.KillRefreshCombo ? 1 : 0); Add(p.KillHeal); Add(p.CritMana);
                return v;
            }
            // Baseline = exactly what a run restart does. It delegates to the SHIPPED reset, so `Fingerprint`'s
            // hand-written field list above stays an INDEPENDENT enumeration — if Player.ResetWitchScalars ever misses
            // a field the trees touch, the round-trip check below catches it instead of the test quietly agreeing.
            void Baseline() { p.S = new Stats(); p.ResetWitchScalars(); }

            int dead = 0, checkedNodes = 0;
            var longName = new List<string>();
            var reqSig = new List<(string who, string sig, int cost)>();   // for the cross-witch uniqueness check
            string Signature(int[] req) { var a = (int[])req.Clone(); System.Array.Sort(a); return string.Join(",", a); }
            for (int w = 0; w < Perks.WitchCount; w++)
            {
                PerkNode[] nodes;
                try { nodes = Perks.Nodes(w); }
                catch (System.Exception ex) { _errors.Add($"witch {w}: Perks.Nodes threw ({ex.GetType().Name}) — a def table is the wrong size"); continue; }
                if (nodes.Length != Perks.NodeCount) { _errors.Add($"witch {w}: {nodes.Length} nodes, expected {Perks.NodeCount}"); continue; }

                for (int id = 0; id < nodes.Length; id++)
                {
                    var n = nodes[id];
                    if (string.IsNullOrWhiteSpace(n.Name)) { _errors.Add($"witch {w} node {id}: empty name"); continue; }
                    if (string.IsNullOrWhiteSpace(n.Desc)) { _errors.Add($"witch {w} '{n.Name}': empty description"); continue; }
                    if (n.Apply == null) { _errors.Add($"witch {w} '{n.Name}': no effect at all"); continue; }
                    if (n.Name.Length > 22) longName.Add($"w{w} node '{n.Name}' ({n.Name.Length})");
                    if (n.Desc.Length > 46) longName.Add($"w{w} desc '{n.Desc}' ({n.Desc.Length})");

                    Baseline();
                    double before = Fingerprint();
                    try { n.Apply(p); }
                    catch (System.Exception ex) { _errors.Add($"witch {w} '{n.Name}': Apply threw {ex.GetType().Name}"); continue; }
                    checkedNodes++;
                    if (System.Math.Abs(Fingerprint() - before) < 1e-9)
                    { _errors.Add($"witch {w} '{n.Name}' ({n.Desc}) changed NOTHING — dead perk"); dead++; }
                }

                var routes = Perks.Routes(w);
                for (int ri = 0; ri < routes.Length; ri++)
                {
                    var r = routes[ri];
                    if (r.Apply == null || r.Req == null || r.Req.Length == 0) { _errors.Add($"witch {w} route '{r.Name}': malformed"); continue; }

                    // ---- can this route actually be COMPLETED in one run? ----
                    // (a) it can never cost more attribute points than a run grants
                    if (r.Req.Length > Perks.AttuneCap)
                        _errors.Add($"witch {w} route '{r.Name}': needs {r.Req.Length} nodes but a run only grants {Perks.AttuneCap} points");
                    // (b) walk it with the GAME's own availability rule, not a re-derivation of the graph. A set can be
                    //     'connected' and still be dead: {24,25} without 20 have each other as predecessors and neither
                    //     can ever be lit.
                    var lit = new HashSet<int>();
                    var want = new HashSet<int>(r.Req);
                    int spent = 0;
                    while (lit.Count < want.Count)
                    {
                        int next = -1;
                        foreach (int cand in Perks.Available(w, lit)) if (want.Contains(cand) && !lit.Contains(cand)) { next = cand; break; }
                        if (next < 0) break;
                        lit.Add(next); spent++;
                    }
                    if (lit.Count < want.Count)
                    {
                        var stuck = new List<int>(); foreach (int n in want) if (!lit.Contains(n)) stuck.Add(n);
                        _errors.Add($"witch {w} route '{r.Name}': UNREACHABLE — stalls with {string.Join(",", stuck)} unlightable (no predecessor in the set)");
                    }
                    else if (spent > Perks.AttuneCap)
                        _errors.Add($"witch {w} route '{r.Name}': costs {spent} points, over the {Perks.AttuneCap} cap");
                    else
                        reqSig.Add(($"w{w}:{r.Name}", Signature(r.Req), spent));

                    // the route panel is NARROWER than the node tooltip — it clipped the old descriptions mid-word
                    if (r.Desc != null && r.Desc.Length > 50) longName.Add($"w{w} route desc '{r.Desc}' ({r.Desc.Length}) — the panel clips past ~50");
                    if (r.Name != null && r.Name.Length > 18) longName.Add($"w{w} route name '{r.Name}' ({r.Name.Length})");
                    foreach (int req in r.Req) if (req < 0 || req >= Perks.NodeCount) _errors.Add($"witch {w} route '{r.Name}': bad required node {req}");
                    Baseline();
                    double before = Fingerprint();
                    try { r.Apply(p); }
                    catch (System.Exception ex) { _errors.Add($"witch {w} route '{r.Name}': Apply threw {ex.GetType().Name}"); continue; }
                    if (System.Math.Abs(Fingerprint() - before) < 1e-9) { _errors.Add($"witch {w} route '{r.Name}' changed NOTHING"); dead++; }
                }

                // ---- RESTART must wipe the slate ----
                // Light every node and fire every route on this witch, then do exactly what starting a fresh run does.
                // The fingerprint has to land back on the pristine value; if it doesn't, some field a perk moved is
                // surviving into the next run — which is what used to happen to all ~50 witch scalars.
                Baseline();
                double pristine = Fingerprint();
                foreach (var n in nodes) { try { n.Apply?.Invoke(p); } catch { } }
                foreach (var rt in routes) { try { rt.Apply?.Invoke(p); } catch { } }
                if (System.Math.Abs(Fingerprint() - pristine) < 1e-9)
                    _errors.Add($"witch {w}: lighting the WHOLE tree changed nothing — the audit isn't measuring anything");
                Baseline();
                if (System.Math.Abs(Fingerprint() - pristine) > 1e-9)
                    _errors.Add($"witch {w}: a restart does NOT clear the tree — Player.ResetWitchScalars is missing a field the perks touch");
            }

            Baseline();
            _warnings.Add($"audited {checkedNodes} nodes + {Perks.WitchCount * 3} routes across {Perks.WitchCount} witches — {dead} dead");
            foreach (var s in longName) _warnings.Add($"TEXT may clip: {s}");

            // Every witch used to point at the same three node-sets, so finding a route on one tree spoiled all nine
            // and the path never matched what the route granted. Each set must now be unique across the whole coven.
            for (int i = 0; i < reqSig.Count; i++)
                for (int j = i + 1; j < reqSig.Count; j++)
                    if (reqSig[i].sig == reqSig[j].sig)
                        _errors.Add($"route node-set SHARED by {reqSig[i].who} and {reqSig[j].who}: [{reqSig[i].sig}]");
            int minC = 99, maxC = 0;
            foreach (var s in reqSig) { if (s.cost < minC) minC = s.cost; if (s.cost > maxC) maxC = s.cost; }
            _warnings.Add($"routes: {reqSig.Count} completable, all node-sets unique, cost {minC}-{maxC} of {Perks.AttuneCap} points");
            _warnings.Add("restart round-trip: whole tree lit then reset → back to pristine on all 9 witches");

            // the dev toggle — snapshot first: this writes the REAL save, and wiping the player's discovery log would
            // be a genuinely destructive side effect of running a test
            var savedRoutes = Perks.DiscoveredSnapshot();
            Perks.SetAllDiscovered(false);
            if (Perks.DiscoveredCount != 0) _errors.Add($"routes off: {Perks.DiscoveredCount} still catalogued");
            Perks.SetAllDiscovered(true);
            if (Perks.DiscoveredCount != Perks.RouteTotal) _errors.Add($"routes on: {Perks.DiscoveredCount}/{Perks.RouteTotal} catalogued");
            _warnings.Add($"routes toggle: off→0, on→{Perks.DiscoveredCount}/{Perks.RouteTotal}");

            // render every witch's tree (routes catalogued, so the hidden-route panel shows real text) — this is what
            // the owner actually reads on the Coven page, so the new names have to fit under their nodes
            if (g.PerkScreenUi == null) _errors.Add("no PerkScreenUi to render");
            else
            {
                for (int w = 0; w < Perks.WitchCount; w++)
                {
                    g.PerkScreenUi.Show(w);
                    await WaitFrames(5);
                    string tag = RunStats.WitchName(w).ToLowerInvariant().Replace(" ", "_").Replace("'", "");
                    await Capture($"{w:00}_{tag}");
                }
                g.PerkScreenUi.Hide();
            }
            Perks.DiscoveredRestore(savedRoutes);
            _warnings.Add($"restored the real route catalogue: {Perks.DiscoveredCount}/{Perks.RouteTotal}");
        }

        // The situational card bonuses are the whole point of the card/perk split, and a conditional that silently never
        // fires is worse than a flat stat — it's a card that reads as power and gives none. So for each one: prove the
        // damage spine is UNCHANGED while the condition is false, and moves by exactly the bonus when it's true.
        private async Task CardConditions()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(20);

            const float Bonus = 1.0f;   // +100%, so a working condition doubles Base() and rounding can't hide it
            int ok = 0;
            // name · arm the field · put the world in the FALSE state · put it in the TRUE state
            void Clear() { p.ResetWitchScalars(); p.Hp = p.S.MaxHp; p.Mana = p.S.ManaMax; p.Combo = 0; }
            void Check(string name, System.Action arm, System.Action makeFalse, System.Action makeTrue)
            {
                Clear();
                makeFalse();
                float bare = p.DebugBase;
                arm();
                float off = p.DebugBase;
                makeTrue();
                float on = p.DebugBase;
                if (Mathf.Abs(off - bare) > 0.001f)
                    _errors.Add($"{name}: fires when its condition is FALSE (base {bare:0.###} → {off:0.###})");
                else if (Mathf.Abs(on - bare * (1f + Bonus)) > 0.01f)
                    _errors.Add($"{name}: does NOT fire when its condition is TRUE (expected {bare * (1f + Bonus):0.###}, got {on:0.###})");
                else { ok++; _warnings.Add($"{name}: off={off:0.##} on={on:0.##} (base {bare:0.##}) OK"); }
                Clear();
            }

            Check("SitHighHp (health above 85%)", () => p.SitHighHp = Bonus,
                  () => p.Hp = p.S.MaxHp * 0.5f, () => p.Hp = p.S.MaxHp);
            Check("SitLowHp (health below 40%)", () => p.SitLowHp = Bonus,
                  () => p.Hp = p.S.MaxHp, () => p.Hp = p.S.MaxHp * 0.2f);
            Check("SitFullMana (mana full)", () => p.SitFullMana = Bonus,
                  () => p.Mana = 0f, () => p.Mana = p.S.ManaMax);
            Check("SitComboCap (combo at cap)", () => p.SitComboCap = Bonus,
                  () => { p.Combo = 0; }, () => { p.Combo = p.S.ComboCap + 1; p.ComboT = Game.GameClock; });
            Check("SitPostDash (4s after a dash)", () => p.SitPostDash = Bonus,
                  () => p.DebugSetPostDash(0f), () => p.DebugSetPostDash(3f));
            Check("SitStill (planted)", () => p.SitStill = Bonus,
                  () => p.DebugSetStill(0f), () => p.DebugSetStill(5f));
            Check("SitGrove (3+ tree-ents)", () => p.SitGrove = Bonus,
                  () => p.Ents.Clear(),
                  () => { p.Ents.Clear(); for (int i = 0; i < 3; i++) { var t = new Thornling { Caster = p, Slot = i }; g.AddChild(t); t.GlobalPosition = p.GlobalPosition; p.Ents.Add(t); } });
            // night/airborne can't be forced from here without faking world state — assert only that they're inert right now
            Clear();
            float b0 = p.DebugBase;
            p.SitNight = Bonus; p.SitAirborne = Bonus;
            float b1 = p.DebugBase;
            bool night = g.IsNight, air = p.Airborne;
            if (!night && !air && Mathf.Abs(b1 - b0) > 0.001f) _errors.Add("SitNight/SitAirborne fire while it is day and she is grounded");
            else _warnings.Add($"SitNight/SitAirborne: inert as expected (night={night} airborne={air}) — gating not force-tested");
            Clear();

            _warnings.Add($"{ok}/7 forceable situational conditions verified off→on");

            // and the restart still wipes them, including the new card fields
            p.SitNight = p.SitAirborne = p.SitLowHp = p.SitHighHp = p.SitComboCap = 0.5f;
            p.SitPostDash = p.SitGrove = p.SitStill = p.SitFullMana = 0.5f;
            p.KillRefreshCombo = true; p.KillHeal = 0.1f; p.CritMana = 0.2f;
            p.ResetWitchScalars();
            bool cleared = p.SitNight == 0f && p.SitAirborne == 0f && p.SitLowHp == 0f && p.SitHighHp == 0f
                        && p.SitComboCap == 0f && p.SitPostDash == 0f && p.SitGrove == 0f && p.SitStill == 0f
                        && p.SitFullMana == 0f && !p.KillRefreshCombo && p.KillHeal == 0f && p.CritMana == 0f;
            if (!cleared) _errors.Add("ResetWitchScalars does NOT clear the card fields — they'd leak into the next run");
            else _warnings.Add("restart clears every situational + on-hit card field");
            p.Ents.Clear();
            await WaitFrames(5);
            await Capture("00_card_conditions");
        }

        // Does every witch actually HAVE a witch-specific card pool, or do some ride on generic stats while others get six
        // signature cards? The defs gate themselves on Game.I.Player, so the only honest way to count is to become each
        // witch in turn and rebuild the pool. Checks the Coven ladder (3 low-rarity cards per witch) separately, since
        // that's the Common/Uncommon/Rare spread the purple effigy rolls from.
        private async Task CardPoolAudit()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(20);

            var totals = new List<int>();
            var lowRarity = new List<int>();
            for (int w = 0; w < Perks.WitchCount; w++)
            {
                g.ChangeWitch(w);
                await WaitFrames(3);
                if (p.WitchIndex != w) { _errors.Add($"witch {w}: ChangeWitch left WitchIndex={p.WitchIndex}"); continue; }

                var titles = new HashSet<string>();
                var lowTitles = new HashSet<string>();
                var byTitle = new Dictionary<string, HashSet<string>>();   // Title → the distinct effects wearing it
                foreach (var c in UpgradePool.DebugPool())
                {
                    if (c == null || c.Hidden || !c.Affinity || string.IsNullOrEmpty(c.Title)) continue;
                    titles.Add(c.Title);
                    if (c.Rarity == Rarity.Common || c.Rarity == Rarity.Uncommon) lowTitles.Add(c.Title);
                    // Rarity only changes the NUMBERS in a desc, so strip digits: what's left identifies the effect.
                    // 's' goes too. Several cards pluralise off their own number — "+1 max fae guardian" against
                    // "+2 max fae guardians" — so stripping digits alone left two shapes for one card and reported
                    // Court of Wings, Sanguine Vessel and Guiding Light as title collisions that do not exist.
                    // Dropping every 's' mangles all shapes identically, which is harmless when they are only ever
                    // compared with each other.
                    var shape = new System.Text.StringBuilder();
                    foreach (char ch in c.Desc ?? "") if (!char.IsDigit(ch) && ch != '.' && ch != 's' && ch != 'S') shape.Append(ch);
                    if (!byTitle.TryGetValue(c.Title, out var shapes)) byTitle[c.Title] = shapes = new HashSet<string>();
                    shapes.Add(shape.ToString());
                }
                // two different cards sharing one name is a real hazard: UpgradePool.Banned keys on Title, so banning
                // one would silently ban the other too
                foreach (var kv in byTitle)
                    if (kv.Value.Count > 1)
                        _errors.Add($"{RunStats.WitchName(w)}: '{kv.Key}' is used by {kv.Value.Count} DIFFERENT cards — Banned keys on Title, so they'd ban together");
                totals.Add(titles.Count); lowRarity.Add(lowTitles.Count);
                _warnings.Add($"{RunStats.WitchName(w)}: {titles.Count} affinity cards ({lowTitles.Count} at Common/Uncommon)");
                if (titles.Count == 0) _errors.Add($"{RunStats.WitchName(w)} has NO affinity cards at all");
                if (lowTitles.Count < 3) _errors.Add($"{RunStats.WitchName(w)} has only {lowTitles.Count} low-rarity affinity cards — the Coven ladder should give every witch 3");
            }

            if (totals.Count == Perks.WitchCount)
            {
                int lo = 99, hi = 0; foreach (int t in totals) { if (t < lo) lo = t; if (t > hi) hi = t; }
                _warnings.Add($"affinity-card spread across the coven: {lo}-{hi}");
                // a witch with a third of another's signature pool will just see generic cards on her rolls
                if (hi > lo * 2) _warnings.Add($"UNEVEN: the richest witch has {hi} affinity cards, the poorest {lo} — her roll-3 will lean generic");
            }
            g.ChangeWitch(0);
            await WaitFrames(5);

            // ---- CANTRIPS: one fixed rarity each, and the gold shrine actually stocks them ----
            // The audit above only inspects AFFINITY cards, so cantrips were never covered by it at all — which is
            // how they went so long registered at every rarity with identical effect.
            {
                var seen = new Dictionary<string, HashSet<Rarity>>();
                foreach (var c in UpgradePool.DebugPool())
                {
                    if (c == null || c.Hidden || string.IsNullOrEmpty(c.Desc) || !c.Desc.StartsWith("CANTRIP")) continue;
                    if (!seen.TryGetValue(c.Title, out var rs)) seen[c.Title] = rs = new HashSet<Rarity>();
                    rs.Add(c.Rarity);
                }
                int nC = 0, nU = 0, nR = 0, nE = 0, nL = 0;
                foreach (MinorType mt in System.Enum.GetValues(typeof(MinorType)))
                {
                    string title = MinorMeta.Name(mt);
                    var want = MinorMeta.Tier(mt);
                    if (!seen.TryGetValue(title, out var rs)) { _errors.Add($"cantrip '{title}' never appears in the card pool"); continue; }
                    if (rs.Count != 1) _errors.Add($"cantrip '{title}' appears at {rs.Count} rarities — a cantrip's tier IS its power budget, so it must be exactly one");
                    else if (!rs.Contains(want)) _errors.Add($"cantrip '{title}' rolls at the wrong rarity (wanted {want})");
                    switch (want)
                    {
                        case Rarity.Common: nC++; break; case Rarity.Uncommon: nU++; break;
                        case Rarity.Rare: nR++; break;   case Rarity.Epic: nE++; break; default: nL++; break;
                    }
                }
                _warnings.Add($"CANTRIP tiers: {nC} Common · {nU} Uncommon · {nR} Rare · {nE} Epic · {nL} Legendary (of {seen.Count} found)");
                if (seen.Count != 18) _errors.Add($"expected 18 cantrips in the pool, found {seen.Count}");
                if (nL > 0) _errors.Add($"{nL} cantrip(s) sit at Legendary — that tier is reserved for the witch route cantrips");
                if (nC + nU < 12) _errors.Add($"only {nC + nU} cantrips are Common/Uncommon — the bulk of them should be low-rarity");

                // the gold (Fortune, kind 2) effigy must now stock cantrips rather than its old two-card theme
                var rng = new RandomNumberGenerator(); rng.Randomize();
                int cantripOffers = 0, offers = 0;
                for (int i = 0; i < 40; i++)
                    foreach (var c in UpgradePool.RollEffigy(p, rng, 2, 3))
                    { offers++; if (c != null && (c.Desc ?? "").StartsWith("CANTRIP")) cantripOffers++; }
                _warnings.Add($"GOLD effigy: {cantripOffers} of {offers} offers across 40 rolls were cantrips");
                if (offers == 0) _errors.Add("the gold effigy produced no offers at all");
                else if (cantripOffers == 0) _errors.Add("the gold effigy never offered a cantrip — its theme set is not picking them up");
            }

            // ---- CROSS-WITCH ELEMENT GATES ----
            // A stat that only one witch's tree could write is now reachable by anyone who CARRIES that element.
            // Asserted in both directions on a witch who is not its owner: hidden with no source, offered with one.
            {
                // RETRY THE SWAP. A single ChangeWitch(0) after the ten-witch loop above does not take — the run left
                // her as the Fae witch, and "a bare Lunar witch already owns Fae" was this test lying about its own
                // setup rather than a broken gate. Insist on the swap before asserting anything.
                for (int i = 0; i < 12 && p.WitchIndex != 0; i++) { g.ChangeWitch(0); await WaitFrames(6); }
                if (p.WitchIndex != 0) { _errors.Add($"could not swap to Lunar for the cross-witch check (stuck on witch {p.WitchIndex})"); }
                p.Fin.Clear(); p.Mods.Clear();
                await WaitFrames(2);

                int FaeCards() { int n = 0; foreach (var c in UpgradePool.DebugPool()) if (c != null && !c.Hidden && (c.Title == "Wyrdtangle" || c.Title == "Ill Fortune")) n++; return n; }
                int CurseCards() { int n = 0; foreach (var c in UpgradePool.DebugPool()) if (c != null && !c.Hidden && c.Title == "Deepening Dread") n++; return n; }

                string finList = ""; foreach (var f in p.Fin) finList += $"{f.Type}({FinMeta.DType(f.Type)}) ";
                string minList = ""; foreach (var n in p.Minors) minList += $"{n.Type}({MinorMeta.DType(n.Type)}) ";
                _warnings.Add($"CROSS-WITCH baseline: witch={p.WitchIndex} WitchDamage={p.WitchDamage} fin=[{finList}] mods={p.Mods.Count} minors=[{minList}]");
                bool fae0 = p.OwnsElement(DamageType.Fae), curse0 = p.OwnsElement(DamageType.Curse), wields0 = p.WieldsFae;
                int faeOff0 = FaeCards(), curseOff0 = CurseCards();

                p.Fin.Add(new FinisherSlot { Type = FinType.WispRoad, Rarity = Rarity.Rare, Every = 6 });   // a fae ability, equippable by any witch
                p.Mods.Add(new Modifier { Type = ModType.Pincushion, Rarity = Rarity.Rare, Mag = 1f });      // a curse ability (Turncoat is retired)
                await WaitFrames(2);
                bool fae1 = p.OwnsElement(DamageType.Fae), curse1 = p.OwnsElement(DamageType.Curse), wields1 = p.WieldsFae;
                int faeOff1 = FaeCards(), curseOff1 = CurseCards();

                _warnings.Add($"CROSS-WITCH on Lunar — fae owned {fae0}->{fae1} (wields {wields0}->{wields1}), cards {faeOff0}->{faeOff1} | curse owned {curse0}->{curse1}, cards {curseOff0}->{curseOff1}");
                if (fae0 || curse0) _errors.Add("a bare Lunar witch already 'owns' Fae or Curse — the gate is not gating");
                if (faeOff0 != 0 || curseOff0 != 0) _errors.Add("cross-witch cards were offered to a witch carrying no source for them");
                if (!fae1) _errors.Add("equipping a Fae finisher did not make her own the Fae element");
                if (!wields1) _errors.Add("she owns a Fae ability but WieldsFae is false — Wild Magic still cannot fire for her");
                if (!curse1) _errors.Add("equipping a Curse mod did not make her own the Curse element");
                if (faeOff1 == 0) _errors.Add("owning a Fae ability offered her no Wild Magic card");
                if (curseOff1 == 0) _errors.Add("owning a Curse ability offered her no Doom Power card");
                // ---- CARRIED-ELEMENT CARDS: offered only for a non-native element she owns, and they must BITE ----
                // The whole family is worthless unless the bonus reaches the thing that actually multiplies damage,
                // which is the attacker's CasterProfile — not Player.ElementDmgMul. Asserted through the profile.
                // (the WispRoad finisher from the gate check above is still equipped — it is the Fae source here too)
                await WaitFrames(2);
                int borrowed = 0, borrowedNative = 0;
                foreach (var c in UpgradePool.DebugPool())
                {
                    if (c == null || c.Hidden || string.IsNullOrEmpty(c.Title) || !c.Title.StartsWith("Borrowed ")) continue;
                    borrowed++;
                    if (c.Title == $"Borrowed {DamageTypes.Name(p.WitchDamage)}") borrowedNative++;
                }
                float faeBefore = p.ElemBonusOf(DamageType.Fae);
                p.AddElemBonus(DamageType.Fae, 0.25f);
                g.LocalProfile?.CaptureFrom(p);
                await WaitFrames(2);
                float mulFae = g.ProfileFor(g.LocalPeer).DmgMul(DamageType.Fae);
                float mulOther = g.ProfileFor(g.LocalPeer).DmgMul(DamageType.Holy);
                _warnings.Add($"CARRIED ELEMENT: {borrowed} Borrowed card(s) offered ({borrowedNative} for her own element), fae bonus {faeBefore:0.00}->{p.ElemBonusOf(DamageType.Fae):0.00}, profile DmgMul fae={mulFae:0.00} holy={mulOther:0.00}");
                if (borrowed == 0) _errors.Add("owning a Fae ability offered her no Borrowed <element> card");
                if (borrowedNative > 0) _errors.Add("a Borrowed card was offered for her OWN element — the witch ladder already covers that");
                if (mulFae < 1.24f) _errors.Add($"the carried-element bonus never reached the damage path (profile DmgMul for fae is {mulFae:0.00}, expected ~1.25) — the card is a placebo");
                if (Mathf.Abs(mulOther - 1f) > 0.001f) _errors.Add($"a fae-only bonus leaked onto another element (holy DmgMul {mulOther:0.00})");
                p.AddElemBonus(DamageType.Fae, -0.25f);

                // ---- THE WIRE. Pack/Unpack are pure, so the fragile half of this change is testable without a peer.
                // Both are exercised at three lengths, because tolerance is the whole design claim: a full packet, a
                // legacy-only packet (a sender from before the element block existed), and a PARTIAL one (a sender
                // from before an element was appended). The partial case is the one that regressed in review.
                {
                    var src = new CasterProfile();
                    src.ElemBonus[(int)DamageType.Fae] = 0.30f;
                    src.ElemBonus[(int)DamageType.Frost] = 0.10f;
                    src.Element = (int)DamageType.Lunar; src.ElementBonus = 0.42f;
                    var full = src.Pack();

                    var rt = new CasterProfile(); rt.Unpack(full);
                    bool rtOk = Mathf.Abs(rt.DmgMul(DamageType.Fae) - 1.30f) < 0.001f
                             && Mathf.Abs(rt.DmgMul(DamageType.Frost) - 1.10f) < 0.001f
                             && Mathf.Abs(rt.DmgMul(DamageType.Holy) - 1f) < 0.001f;

                    var legacy = new float[CasterProfile.LegacySlots];
                    System.Array.Copy(full, legacy, CasterProfile.LegacySlots);
                    var oldSender = new CasterProfile(); oldSender.Unpack(legacy);
                    bool legacyOk = Mathf.Abs(oldSender.DmgMul(DamageType.Lunar) - 1.42f) < 0.001f;   // native via the legacy pair

                    int partialLen = CasterProfile.LegacySlots + (int)DamageType.Frost + 1;   // element block cut short
                    var partial = new float[partialLen];
                    System.Array.Copy(full, partial, partialLen);
                    var midSender = new CasterProfile();
                    midSender.ElemBonus[(int)DamageType.Fae] = 0.77f;   // pre-dirty a slot the partial packet omits
                    midSender.Unpack(partial);
                    // …AND the slots past the cut must read as ZERO, not as whatever was there before. Net reuses one
                    // CasterProfile per peer forever, so a missing Array.Clear would keep a dropped bonus alive on
                    // the host for the rest of the session — and without this second assert the test would pass.
                    bool partialOk = Mathf.Abs(midSender.DmgMul(DamageType.Frost) - 1.10f) < 0.001f
                                  && Mathf.Abs(midSender.DmgMul(DamageType.Fae) - 1f) < 0.001f;

                    var tooShort = new CasterProfile(); tooShort.ElemBonus[(int)DamageType.Fae] = 0.9f;
                    tooShort.Unpack(new float[3]);   // must be REJECTED, leaving the profile untouched
                    bool shortOk = Mathf.Abs(tooShort.DmgMul(DamageType.Fae) - 1.9f) < 0.001f;

                    _warnings.Add($"WIRE: slots={CasterProfile.Slots} (legacy {CasterProfile.LegacySlots}) roundTrip={rtOk} legacyOnly={legacyOk} partial={partialOk} rejectShort={shortOk}");
                    if (!rtOk) _errors.Add("CasterProfile Pack/Unpack round-trip lost the per-element bonuses");
                    if (!legacyOk) _errors.Add("a legacy-length packet did not reconstruct the native element bonus");
                    if (!partialOk) _errors.Add("a PARTIAL element block was discarded — the elements that WERE sent must still land");
                    if (!shortOk) _errors.Add("an undersized packet was accepted and corrupted the profile");
                }

                p.Fin.Clear(); p.Mods.Clear();
                await WaitFrames(2);
            }

            await Capture("00_pool");
        }

        // Is the game CPU-bound or GPU-bound? perf_haunt sweeps GRAPHICS settings, so it can only ever answer the GPU
        // half. This one reads Godot's own monitors to split the frame: TimeProcess is main-thread SCRIPT time, and it
        // is RESOLUTION-INDEPENDENT — so measuring at 720p headless still tells you what's happening at 4K.
        // The enemy ramp gives the number that actually matters: main-thread milliseconds PER ENEMY.
        private async Task PerfCpu()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            Engine.MaxFps = 0;
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            g.NoSpawn = true; g.ClearEnemies();

            void Guard()
            {
                if (g.State != GameState.Playing) { g.State = GameState.Playing; Input.MouseMode = Input.MouseModeEnum.Captured; }
                p.Hp = 100000f;
                Input.ParseInputEvent(new InputEventMouseMotion { Relative = new Vector2(11f, 0f) });   // pan so culling can't flatter us
            }
            async Task GWait(int n) { for (int i = 0; i < n; i++) { await NextFrame(); _frame++; Guard(); } }

            double Mon(Performance.Monitor m) { try { return Performance.GetMonitor(m); } catch { return -1; } }
            // MEDIAN, not mean: spawning a batch of enemies costs one enormous frame (authored GLBs get instanced), and
            // TimeProcess decays from that spike for a long time. A mean over the sample window reports the spike, not
            // the steady state — the first version of this scenario "measured" 85ms of script inside an 11.6ms frame.
            double Median(List<double> v) { if (v.Count == 0) return 0; v.Sort(); return v[v.Count / 2]; }
            async Task<(double fps, double ms, double proc)> Sample(string tag, int frames)
            {
                var fpsV = new List<double>(); var procV = new List<double>(); var physV = new List<double>();
                for (int i = 0; i < frames; i++)
                {
                    await NextFrame(); _frame++; Guard();
                    double f = Engine.GetFramesPerSecond();
                    if (f > 0)
                    {
                        fpsV.Add(f);
                        procV.Add(Mon(Performance.Monitor.TimeProcess) * 1000.0);
                        physV.Add(Mon(Performance.Monitor.TimePhysicsProcess) * 1000.0);
                    }
                }
                if (fpsV.Count == 0) { _warnings.Add($"{tag}: no frames"); return (0, 0, 0); }
                double fps = Median(fpsV), proc = Median(procV), phys = Median(physV);
                double frameMs = fps > 0 ? 1000.0 / fps : 0;
                double draws = Mon(Performance.Monitor.RenderTotalDrawCallsInFrame);
                double nodes = Mon(Performance.Monitor.ObjectNodeCount);
                // script > frame time means the monitor is still polluted; flag it rather than quietly reporting nonsense
                string warn = proc > frameMs + 0.5 ? "  [!! script > frame time — monitor unreliable, trust the ms column]" : "";
                _warnings.Add($"{tag}: {fps:0} fps ({frameMs:0.0}ms) | script {proc:0.00}ms phys {phys:0.00}ms | draws {draws:0} | nodes {nodes:0}{warn}");
                return (fps, frameMs, proc);
            }

            await GWait(180);   // long warmup: shader compile + streaming settle, or the first sample is a lie
            var baseline = await Sample("00 world only, no enemies", 120);

            string[] mix = { "shade", "swarmer", "caster", "archer", "brute", "zapper" };
            int spawned = 0;
            Vector3 c = p.GlobalPosition;
            void SpawnRing(int n)
            {
                for (int i = 0; i < n; i++)
                {
                    float a = spawned * 2.399963f, r = 6f + (i % 5) * 6f;
                    var pos = c + new Vector3(Mathf.Cos(a) * r, 0, Mathf.Sin(a) * r); pos.Y = g.SurfaceHeight(pos, 1e9f);
                    var e = g.SpawnEnemyForTest(mix[spawned % mix.Length], pos); if (e != null) e.WakeSilent(); spawned++;
                }
            }

            double lastMs = baseline.ms; int lastN = 0;
            foreach (int step in new[] { 20, 20, 20 })
            {
                SpawnRing(step);
                await GWait(240);   // let the spawn spike fully decay before sampling — 90 frames was not enough
                var s = await Sample($"{spawned:00} enemies", 150);
                lastMs = s.ms; lastN = spawned;
            }

            // THE decisive test: at a fixed enemy count, collapse the pixel cost. If the frame time barely moves, the
            // GPU was never the wall and no graphics setting will save us. If it drops hard, we're fill-rate bound.
            g.SetUpscaleMode(0);
            g.SetRenderScale(0.5f); await GWait(120);
            var half = await Sample($"{lastN:00} enemies @ renderScale 0.5", 150);
            g.SetRenderScale(0.25f); await GWait(120);
            var quarter = await Sample($"{lastN:00} enemies @ renderScale 0.25", 150);
            g.SetRenderScale(1f); await GWait(90);

            _warnings.Add("---- READING ----");
            _warnings.Add($"world alone {baseline.ms:0.0}ms → +{lastN} enemies {lastMs:0.0}ms  (enemies cost {lastMs - baseline.ms:0.0}ms total, {(lastMs - baseline.ms) / Mathf.Max(1, lastN):0.000}ms each)");
            _warnings.Add($"same {lastN} enemies at quarter pixels: {quarter.ms:0.0}ms (vs {lastMs:0.0}ms full)");
            double gpuShare = lastMs - quarter.ms;
            if (gpuShare < lastMs * 0.25)
                _warnings.Add($"VERDICT: CPU-BOUND. Cutting to 1/4 the pixels only saved {gpuShare:0.0}ms of {lastMs:0.0}ms — the frame is CPU work (draw-call submission / node _Process), so graphics settings can't fix it.");
            else
                _warnings.Add($"VERDICT: GPU/fill-bound at this resolution — {gpuShare:0.0}ms of {lastMs:0.0}ms was pixels.");
            _warnings.Add($"NOTE: measured at {DisplayServer.WindowGetSize().X}x{DisplayServer.WindowGetSize().Y}. CPU cost is resolution-independent, so the CPU figure carries to 4K; the GPU share does NOT (it grows).");
            await Capture("00_perf_cpu");
        }

        // PERF: THE EMBER CASE. The complaint is specific — "I drop ~20 frames when a Living Bomb goes off in front of me",
        // and the same for flame dash and Ember Fervor. perf_haunt sweeps graphics settings and perf_cpu sweeps enemy count;
        // neither can name the AUTHORED VFX, which is the thing that actually changed. This one does, three ways:
        //   (1) it reads the REAL per-viewport GPU and CPU render times instead of inferring a bound from fps;
        //   (2) it isolates each Ember cost centre on its own — primary, the 3 finishers, the 2 charged mods, the 3 ults,
        //       and Living Bombs both as a one-frame mass detonation and as a sustained stream — so the expensive one is named;
        //   (3) it A/Bs the IDENTICAL load with VfxPlay.Enabled off then on. That delta is the price of the imported packs.
        // The camera is deliberately HELD STILL facing the pack. "It explodes in front of me" is a fill-rate case, and the
        // panning Guard the other perf scenarios use would swing the blast off-screen and measure the wrong frame.
        private async Task PerfEmber()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            Engine.MaxFps = 0;
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            g.NoSpawn = true; g.ClearEnemies();
            var vpRid = GetViewport().GetViewportRid();
            RenderingServer.ViewportSetMeasureRenderTime(vpRid, true);   // real GPU/CPU ms, the same source PerfHud reads

            var foes = new List<Enemy>();
            const int PackSize = 40;
            System.Action repopulate = null;   // assigned once the spawn ring below is defined

            // Foes MUST be killable: a Living Bomb's real cost is EmberDeathBurst, which only runs on DEATH — Z blasts
            // 0.2s apart, each one an ember_burst that damages nearby foes and cascades. Invincible foes would measure
            // only the small threshold pop and miss the whole thing. So instead of immortality, the pack is REPOPULATED.
            // Level-ups are blocked at the source (XpNext out of reach) rather than by fighting GameState — the pick-3
            // opens from inside the XP-add loop, so forcing State back afterwards would already be a frame too late.
            void Guard()
            {
                if (g.State != GameState.Playing) { g.State = GameState.Playing; Input.MouseMode = Input.MouseModeEnum.Captured; }
                p.Hp = 100000f; p.Mana = 100f; p.XpNext = 1e9f; p.Xp = 0f;
                repopulate?.Invoke();
            }
            async Task GWait(int n) { for (int i = 0; i < n; i++) { await NextFrame(); _frame++; Guard(); } }

            double Mon(Performance.Monitor m) { try { return Performance.GetMonitor(m); } catch { return -1; } }
            double Median(List<double> v) { if (v.Count == 0) return 0; v.Sort(); return v[v.Count / 2]; }

            // `during` runs every sampled frame — that's how a cost centre is held ON for the whole window.
            //
            // MEASUREMENT NOTE. Two things used to poison this. (1) Engine.GetFramesPerSecond() is SMOOTHED, so one
            // stalled frame drags the reported rate for a long time afterwards; we now take the real unsmoothed
            // per-frame delta instead. (2) Capture() does a GPU→CPU readback — ~32MB at 4K — which stalls hard, and a
            // sample starting right after one was measuring the screenshot, not the game. Every sample now burns a
            // settle window first. This is exactly what made "02 primary cast held" read 18ms once and 250ms the next.
            const int Settle = 30;
            async Task<(double ms, double gpu, double cpu)> Sample(string tag, int frames, System.Action during = null)
            {
                var msV = new List<double>(); var gpuV = new List<double>(); var cpuV = new List<double>(); var scrV = new List<double>();
                double draws = 0, nodes = 0;
                for (int i = 0; i < Settle; i++)
                {
                    await NextFrame(); _frame++; Guard();
                    try { during?.Invoke(); } catch { }
                }
                for (int i = 0; i < frames; i++)
                {
                    await NextFrame(); _frame++; Guard();
                    try { during?.Invoke(); } catch (System.Exception ex) { _warnings.Add($"{tag}: during() threw {ex.GetType().Name}"); during = null; }
                    double f = 1.0 / Mathf.Max(0.0001f, (float)GetProcessDeltaTime()); if (f <= 0) continue;
                    msV.Add(1000.0 / f);
                    gpuV.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(vpRid));
                    cpuV.Add(RenderingServer.ViewportGetMeasuredRenderTimeCpu(vpRid));
                    scrV.Add(Mon(Performance.Monitor.TimeProcess) * 1000.0);
                    draws = Mon(Performance.Monitor.RenderTotalDrawCallsInFrame);
                    nodes = Mon(Performance.Monitor.ObjectNodeCount);
                }
                if (msV.Count == 0) { _warnings.Add($"{tag}: no frames"); return (0, 0, 0); }
                double ms = Median(msV), gpu = Median(gpuV), cpu = Median(cpuV), scr = Median(scrV);
                _warnings.Add($"{tag,-34} {1000.0 / ms,5:0} fps | frame {ms,6:0.00}ms | GPU {gpu,6:0.00} | CPUrender {cpu,6:0.00} | script {scr,5:0.00} | draws {draws,5:0} | nodes {nodes,6:0} | alive {Alive()}");
                return (ms, gpu, cpu);
            }

            // ---- kit: everything the report named, at legendary so the stacks are live ----
            p.Ult = Player.UltKind.MeteorDescent;
            p.EquipFinisher(FinType.Fireball, 1, 1f, Rarity.Legendary);
            p.EquipFinisher(FinType.FireWall, 1, 1f, Rarity.Legendary);
            p.EquipFinisher(FinType.EmberFervor, 1, 1f, Rarity.Legendary);
            p.EquipModifier(ModType.Meteor, 5.5f, Rarity.Legendary);
            p.EquipModifier(ModType.Eruption, 5.5f, Rarity.Legendary);

            await GWait(30);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            Vector3 c = p.GlobalPosition + fwd * 15f;    // the pack sits IN FRONT of her, so every blast is on-screen
            var res = DisplayServer.WindowGetSize();

            string[] mix = { "shade", "swarmer", "caster", "archer", "brute", "zapper" };
            int spawnSeq = 0;
            void SpawnOne()
            {
                float a = spawnSeq * 2.399963f, r = 3f + (spawnSeq % 5) * 2.6f;
                var pos = c + new Vector3(Mathf.Cos(a) * r, 0, Mathf.Sin(a) * r); pos.Y = g.SurfaceHeight(pos, 1e9f);
                var e = g.SpawnEnemyForTest(mix[spawnSeq % mix.Length], pos);
                spawnSeq++;
                if (e != null) { e.WakeSilent(); foes.Add(e); }
            }
            int Alive() { int n = 0; foreach (var e in foes) if (e != null && GodotObject.IsInstanceValid(e) && !e.Dead) n++; return n; }
            // Refill toward PackSize, but only a couple per frame: instancing the authored GLBs is expensive, and dumping
            // 40 at once would put a spawn spike inside the sample instead of the effect being measured.
            repopulate = () =>
            {
                foes.RemoveAll(e => e == null || !GodotObject.IsInstanceValid(e) || e.Dead);
                for (int i = 0; i < 2 && foes.Count < PackSize; i++) SpawnOne();
            };

            // A REAL Living Bomb death. Brand the foe with `stacks` Living Bomb stacks (bombFlat kept negligible so the
            // threshold pops don't kill it before the stacks pile up), then kill it — which is what actually spawns
            // EmberDeathBurst: `stacks` blasts 0.2s apart, each chaining damage into the neighbours and detonating them too.
            void Bombs(int stacks, int count)
            {
                int done = 0;
                foreach (var e in foes.ToArray())
                {
                    if (done >= count) break;
                    if (e == null || !GodotObject.IsInstanceValid(e) || e.Dead) continue;
                    e.AddBurn(e.LivingBombThreshold * stacks + 0.01f, 4f, 0.1f, 0f, g.LocalPeer);
                    e.Hurt(e.MaxHp * 10f, DamageType.Ember, true);
                    done++;
                }
            }

            await GWait(200);   // long warmup: shader compile + streaming settle, or sample 1 is a lie
            await Sample($"00 world only [{res.X}x{res.Y}]", 120);

            for (int i = 0; i < PackSize; i++) SpawnOne();
            await GWait(240);   // the spawn spike (authored GLBs instancing) must fully decay before sampling
            var idle = await Sample($"01 +{PackSize} foes, idle", 150);
            await Capture("01_pack_idle");

            // ---- each Ember cost centre alone ----
            await Sample("02 primary cast held", 150, () => p.DevFirePrimary(0f));

            int rot = 0;
            await Sample("03 finisher Fireball", 120, () => { if (++rot % 12 == 0) p.DevCastFinisher(FinType.Fireball); });
            await GWait(60);
            await Sample("04 finisher FireWall", 120, () => { if (++rot % 20 == 0) p.DevCastFinisher(FinType.FireWall); });
            await GWait(60);
            await Sample("05 finisher EmberFervor", 120, () => { if (++rot % 20 == 0) p.DevCastFinisher(FinType.EmberFervor); });
            await Capture("05_ember_fervor");
            await GWait(60);

            await Sample("06 mod Meteor (charged RMB)", 120, () => { if (++rot % 18 == 0) p.DevCastMod(ModType.Meteor, c); });
            await GWait(60);
            await Sample("07 mod Eruption (charged RMB)", 120, () => { if (++rot % 18 == 0) p.DevCastMod(ModType.Eruption, c); });
            await Capture("07_mod_eruption");
            await GWait(60);

            // ---- Living Bombs: the headline complaint. The cost is the DEATH cascade, so these kill for real. ----
            var beforeBurst = await Sample("08 quiet (pre-bomb reference)", 120);
            Bombs(4, PackSize);                          // the whole pack dies carrying 4 stacks → 160 chained blasts
            var burst = await Sample("09 BOMB CASCADE (whole pack)", 120);
            await Capture("09_bomb_cascade");
            await GWait(150);                            // let the cascade finish AND the pack refill before the next leg
            await Sample("10 bombs sustained (~3 deaths/s)", 180, () => { if (++rot % 20 == 0) Bombs(3, 3); });
            await Capture("10_bombs_sustained");
            await GWait(150);

            // ---- the three ults ----
            async Task Ult(string tag, Player.UltKind k, string cap)
            {
                p.Ult = k; p.UltCharge = 1f; p.TryUlt();
                await GWait(20);
                await Sample(tag, 130);
                await Capture(cap);
                await GWait(120);   // let the window/linger expire before the next one
            }
            await Ult("11 ult Meteor Descent", Player.UltKind.MeteorDescent, "11_meteor_descent");
            p.Ult = Player.UltKind.WildfireRush; p.UltCharge = 1f; p.TryUlt();
            await GWait(20);
            await Sample("12 ult Wildfire + flame dash", 130, () => { if (++rot % 30 == 0) p.TryUlt(); });   // Q during the window = a flame dash
            await Capture("12_flame_dash");
            await GWait(150);
            await Ult("13 ult Phoenix Ascendant", Player.UltKind.PhoenixAscend, "13_phoenix");

            // ---- WORST CASE: everything at once, then the decisive A/B on that exact load ----
            void Everything()
            {
                p.DevFirePrimary(0f);
                rot++;
                if (rot % 10 == 0) p.DevCastFinisher(FinType.Fireball);
                if (rot % 24 == 0) p.DevCastFinisher(FinType.EmberFervor);
                if (rot % 26 == 0) p.DevCastMod(ModType.Meteor, c);
                if (rot % 15 == 0) Bombs(3, 4);   // a steady stream of 4-stack deaths cascading through the pack
            }
            var worstOn = await Sample("14 WORST CASE, authored VFX ON", 150, Everything);
            await Capture("14_worst_case");

            VfxPlay.Enabled = false;                     // the whole point: same load, packs off
            await GWait(90);
            var worstOff = await Sample("15 WORST CASE, authored VFX OFF", 150, Everything);
            await Capture("15_worst_vfx_off");
            VfxPlay.Enabled = true;
            await GWait(90);

            // ---- levers, all measured on the worst-case load ----
            g.SetVfxDensity(0.55f);
            var dens = await Sample("16 worst @ VfxDensity 0.55", 150, Everything);
            g.SetVfxDensity(1f); await GWait(60);
            g.SetUpscaleMode(0); g.SetRenderScale(0.5f); await GWait(90);
            var half = await Sample("17 worst @ renderScale 0.5", 150, Everything);
            g.SetRenderScale(0.25f); await GWait(90);
            var quarter = await Sample("18 worst @ renderScale 0.25", 150, Everything);
            g.SetRenderScale(1f);

            // ---- reading ----
            _warnings.Add("---- READING ----");
            _warnings.Add($"idle 40 foes {idle.ms:0.0}ms  →  worst case {worstOn.ms:0.0}ms   (Ember's whole kit costs {worstOn.ms - idle.ms:0.0}ms)");
            _warnings.Add($"LIVING BOMB death cascade (whole pack, 4 stacks each): {burst.ms:0.0}ms vs {beforeBurst.ms:0.0}ms quiet  (+{burst.ms - beforeBurst.ms:0.0}ms, GPU {beforeBurst.gpu:0.0}→{burst.gpu:0.0}, CPU {beforeBurst.cpu:0.0}→{burst.cpu:0.0})");
            _warnings.Add($"AUTHORED VFX PRICE: {worstOn.ms:0.0}ms on vs {worstOff.ms:0.0}ms off = {worstOn.ms - worstOff.ms:0.0}ms  (GPU {worstOn.gpu - worstOff.gpu:+0.0;-0.0}, CPU {worstOn.cpu - worstOff.cpu:+0.0;-0.0})");
            _warnings.Add($"levers on that load: VfxDensity 0.55 {dens.ms:0.0}ms | renderScale 0.5 {half.ms:0.0}ms | 0.25 {quarter.ms:0.0}ms  (vs {worstOn.ms:0.0}ms)");
            double pixels = worstOn.ms - quarter.ms;
            if (pixels < worstOn.ms * 0.25)
                _warnings.Add($"VERDICT: CPU-BOUND. Quartering the pixels only saved {pixels:0.0}ms of {worstOn.ms:0.0}ms — the cost is scene instantiation / draw submission, so POOL the authored scenes; render scale and Effect Density will barely help.");
            else
                _warnings.Add($"VERDICT: GPU/FILL-BOUND — {pixels:0.0}ms of {worstOn.ms:0.0}ms was pixels. Cut overdraw (particle count/size, additive layers), not node counts.");
            _warnings.Add($"NOTE: measured at {res.X}x{res.Y}. The CPU/script figures carry to 4K unchanged; the GPU share does NOT — it grows with pixels.");
            await Capture("19_perf_ember_done");
        }

        // PERF PROFILING RIG. Our own in-engine counters have now lied to us twice (TimeProcess reporting 220ms inside an
        // 11.9ms frame; a screenshot's GPU readback bleeding into the next sample through Godot's SMOOTHED fps). So this
        // scenario measures nothing at all — it just builds the worst-case Ember combat load and HOLDS it, steady, with
        // no phase changes and no captures, so an external CPU sampler (dotnet-trace) sees one homogeneous workload and
        // can name the actual hot methods. Everything interesting is in the trace, not in result.json.
        private async Task PerfHold()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            Engine.MaxFps = 0;
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            g.NoSpawn = true; g.ClearEnemies();

            var foes = new List<Enemy>();
            const int PackSize = 40;
            string[] mix = { "shade", "swarmer", "caster", "archer", "brute", "zapper" };
            int seq = 0;
            Vector3 c = Vector3.Zero;
            void SpawnOne()
            {
                float a = seq * 2.399963f, r = 3f + (seq % 5) * 2.6f;
                var pos = c + new Vector3(Mathf.Cos(a) * r, 0, Mathf.Sin(a) * r); pos.Y = g.SurfaceHeight(pos, 1e9f);
                var e = g.SpawnEnemyForTest(mix[seq % mix.Length], pos); seq++;
                if (e != null) { e.WakeSilent(); foes.Add(e); }
            }
            void Guard()
            {
                if (g.State != GameState.Playing) { g.State = GameState.Playing; Input.MouseMode = Input.MouseModeEnum.Captured; }
                p.Hp = 100000f; p.Mana = 100f; p.XpNext = 1e9f; p.Xp = 0f;
                foes.RemoveAll(e => e == null || !GodotObject.IsInstanceValid(e) || e.Dead);
                for (int i = 0; i < 2 && foes.Count < PackSize; i++) SpawnOne();
            }
            async Task GWait(int n) { for (int i = 0; i < n; i++) { await NextFrame(); _frame++; Guard(); } }

            p.Ult = Player.UltKind.MeteorDescent;
            p.EquipFinisher(FinType.Fireball, 1, 1f, Rarity.Legendary);
            p.EquipFinisher(FinType.EmberFervor, 1, 1f, Rarity.Legendary);
            p.EquipModifier(ModType.Meteor, 5.5f, Rarity.Legendary);
            p.EquipModifier(ModType.Eruption, 5.5f, Rarity.Legendary);
            await GWait(30);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f;
            c = p.GlobalPosition + fwd.Normalized() * 15f;
            for (int i = 0; i < PackSize; i++) SpawnOne();
            await GWait(300);   // spawn spike + shader compile must be fully behind us before the sampler starts

            _warnings.Add("HOLD BEGINS — attach the profiler now; steady worst-case load follows");
            int rot = 0;
            // ~90s at 30fps. The load is identical every frame so the sampler's aggregate IS the per-frame cost profile.
            for (int i = 0; i < 2700; i++)
            {
                await NextFrame(); _frame++; Guard();
                p.DevFirePrimary(0f);
                rot++;
                if (rot % 10 == 0) p.DevCastFinisher(FinType.Fireball);
                if (rot % 24 == 0) p.DevCastFinisher(FinType.EmberFervor);
                if (rot % 26 == 0) p.DevCastMod(ModType.Meteor, c);
                if (rot % 15 == 0)
                    foreach (var e in foes.ToArray())
                    {
                        if (e == null || !GodotObject.IsInstanceValid(e) || e.Dead) continue;
                        e.AddBurn(e.LivingBombThreshold * 3 + 0.01f, 4f, 0.1f, 0f, g.LocalPeer);
                        e.Hurt(e.MaxHp * 10f, DamageType.Ember, true);
                        break;
                    }
            }
            _warnings.Add("HOLD ENDS");
            await Capture("00_hold_done");
        }

        // WHERE do the ~1200 empty-world draw calls come from? Two passes that check each other:
        //  (a) a static inventory of every visible VisualInstance3D, bucketed by the subsystem node it hangs under,
        //      counting surfaces AND next-pass chains (an inverted-hull outline doubles a surface's draw calls), then
        //  (b) an EMPIRICAL pass that hides each big bucket and reads the real change in RenderTotalDrawCallsInFrame.
        // The camera is deliberately HELD STILL here — panning changes what's culled and would make deltas unreadable.
        private async Task DrawCallAudit()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            Engine.MaxFps = 0;
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            g.NoSpawn = true; g.ClearEnemies();
            void Guard() { if (g.State != GameState.Playing) { g.State = GameState.Playing; Input.MouseMode = Input.MouseModeEnum.Captured; } p.Hp = 100000f; }
            async Task GWait(int n) { for (int i = 0; i < n; i++) { await NextFrame(); _frame++; Guard(); } }
            double Median(List<double> v) { if (v.Count == 0) return 0; v.Sort(); return v[v.Count / 2]; }
            async Task<(double draws, double fps)> Read(int frames = 60)
            {
                var d = new List<double>(); var f = new List<double>();
                for (int i = 0; i < frames; i++)
                {
                    await NextFrame(); _frame++; Guard();
                    d.Add(Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame));
                    double fp = Engine.GetFramesPerSecond(); if (fp > 0) f.Add(fp);
                }
                return (Median(d), Median(f));
            }

            await GWait(200);   // warm up: shaders + streaming, and let the camera settle
            var base0 = await Read(90);
            _warnings.Add($"BASELINE (empty world, camera still): {base0.draws:0} draw calls, {base0.fps:0} fps @ {DisplayServer.WindowGetSize().X}x{DisplayServer.WindowGetSize().Y}");

            // ---------- (a) static inventory ----------
            var buckets = new Dictionary<string, int[]>();   // name → [meshNodes, surfaces, passes(incl next_pass), multimeshNodes, particles]
            var bucketNodes = new Dictionary<string, List<Node3D>>();   // so the empirical pass can hide the whole bucket
            int outlinedSurfaces = 0, totalSurfaces = 0;
            void Bump(string k, int idx, int by) { if (!buckets.TryGetValue(k, out var a)) buckets[k] = a = new int[5]; a[idx] += by; }
            int PassCount(Material m) { int n = 0; while (m != null && n < 8) { n++; m = m.NextPass; } return Mathf.Max(1, n); }
            // GetActiveMaterial only exists on MeshInstance3D; resolve the effective material by hand for the rest
            Material MatOf(GeometryInstance3D gi, Mesh mesh, int s)
            {
                if (gi.MaterialOverride != null) return gi.MaterialOverride;
                if (gi is MeshInstance3D m3) { var so = m3.GetSurfaceOverrideMaterial(s); if (so != null) return so; }
                return mesh?.SurfaceGetMaterial(s);
            }
            void Walk(Node n, string bucket)
            {
                foreach (var ch in n.GetChildren())
                {
                    // bucket by the C# CLASS of the top-level node under Game — these are added as `AddChild(new Haunt())`
                    // etc., so the auto-generated node names (@Node3D@1353) are meaningless but the type is not.
                    string b = bucket;
                    if (b == null)
                    {
                        string tn = ch.GetType().Name;
                        b = tn == "Node3D" || tn == "Node" ? ch.Name.ToString() : tn;
                        if (ch is Node3D top) { if (!bucketNodes.TryGetValue(b, out var l)) bucketNodes[b] = l = new List<Node3D>(); l.Add(top); }
                    }
                    if (ch is Node3D n3 && !n3.IsVisibleInTree()) { continue; }   // hidden subtrees cost nothing
                    if (ch is MeshInstance3D mi && mi.Mesh != null)
                    {
                        int sc = mi.Mesh.GetSurfaceCount();
                        int passes = 0, outlined = 0;
                        for (int s = 0; s < sc; s++)
                        {
                            var mat = mi.GetActiveMaterial(s);
                            int pc = PassCount(mat);
                            passes += pc;
                            if (pc > 1) outlined++;
                        }
                        Bump(b, 0, 1); Bump(b, 1, sc); Bump(b, 2, passes);
                        totalSurfaces += sc; outlinedSurfaces += outlined;
                    }
                    else if (ch is MultiMeshInstance3D mmi && mmi.Multimesh?.Mesh != null)
                    {
                        int sc = mmi.Multimesh.Mesh.GetSurfaceCount();
                        int passes = 0;
                        for (int s = 0; s < sc; s++) passes += PassCount(MatOf(mmi, mmi.Multimesh.Mesh, s));
                        Bump(b, 3, 1); Bump(b, 1, sc); Bump(b, 2, passes);
                        totalSurfaces += sc;
                    }
                    else if (ch is GpuParticles3D) Bump(b, 4, 1);
                    Walk(ch, b);
                }
            }
            Walk(g, null);

            var rows = new List<(string name, int[] a)>();
            foreach (var kv in buckets) rows.Add((kv.Key, kv.Value));
            rows.Sort((x, y) => y.a[2].CompareTo(x.a[2]));
            _warnings.Add("---- INVENTORY (visible only; 'passes' = surfaces x next_pass chain = the real submit count) ----");
            for (int i = 0; i < rows.Count && i < 14; i++)
            {
                var a = rows[i].a;
                if (a[2] == 0 && a[4] == 0) continue;
                _warnings.Add($"  {rows[i].name}: passes {a[2]} (surfaces {a[1]}) · meshNodes {a[0]} · multimesh {a[3]}{(a[4] > 0 ? $" · particles {a[4]}" : "")}");
            }
            _warnings.Add($"  TOTAL visible surfaces {totalSurfaces}, of which {outlinedSurfaces} carry an extra next_pass (outline) = {outlinedSurfaces} bonus draw calls");

            // ---------- (b) the outline tax, measured ----------
            // Game.Toon() attaches an inverted-hull Outline() as next_pass by default. The art direction is "painterly,
            // NO ink outlines" — so if these are still rendering, every one is a wasted second submit of the same mesh.
            var stripped = new List<(Material mat, Material next)>();
            void Strip(Node n)
            {
                foreach (var ch in n.GetChildren())
                {
                    if (ch is GeometryInstance3D gi)
                    {
                        Mesh msh = gi is MeshInstance3D m2 ? m2.Mesh : gi is MultiMeshInstance3D mm ? mm.Multimesh?.Mesh : null;
                        int sc = msh != null ? msh.GetSurfaceCount() : 0;
                        for (int s = 0; s < sc; s++)
                        {
                            var mat = MatOf(gi, msh, s);
                            if (mat != null && mat.NextPass != null) { stripped.Add((mat, mat.NextPass)); mat.NextPass = null; }
                        }
                    }
                    Strip(ch);
                }
            }
            Strip(g);
            await GWait(30);
            var noOutline = await Read(90);
            _warnings.Add($"---- OUTLINE PASS STRIPPED: {noOutline.draws:0} draws ({noOutline.draws - base0.draws:+0;-0} vs baseline), {noOutline.fps:0} fps ({noOutline.fps - base0.fps:+0;-0}) · {stripped.Count} materials had one");
            foreach (var (mat, next) in stripped) if (GodotObject.IsInstanceValid(mat)) mat.NextPass = next;   // restore
            await GWait(30);

            // ---------- (c) hide each big subsystem and measure the REAL delta ----------
            _warnings.Add("---- MEASURED PER-SUBSYSTEM (hide it, read the change) ----");
            int probed = 0;
            foreach (var (name, a) in rows)
            {
                if (probed >= 10) break;
                if (a[2] < 8 && a[4] == 0) continue;
                if (!bucketNodes.TryGetValue(name, out var nodes) || nodes.Count == 0) continue;
                var hidden = new List<Node3D>();
                foreach (var nd in nodes) if (GodotObject.IsInstanceValid(nd) && nd.Visible) { nd.Visible = false; hidden.Add(nd); }
                if (hidden.Count == 0) continue;
                // NO Capture() in this loop: a 4K GetImage() readback stalls the pipeline and poisons the NEXT fps
                // sample (it read "hiding a chest costs 72fps"). Settle generously instead — GetFramesPerSecond is a
                // smoothed counter and needs time to reflect the new steady state.
                await GWait(90);
                var off = await Read(90);
                foreach (var nd in hidden) if (GodotObject.IsInstanceValid(nd)) nd.Visible = true;
                await GWait(90);
                // fps delta is the one that matters — a bucket can own hundreds of draw calls and cost nothing
                _warnings.Add($"  hiding {name} (x{hidden.Count}): draws {base0.draws:0}→{off.draws:0} ({base0.draws - off.draws:+0;-0}) · FPS {base0.fps:0}→{off.fps:0} ({off.fps - base0.fps:+0;-0})");
                probed++;
            }
            // re-read the baseline at the END: if it drifted from the opening read, the per-subsystem deltas above are
            // measured against a moving target and shouldn't be trusted
            var base1 = await Read(90);
            _warnings.Add($"BASELINE RECHECK: {base1.draws:0} draws, {base1.fps:0} fps (opened at {base0.draws:0}/{base0.fps:0}) — deltas are only meaningful if these agree");
            await Capture("00_world");
        }

        // RISEN: a skeleton claws out of the ground instead of walking in. Two things are being proven here, and only
        // one of them is visual. The captures step through the arrival so the mound, the arm, the climb and the
        // break-free burst can be judged frame by frame. The assertions cover the part a screenshot cannot show: while
        // it is still buried it must be unkillable, unmoving and unshovable — a foe you can delete mid-animation turns
        // its own telegraph into a liability and makes spawn-camping the correct play.
        private async Task RisenScenario()
        {
            var p = Game.I?.Player; if (p == null) { _errors.Add("no Player"); return; }
            Game.I.NoSpawn = true; Game.I.ClearEnemies();
            await WaitFrames(20);
            // DRY GROUND OR THE TEST IS WORTHLESS. The first run of this scenario put the whole thing in a pond: a
            // mound of earth under water reads as a floating plate and proves nothing. Sweep the compass for a spot
            // that is actually land before spawning anything.
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            Vector3 at = p.GlobalPosition + fwd * 6.5f;
            // MOVE THE WITCH TO THE SUBJECT, don't hunt for a subject around the witch. The run starts her in a pond,
            // and searching outward from there either finds water (a mound under water reads as a floating plate) or
            // finds land 50° off her heading — which is dry, and almost entirely behind the HUD. There is no harness
            // hook to turn her, so the only way to get the mound centred is to place her looking at it.
            bool dry = false;
            Vector3 start = p.GlobalPosition;
            for (int ring = 1; ring <= 12 && !dry; ring++)
            {
                for (int i = 0; i < 12 && !dry; i++)
                {
                    float a = i / 12f * Mathf.Tau;
                    var cand = start + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (ring * 6f);
                    var behind = cand - fwd * 4.5f;                      // close, so a foot-height effect actually fills some frame
                    float gy = Game.I.SurfaceHeight(cand, start.Y + 6f);
                    float by = Game.I.SurfaceHeight(behind, start.Y + 6f);
                    if (Game.I.InWater(cand, gy) || Game.I.InWater(behind, by)) continue;
                    if (Mathf.Abs(gy - by) > 1.2f) continue;             // and on ground flat enough to judge a heap on
                    at = new Vector3(cand.X, gy, cand.Z);
                    p.GlobalPosition = new Vector3(behind.X, by + 1.0f, behind.Z);
                    dry = true;
                }
            }
            if (!dry) _warnings.Add("found no flat DRY ground within 72u — judging the mound in water is not a fair read");
            await WaitFrames(10);
            float aim = new Vector2(at.X - p.GlobalPosition.X, at.Z - p.GlobalPosition.Z).Length();
            var toTgt = (at - p.GlobalPosition); toTgt.Y = 0f;
            float offAxis = Mathf.RadToDeg(Mathf.Acos(Mathf.Clamp(toTgt.Normalized().Dot(fwd), -1f, 1f)));
            _warnings.Add($"FRAMING: witch at {p.GlobalPosition.X:0.0},{p.GlobalPosition.Z:0.0} · mound {aim:0.0}u ahead · {offAxis:0}° off her heading · dryFound={dry}");

            // ---- (1) THE ARRIVAL. Paced off EmergeFrac, never off frame counts (see Enemy.EmergeFrac). ----
            var e = Game.I.SpawnMinionAt("skelly", at, poof: false);
            if (e == null || !GodotObject.IsInstanceValid(e)) { _errors.Add("no skeleton spawned"); return; }
            e.BeginEmerge();
            if (!e.Emerging) { _errors.Add("BeginEmerge did not put it into the emerging state"); return; }
            Vector3 startPos = e.GlobalPosition;
            float startHp = e.Hp;
            _warnings.Add($"emerge began: hp={startHp:0} radius={e.Radius:0.00} invuln={e.Invuln}");

            async Task Shot(float frac, string name)
            {
                if (!await WaitUntil(() => !GodotObject.IsInstanceValid(e) || e.EmergeFrac >= frac || !e.Emerging, 600))
                    _warnings.Add($"never reached {frac:0.00} of the emerge before the wait ran out");
                if (GodotObject.IsInstanceValid(e)) _warnings.Add($"{name}: frac={e.EmergeFrac:0.00} invuln={e.Invuln}");
                await Capture(name);
            }
            await Shot(0.04f, "00_heap_rising");        // the heap starting to lift, body still under the turf
            await Shot(0.30f, "01_heap_worked");        // the ground working — the only warning there is

            // ---- (2) THE PROTECTED WINDOW ----
            // Run EARLY, at ~a third of the way up. The first version of this ran at 0.80 and then waited 6 frames to
            // read the result — but the harness runs well below 60fps while writing PNGs, so those 6 frames outlasted
            // the remaining 0.27s of the animation. It measured a skeleton that had finished and started WALKING, and
            // reported the walk as a failed knockback guard.
            if (!e.Emerging) _errors.Add("it finished rising before the protected-window checks could run");
            else
            {
                float hpBefore = e.Hp;
                e.Hurt(9999f, DamageType.Physical, false, false, true);
                if (e.Dead) _errors.Add("a rising skeleton was KILLED mid-emerge — the invulnerable window is not holding");
                else if (e.Hp < hpBefore - 0.01f) _errors.Add($"a rising skeleton took damage mid-emerge ({hpBefore:0} -> {e.Hp:0})");
                else _warnings.Add($"invuln HELD: {hpBefore:0} hp survived a 9999 hit while emerging");

                // …and it must not be draggable out of its own hole
                Vector3 preShove = e.GlobalPosition;
                e.Knockback(p.GlobalPosition, 40f);
                e.Fling(new Vector3(0f, 22f, 0f));
                await WaitFrames(2);
                float moved = new Vector2(e.GlobalPosition.X - preShove.X, e.GlobalPosition.Z - preShove.Z).Length();
                // only a verdict if it was STILL protected when we read it — otherwise we are timing its walk cycle
                if (!e.Emerging) _warnings.Add($"shove check inconclusive: the emerge ended during the read ({moved:0.00}u)");
                else if (moved > 0.6f) _errors.Add($"a rising skeleton was shoved {moved:0.00}u out of its mound");
                else _warnings.Add($"knockback + fling at frac={e.EmergeFrac:0.00} moved it {moved:0.00}u (expected ~0)");
                await Capture("04_shoved_but_held");
            }
            await Shot(0.55f, "02_mid_rise");          // hauling out, heap subsiding
            await Shot(0.80f, "03_shoulders_clear");
            {
            }

            // ---- (3) THE BREAK, then the settle ----
            bool done = await WaitUntil(() => !GodotObject.IsInstanceValid(e) || !e.Emerging, 240);
            if (!done) _errors.Add("it never finished emerging within 4s");
            await Capture("05_break_free");
            await WaitFrames(30); await Capture("06_settled");
            await WaitFrames(70); await Capture("07_mound_gone");

            if (GodotObject.IsInstanceValid(e))
            {
                if (e.Invuln) _errors.Add("still invulnerable after the emerge finished — it can never be killed");
                float drift = new Vector2(e.GlobalPosition.X - startPos.X, e.GlobalPosition.Z - startPos.Z).Length();
                _warnings.Add($"drift across the whole emerge: {drift:0.00}u (AI should have been frozen throughout)");
                // now it must actually be killable
                float hp2 = e.Hp;
                e.Hurt(5f, DamageType.Physical, false, false, true);
                if (e.Hp >= hp2 - 0.01f) _errors.Add("it is STILL not taking damage after emerging");
                else _warnings.Add($"damageable after emerge: {hp2:0} -> {e.Hp:0}");
            }

            // ---- (4) THE SORCERESS RAISE uses the same arrival ----
            Game.I.ClearEnemies();
            await WaitFrames(15);
            var s = Game.I.SpawnEnemyForTest("sorceress", p.GlobalPosition + fwd * 11f);
            await WaitFrames(30);
            if (s == null || !GodotObject.IsInstanceValid(s)) { _errors.Add("no sorceress spawned"); return; }
            s.DebugSummon();
            await WaitFrames(3);
            int rising = 0, total = 0;
            foreach (var o in Game.I.Enemies)
                if (o != null && GodotObject.IsInstanceValid(o) && o.TypeName == "skelly") { total++; if (o.Emerging) rising++; }
            _warnings.Add($"sorceress raise: {total} skeletons, {rising} of them emerging");
            if (total > 0 && rising < total) _errors.Add($"{total - rising} of her skeletons appeared WITHOUT the burrow-emerge");
            await Capture("08_sorceress_raise");
            await WaitFrames(45); await Capture("09_sorceress_risen");
        }

        // THE SORCERESS: her own GLB resolves 5 clips, she STANDS in a real idle rather than marching on the spot, her
        // raise is a telegraphed wind-up that puts exactly 3 skeletons on the ground in front of her, the brood is
        // budget-capped at 10, and the skeletons chop with the procedural single-arm swing (random left/right).
        private async Task SorceressScenario()
        {
            var p = Game.I?.Player; if (p == null) { _errors.Add("no Player"); return; }
            Game.I.NoSpawn = true; Game.I.ClearEnemies();
            await WaitFrames(20);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            Vector3 pin = p.GlobalPosition + fwd * 9f;
            var e = Game.I.SpawnEnemyForTest("sorceress", pin);
            await WaitFrames(40);
            if (e == null || !GodotObject.IsInstanceValid(e)) { _errors.Add("no sorceress spawned"); return; }
            if (!e.IsAuthoredGoblin) { _errors.Add("sorceress fell back to the procedural body — sorceress.glb did not load"); return; }

            // ---- (0) the merge: every clip the behaviour asks for must exist, or she silently plays her walk instead ----
            _warnings.Add($"SORCERESS clips resolved={e.DebugClipCount}");
            foreach (var c in new[] { "idle", "walk", "run", "summon", "cast4" })
                if (!e.DebugHasClip(c)) _errors.Add($"sorceress rig has no '{c}' clip — the merge did not register it");

            // ---- (1) IDLE: standing still must select the idle clip, not a walk cycle played in place ----
            // She opens fire on arrival, and a cast clip owns the whole body — so wait for a genuine gap between casts
            // or this reads her mid-'cast4' and proves nothing about the idle.
            async Task<bool> Gap(int cap)
            {
                int w = 0;
                while (GodotObject.IsInstanceValid(e) && e.DebugCasting && w++ < cap) { p.Heal(9999f); await PinHold(e, pin, 1); }
                return GodotObject.IsInstanceValid(e) && !e.DebugCasting;
            }
            if (!await Gap(600)) _errors.Add("she never stopped casting long enough to observe her locomotion");
            e.DebugWalk(0f);
            await PinHold(e, pin, 12);
            float gapIdle = e.DebugFootGap;
            string idleClip = e.DebugBossClipState;
            _warnings.Add($"idle clip='{idleClip}' footGap={gapIdle:0.00}R");
            if (!idleClip.StartsWith("idle@")) _errors.Add($"standing still played '{idleClip}' instead of the idle clip");
            if (Mathf.Abs(gapIdle) > 0.35f) _errors.Add($"idle pose leaves her feet {gapIdle:0.00} radii off the ground");
            await Capture("00_idle");
            await Gap(600);
            e.DebugWalk(1f); await PinHold(e, pin, 12);
            string walkClip = e.DebugBossClipState;
            _warnings.Add($"walk clip='{walkClip}'");
            if (!walkClip.StartsWith("walk@")) _errors.Add($"moving played '{walkClip}' instead of the walk clip");
            await Capture("01_walk");
            e.DebugWalk(-1f);   // back to movement-derived

            // ---- (2) THE RAISE: wind-up → release → exactly 3 skeletons, in front of her ----
            // Wait for the SUMMON specifically (pend=4), not just any cast — she interleaves bolts, and capturing one of
            // those would leave the raise's own wind-up pose unproven.
            int before = e.DebugMinionCount;
            int guard = 0;
            while (GodotObject.IsInstanceValid(e) && !e.DebugCastState.Contains("pend=4") && guard++ < 900)
            { before = e.DebugMinionCount; p.Heal(9999f); await PinHold(e, pin, 1); }
            await PinHold(e, pin, 4);
            string cast = e.DebugBossClipState;
            _warnings.Add($"summon wind-up after {guard}f: clip='{cast}' state={e.DebugCastState}");
            if (guard >= 900) _errors.Add("she never started a summon within 900 frames");
            else if (!cast.StartsWith("summon@")) _errors.Add($"the raise wound up on '{cast}' instead of the 'summon' clip");
            float gapCast = e.DebugFootGap;
            if (Mathf.Abs(gapCast) > 0.35f) _errors.Add($"cast pose leaves her feet {gapCast:0.00} radii off the ground");
            await Capture("02_cast_windup");

            // hold until the raise actually lands (she may bolt first — keep going until the brood grows)
            guard = 0;
            while (GodotObject.IsInstanceValid(e) && e.DebugMinionCount <= before && guard++ < 900)
            { p.Heal(9999f); await PinHold(e, pin, 1); }
            // Measure the DELTA, not the absolute: she casts on her own cadence throughout, so by the time the idle and
            // walk observations above are done she has usually already raised a batch. Asserting "== 3" total made the
            // test fail on a perfectly correct 0 -> 3 -> 6.
            int afterOne = GodotObject.IsInstanceValid(e) ? e.DebugMinionCount : -1;
            int gained = afterOne - before;
            _warnings.Add($"raise landed after {guard}f: {before} -> {afterOne} minions (delta {gained}, expect 3)");
            if (gained != 3) _errors.Add($"the raise put {gained} skeletons up, expected exactly 3");
            await PinHold(e, pin, 20); await Capture("03_raised_three");

            // ---- (3) STACKING: she keeps adding, and the brood is BUDGET-CAPPED (uncapped fan-out froze MP once) ----
            for (int i = 0; i < 8 && GodotObject.IsInstanceValid(e); i++) { e.DebugSummon(); await PinHold(e, pin, 6); }
            int capped = GodotObject.IsInstanceValid(e) ? e.DebugMinionCount : -1;
            _warnings.Add($"after 8 forced raises: minions={capped} (cap is 10)");
            if (capped > 10) _errors.Add($"the brood blew past its cap: {capped} skeletons alive (max 10)");
            if (capped < 9) _errors.Add($"she stopped raising early: only {capped} skeletons for 8 forced raises");
            await Capture("04_brood_capped");

            // ---- (4) THE SKELETONS: authored body + the procedural single-arm chop, left and right ----
            Enemy k = null;
            foreach (var o in Game.I.Enemies)
                if (o != null && GodotObject.IsInstanceValid(o) && o.TypeName == "skelly") { k = o; break; }
            if (k == null) { _errors.Add("no skeleton to inspect"); return; }
            if (!k.IsAuthoredGoblin) _errors.Add("skeleton fell back to the procedural body — skeleton.glb did not load");
            _warnings.Add($"SKELETON clips resolved={k.DebugClipCount} footGap={k.DebugFootGap:0.00}R");
            Vector3 kpin = p.GlobalPosition + fwd * 5f;
            k.DebugWalk(0f); await PinHold(k, kpin, 20); await Capture("05_skeleton_idle");
            k.DebugWalk(1f); await PinHold(k, kpin, 30); await Capture("06_skeleton_walk");
            k.DebugWalk(0f); k.DebugSlash(true);
            await PinHold(k, kpin, 4);  await Capture("07_skeleton_chop_left");
            await PinHold(k, kpin, 14);
            k.DebugSlash(false);
            await PinHold(k, kpin, 4);  await Capture("08_skeleton_chop_right");

            // ---- (5) SHE KITES: released, she must open the range, never close to melee ----
            Game.I.ClearEnemies();
            var e2 = Game.I.SpawnEnemyForTest("sorceress", p.GlobalPosition + fwd * 6f);
            await WaitFrames(20);
            float closest = 999f;
            for (int i = 0; i < 420 && GodotObject.IsInstanceValid(e2); i++)
            {
                p.Heal(9999f);
                var d = e2.GlobalPosition - p.GlobalPosition; d.Y = 0f;
                closest = Mathf.Min(closest, d.Length());
                await WaitFrames(1);
            }
            _warnings.Add($"kite check: closest she ever got = {closest:0.0}u (spawned at 6u, prefers 24u)");
            if (closest < 4f) _errors.Add($"she closed to {closest:0.0}u — a summoner that walks into melee defeats the whole design");
            await Capture("09_kited_away");
        }

        // THE MARKSMAN: his own GLB resolves, he holds extreme range, the draw is a LASER-SIGHTED telegraph on a random
        // warden, the arrow leaves on the LAST frame of the clip, it hurts, and it PIERCES (keeps flying through the
        // warden it hits instead of stopping).
        // FAESKIP — the Fae finisher. Checks the things a compile cannot: that the solved path really is N bounces
        // at the spacing we tuned, that the faelight passes THROUGH foes instead of stopping on them, that the fields
        // slow foes and feed the witch mana, that the yank drags specials but NOT minibosses, that the nova fires —
        // and that a wall STEERS the path rather than mirroring it back at the caster.
        private async Task FaeSkipScenario()
        {
            var p = Game.I?.Player; if (p == null) { _errors.Add("no Player"); return; }
            Game.I.NoSpawn = true; Game.I.ClearEnemies();
            p.EquipFinisher(FinType.FaeSkip, 1, 1f, Rarity.Legendary);
            await WaitFrames(20);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            Vector3 home = p.GlobalPosition;

            // ---- (A) the PURE path solve, before anything renders. Deterministic, so a spacing regression is caught
            //          here as a number rather than left for me to misjudge from a screenshot. ----
            var pts = new List<Vector3>(); var bnc = new List<bool>();
            FaeSkip.SolvePath(home, fwd, FaeSkip.HopLen, FaeSkip.BaseHops, pts, bnc);
            int solved = 0; for (int i = 0; i < bnc.Count; i++) if (bnc[i]) solved++;
            if (solved != FaeSkip.BaseHops) _errors.Add($"path solved {solved} bounces, expected {FaeSkip.BaseHops}");
            var bouncePts = new List<Vector3>();
            for (int i = 0; i < pts.Count; i++) if (bnc[i]) bouncePts.Add(pts[i]);
            for (int i = 1; i < bouncePts.Count; i++)
            {
                float gap = new Vector2(bouncePts[i].X - bouncePts[i - 1].X, bouncePts[i].Z - bouncePts[i - 1].Z).Length();
                _warnings.Add($"bounce {i - 1}->{i} spacing {gap:0.0}u (hop={FaeSkip.HopLen})");
                // On open ground with nothing to deflect off, each hop must be its full length — this is what keeps the
                // fields from bunching into one smear, which is the thing we deliberately retuned 9u -> 13u to avoid.
                if (gap < FaeSkip.HopLen * 0.6f) _errors.Add($"bounce {i} landed only {gap:0.0}u from the last — fields will overlap");
            }

            // ---- (B) DEFLECTION: drop a synthetic wall in the lane and re-solve. A wall must BEND the path, never
            //          mirror it back at the caster. Injecting the Blocker is deterministic; hunting for a real ruin
            //          would make this test depend on where the world generator happened to put one. ----
            var wall = new Blocker { Pos = home + fwd * (FaeSkip.HopLen * 1.5f), Radius = 5f, Top = 7f };
            Game.I.Blockers.Add(wall);
            var wpts = new List<Vector3>(); var wbnc = new List<bool>();
            FaeSkip.SolvePath(home, fwd, FaeSkip.HopLen, FaeSkip.BaseHops, wpts, wbnc);
            int deflects = 0; for (int i = 1; i < wbnc.Count; i++) if (!wbnc[i]) deflects++;
            Vector3 wLast = wpts[wpts.Count - 1];
            float endDist = new Vector2(wLast.X - home.X, wLast.Z - home.Z).Length();
            Vector3 toEnd = (wLast - home); toEnd.Y = 0f;
            float endDot = toEnd.LengthSquared() > 0.01f ? toEnd.Normalized().Dot(fwd) : 0f;
            _warnings.Add($"WALL solve: {deflects} deflections, end {endDist:0.0}u out, forward-dot {endDot:0.00}");
            if (deflects == 0) _warnings.Add("the wall produced no deflection — it may sit outside the traced lane");
            if (endDot < -0.2f) _errors.Add($"the path came BACK past the caster (forward-dot {endDot:0.00}) — the turn clamp is not holding");
            // no bounce may end up inside the wall we just placed
            for (int i = 0; i < wpts.Count; i++)
                if (wbnc[i] && new Vector2(wpts[i].X - wall.Pos.X, wpts[i].Z - wall.Pos.Z).Length() < wall.Radius - 0.5f)
                    _errors.Add($"bounce {i} landed INSIDE the wall");
            Game.I.Blockers.Remove(wall);

            // ---- (C) live cast into a pack: pass-through, fields, slow ----
            // "brute" = 60hp melee fodder along the lane; "taker" = a SPECIAL (260hp, survives) which must BE dragged;
            // "miniboss" = the exemption. Deliberately not a made-up type name — Configure would silently fall through
            // to its default and the whole test would be measuring the wrong creature.
            var foes = new List<Enemy>();
            for (int i = 0; i < 5; i++)
            {
                float d = FaeSkip.HopLen * (0.5f + i * 0.5f);
                var f = Game.I.SpawnEnemyForTest("brute", home + fwd * d + new Vector3((i % 2 == 0 ? 1f : -1f) * 1.2f, 0f, 0f));
                // Hold them still. Brutes chase the witch, so a drifting pack made "how many did the faelight hit"
                // swing 4/5 -> 2/5 between identical runs and the number stopped meaning anything.
                if (f != null) { f.DebugWalk(-1f); foes.Add(f); }
            }
            var spec = Game.I.SpawnEnemyForTest("taker", home + fwd * (FaeSkip.HopLen * 0.55f));
            var mini = Game.I.SpawnEnemyForTest("miniboss", home + fwd * (FaeSkip.HopLen * 1.0f) + new Vector3(4.5f, 0f, 0f));
            await WaitFrames(30);
            if (foes.Count == 0) { _errors.Add("no test foes spawned"); return; }
            var hpBefore = new Dictionary<Enemy, float>();
            foreach (var f in foes) if (GodotObject.IsInstanceValid(f)) hpBefore[f] = f.Hp;
            Vector3 miniBefore = mini != null && GodotObject.IsInstanceValid(mini) ? mini.GlobalPosition : Vector3.Zero;
            Vector3 specBefore = spec != null && GodotObject.IsInstanceValid(spec) ? spec.GlobalPosition : Vector3.Zero;
            p.Mana = 0f;   // so any mana at the end is unambiguously the FIELD's doing
            await Capture("00_before_cast");

            FaeSkip.DbgReset();
            if (!p.DebugFireFinisher(FinType.FaeSkip)) { _errors.Add("DebugFireFinisher(FaeSkip) found no equipped slot"); return; }
            await WaitFrames(8);  await Capture("01_faelight_in_flight");
            await WaitFrames(14); await Capture("02_first_bounce_field");
            await WaitFrames(16); await Capture("03_mid_flight");

            // wait out the flight + drag, then the nova
            bool novaFired = await WaitUntil(() => FaeSkip.DbgNovas > 0, 400);
            await Capture("04_nova");
            if (!novaFired) _errors.Add("the nova never fired");
            _warnings.Add($"CAST: bounces={FaeSkip.DbgBounces} tagged={FaeSkip.DbgTagged} novas={FaeSkip.DbgNovas} deflects={FaeSkip.DbgDeflects}");
            if (FaeSkip.DbgBounces != FaeSkip.BaseHops) _errors.Add($"dropped {FaeSkip.DbgBounces} fields, expected {FaeSkip.BaseHops}");
            if (FaeSkip.DbgTagged == 0) _errors.Add("the faelight tagged NOBODY — it is not passing through foes");

            // pass-through damage actually landed
            int hurt = 0;
            foreach (var kv in hpBefore)
                if (GodotObject.IsInstanceValid(kv.Key) && (kv.Key.Dead || kv.Key.Hp < kv.Value - 0.01f)) hurt++;
            _warnings.Add($"{hurt}/{hpBefore.Count} foes in the lane took damage");
            if (hurt == 0) _errors.Add("no foe in the lane took any damage");

            // a SPECIAL must be reeled in — the owner was explicit that specials are draggable
            if (spec != null && GodotObject.IsInstanceValid(spec) && !spec.Dead)
            {
                float specToNova = new Vector2(spec.GlobalPosition.X - FaeSkip.DbgNovaAt.X, spec.GlobalPosition.Z - FaeSkip.DbgNovaAt.Z).Length();
                float specMoved = new Vector2(spec.GlobalPosition.X - specBefore.X, spec.GlobalPosition.Z - specBefore.Z).Length();
                _warnings.Add($"special (taker) moved {specMoved:0.0}u, ended {specToNova:0.0}u from the nova");
                if (specMoved < 1.5f) _errors.Add($"the special was not dragged (moved {specMoved:0.0}u) — specials must be reeled in");
            }
            else _warnings.Add("the taker died or did not spawn — the special-drag check did not run");

            // the miniboss must NOT have been dragged to the nova (specials may be; authored fights never)
            if (mini != null && GodotObject.IsInstanceValid(mini))
            {
                float moved = new Vector2(mini.GlobalPosition.X - miniBefore.X, mini.GlobalPosition.Z - miniBefore.Z).Length();
                _warnings.Add($"miniboss moved {moved:0.0}u during the yank");
                if (moved > 6f) _errors.Add($"the miniboss was dragged {moved:0.0}u — bosses/minibosses must be exempt from the yank");
            }
            else _warnings.Add("no miniboss spawned — the exemption check did not run");

            // ---- (D) the FIELDS: a foe standing in one must be slowed, and the witch must gain mana ----
            var fields = new List<GroundField>();
            foreach (var n in Game.I.GetChildren())
                if (n is GroundField gf && GodotObject.IsInstanceValid(gf) && gf.DType == DamageType.Fae) fields.Add(gf);
            _warnings.Add($"{fields.Count} fae fields alive after the cast");
            if (fields.Count == 0) _errors.Add("no fae field survived the cast");
            else
            {
                var fld = fields[0];
                _warnings.Add($"field: r={fld.Radius:0.0} dur={fld.Dur:0.0} slow={fld.SlowMul:0.00} allyMana={fld.AllyMana:0.00}");
                if (fld.AllyMana <= 0f) _errors.Add("the field grants no ally mana");
                if (fld.SlowMul <= 0f || fld.SlowMul > 0.5f) _errors.Add($"field slow is {fld.SlowMul:0.00} — expected a severe (<=0.35) slow");

                // park a foe in it and confirm the slow lands
                var slowTgt = Game.I.SpawnEnemyForTest("grunt", fld.GlobalPosition);
                await WaitFrames(30);
                if (slowTgt != null && GodotObject.IsInstanceValid(slowTgt))
                    _warnings.Add($"foe in field: SlowT={slowTgt.SlowT:0.00} SlowMul={slowTgt.SlowMul:0.00}");

                // stand the witch in it with empty mana and confirm it fills
                p.Mana = 0f;
                p.GlobalPosition = new Vector3(fld.GlobalPosition.X, p.GlobalPosition.Y, fld.GlobalPosition.Z);
                float m0 = p.Mana;
                ulong mt0 = Time.GetTicksMsec();
                // Heal each frame: she is standing in a pack of brutes, and dying mid-measurement would read as
                // "the field grants no mana". Heal never touches mana, so it can't contaminate what we're measuring.
                for (int i = 0; i < 90; i++) { p.Heal(9999f); await WaitFrames(1); }
                float manaSecs = (Time.GetTicksMsec() - mt0) / 1000f;
                float gained = p.Mana - m0;
                _warnings.Add($"mana test ran {manaSecs:0.00}s → expected ~{fld.AllyMana * manaSecs:0.000}");
                _warnings.Add($"witch gained {gained:0.000} mana (rate {fld.AllyMana:0.00}/s, max {p.S.ManaMax:0.0})");
                if (gained <= 0.001f) _errors.Add("standing in a fae field granted NO mana");
                await Capture("05_standing_in_field");
            }

            p.GlobalPosition = home;
            await WaitFrames(20);

            // ---- (E) THE VISUAL PASS. Everything above is assertions; none of it is judgeable in a capture, because a
            //          39u lane pointed away from the camera is crushed into the horizon and the miniboss (a BOLT
            //          THROWER) fills a third of the frame. So: clear the field, drop the FP arms, and fire the SAME
            //          finisher along a lane that runs ACROSS the view. Only the origin/heading differ.
            Game.I.ClearEnemies();
            p.DevSetFpArmsVisible(false);
            // Free the assertion pass's fields FIRST. They live 6s and sit one hop apart straight ahead, so they were
            // still on screen during the visual pass and I mistook them for the new lane's — extra pink discs
            // in frame made the spacing impossible to judge.
            foreach (var n in Game.I.GetChildren())
                if (n is GroundField old && GodotObject.IsInstanceValid(old)) old.QueueFree();
            await WaitFrames(30);
            Vector3 right = p.GlobalTransform.Basis.X; right.Y = 0f; right = right.Normalized();
            float lane = FaeSkip.HopLen * FaeSkip.BaseHops;                 // the full lane…
            Vector3 laneStart = home + fwd * 30f - right * (lane * 0.5f);     // …centred, 30u out, crossing the view
            laneStart.Y = Game.I.SurfaceHeight(laneStart, 1e9f);

            // fodder ON the lane so the pass-through and the yank are both visible
            for (int i = 0; i < 5; i++)
            {
                var f = Game.I.SpawnEnemyForTest("brute", laneStart + right * (lane * (0.15f + i * 0.18f)));
                if (f != null) f.DebugWalk(-1f);   // hold still so they stay ON the lane for the capture
            }
            await WaitFrames(30);
            await Capture("07_lane_before");

            FaeSkip.DbgReset();
            if (!p.DevFaeSkipAt(laneStart, right)) _errors.Add("DevFaeSkipAt found no equipped FaeSkip");
            await WaitFrames(6);  await Capture("08_lane_flight_a");
            await WaitFrames(10); await Capture("09_lane_flight_b");
            await WaitFrames(10); await Capture("10_lane_flight_c");
            await WaitUntil(() => FaeSkip.DbgBounces >= FaeSkip.BaseHops, 200);
            await Capture("11_lane_all_fields");
            await WaitUntil(() => FaeSkip.DbgNovas > 0, 300);
            // Three beats, because the burst shader ANIMATES: at +3 frames prog is ~0.07 and only the core flash
            // exists, so a single early capture shows a featureless blob and hides the spokes entirely.
            await WaitFrames(3);  await Capture("12_lane_nova_a");
            await WaitFrames(12); await Capture("12_lane_nova_b");
            await WaitFrames(12); await Capture("12_lane_nova_c");
            await WaitFrames(45);
            await Capture("13_lane_settled");
        }

        private async Task MarksmanScenario()
        {
            var p = Game.I?.Player; if (p == null) { _errors.Add("no Player"); return; }
            Game.I.NoSpawn = true; Game.I.ClearEnemies();
            await WaitFrames(20);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();

            // ---- (0) up close first, purely so the body/clips are judgeable in a capture ----
            Vector3 near = p.GlobalPosition + fwd * 9f;
            var e = Game.I.SpawnEnemyForTest("marksman", near);
            await WaitFrames(40);
            if (e == null || !GodotObject.IsInstanceValid(e)) { _errors.Add("no marksman spawned"); return; }
            if (!e.IsAuthoredGoblin) { _errors.Add("marksman fell back to the procedural body — marksman.glb did not load"); return; }
            _warnings.Add($"MARKSMAN clips resolved={e.DebugClipCount} cadence={e.DebugSnipeCadence:0.0}s bow={e.DebugHasBow}");
            if (!e.DebugHasBow) _errors.Add("the bow did not attach — marksman_bow.glb missing, or no LeftHand bone on the rig");
            foreach (var c in new[] { "walk", "aim", "run" })
                if (!e.DebugHasClip(c)) _errors.Add($"marksman rig has no '{c}' clip — the merge did not register it");

            e.DebugWalk(1f); await PinHold(e, near, 20); await Capture("00_walk_with_bow");
            e.DebugWalk(-1f);

            // ---- (1) the draw: laser sight on, 'aim' clip driving the body, feet planted ----
            e.DebugSnipeNow();
            int guard = 0;
            while (GodotObject.IsInstanceValid(e) && !e.Aiming && guard++ < 400) { p.Heal(9999f); await PinHold(e, near, 1); }
            await PinHold(e, near, 4);
            string clip = e.DebugBossClipState;
            _warnings.Add($"draw started after {guard}f: clip='{clip}' aimFrac={e.AimFrac:0.00} state={e.DebugCastState}");
            if (guard >= 400) _errors.Add("he never started a draw within 400 frames");
            else if (!clip.StartsWith("aim@")) _errors.Add($"the draw wound up on '{clip}' instead of the 'aim' clip");
            if (Mathf.Abs(e.DebugFootGap) > 0.35f) _errors.Add($"the draw pose leaves his feet {e.DebugFootGap:0.00} radii off the ground");
            await Capture("01_laser_sight");

            // ---- (1b) TRACKING: while he is drawing but not yet committed, the sight must FOLLOW the witch ----
            Vector3 home = p.GlobalPosition;
            float worstTrack = 0f; int tracked = 0;
            for (int i = 0; i < 60 && GodotObject.IsInstanceValid(e) && e.Aiming && !e.DebugSnipeLocked; i++)
            {
                // slide her sideways under the beam
                p.GlobalPosition = home + new Vector3(Mathf.Sin(i * 0.12f) * 5f, 0f, 0f);
                await PinHold(e, near, 1);
                if (e.DebugSnipeLocked) break;
                var off = e.DebugAimAt - p.GlobalPosition; off.Y = 0f;
                worstTrack = Mathf.Max(worstTrack, off.Length());
                tracked++;
            }
            _warnings.Add($"tracking: {tracked} frames sampled, worst sight-to-witch gap {worstTrack:0.00}u");
            if (tracked > 5 && worstTrack > 1.5f)
                _errors.Add($"the sight lagged {worstTrack:0.0}u behind her while tracking — it should stay on her until he commits");
            await Capture("02_tracking");

            // ---- (1c) THE COMMIT: aim FREEZES, and the window before the loose is ~0.75s ----
            int lockGuard = 0;
            while (GodotObject.IsInstanceValid(e) && e.Aiming && !e.DebugSnipeLocked && lockGuard++ < 600)
            { p.Heal(9999f); await PinHold(e, near, 1); }
            if (!GodotObject.IsInstanceValid(e) || !e.DebugSnipeLocked) _errors.Add("he never reached the committed (locked) state");
            else
            {
                Vector3 frozen = e.DebugAimAt;
                await Capture("03_locked");
                // WALL-CLOCK, not a frame count — the harness doesn't pin a frame rate, so counting frames and dividing
                // by an assumed 60 would fail this on any machine that isn't running at exactly that.
                ulong t0 = Time.GetTicksMsec();
                // shove her well clear — a locked aim must NOT follow, or there'd be nothing to dodge
                for (int i = 0; i < 400 && GodotObject.IsInstanceValid(e) && e.DebugSnipeLocked; i++)
                {
                    p.GlobalPosition = home + new Vector3(9f, 0f, 0f);
                    await PinHold(e, near, 1);
                }
                float lockSecs = (Time.GetTicksMsec() - t0) / 1000f;
                float drift = (e != null && GodotObject.IsInstanceValid(e)) ? (e.DebugAimAt - frozen).Length() : 0f;
                _warnings.Add($"commit window {lockSecs:0.00}s (target 0.75s) · aim drift after lock {drift:0.00}u");
                if (drift > 0.2f) _errors.Add($"the aim moved {drift:0.00}u AFTER locking — the dodge window means nothing if it keeps tracking");
                if (lockSecs < 0.5f || lockSecs > 1.1f)
                    _errors.Add($"the commit window was {lockSecs:0.00}s, expected ~0.75s");
            }
            p.GlobalPosition = home;

            // ---- (2) the loose lands on the LAST frame, and the arrow is a piercing one ----
            float hpBefore = p.Hp;
            guard = 0;
            float fracAtLoose = -1f;
            while (GodotObject.IsInstanceValid(e) && guard++ < 500)
            {
                float f = e.AimFrac;
                bool wasAiming = e.Aiming;
                await PinHold(e, near, 1);
                if (wasAiming && !e.Aiming) { fracAtLoose = f; break; }   // the frame the draw ended
            }
            _warnings.Add($"loosed at aimFrac={fracAtLoose:0.00} (1.00 = last frame of the clip)");
            if (fracAtLoose < 0f) _errors.Add("the draw never resolved into a shot");
            else if (fracAtLoose < 0.85f) _errors.Add($"the arrow left at {fracAtLoose:0.00} through the clip — it must loose on the LAST frame");
            await Capture("04_loosed");

            // the arrow is in flight: confirm one exists, then that it PASSES THROUGH rather than stopping on the player
            int live = 0; bool pierces = false;
            foreach (var b in EnemyBolt.All) if (b != null && GodotObject.IsInstanceValid(b)) { live++; if (b.Pierce) pierces = true; }
            _warnings.Add($"arrows in flight={live} pierce={pierces}");
            if (live == 0) _errors.Add("no arrow was spawned by the loose");
            if (!pierces) _errors.Add("the arrow is not flagged Pierce — it would stop on the first warden");

            for (int i = 0; i < 90 && p.Hp >= hpBefore; i++) { await WaitFrames(1); }
            float dmg = hpBefore - p.Hp;
            _warnings.Add($"arrow damage to the witch: {dmg:0.0} (of {p.S.MaxHp:0} max)");
            if (dmg <= 0f) _errors.Add("the arrow never damaged the witch");
            // it must survive the hit — that IS the pierce, and a non-piercing bolt would already be freed
            int after = 0; foreach (var b in EnemyBolt.All) if (b != null && GodotObject.IsInstanceValid(b) && b.Pierce) after++;
            _warnings.Add($"piercing arrows still alive one hit later: {after}");
            await Capture("05_after_hit");

            // ---- (3) at real range: he holds ~60u and does NOT walk in ----
            Game.I.ClearEnemies();
            var far = Game.I.SpawnEnemyForTest("marksman", p.GlobalPosition + fwd * 62f);
            await WaitFrames(30);
            float closest = 999f, farthest = 0f;
            for (int i = 0; i < 480 && GodotObject.IsInstanceValid(far); i++)
            {
                p.Heal(9999f);
                var d = far.GlobalPosition - p.GlobalPosition; d.Y = 0f;
                float l = d.Length();
                closest = Mathf.Min(closest, l); farthest = Mathf.Max(farthest, l);
                await WaitFrames(1);
            }
            _warnings.Add($"standoff over 480f: {closest:0.0}u .. {farthest:0.0}u (he prefers 60u)");
            if (closest < 35f) _errors.Add($"he closed to {closest:0.0}u — a sniper that walks into the fight isn't one");
            await Capture("06_at_range");
        }

        // THE GRIMOIRE (Tab). Builds a realistically LOADED witch — an ult at a mid tier with its legendary mod, several
        // combos and modifiers at mixed upgrade ranks, a couple of minors — then opens the sheet. A page that only ever
        // gets looked at empty is exactly how the old one kept "THE MOON WITCH" hardcoded on all nine witches.
        // KEYWORD CARDS — StatusReg drives card text. Two halves:
        //   (a) a REGISTRY audit that needs no pixels: names unique, probes present, every Define() evaluates, and
        //       Wild Magic's generated outcome list really covers the live roll table and sums to 100%.
        //   (b) the RENDER: a synthetic card built to break the matcher (multi-word, punctuation, a lowercase decoy
        //       that must NOT light up), next to two REAL authored descriptions, then the hover panel.

        // STATUS TELLS — the two surfaces StatusReg drives that had never been on screen: the foe PIP ROW under the
        // nameplate and the ally CHIP STRIP. Both were written against the registry and neither was ever looked at.
        // The pips are the risk: ~7px glyphs, 23 of which resolve through an OS font fallback.

        // NOVELTY BIAS — two claims, both measured rather than asserted:
        //   1. RARITY ODDS ARE UNTOUCHED. The bias only steers WHICH card of an already-chosen rarity you get, so a
        //      legendary must stay exactly as rare with the bias on. This is the claim that matters: if it fails,
        //      rerolling would become a way to farm legendaries.
        //   2. COVERAGE IMPROVES. Rolling the same pool repeatedly should surface more DISTINCT cards with the bias
        //      on than off — that is the thing the player actually asked for.

        // VFX LOG HYGIENE. Pack scenes carry OmniLight3Ds; past a small budget VfxLib STRIPS them, which leaves the
        // scene's AnimationPlayers holding tracks pointed at nodes that no longer exist. Godot then warns on EVERY
        // Play() — the Haunt's tornado alone re-fires every few seconds — and real errors drown in it.
        // Firing every slot many times guarantees the budget is exceeded and the strip path runs. The assertion is
        // the LOG: grep godot.log for "couldn't resolve track" after this.

        // BOSS CYCLE RESET. Two things must both be true after a boss falls: the field is CLEARED and the body-count
        // ramp restarts from nothing, while the difficulty tier (damage / HP / elites) keeps climbing. Resetting the
        // spawn budget alone was never enough — the foes already alive stayed, so the horde only stopped growing.
        private async Task BossReset()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            await WaitFrames(20);

            var fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            for (int i = 0; i < 24; i++)
            {
                var at = p.GlobalPosition + fwd.Rotated(Vector3.Up, i * 0.26f) * (8f + (i % 5) * 2f);
                var e = g.SpawnEnemyForTest(i % 7 == 0 ? "brute" : "shade", at);
                if (e != null) e.WakeSilent();
            }
            await WaitFrames(40);

            int before = g.Enemies.Count;
            float tierBefore = g.Difficulty;
            _warnings.Add($"before: {before} foes · tier {tierBefore:0.00} · spawnTarget {g.DebugSpawnTarget:0.0}");
            if (before < 15) { _errors.Add($"only {before} foes staged — the sweep test proves nothing"); return; }

            g.DebugBossCleared();
            await WaitFrames(20);

            int after = 0;
            foreach (var e in g.Enemies) if (e != null && GodotObject.IsInstanceValid(e) && !e.Dead) after++;
            float tierAfter = g.Difficulty;
            _warnings.Add($"after : {after} foes · tier {tierAfter:0.00} · spawnTarget {g.DebugSpawnTarget:0.0} · credits {g.DebugCredits:0.0} · rebuildFrac {g.PostBossRebuildFrac:0.00}");

            if (after > 2) _errors.Add($"{after} foes survived the boss clear — the horde did not start fresh");
            if (g.DebugSpawnTarget > 0.5f) _errors.Add($"spawnTarget did not reset ({g.DebugSpawnTarget:0.0}) — the count would resume mid-swarm");
            if (g.DebugCredits > 0.5f) _errors.Add($"banked credits ({g.DebugCredits:0.0}) would dump a backlog the moment the lull lifts");
            if (g.PostBossRebuildFrac > 0.05f) _errors.Add("the post-boss rebuild ramp did not arm — the cap would refill instantly");
            // difficulty must NOT fall: the reward for winning is a harder world with fewer bodies, not an easier one
            if (tierAfter < tierBefore - 0.01f) _errors.Add($"difficulty DROPPED {tierBefore:0.00} -> {tierAfter:0.00} — clearing the boss must not make the world easier");
            _warnings.Add($"lull {g.LullT:0.0}s · bossKills {g.BossKills}");

            await WaitFrames(10);
            await Capture("00_after_boss_clear");
        }

        private async Task VfxTracks()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(20);

            var ids = VfxPlay.AllIds();
            _warnings.Add($"authored slots: {ids.Count}");
            if (ids.Count == 0) { _errors.Add("no authored VFX slots loaded — this scenario proves nothing"); return; }

            var basePos = p.GlobalPosition;
            int fired = 0;
            for (int pass = 0; pass < 3; pass++)   // 3 passes: the first fills the light budget, later ones take the strip path
            {
                for (int i = 0; i < ids.Count; i++)
                {
                    var at = basePos + new Vector3((i % 9) * 1.5f - 6f, 0.4f, (i / 9) * 1.5f - 6f);
                    VfxPlay.Add(ids[i], at, DamageTypes.Col(DamageType.Fae), 1.5f, 1.2f);
                    fired++;
                    if ((i % 12) == 11) await WaitFrames(1);
                }
                await WaitFrames(30);
            }
            _warnings.Add($"fired {fired} compositions across 3 passes (light budget is 8, so passes 2-3 strip)");
            await WaitFrames(90);
            await Capture("00_vfx_sweep");
        }

        private async Task RollBias()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(20);

            // 3000 rounds x 3 cards = 9000 samples, so a rarity share has a standard error near 0.45pp and the 2.5pp
            // threshold below is a ~5-sigma test rather than a coin flip. Each arm RE-SEEDS to the same value: sharing
            // one stream across arms meant they sampled different segments of it, which is noise masquerading as bias.
            const int Rounds = 3000;
            var rng = new RandomNumberGenerator();

            // COVERAGE IS ABOUT SPEED, NOT THE CEILING. Over 3000 rounds every arm eventually exhausts the pool, so
            // "distinct seen by the end" saturates and can't tell the arms apart. What the player actually feels is
            // how many rounds it takes to be SHOWN most of the pool, so that is what this measures.
            (int[] rar, int early, int rounds75, int total) Trial(bool bias, int streak)
            {
                rng.Seed = 987654321UL;
                UpgradePool.ResetNovelty();
                UpgradePool.NoveltyBias = bias;
                UpgradePool.RerollStreak = streak;
                var counts = new int[5];
                var seen = new System.Collections.Generic.HashSet<string>();
                int earlyN = 0, r75 = -1;
                for (int i = 0; i < Rounds; i++)
                {
                    var list = UpgradePool.RollThree(p, rng);
                    foreach (var c in list)
                    {
                        if (c == null) continue;
                        int ri = (int)c.Rarity; if (ri >= 0 && ri < 5) counts[ri]++;
                        if (!string.IsNullOrEmpty(c.Title)) seen.Add(c.Title);
                    }
                    UpgradePool.NoteShown(list);
                    if (i == 39) earlyN = seen.Count;          // ~a realistic run's worth of level-ups
                    if (r75 < 0 && seen.Count >= 82) r75 = i;   // 75% of the ~109-card reachable pool
                }
                return (counts, earlyN, r75 < 0 ? Rounds : r75, seen.Count);
            }

            var off = Trial(false, 0);
            var on0 = Trial(true, 0);
            var on6 = Trial(true, 6);   // as if the player had rerolled six times in a row
            UpgradePool.NoveltyBias = true; UpgradePool.ResetNovelty();

            string Fmt(int[] c) { int tot = 0; foreach (var v in c) tot += v; var sb = new System.Text.StringBuilder();
                for (int i = 0; i < 5; i++) sb.Append($"{Rarities.Name((Rarity)i)} {(tot > 0 ? c[i] * 100f / tot : 0f):0.0}%  "); return sb.ToString().TrimEnd(); }

            _warnings.Add($"rarity OFF     : {Fmt(off.rar)}");
            _warnings.Add($"rarity ON s0   : {Fmt(on0.rar)}");
            _warnings.Add($"rarity ON s6   : {Fmt(on6.rar)}");
            _warnings.Add($"distinct after 40 rolls  — off={off.early} on(s0)={on0.early} on(s6)={on6.early}");
            _warnings.Add($"rolls to reach 75% pool  — off={off.rounds75} on(s0)={on0.rounds75} on(s6)={on6.rounds75}");
            _warnings.Add($"pool exhausted at        — off={off.total} on(s0)={on0.total} on(s6)={on6.total} (should match)");

            // CLAIM 1: every rarity's share must move less than 2.5 percentage points. Anything larger means the bias
            // has leaked into rarity selection, which would be a balance break, not a nicety.
            int totOff = 0, totOn = 0, totOn6 = 0;
            foreach (var v in off.rar) totOff += v;
            foreach (var v in on0.rar) totOn += v;
            foreach (var v in on6.rar) totOn6 += v;
            for (int i = 0; i < 5; i++)
            {
                float a = totOff > 0 ? off.rar[i] * 100f / totOff : 0f;
                float b = totOn > 0 ? on0.rar[i] * 100f / totOn : 0f;
                float c6 = totOn6 > 0 ? on6.rar[i] * 100f / totOn6 : 0f;
                if (Mathf.Abs(a - b) > 2.5f) _errors.Add($"{Rarities.Name((Rarity)i)}: bias shifted its share {a:0.0}% -> {b:0.0}% — the bias LEAKED into rarity odds");
                if (Mathf.Abs(a - c6) > 2.5f) _errors.Add($"{Rarities.Name((Rarity)i)}: at reroll-streak 6 its share moved {a:0.0}% -> {c6:0.0}% — fishing must not farm rarity");
            }

            // CLAIM 2: it has to actually do something, and more of it under a reroll streak.
            if (on0.early < off.early) _errors.Add($"bias made early coverage WORSE ({on0.early} < {off.early} distinct in 40 rolls)");
            if (on6.early <= off.early) _errors.Add($"a 6-reroll streak showed no more distinct cards in 40 rolls than uniform ({on6.early} vs {off.early}) — too weak to matter");
            if (on6.rounds75 >= off.rounds75) _errors.Add($"a 6-reroll streak took as long to cover 75% of the pool as uniform ({on6.rounds75} vs {off.rounds75})");

            // The real output of this scenario is the numbers above, but Finish() requires an artifact (passed =
            // no errors AND at least one capture), so show one live biased hand rather than a blank frame.
            UpgradePool.ResetNovelty();
            g.Choices = UpgradePool.RollThree(p, rng);
            g.ChoiceGen++;
            g.State = GameState.LevelUp;
            await WaitFrames(240);
            await Capture("00_biased_hand");
            g.State = GameState.Playing;
            await WaitFrames(4);
        }

        private async Task StatusTells()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            // FIRST PERSON, arms hidden. tp3 put the witch's cape across the middle of the frame and pushed the
            // nameplates to a few pixels — the pips are ~7px glyphs, so the shot has to be close and unobstructed.
            p.DevSetFpArmsVisible(false);
            await WaitFrames(30);

            var fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            var stage = p.GlobalPosition + fwd * 7.0f;

            // three foes, each carrying a DIFFERENT load, so one frame shows a light, a heavy and an overflowing row
            var foes = new System.Collections.Generic.List<Enemy>();
            for (int i = 0; i < 3; i++)
            {
                var at = stage + fwd.Rotated(Vector3.Up, (i - 1) * 0.62f) * 3.2f;
                var e = g.SpawnEnemyForTest("shade", at);
                if (e != null) { e.WakeSilent(); foes.Add(e); }
            }
            await WaitFrames(30);
            if (foes.Count < 3) { _errors.Add($"only {foes.Count}/3 foes spawned"); return; }

            void Load(Enemy e, int tier)
            {
                e.Slow(30f, 0.5f);
                if (tier >= 1) { e.Root(30f); e.Bleed(1f, 30f); e.Mark(30f, 1.3f, 0); }
                if (tier >= 2) { e.Stun(30f); e.Poison(2f, 30f); e.Flee(e.GlobalPosition - fwd, 30f); e.MarkConduit(30f); e.AddDoom(e.MaxHp * 0.2f); }
            }
            for (int i = 0; i < 3; i++) Load(foes[i], i);
            await WaitFrames(10);

            // what the registry believes is showing — the count the pip row will actually draw
            var buf = new System.Collections.Generic.List<(StatusDef def, StatusRead read)>();
            for (int i = 0; i < 3; i++)
            {
                StatusReg.FoeIn(foes[i], StatusSlot.Pip, buf);
                var names = new System.Collections.Generic.List<string>();
                foreach (var b in buf) names.Add(b.def.Name);
                _warnings.Add($"foe {i}: {buf.Count} pips — {string.Join(", ", names)}");
                if (buf.Count == 0) _errors.Add($"foe {i}: statuses applied but the registry reports NO pips — the read probes are wrong");
            }
            StatusReg.FoeIn(foes[2], StatusSlot.Pip, buf);
            if (buf.Count <= 6) _warnings.Add($"foe 2 has {buf.Count} pips — the +N overflow (>6) is NOT exercised by this run");

            await WaitFrames(180);   // let the "new task" banner finish sweeping — it crosses the middle of the frame
            await Capture("00_foe_pips");

            // ---- MP WIRE ROUND-TRIP. A client never sees a foe's real timers — it only gets StatusMask, so a status
            // with no bit is invisible in co-op no matter how correct the local code is. This packs the loaded foe's
            // mask and unpacks it onto ANOTHER foe, then compares what the registry reports for each. It is the test
            // that actually proves the reclaimed tether bits (28-30 = Stunned / Poisoned / Routed) reach a client.
            int mask = foes[2].StatusMask();
            // The target must be a REAL proxy. Several reads branch on Remote (ArcaneMarked/Conduit and Puppeted
            // consult client-mirror fields rather than the host-side ones), so unpacking onto a host-side enemy
            // reported Conduit as lost when in a real client it arrives fine — a false alarm from the test, not a bug.
            foes[0].Remote = true;
            foes[0].SetRemoteStatus(mask);
            await WaitFrames(2);
            var wire = new System.Collections.Generic.List<(StatusDef def, StatusRead read)>();
            StatusReg.FoeIn(foes[2], StatusSlot.Pip, buf);
            StatusReg.FoeIn(foes[0], StatusSlot.Pip, wire);
            // Doom rides its own packed int (PackDoom), not the mask, so it is not part of this comparison.
            var src = new System.Collections.Generic.HashSet<string>();
            foreach (var b in buf) if (b.def.Id != StatusId.Doomed) src.Add(b.def.Name);
            var got = new System.Collections.Generic.HashSet<string>();
            foreach (var b in wire) if (b.def.Id != StatusId.Doomed) got.Add(b.def.Name);
            _warnings.Add($"wire round-trip: mask=0x{mask:X8} sent[{string.Join(",", src)}] got[{string.Join(",", got)}]");
            foreach (var nm in src) if (!got.Contains(nm)) _errors.Add($"'{nm}' does not survive StatusMask — it is INVISIBLE to every client in co-op");
            foreach (var nm in got) if (!src.Contains(nm)) _errors.Add($"'{nm}' appeared on the client mirror but was never applied — a bit collision in StatusMask");

            // ---- ally chip strip ----
            // Venom FIRST and alone-ish: Blessed purges it (Player.cs:599), so granting both at once and expecting
            // to see both is wrong — that interaction is asserted below rather than fought.
            p.GrantHaste(1.3f, 30f);
            p.GrantResistBonus(0.2f, 30f);
            p.WindZoneT = 30f;
            p.VenomT = 30f; p.VenomDps = 3f;
            await WaitFrames(10);
            StatusReg.AllyIn(p, StatusSlot.Chip, buf);
            var cn = new System.Collections.Generic.List<string>();
            foreach (var b in buf) cn.Add(b.def.Name);
            _warnings.Add($"ally chips: {buf.Count} — {string.Join(", ", cn)}");
            if (buf.Count < 4) _errors.Add($"granted 4 ally buffs but the strip reports {buf.Count} — a read probe is wrong");
            bool venomShown = false; foreach (var b in buf) if (b.def.Id == StatusId.Venomed) venomShown = true;
            if (!venomShown) _errors.Add("Venom was applied but the chip strip doesn't show it");
            await Capture("01_ally_chips");

            // BLESSED IS A FULL CLEANSE. Pile on every negative the player can carry, then bless, and assert they are
            // ALL gone — not just Venom, which is all the old special case handled.
            p.Stun(30f);
            p.SlowMe(30f, 0.4f);
            p._snareT = 30f;
            p.RootingSnakeId = 1234;
            await WaitFrames(6);
            _warnings.Add($"before Bless: stun={p.StunT:0.0} snare={p._snareT:0.0} venom={p.VenomT:0.0} snakeRoot={p.RootingSnakeId}");
            if (p.StunT <= 0f || p.VenomT <= 0f) _errors.Add("could not load the player with debuffs — the cleanse test proves nothing");

            p.BlessedT = 30f;
            await WaitFrames(20);
            StatusReg.AllyIn(p, StatusSlot.Chip, buf);
            bool venomAfter = false, blessAfter = false;
            foreach (var b in buf) { if (b.def.Id == StatusId.Venomed) venomAfter = true; if (b.def.Id == StatusId.Blessed) blessAfter = true; }
            _warnings.Add($"after Bless: stun={p.StunT:0.0} snare={p._snareT:0.0} venom={p.VenomT:0.0} snakeRoot={p.RootingSnakeId} · chips={buf.Count}");
            if (!blessAfter) _errors.Add("Blessed applied but not shown on the chip strip");
            if (venomAfter || p.VenomT > 0f) _errors.Add("Blessed did not purge Venom");
            if (p.StunT > 0f) _errors.Add("Blessed did not purge Stun");
            if (p._snareT > 0f) _errors.Add("Blessed did not purge the snare");
            if (p.RootingSnakeId != 0) _errors.Add("Blessed did not release the snake root");
            await Capture("02_bless_cleanse");

            g.ClearEnemies();
            await WaitFrames(6);
        }

        private async Task KeywordCards()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(20);

            // ---- (a) registry audit ----
            var seen = new System.Collections.Generic.HashSet<string>();
            int noSlot = 0, unsynced = 0;
            foreach (var s in StatusReg.All)
            {
                if (string.IsNullOrEmpty(s.Name)) { _errors.Add($"{s.Id}: no Name — card text matches on the name, so it can never light up"); continue; }
                if (string.IsNullOrEmpty(s.Glyph)) _errors.Add($"{s.Name}: no Glyph — it would draw as an empty pip");
                if (!seen.Add(s.Name)) _errors.Add($"duplicate keyword name '{s.Name}' — ByName is ambiguous");
                if (s.ReadFoe == null && s.ReadAlly == null && s.Cat != StatusCat.Event)
                    _errors.Add($"{s.Name}: no read probe — nothing can ever show it");
                if (s.Primary == StatusSlot.None && s.Cat != StatusCat.Event) noSlot++;
                if (!s.Synced) unsynced++;
                string def = null;
                try { def = s.Define?.Invoke(); } catch (System.Exception ex) { _errors.Add($"{s.Name}: Define() threw — {ex.Message}"); }
                if (string.IsNullOrEmpty(def)) _errors.Add($"{s.Name}: empty definition — the hover panel would be blank");
                if (StatusReg.ByName(s.Name) != s) _errors.Add($"{s.Name}: ByName round-trip failed");
            }
            _warnings.Add($"registry: {StatusReg.All.Length} keywords · {noSlot} with no presentation slot · {unsynced} not synced to clients (invisible in MP)");

            // GLYPH COVERAGE — a WARNING, not an error, and the distinction cost a run to learn. Font.HasChar reports
            // only the font's OWN coverage, so it says false for every symbol here even though they visibly render:
            // Godot resolves them through its fallback chain at draw time. So this can't prove a glyph is broken.
            // What it CAN tell you is which glyphs depend on an OS fallback — a real portability risk, since another
            // machine's fallback may differ or be absent. Zero measured width is the one case that is genuinely dead.
            var fnt = Game.I?.Hud?.DebugBodyFont;
            if (fnt == null) _warnings.Add("no body font — glyph coverage unchecked");
            else
            {
                int viaFallback = 0;
                foreach (var s2 in StatusReg.All)
                {
                    if (string.IsNullOrEmpty(s2.Glyph)) continue;
                    int cp = char.ConvertToUtf32(s2.Glyph, 0);
                    if (!fnt.HasChar(cp)) viaFallback++;
                    if (fnt.GetStringSize(s2.Glyph, HorizontalAlignment.Left, -1, 24).X <= 0.5f)
                        _errors.Add($"{s2.Name}: glyph '{s2.Glyph}' (U+{cp:X4}) measures zero width — it would draw nothing at all");
                }
                _warnings.Add($"glyphs: {viaFallback}/{StatusReg.All.Length} are not in the game font and render via OS fallback (they DO draw — verified in capture — but may differ on another machine)");
            }

            // the generated Wild Magic text must actually describe the live roll table
            var wm = StatusReg.Get(StatusId.WildMagic); string wmText = wm?.Define?.Invoke() ?? "";
            int listed = 0; foreach (var n in Player.WildNames) if (wmText.Contains(n)) listed++;
            _warnings.Add($"wild magic: {Player.WildWeights.Length} rolls, {listed} named in the generated text");
            if (listed != Player.WildNames.Length)
                _errors.Add($"the Wild Magic definition names only {listed}/{Player.WildNames.Length} outcomes — the panel would be lying about what it does");
            if (Player.WildNames.Length != Player.WildWeights.Length)
                _errors.Add("Wild Magic weights/names are out of step — the generated odds are wrong");

            // ---- (b) render ----
            // A deliberately hostile string: a multi-word keyword, one with trailing punctuation, and a LOWERCASE
            // decoy that must stay plain — capitalisation is the author's opt-in and this is what proves it.
            var probe = new UpgradeCard {
                Rarity = Rarity.Legendary, Title = "Keyword Probe",
                Desc = "Strikes leave foes Frozen and Rooted. Stacks build toward Living Bomb, and allies are Hasted. "
                     + "A frozen decoy in lowercase must stay plain, and Wild Magic ends the sentence.",
            };
            probe.FinKind = FinType.IceSpike;   // gives the probe card a Frost element seal
            var wisp = new UpgradeCard { Rarity = Rarity.Epic, Title = FinMeta.Name(FinType.WispRoad), Desc = FinMeta.Desc(FinType.WispRoad), FinKind = FinType.WispRoad };
            var skip = new UpgradeCard { Rarity = Rarity.Rare, Title = FinMeta.Name(FinType.FaeSkip), Desc = FinMeta.Desc(FinType.FaeSkip), FinKind = FinType.FaeSkip };

            g.Choices = new System.Collections.Generic.List<UpgradeCard> { probe, wisp, skip };
            g.ChoiceGen++;
            g.State = GameState.LevelUp;
            await WaitFrames(150);   // let the slot-roll animation settle so the faces are actually drawn
            await Capture("00_cards_no_hover");

            var hud = g.Hud;
            if (hud == null) { _errors.Add("no Hud"); g.State = GameState.Playing; return; }

            // hover card 0 so hit-testing goes live, then aim at the first keyword it reports.
            // DebugMouse, not Input.WarpMouse — a scenario window isn't reliably focused, so a warp silently no-ops
            // and hit-testing quietly uses wherever the real cursor is (that is exactly how the first run failed).
            var c0 = hud.CardRect(0);
            hud.DebugMouse = c0.Position + c0.Size * 0.5f;
            await WaitFrames(6);
            var kr = hud.DebugKwRect;
            _warnings.Add($"first keyword rect on card 0: {kr}");
            if (kr.Size.X <= 0f)
            {
                _errors.Add("no keyword runs detected on a card whose text contains Frozen/Rooted/Living Bomb — the matcher isn't firing");
            }
            else
            {
                hud.DebugMouse = kr.Position + kr.Size * 0.5f;
                await WaitFrames(6);
                _warnings.Add($"hovered keyword: '{hud.DebugKwHovered}'");
                if (string.IsNullOrEmpty(hud.DebugKwHovered))
                    _errors.Add("cursor is inside a keyword's rect but nothing registered as hovered — the hit box is misaligned with the drawn text");
                await Capture("01_keyword_hover");
            }

            // a real authored description, hovered — proves the shipping strings work, not just the probe
            var c1 = hud.CardRect(1);
            hud.DebugMouse = c1.Position + c1.Size * 0.5f;
            await WaitFrames(6);
            var kr1 = hud.DebugKwRect;
            if (kr1.Size.X > 0f)
            {
                hud.DebugMouse = kr1.Position + kr1.Size * 0.5f;
                await WaitFrames(6);
                _warnings.Add($"wisp road keyword hovered: '{hud.DebugKwHovered}'");
                await Capture("02_real_desc_hover");
            }
            else _errors.Add("Wisp Road's authored description produced no keywords — it names Hasted, Warded and Wild Magic");

            // ---- (c) THE ELEMENT SEALS. Every sigil is hand-drawn vector work, so the only way to know one reads —
            // and that no two look alike at card size — is to put them on screen. Swept three at a time.
            var sheet = new[] {
                new[] { FinType.LunarNova, FinType.ArcaneBlast, FinType.SeedMine },
                new[] { FinType.IceSpike,  FinType.Rout,        FinType.Halo     },
                new[] { FinType.Fireball,  FinType.BloodNova,   FinType.WindSlice },
            };
            for (int s3 = 0; s3 < sheet.Length; s3++)
            {
                var page = new System.Collections.Generic.List<UpgradeCard>();
                foreach (var ft in sheet[s3])
                    page.Add(new UpgradeCard {
                        Rarity = Rarity.Epic, FinKind = ft,
                        Title = FinMeta.Name(ft),
                        Desc = $"{DamageTypes.Name(FinMeta.DType(ft))} element seal — {FinMeta.Desc(ft)}",
                    });
                g.Choices = page; g.ChoiceGen++;
                hud.DebugMouse = new Vector2(-1f, -1f);
                await WaitFrames(240);   // the slot-roll restarts on every ChoiceGen bump and locks L->R; 150 left card 3 mid-spin
                if (hud.RollBusy) _warnings.Add($"seal page {s3}: still rolling at capture time");
                await Capture($"0{3 + s3}_seals_{s3}");
            }

            hud.DebugMouse = new Vector2(-1f, -1f);   // hand the cursor back to the player
            g.State = GameState.Playing;
            await WaitFrames(4);
        }

        // THE UNWEAVING STONE (Respec.cs). The refund is the whole feature, so this scenario is built around making the
        // arithmetic falsifiable: it builds a kit with HAND-COMPUTED investment totals through the real accrual API
        // (EquipFinisher + UpgradeFin + MasterFin), then proves the stone hands back exactly that many levels — once,
        // and that the carved grooves, the on-screen rack and the warden's real CAPACITY are all the same number.
        // ================= respec_flow ===============================================================================
        // A LOOK, not a test. respec_stone proves the refund arithmetic, the slot bookkeeping, the arm/confirm gate and the
        // clock — all things that must never regress, and all things that make its captures useless for judging the
        // PERFORMANCE, because they are taken where the assertions need them rather than where the action is.
        // This does one thing: raise the stone, unweave ONE ability, and photograph the journey densely enough to see
        // whether the thread actually follows her up the rock.
        // `live` is the SAME performance with the harness's thumbs off it: real time, no PNG writes, no slow motion.
        // Writing a capture costs about a quarter-second of real time and dt here is real, so a captured run is a
        // flip-book — fine for picking a beat apart, useless for judging whether the thing has any punch. A human
        // watching needs the clock left alone.
        private async Task RespecFlowScenario(bool live = false)
        {
            var g = Game.I; var p = g.Player;
            async Task Shot(string name) { if (!live) await Capture(name); }
            p.DevSetFpArmsVisible(false);                       // the FP gloves sit exactly where the stone does

            p.EquipFinisher(FinType.Fireball, 6, 1f, Rarity.Epic);
            for (int i = 0; i < 4; i++) p.UpgradeFin(FinType.Fireball, 0);
            p.EquipFinisher(FinType.FireWall, 6, 1f, Rarity.Common);
            p.EquipFinisher(FinType.EmberFervor, 6, 1f, Rarity.Rare);
            p.EquipModifier(ModType.Meteor, 5.5f, Rarity.Legendary);
            p.EquipModifier(ModType.Eruption, 5.5f, Rarity.Common);
            await WaitFrames(2);

            var at = p.GlobalPosition + p.GlobalTransform.Basis.Z * -6f;
            g.SpawnRespecStone(at);
            await WaitFrames(30);                               // let her settle onto her seat
            var stone = g.RespecStone;
            var fwd = stone.GlobalPosition - p.GlobalPosition; fwd.Y = 0f; fwd = fwd.Normalized();

            // ONE camera for the whole run, so the strip reads as an animation instead of a set of unrelated angles.
            void Watch()
            {
                p.GlobalPosition = stone.GlobalPosition - fwd * (RespecShrine.HalfW + 3.2f)
                                 + Vector3.Up * (RespecShrine.StoneH * 0.34f);
                p.LookAtForTest(stone.GlobalPosition + Vector3.Up * (RespecShrine.StoneH * 0.62f));
            }
            Watch(); await WaitFrames(4);
            await Shot("00_spawned");

            g.OpenRespec(); await WaitFrames(6);
            await Shot("01_menu");
            g.DoRespec(0); await WaitFrames(4);                 // ARM: she sets off for that mark
            await Shot("02_armed");

            // Poll until she stops rather than counting frames — her speed is derived, so any fixed wait is correct at
            // exactly one size.
            for (int i = 0; i < 10 && !stone.DebugWeaverArrived; i++) { Watch(); await WaitFrames(10); }
            await Shot("03_at_the_mark");

            g.DoRespec(0);                                      // COMMIT: grab, carry, present, burst
            _warnings.Add($"committed - {stone.DebugWeaver}");

            // Log the STATE at every step of the carry. "the level-up shows before she snaps it" is a claim about
            // ordering, and ordering is the one thing a strip of screenshots cannot settle on its own.
            // EVERY WAIT BELOW COUNTS FRAMES, AND A FRAME IS NOT A UNIT OF TIME. With captures on, writing a PNG makes
            // a frame ~260ms and this loop spans most of the carry; with captures off a frame is ~7ms and the same
            // ten steps covered 0.6s of a 4s climb, so the live run fell out of every subsequent poll and reported
            // three failures that were purely the harness's own clock. Live waits on the EVENT, always.
            if (live) await WaitUntil(() => stone.DebugPresenting || stone.DebugCeremonyBurst, 4000);
            else
                for (int i = 0; i < 10; i++)
                {
                    Watch(); await WaitFrames(9);
                    await Shot($"04_{i:00}_carry");
                    _warnings.Add($"carry {i:00}: {g.State} · {stone.DebugCeremony}");
                }
            // SHE MUST ACTUALLY GET HOME. This scenario reported "passed" through several builds in which she never
            // climbed back to her seat at all — it LOGGED her position and asserted nothing, so the one requirement
            // the whole performance rests on could not fail. It can now.
            if (!stone.DebugWeaverAtSeat)
                _errors.Add($"the weaver never climbed back to her seat before the presentation: {stone.DebugCeremony}");

            // HER LEGS MUST BE UP WHILE SHE WORKS IT. Sampled across the presentation rather than once, because a
            // single probe can land in the trough between the bite's snaps and read zero on a correct build.
            float rearPeak = 0f; bool sawPresent = false;
            // 240 SINGLE FRAMES, not 40 doubles. At 40 this loop ran out of iterations roughly a second BEFORE the
            // pop and fell through anyway, so the "burst strip" below opened on the presentation and the first four
            // of its captures were of her still holding the thread. The exit must be the event, never the counter.
            for (int k = 0; k < (live ? 4000 : 240); k++)
            {
                if (stone.DebugPresenting) { sawPresent = true; rearPeak = Mathf.Max(rearPeak, stone.DebugWeaverRear); }
                // STOP AT THE POP, not at the end of the ceremony. The burst is the shortest and most expensive beat
                // in the whole performance and it was going completely unphotographed — this loop used to run
                // straight through it and the next capture was taken after the debris had already gone.
                if (stone.DebugCeremonyBurst || !stone.Unweaving) break;
                await WaitFrames(1);
            }
            if (!sawPresent) _errors.Add("the presentation beat never ran — she never raised and worked the thread");
            else if (rearPeak < 0.25f) _errors.Add($"her front legs never came up while she broke it (peak rear {rearPeak:0.00})");
            _warnings.Add($"presentation: seen {sawPresent} · peak front-leg raise {rearPeak:0.00}");

            // THE BURST STRIP, IN SLOW MOTION. Writing a PNG costs about a quarter-second of real time, and dt here is
            // real — so at TimeScale 1 a 0.85s burst is photographed THREE times and the pop at 0.10 is simply not in
            // any of them. Slowing the clock is the only way a capture-based harness can resolve a beat shorter than
            // its own shutter. 0.12 for the wind-up, the pop and the shock front; 0.5 for the tail, where the embers
            // are the only thing still moving and nothing needs frame-level resolution.
            int liveMax = 0; float spreadMax = 0f;
            const int BurstShots = 22, FastShots = 14;
            for (int k = 0; k < BurstShots; k++)
            {
                if (!live) Engine.TimeScale = k < FastShots ? 0.12f : 0.5f;
                Watch();
                await Shot($"05_{k:00}_burst");
                liveMax = Mathf.Max(liveMax, stone.DebugBurstAlive);
                spreadMax = Mathf.Max(spreadMax, stone.DebugBurstSpread);
                if (!live) _warnings.Add($"burst {k:00}: alive {stone.DebugBurstAlive} · spread {stone.DebugBurstSpread:0.00} glyphs · phaseT {stone.DebugCeremonyPhase:0.000}");
                // Live, this is just a watcher: one frame at a time so the camera keeps tracking and the burst plays
                // at the speed it will actually ship at.
                await WaitFrames(live ? 14 : 1);
            }
            // RESTORED UNCONDITIONALLY. A leaked TimeScale would slow every beat after this point and the run would
            // still report passed — it would just quietly stop being a test of the shipping speed of anything.
            Engine.TimeScale = 1f;
            // THE BURST HAS TO EXIST AND IT HAS TO TRAVEL. Counting alone would pass a build whose debris spawned
            // with a zero basis or a dead velocity and sat invisibly on top of the mark — which is the failure mode
            // this whole rework exists to replace, so it is the one the harness must be able to catch.
            if (liveMax <= 0) _errors.Add("nothing was thrown by the burst — no shards, no thread fragments, no embers");
            else if (spreadMax < 1.5f) _errors.Add($"the burst debris never travelled (furthest piece {spreadMax:0.00} glyph radii from the mark)");
            _warnings.Add($"burst debris: peak alive {liveMax} · furthest {spreadMax:0.00} glyph radii");

            await WaitUntil(() => !stone.Performing, 600);   // she must be DONE, not just the mark
            Watch(); await WaitFrames(4);
            await Shot("05_after_burst");
            _warnings.Add($"after the burst - state {g.State} - pending {g.DebugPendingLevels} - stone live {!stone.Used}");
            // AND THE MARK SHE PULLED IS GONE. Read off the node, so a burst that "completed" without actually
            // switching the sigil off cannot pass.
            if (!stone.DebugSlotHidden(0))
                _errors.Add("the sigil she unwove is still lit — the burst finished but never removed the mark");

            await WaitFrames(40);
            Watch(); await Shot("06_level_up");
            _warnings.Add($"level-up reached: state {g.State}");
            // Live only: hold on the aftermath instead of slamming the window shut the frame the level-up opens.
            if (live) { for (int k = 0; k < 45; k++) { Watch(); await WaitFrames(4); } }
        }


        // ================= respec_max ================================================================================
        // A FULL KIT, UNWOVEN BACK TO BACK, LIVE. Two things this is the only look at:
        //   1. the stone at its widest — 5 combo slots + 3 modifier slots is the cap (Coven Bond / Coven's Reach), so
        //      EIGHT grooves, which is the most the row will ever have to lay out and space;
        //   2. all eight in DIFFERENT damage types, so every sigil, thread colour and burst is a different element and
        //      any two that read the same on screen are a real problem rather than a coincidence of the test kit.
        // It is also the first thing that has ever performed more than ONE unweave on a single stone, which is what
        // turned up the chooser-row/groove mapping bug (see RespecShrine.GrooveFor).
        //
        // No captures: this is for watching. The clock is the point — the stone lives 60 seconds and the whole kit has
        // to go through it, so anything that slows a frame down (a PNG write) would change the thing being measured.

        // ================= ice_wall ==================================================================================
        // The ice is a LOOK, so this is framing and captures, not assertions. It exists because a shader that fails to
        // compile falls back to FLAT WHITE and a scenario still reports passed (shaders/CLAUDE.md) — so the log gets
        // grepped for SHADER ERROR and every frame gets opened.
        private async Task IceWallScenario()
        {
            var g = Game.I; var p = g.Player;
            p.DevSetFpArmsVisible(false);
            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(10);

            // RENDER SCALE PINNED TO 1.0. A reviewer spotted the giveaway that two iterations of shader tuning had
            // missed: the "blocky checker" they were seeing appeared on the WATER and the SHORELINE too, which no
            // ice shader touches. That is the 3D upscaler, not the material — and it means noise frequencies were
            // being tuned against an artifact that was never in the asset. A look bench must render natively.
            g.SetRenderScale(1f);
            g.SetUpscaleMode(0);
            await WaitFrames(4);

            // OFF THE WATER. The default spawn sits in a pond, and a reviewer read its LILY PADS as failed ice
            // gravel — flat dark hexagons at the wall's foot. Judging a material against scene dressing wastes a
            // whole review cycle, so the bench stands on dry ground.
            var basePos = g.DryRespecSpot(p.GlobalPosition + new Vector3(14f, 0f, 14f));
            basePos.Y = g.SurfaceHeight(basePos, 1e9f);
            p.GlobalPosition = basePos + Vector3.Up * 1.6f;
            var fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            var right = new Vector3(fwd.Z, 0f, -fwd.X);

            void Watch(Vector3 at, float back, float up, float lookUp)
            {
                p.GlobalPosition = at - fwd * back + Vector3.Up * up;
                p.LookAtForTest(at + Vector3.Up * lookUp);
            }

            // ---- the BARRIER (Frost Wall modifier) ----
            var wallAt = basePos + fwd * 9f;
            // TERRAIN MEASURED BEFORE THE WALL EXISTS. SurfaceHeight returns the highest surface INCLUDING decks, so
            // once the wall registers its own the call returns the wall's own top — an assertion comparing the two
            // afterwards is comparing the deck against itself and can never pass however correct the collider is.
            float terrainBefore = g.SurfaceHeight(wallAt, 1e9f);
            p.DevSpawnFrostWall(wallAt);
            await WaitFrames(6);
            Watch(wallAt, 7f, 2.0f, 1.4f); await WaitFrames(3);
            await Capture("00_barrier_rise");        // caught mid-heave

            // THE WALL MUST BE A REAL BARRIER, not a picture of one. Decks are what make it standable, solid to walk
            // into, and something bolts splat on (Bolt.cs walks Game.I.Decks) — so assert they exist and that the
            // standable top is actually up at the ice, not at ground level.
            int wallDecks = 0; float bestTop = 0f;
            foreach (var d in g.Decks)
            {
                if (new Vector2(d.Center.X - wallAt.X, d.Center.Z - wallAt.Z).Length() > 8f) continue;
                wallDecks++; bestTop = Mathf.Max(bestTop, d.TopY);
            }
            var tops = new System.Text.StringBuilder();
            foreach (var d in g.Decks)
            {
                if (new Vector2(d.Center.X - wallAt.X, d.Center.Z - wallAt.Z).Length() > 8f) continue;
                tops.Append($"[top {d.TopY:0.0} half {d.Half.X:0.0} solid {d.Solid}]");
            }
            _warnings.Add($"wall colliders: {wallDecks} decks · standable top {bestTop:0.0} · terrain before {terrainBefore:0.0} · rise {bestTop - terrainBefore:0.0}u {tops}");
            if (wallDecks < 3) _errors.Add($"the frost wall registered {wallDecks} decks — it is not solid and bolts will fly through it");
            if (bestTop < terrainBefore + 2f) _errors.Add($"the wall's standable top ({bestTop:0.0}) is barely above the terrain it grew from ({terrainBefore:0.0}) — nothing can stand on it");
            // …and that the player is actually blocked from occupying the wall's volume.
            // Standing ON it: with feet at the crest, the surface under you must be the wall, not the ground far below.
            float sh = g.SurfaceHeight(wallAt, bestTop + 0.5f);
            _warnings.Add($"standing check — surface under feet at the crest: {sh:0.0} (wall top {bestTop:0.0})");
            if (Mathf.Abs(sh - bestTop) > 0.6f) _errors.Add($"standing on the wall does not find it underfoot (got {sh:0.0}, wall top {bestTop:0.0}) — you would fall through");
            await WaitFrames(24);
            Watch(wallAt, 6f, 1.6f, 1.6f); await WaitFrames(3);
            await Capture("01_barrier_front");       // the silhouette + crest
            Watch(wallAt, 2.6f, 1.2f, 1.2f); await WaitFrames(3);
            await Capture("02_barrier_close");       // fracture planes, rime at the foot
            // from the side: the fresnel should make it MUCH denser edge-on than face-on
            p.GlobalPosition = wallAt + right * 7f + Vector3.Up * 1.6f;
            p.LookAtForTest(wallAt + Vector3.Up * 1.4f);
            await WaitFrames(3);
            await Capture("03_barrier_edge_on");
            // and from above, so the blocks read as separate shouldered chunks rather than one box
            p.GlobalPosition = wallAt + Vector3.Up * 9f - fwd * 3f;
            p.LookAtForTest(wallAt);
            await WaitFrames(3);
            await Capture("04_barrier_above");

            // ---- the SHATTER (the melt tail that used to be a one-frame delete) ----
            Watch(wallAt, 6f, 1.6f, 1.6f); await WaitFrames(3);
            p.DevShatterFrostWalls();
            for (int k = 0; k < 5; k++) { await WaitFrames(2); await Capture($"05_{k:00}_shatter"); }

            // ---- GLACIAL VISE (the clapping slabs) ----
            await WaitFrames(20);
            var viseAt = basePos + fwd * 10f;
            Watch(viseAt, 11f, 3.0f, 1.0f); await WaitFrames(3);
            p.SpawnFrostWalls(viseAt, fwd, right, 5.5f, DamageTypes.Col(DamageType.Frost));
            for (int k = 0; k < 6; k++) { await WaitFrames(3); await Capture($"06_{k:00}_vise"); }

            _warnings.Add("ice_wall: framing only — judge the captures, and grep godot.log for SHADER ERROR");
        }

        private async Task RespecMaxScenario()
        {
            var g = Game.I; var p = g.Player;
            p.DevSetFpArmsVisible(false);                       // the FP gloves sit exactly where the stone does
            g.NoSpawn = true; g.ClearEnemies();                 // nothing to look at but the stone
            p.Fin.Clear(); p.Mods.Clear();
            p.S.FinSlots = 5; p.S.ModSlots = 3;                 // the in-run caps, so the rock carves its widest row

            // EIGHT DISTINCT DAMAGE TYPES. Fae only exists as a finisher (no modifier maps to it), so it has to come
            // out of the combo half; everything else is picked to keep all eight apart. Equipping alone banks one
            // level, which is what makes each one refundable — a zero-refund ability never reaches a ceremony at all.
            p.EquipFinisher(FinType.Fireball, 6, 1f, Rarity.Epic);        // Ember
            p.EquipFinisher(FinType.IceSpike, 6, 1f, Rarity.Rare);        // Frost
            p.EquipFinisher(FinType.Halo, 6, 1f, Rarity.Common);          // Holy
            p.EquipFinisher(FinType.BloodNova, 6, 1f, Rarity.Rare);       // Blood
            p.EquipFinisher(FinType.FaeSkip, 6, 1f, Rarity.Epic);         // Fae
            p.EquipModifier(ModType.Moonbeam, 5f, Rarity.Rare);           // Lunar
            p.EquipModifier(ModType.ArcaneVortex, 5f, Rarity.Legendary);  // Arcane
            p.EquipModifier(ModType.Bramble, 5f, Rarity.Common);          // Nature
            await WaitFrames(4);
            _warnings.Add($"kit: {p.Fin.Count} combos + {p.Mods.Count} modifiers in {p.S.FinSlots}+{p.S.ModSlots} slots");

            var at = p.GlobalPosition + p.GlobalTransform.Basis.Z * -6f;
            g.SpawnRespecStone(at);
            await WaitFrames(30);
            var stone = g.RespecStone;
            var fwd = stone.GlobalPosition - p.GlobalPosition; fwd.Y = 0f; fwd = fwd.Normalized();
            // Further back than respec_flow: eight sigils is a much wider row than five and the outer pair fall off
            // the side of that framing entirely.
            void Watch()
            {
                p.GlobalPosition = stone.GlobalPosition - fwd * (RespecShrine.HalfW + 4.6f)
                                 + Vector3.Up * (RespecShrine.StoneH * 0.34f);
                p.LookAtForTest(stone.GlobalPosition + Vector3.Up * (RespecShrine.StoneH * 0.58f));
            }
            Watch();
            _warnings.Add($"grooves carved: {stone.DebugGrooveCount} · sigils lit: {stone.DebugLitCount}");
            if (stone.DebugLitCount != 8)
                _errors.Add($"the stone lit {stone.DebugLitCount} sigils for a kit of 8 — the row does not match the kit");
            // THREE SHOTS OF THE LIT ROW, and nothing else. Taken BEFORE any ceremony starts, so the PNG writes cannot
            // distort the thing this scenario exists to show; the point is to be able to answer "does the lunar mark
            // read as a crescent or as a white disc" from the artifact instead of from a colour theory. A simulation
            // of the shader said it should read fine, which means the simulation is missing something the engine does.
            await Capture("00_row_wide");
            var eye = p.GlobalPosition;
            p.GlobalPosition = stone.GlobalPosition - fwd * (RespecShrine.HalfW + 1.9f) + Vector3.Up * (RespecShrine.StoneH * 0.30f);
            p.LookAtForTest(stone.GlobalPosition + Vector3.Up * (RespecShrine.StoneH * 0.42f));
            await WaitFrames(3);
            await Capture("00_row_close");      // close enough that the filigree cannot be blamed on resolution
            p.GlobalPosition = eye; Watch(); await WaitFrames(3);
            await Capture("00_row_back");
            for (int k = 0; k < 30; k++) { Watch(); await WaitFrames(3); }   // a beat to see all eight before anything happens

            // BACK TO BACK. Row 0 every time: the chooser lists only what is still equipped, so the list compacts
            // under us and row 0 is always the next survivor. The GROOVE it maps to is not 0 after the first pass —
            // that is the whole point of GrooveFor.
            int done = 0;
            for (int n = 0; n < 8; n++)
            {
                if (stone.Used) { _warnings.Add($"the stone expired with {8 - n} abilities still woven"); break; }
                g.OpenRespec(); await WaitFrames(5);
                // THE CHOOSER AT FULL WIDTH, once. Nothing had ever photographed this screen at the slot caps — it was
                // built and reviewed against five rows, and every layout fault in it only appears when the rack has to
                // shrink to fit. One capture on the first pass; the rest of the run stays clean.
                if (n == 0) { await Capture("01_chooser_8"); }
                g.DoRespec(0);                                  // ARM: the thread lights and she sets off for that mark
                if (n == 0) { await WaitFrames(4); await Capture("02_armed_8"); }
                // SHE HAS TO GET THERE FIRST. Committing five frames after arming — which is what this did — means she
                // is still sitting on her seat when the ceremony starts, so there is no walk down, no grab and no
                // carry back: GoHome arrives instantly and the thread is straight from the first frame. Seven of the
                // eight unweaves in the previous run were that, which is why the carry "never went taut" on screen —
                // there was no carry. Wait for the arrival, exactly as respec_flow does.
                // WAIT FOR HER TO SET OFF FIRST. She still reports Arrived from the PREVIOUS ceremony's GoHome for the
                // first frames after the walk order, so polling `while (!Arrived)` falls straight through and the
                // commit lands while she is barely off her seat — measured as taut never dropping below 0.59, i.e.
                // she had covered about 40% of the descent. Two phases: leaves, then arrives.
                for (int w = 0; w < 40 && stone.DebugWeaverArrived; w++) await WaitFrames(2);
                for (int w = 0; w < 90 && !stone.DebugWeaverArrived; w++) await WaitFrames(4);
                await WaitFrames(4);
                g.DoRespec(0);                                  // COMMIT
                if (!stone.Unweaving && !stone.WeaverBusy)
                { _errors.Add($"unweave {n}: the commit did not start a ceremony (fins {p.Fin.Count} mods {p.Mods.Count})"); break; }
                // THE THREAD MUST TIGHTEN AS SHE CLIMBS. Sampled all the way through the carry, because "it goes taut"
                // is a claim about the END of the climb and a single reading cannot distinguish a line that tightened
                // from one that was always slack.
                float tautMin = 2f, tautMax = 0f;
                while (stone.Performing)
                {
                    float t = stone.DebugThreadTaut;
                    if (t >= 0f) { tautMin = Mathf.Min(tautMin, t); tautMax = Mathf.Max(tautMax, t); }
                    await WaitFrames(2);
                }
                done++;
                _warnings.Add($"unweave {n}: {stone.Life:0.0}s left · {p.Fin.Count} combos + {p.Mods.Count} mods remain · lit {stone.DebugLitCount} · thread taut {tautMin:0.00}→{tautMax:0.00}");
                // BOTH ENDS OF THE ARC. A peak alone passes a thread that was straight the whole way; the beat is the
                // TRAVEL from slack to tight, so a run where it never sagged is just as wrong as one where it never
                // pulled — and the previous build passed on exactly that.
                if (tautMax < 0.80f)
                    _errors.Add($"unweave {n}: the carried thread never went taut (peak {tautMax:0.00} of 1.0) — it reached the top still sagging");
                else if (tautMin > 0.45f)
                    _errors.Add($"unweave {n}: the thread was never slack (min {tautMin:0.00}) — there was no carry to tighten, so the beat did not happen");
                await WaitFrames(10);
                g.DebugClearLevelUp();                          // straight back to the stone; the picks are respec_stone's job
                await WaitFrames(5);
            }

            // THE WHOLE KIT, OR AN HONEST ACCOUNT OF WHY NOT. Running out of clock is a legitimate result and must be
            // reported as one — it is a tuning answer about the 60s window, not a harness failure.
            _warnings.Add($"unwove {done}/8 · {stone.Life:0.0}s left on the stone · {p.Fin.Count} combos + {p.Mods.Count} mods still equipped");
            if (done < 8 && !stone.Used)
                _errors.Add($"only {done} of 8 unwove and the stone was still live — something stopped the loop that was not the clock");
            for (int k = 0; k < 40; k++) { Watch(); await WaitFrames(4); }
        }

        private async Task RespecStoneScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(20);

            p.Fin.Clear(); p.Mods.Clear();
            // A NON-DEFAULT capacity on purpose. Base is 2/1, and the old 3/2 was exactly the size of the kit below — so
            // every index coincided with an owned ability and nothing here could catch a rack (or a rock) that draws one
            // frame per ABILITY. 4 combo + 3 modifier slots against 3 fins + 2 mods leaves one EMPTY slot in each row,
            // and a stone hard-coded to 3 or 5 grooves now fails instead of sailing through.
            p.S.FinSlots = 4; p.S.ModSlots = 3;

            // ---- (a) build a kit whose refund totals are known by hand -------------------------------------------
            // Everything goes in through the SHIPPING api, so if the accrual path or the cap changes, this breaks here
            // rather than silently disagreeing with what the player actually paid.
            p.EquipFinisher(FinType.Fireball, 6, 1f, Rarity.Epic);
            for (int i = 0; i < 4; i++) p.UpgradeFin(FinType.Fireball, 0);     // stat0 -> 4 (at the cap)
            for (int i = 0; i < 2; i++) p.UpgradeFin(FinType.Fireball, 1);     // stat1 -> 2
            p.UpgradeFin(FinType.Fireball, 3);                                 // evo0  -> 1
            p.MasterFin(FinType.Fireball, 1); p.MasterFin(FinType.Fireball, 1); p.MasterFin(FinType.Fireball, 1);
            const int ExpectFireball = 1 + (4 + 2 + 0) + (1 + 0) + 3;          // = 11

            p.EquipFinisher(FinType.FireWall, 6, 1f, Rarity.Common);           // untouched — the floor case
            const int ExpectFireWall = 1;

            p.EquipFinisher(FinType.EmberFervor, 6, 1f, Rarity.Rare);
            for (int i = 0; i < 3; i++) p.UpgradeFin(FinType.EmberFervor, i);  // one into each stat path
            for (int i = 0; i < 2; i++) { p.UpgradeFin(FinType.EmberFervor, 3); p.UpgradeFin(FinType.EmberFervor, 4); }
            const int ExpectFervor = 1 + 3 + 4;                                // = 8

            p.EquipModifier(ModType.Meteor, 5f, Rarity.Legendary);
            for (int path = 0; path < 5; path++) for (int i = 0; i < 6; i++) p.UpgradeMod(ModType.Meteor, path);  // over-push: must CLAMP at 4
            p.MasterMod(ModType.Meteor, 1); p.MasterMod(ModType.Meteor, 1);
            const int ExpectMeteor = 1 + 12 + 8 + 2;                           // = 23 (proves the cap held)

            p.EquipModifier(ModType.Eruption, 3f, Rarity.Uncommon);
            p.UpgradeMod(ModType.Eruption, 1);
            const int ExpectEruption = 1 + 1;                                  // = 2

            int[] want = { ExpectFireball, ExpectFireWall, ExpectFervor, ExpectMeteor, ExpectEruption };
            var got = new int[5];
            for (int i = 0; i < p.Fin.Count && i < 3; i++) got[i] = Player.Invested(p.Fin[i]);
            for (int i = 0; i < p.Mods.Count && i < 2; i++) got[3 + i] = Player.Invested(p.Mods[i]);
            _warnings.Add($"invested: fireball {got[0]} · firewall {got[1]} · fervor {got[2]} · meteor {got[3]} · eruption {got[4]}");
            string[] nm = { "Fireball", "Fire Wall", "Ember Fervor", "Meteor", "Eruption" };
            for (int i = 0; i < 5; i++)
                if (got[i] != want[i]) _errors.Add($"{nm[i]}: refund would be {got[i]} levels, but {want[i]} were actually spent on it");
            if (p.Fin.Count != 3 || p.Mods.Count != 2) { _errors.Add($"kit did not build ({p.Fin.Count} fins / {p.Mods.Count} mods)"); return; }

            // ---- (b) the stone in the world ---------------------------------------------------------------------
            p.DevSetFpArmsVisible(false);   // the gloves sit dead centre over the subject in FP and hid the stone entirely
            var fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            var stoneAt = p.GlobalPosition + fwd * 5f;
            g.SpawnRespecStone(stoneAt);
            await WaitFrames(80);   // it HEAVES out of the ground over 1.10s — capture it standing, not mid-rise
            var stone = g.RespecStone;
            if (stone == null || !GodotObject.IsInstanceValid(stone)) { _errors.Add("no stone spawned"); return; }

            // FRAME THE SUBJECT. The shot named "stone_in_world" used to be taken from wherever the player happened to
            // be standing and looking, and the last run produced a frame of pond, reeds and lily pads with NO STONE IN
            // IT AT ALL — an artifact that cannot answer the only question it exists to ask. Both establishing shots
            // now aim at the crown from a stated distance, so "can this be spotted?" is actually evidenced.
            // 17u first: this is the distance read (does a 1.3u rock in autumn scatter announce itself?).
            var afar = stone.GlobalPosition - fwd * 17f;
            afar.Y = g.SurfaceHeight(afar, afar.Y) + 1.2f;
            p.GlobalPosition = afar;
            p.LookAtForTest(stone.GlobalPosition + Vector3.Up * (RespecShrine.StoneH * 0.6f));
            await WaitFrames(30);
            await Capture("00a_stone_at_distance");
            // …then the approach, at ~9u, which is where the silhouette, the hat and the rising motes have to sell it.
            var near = stone.GlobalPosition - fwd * 9f;
            near.Y = g.SurfaceHeight(near, near.Y) + 1.2f;
            p.GlobalPosition = near;
            p.LookAtForTest(stone.GlobalPosition + Vector3.Up * (RespecShrine.StoneH * 0.55f));
            await WaitFrames(30);
            await Capture("00_stone_in_world");

            // THE GROOVES. Carved at _Ready from the capacity Game hands over BEFORE AddChild, so this is the assertion
            // that stops the rock, the rack and the kit ever disagreeing: 4 combo + 3 modifier slots = SEVEN grooves.
            _warnings.Add($"grooves={stone.DebugGrooveCount} · RespecSlots={g.RespecSlots} (fin {g.RespecFinRows} + mod {g.RespecModRows}) · capacity {p.S.FinSlots}/{p.S.ModSlots}");
            // The ROCK and the CHOOSER deliberately count different things now, so they get separate assertions.
            // The rock carves one groove per SLOT (4+3=7) because an empty slot needs somewhere to be empty; the
            // chooser lists only EQUIPPED abilities (3+2=5) because an empty slot is not something you can unweave.
            // Asserting they are equal - which is what this did - now fails on a correct build.
            int cap = p.S.FinSlots + p.S.ModSlots, equipped = p.Fin.Count + p.Mods.Count;
            if (stone.DebugGrooveCount != cap) _errors.Add($"the stone carved {stone.DebugGrooveCount} grooves for a {p.S.FinSlots}+{p.S.ModSlots} capacity");
            if (g.RespecSlots != equipped) _errors.Add($"{g.RespecSlots} chooser rows for {equipped} equipped abilities");

            // The carved face up close: three lit combo grooves + one dark empty one, two lit modifier studs + one dark.
            // That contrast IS the lesson the stone teaches without text, so it gets its own framed shot.
            // Aimed at the BAND, not at the rock's middle. The carved run sits a little under the boulder's waist now
            // (it had to drop clear of the hat's shadow and of where the weaver stands), so a shot framed on 0.7*StoneH
            // photographs the blank shoulder above it.
            p.GlobalPosition = stone.GlobalPosition - fwd * (RespecShrine.HalfW + 2.2f);   // clear of the rock, not inside it
            p.LookAtForTest(stone.GlobalPosition + Vector3.Up * (RespecShrine.StoneH * 0.44f));
            await WaitFrames(30);
            await Capture("00b_grooves_front");

            // THE WEAVER, WITH THE MENU CLOSED. The rejected build reported `spider=Reach` in result.json while she
            // was placed INSIDE the boulder, and the only frames that could have shown her had the respec rack drawn
            // across the rock. So: force the beat with no UI up, assert she is VISIBLE and standing proud of the
            // shell (radius > 1 on the ideal ellipsoid), and photograph it.
            stone.DebugForce(SpiderState.Reach);
            // CLOSE, and aimed at the perch — not at the rock's middle. She stands on the front panel a little under
            // the crown; framing the whole boulder from 2.2u made her ~15px and every reviewer said so.
            p.GlobalPosition = stone.GlobalPosition - fwd * (RespecShrine.HalfW + 1.5f);   // clear of the rock, not inside it
            p.LookAtForTest(stone.GlobalPosition + Vector3.Up * (RespecShrine.StoneH * 0.72f));
            await WaitFrames(20);
            float sr = stone.DebugSpiderRadius();
            _warnings.Add($"weaver forced to Reach: visible={stone.DebugSpiderVisible} shellRadius={sr:0.00} (>1 = outside the body)");
            if (RespecShrine.ShowSpider && !stone.DebugSpiderVisible) _errors.Add("the weaver is not visible in the Reach beat - the character the whole feature is built around never appears");
            if (sr >= 0f && sr < 1.02f) _errors.Add($"the weaver sits at shell radius {sr:0.00} - she is inside the boulder, which is why no capture ever showed her");
            await Capture("00c_weaver_on_stone");
            stone.DebugForce(SpiderState.Hidden);
            stone.DropHat();   // DebugForce only ever LIFTS — leave the stone idle again or every later shot is a lifted hat
            await WaitFrames(10);

            // ---- THE DESCENT, WHICH NOTHING IN THIS RUN COULD SEE ------------------------------------------------
            // Four rejections in a row happened with a capture set in which the walk was never once framed: every
            // shot of her moving was taken from ~1.5-2.4u aimed BELOW the stone's middle (so the rack would ride
            // high), which puts the crown and most of the face above the top of the frame — one of them showed leg
            // tips only. The walk is the feature, so it gets its own beat with NO MENU UP, the whole stone in frame,
            // and four captures across the crawl: crown, turn, mid-face, at the mark.
            var side = new Vector3(-fwd.Z, 0f, fwd.X);                  // the stone's own left, for the belly shot
            var head = stone.GlobalPosition - fwd * 8f;
            head.Y = g.SurfaceHeight(head, head.Y) + RespecShrine.StoneH * 0.45f;
            p.GlobalPosition = head;
            p.LookAtForTest(stone.GlobalPosition + Vector3.Up * (RespecShrine.StoneH * 0.55f));
            await WaitFrames(40);   // the stone eases its carved face round to whoever is reading it — let it land first
            _warnings.Add($"weaver at rest: pos={stone.DebugWeaverPos} up={stone.DebugWeaverNormal} · {stone.DebugWeaver}");
            if (stone.DebugWeaverOn && Mathf.Abs(stone.DebugWeaverFootResidual) > 0.02f)
                _errors.Add($"seated: her claws are {Mathf.Abs(stone.DebugWeaverFootResidual):0.000}u {(stone.DebugWeaverFootResidual < 0f ? "BURIED IN" : "OFF")} the rock — the residual is SIGNED, and these two need opposite fixes");
            if (stone.DebugWeaverOn && stone.DebugWeaverExtension > 0.95f)
                _errors.Add($"the weaver stands at {stone.DebugWeaverExtension:0.00} of her own leg reach — every leg is a straight spoke, which means her foot targets are past what the rig can reach");
            await Capture("00e_weaver_crown");

            stone.DebugWeaverWalk(0);   // send her to slot 0's mark, menu closed, whole stone in frame
            _warnings.Add($"weaver walk to slot 0: {stone.DebugWeaver}");
            await WaitFrames(22);  await Capture("00f_weaver_turn");      // ~0.37s: she should be round and starting down
            await WaitFrames(24);  await Capture("00g_weaver_face");      // ~0.77s: mid-face, belly to the stone
            // SIDE-ON, and captured immediately: this is the only angle that can show a gap between her belly and the
            // rock, and the stone re-aims its face at whoever is near it at 3.5rad/s — so four frames after the
            // teleport it has barely moved (~0.07rad) and the descent is still square to the camera.
            var flank = stone.GlobalPosition + side * 8f;
            flank.Y = g.SurfaceHeight(flank, flank.Y) + RespecShrine.StoneH * 0.45f;
            p.GlobalPosition = flank;
            p.LookAtForTest(stone.GlobalPosition + Vector3.Up * (RespecShrine.StoneH * 0.55f));
            await WaitFrames(4);
            await Capture("00h_weaver_side");
            p.GlobalPosition = head;
            p.LookAtForTest(stone.GlobalPosition + Vector3.Up * (RespecShrine.StoneH * 0.55f));
            if (!await WaitUntil(() => stone.DebugWeaverArrived, 180))
                _errors.Add($"the weaver never reached the mark: {stone.DebugWeaver}");
            await WaitFrames(4);
            await Capture("00i_weaver_at_mark");
            _warnings.Add($"weaver at the mark: pos={stone.DebugWeaverPos} · {stone.DebugWeaver}");
            if (stone.DebugWeaverOn && Mathf.Abs(stone.DebugWeaverFootResidual) > 0.02f)
                _errors.Add($"at the mark: her claws are {Mathf.Abs(stone.DebugWeaverFootResidual):0.000}u {(stone.DebugWeaverFootResidual < 0f ? "BURIED IN" : "OFF")} the rock");
            if (stone.DebugWeaverOn && stone.DebugWeaverExtension > 0.95f)
                _errors.Add($"at the mark the weaver is at {stone.DebugWeaverExtension:0.00} of leg reach — the stance is clamped straight");
            stone.DebugWeaverHome();
            await WaitFrames(90);   // back to her seat, so the real ceremony below still has a walk to perform

            // THE MINIMAP PIN, from far enough away that it is not sitting under the player arrow. This is the ONLY thing
            // that leads an ally to the stone in co-op, and 60s is not long enough to go hunting — so it gets its own shot.
            var far = stone.GlobalPosition - fwd * 52f;
            far.Y = g.SurfaceHeight(far, far.Y) + 1.2f;
            p.GlobalPosition = far;
            await WaitFrames(60);
            _warnings.Add($"minimap check at {p.GlobalPosition.DistanceTo(stone.GlobalPosition):0}u · stone life {stone.Life:0}s");
            await Capture("00d_minimap_pin");
            p.GlobalPosition = stone.GlobalPosition - fwd * (RespecShrine.HalfW + 2.4f);   // clear of the rock, not inside it
            await WaitFrames(30);

            // Close to inside the 3.5u interact reach. The prompt is the ONLY thing in the world that tells the player
            // this exists, so it is worth asserting rather than assuming.
            p.GlobalPosition = stone.GlobalPosition - fwd * (RespecShrine.HalfW + 2.4f);   // clear of the rock, not inside it
            await WaitFrames(30);
            _warnings.Add($"hold-E prompt at the stone: '{g.HoldEPrompt}'");
            if (!g.HoldEPrompt.Contains("Unweaving"))
                _errors.Add($"standing at the stone offers '{g.HoldEPrompt}' — the respec is unreachable from the world");

            // ---- (c) THE CLOCK MUST HOLD WHILE YOU DECIDE -------------------------------------------------------
            // In co-op the fight rolls on around a menuing witch, so a naive timer would tick the offer out from under
            // her mid-decision. Open the menu, sit in it, and prove Life did not move.
            // Aim LOW so the boulder rides high in the frame: the rack now starts at 37.5% of screen height and the
            // window above it is where the carved face and the weaver have to be judged from.
            p.LookAtForTest(stone.GlobalPosition - Vector3.Up * 0.35f);
            g.OpenRespec();
            await WaitFrames(5);
            if (g.State != GameState.Respec) { _errors.Add($"OpenRespec left the game in {g.State}"); return; }
            float lifeIn = stone.Life;
            await WaitFrames(90);
            float lifeOut = stone.Life;
            _warnings.Add($"clock across 90 frames in the menu: {lifeIn:0.00}s -> {lifeOut:0.00}s");
            if (lifeIn - lifeOut > 0.05f) _errors.Add($"the stone lost {lifeIn - lifeOut:0.00}s while the player was deciding — the offer expires mid-menu");

            // THE SPIDER. 0.30s hat lift + 0.55 peek + 0.75 descend, so by now she is on the face. If she never comes out
            // the stone unweaves by itself and the entire character of the feature is decoration.
            _warnings.Add($"spider after emerge: state={stone.DebugSpiderState} hatLifted={stone.HatLifted} visible={stone.DebugSpiderVisible} shellRadius={stone.DebugSpiderRadius():0.00}");
            // Gated on the hat actually existing. It is switched off while the crown is reserved for the spider,
            // and an assertion about a part that is deliberately absent is a false failure, not a caught regression.
            if (RespecShrine.ShowHat && !stone.HatLifted) _errors.Add("the hat never lifted — nothing lives under it");
            if (stone.DebugSpiderState == "Hidden") _errors.Add("the spider never emerged — nothing performs the unweaving");
            if (RespecShrine.ShowSpider && !stone.DebugSpiderVisible) _errors.Add("the spider is in a beat but not visible — nothing performs the unweaving on screen");
            await Capture("01_respec_menu");

            // ---- (d) the EMPTY slot, then the arm -> confirm gate ------------------------------------------------
            // Slot 5 is PAST the end of the chooser (3 fins + 2 mods = 5 rows, indices 0-4). It used to be slot 3,
            // which was the free combo slot back when the chooser drew a frame per capacity slot - but the chooser
            // lists equipped abilities only now, so slot 3 is a real modifier and arming it is correct.
            g.DoRespec(5);
            await WaitFrames(4);
            if (g.RespecArmed >= 0) _errors.Add($"an out-of-range slot armed (RespecArmed={g.RespecArmed}) — the confirm would dissolve nothing");
            if (p.Fin.Count != 3 || p.Mods.Count != 2) _errors.Add("pressing an empty slot changed the kit");
            await Capture("01b_empty_slot");

            g.DoRespec(0);   // FIRST press on slot 0: arms only
            await WaitFrames(8);
            if (g.RespecArmed != 0) _errors.Add("the first press did not arm the slot");
            if (p.Fin.Count != 3) _errors.Add("the FIRST press dissolved the spell — a stray click would delete a build");
            _warnings.Add($"armed slot 0 · spider={stone.DebugSpiderState}");
            await Capture("02_armed_confirm");

            // pressing a DIFFERENT slot must move the arm, never commit the one you were looking at
            g.DoRespec(2);
            await WaitFrames(4);
            if (g.RespecArmed != 2) _errors.Add("arming moved to a second slot but RespecArmed did not follow");
            if (p.Fin.Count != 3) _errors.Add("re-aiming at another slot committed a dissolve");
            g.DoRespec(0);
            await WaitFrames(4);

            // ---- (e) the commit, the ceremony, and EXACTLY ONE payment -------------------------------------------
            int pendBefore = g.DebugPendingLevels;
            bool hadBind = p.Fin[0].Bind != Key.None;
            g.DoRespec(0);   // SECOND press on slot 0: commits
            await WaitFrames(10);
            int paid = g.DebugPendingLevels - pendBefore;   // banked at the CUT, not at the hand-off
            _warnings.Add($"dissolve Fireball: pending levels {pendBefore} -> {g.DebugPendingLevels} (+{paid}) · fins now {p.Fin.Count} · state {g.State} · ceremony {g.RespecCeremony:0.00}s");
            if (paid != ExpectFireball) _errors.Add($"refunded {paid} levels for an ability that cost {ExpectFireball} — the player is being short-changed or paid twice");
            if (p.Fin.Exists(f => f.Type == FinType.Fireball)) _errors.Add("Fireball survived the dissolve");
            if (p.Fin.Count != 2) _errors.Add($"{p.Fin.Count} finishers left after dissolving one of three");
            // INVERTED, deliberately. The stone is a sixty-second WINDOW now, not one shot: it must still be live
            // after a commit so the warden can unweave again, and it may only go dead when the clock runs out. The
            // old assertion demanded the opposite and would fail every correct build.
            if (stone.Used) _errors.Add("the stone went dead after ONE unweave — it is a 60s window and must stay usable until the clock expires");
            if (g.RespecCeremony <= 0f) _errors.Add("the commit skipped the unweaving ceremony — the menu never got out of the spider's way");
            if (g.State != GameState.Respec) _errors.Add($"the ceremony left the game in {g.State} — the level-up stole the beat it was supposed to pay for");

            // EXACTLY ONCE. Replayed presses during the ceremony must not reach a second Dissolve — neither the slot that
            // was just emptied nor a different one.
            g.DoRespec(0); g.DoRespec(2); g.DoRespec(-1);
            await WaitFrames(4);
            if (g.DebugPendingLevels - pendBefore != ExpectFireball) _errors.Add("a press DURING the ceremony paid a second refund");
            if (p.Fin.Count != 2) _errors.Add("a press during the ceremony dissolved a second ability");

            // Three beats, not one. The rejected build released the first strands at 0.20s and everything else at
            // 0.42s, so the INTACT woven thread — the thing being pulled — was never on screen in any frame. It is
            // now held to 0.62 / 0.96, and each of the three beats gets its own capture so none of them can go
            // unproven again.
            _warnings.Add($"weaver through the ceremony: {stone.DebugWeaver}");
            // FRAME THE SIGIL ROW, not the plinth. These three shots are the only evidence of the shake-and-burst,
            // and they were aimed low enough that the marks sat off the top edge — the effect could not be judged
            // from the very captures that exist to judge it. Stand back and look at the row's own height.
            p.GlobalPosition = stone.GlobalPosition - fwd * (RespecShrine.HalfW + 3.4f) + Vector3.Up * (RespecShrine.StoneH * 0.30f);
            p.LookAtForTest(stone.GlobalPosition + Vector3.Up * (RespecShrine.StoneH * 0.58f));
            await WaitFrames(8);  await Capture("02b_ceremony");      // ~0.37s: the thread is WHOLE and under tension
            await WaitFrames(26); await Capture("02c_unravel");       // ~0.80s: parted at the mark, strands springing apart
            await WaitFrames(30); await Capture("02d_motes_home");    // ~1.30s: mark untied and dark, levels flying home
            // Poll the clock rather than counting frames — a hard-coded wait is what broke this assertion when the
            // ceremony was added, and it would break again the moment RespecCeremonyTime is retuned.
            if (!await WaitUntil(() => g.RespecCeremony <= 0f, 300))
                _errors.Add("the ceremony never ended — the refund's level-up would never open and the levels would sit unspendable");
            await WaitFrames(4);
            if (g.State != GameState.LevelUp) _errors.Add($"the refund did not open the level-up — landed in {g.State}, so the picks would be invisible");
            if (!g.RespecEchoOn) _errors.Add("the level-up never says what was unwoven or which slot opened — the picks arrive as an unexplained windfall");
            if (g.RespecRefund != ExpectFireball) _errors.Add($"the hand-off ribbon claims {g.RespecRefund} levels, not the {ExpectFireball} actually paid");
            if (g.DebugPendingLevels - pendBefore != ExpectFireball) _errors.Add("the ceremony's tail paid the refund a SECOND time");
            // The level-up reels spin on every ChoiceGen bump and lock left-to-right; capturing at 10 frames caught three
            // BLANK cards and proved nothing about what the refund actually offers.
            await WaitFrames(250);
            if (g.Hud != null && g.Hud.RollBusy) _warnings.Add("refund roll still spinning at capture time");
            int titled = 0;
            if (g.Choices != null) foreach (var ch in g.Choices) if (ch != null && !string.IsNullOrEmpty(ch.Title)) titled++;
            _warnings.Add($"refund hand: {titled}/{g.Choices?.Count ?? 0} cards have a title");
            if (titled < 3) _errors.Add($"only {titled} of the refund's cards resolved — the refunded picks would show blank faces");
            await Capture("03_refund_levelup");

            // the freed slot has to be REACHABLE again, or the refund buys nothing
            if (p.FinisherFull) _errors.Add("the slot did not free — new spell cards stay tapered out and the refund is dead levels");
            p.EquipFinisher(FinType.Volley, 6, 1f, Rarity.Common);
            var fresh = p.Fin.Find(f => f.Type == FinType.Volley);
            if (fresh == null) _errors.Add("could not equip into the freed slot");
            else if (hadBind && fresh.Bind == Key.None) _errors.Add("the freed bind key was not recycled — the new spell has no key to fire it");
            else _warnings.Add($"freed slot re-armed: Volley bound to {fresh.Bind}");

            g.State = GameState.Playing;
            await WaitFrames(4);

            // ---- (f) single use, then the clock ------------------------------------------------------------------
            await WaitFrames(40);
            // The stone is a WINDOW, not one shot — it is SUPPOSED to keep offering after a commit. What must not
            // happen is it offering after the CLOCK runs out, which the expiry block below already checks.

            g.SpawnRespecStone(p.GlobalPosition + fwd * 2.4f);
            await WaitFrames(20);
            var s2 = g.RespecStone;
            if (s2 == null || !GodotObject.IsInstanceValid(s2)) { _errors.Add("second stone did not spawn"); return; }
            if (s2.Life < RespecShrine.Lifetime - 1f) _errors.Add($"a fresh stone started at {s2.Life:0.0}s instead of {RespecShrine.Lifetime:0}s");
            s2.Life = 0.4f;                       // fast-forward the last moments rather than idling 60s of real time
            await WaitFrames(20);
            await Capture("04_stone_expiring");
            await WaitFrames(80);
            _warnings.Add($"after expiry: Used={s2.Used} · valid={GodotObject.IsInstanceValid(s2)}");
            if (!s2.Used) _errors.Add("the stone outlived its clock — the one-minute window never closes");
            await WaitFrames(30);
            if (g.HoldEPrompt.Contains("Unweaving")) _errors.Add("an EXPIRED stone still offers a respec");
        }

        // THE UNWEAVING STONE — the LOOK. Where `respec_stone` above proves the refund arithmetic, this one is a visual
        // bench for the rock itself. There is no authored mesh any more (the plum-purple boulder with the hat welded into
        // it is gone), so there is nothing left to dump an AABB for — the boulder, the hat rig, the grooves and the spider
        // are all built in code, and what needs checking is whether they READ. It raises the same shrine at THREE
        // capacities so the carved face can be judged across its whole 3..8 range, then walks one stone through
        // idle → spider → armed thread → unravel → dead groove.
        private async Task UnweavingStoneShowcase()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            p.DevSetFpArmsVisible(false);   // clean plate — no FP gloves over the subject
            await WaitFrames(20);

            var fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            var at = p.GlobalPosition + fwd * 4.0f;
            var lookAt = at + Vector3.Up * (RespecShrine.StoneH * 0.72f);
            // The stone is waist-high, so every shot is framed from an EYE at 1.55u looking slightly DOWN at it. Judged
            // from a tp3 camera it will look knee-high next to the 4.8u puppet, and that is not a reason to re-inflate it.
            Vector3 EyeSpot(float d) { var c = at - fwd * d; c.Y = g.SurfaceHeight(c, 1e9f) + 1.55f; return c; }

            // ---- (a) the groove layout across its whole range ----------------------------------------------------
            // 2+1 is the base warden, 3+2 the meta-tree one, 5+3 both Coven legendaries. A face that reads elegantly at
            // three and turns into a cramped smear at eight fails HERE, before anyone ever meets it in a run.
            p.Fin.Clear(); p.Mods.Clear();   // the rows are Max(capacity, count) — a starting kit bigger than 2/1 would carve extra grooves and fail (a) for the wrong reason
            (int fin, int mod)[] caps = { (2, 1), (3, 2), (5, 3) };
            foreach (var (fin, mod) in caps)
            {
                p.S.FinSlots = fin; p.S.ModSlots = mod;
                g.SpawnRespecStone(at);
                await WaitFrames(80);   // the 1.10s heave out of the ground, plus slack
                var s = g.RespecStone;
                if (s == null || !GodotObject.IsInstanceValid(s)) { _errors.Add($"no stone spawned for a {fin}+{mod} warden"); return; }
                if (s.DebugGrooveCount != fin + mod) _errors.Add($"a {fin}+{mod} warden got {s.DebugGrooveCount} grooves — the carve is hard-coded");
                p.GlobalPosition = EyeSpot(2.1f); p.LookAtForTest(lookAt);
                await WaitFrames(20);
                await Capture($"00_grooves_{fin + mod}");
            }

            // ---- (b) a real kit, so the grooves light in their own damage-type colours ----------------------------
            // Three schools on purpose (ember / frost / lunar): the grooves are a window into the KIT, and three grooves
            // in three different colours next to two dark empty ones is the whole readout in one frame.
            p.S.FinSlots = 5; p.S.ModSlots = 3;   // eight grooves — the worst case is also the best test
            p.EquipFinisher(FinType.Fireball, 6, 1f, Rarity.Epic);
            p.EquipFinisher(FinType.IceSpike, 6, 1f, Rarity.Rare);
            p.EquipFinisher(FinType.LunarNova, 6, 1f, Rarity.Common);
            p.EquipModifier(ModType.FrostNova, 4f, Rarity.Uncommon);
            p.EquipModifier(ModType.Moonbeam, 4f, Rarity.Rare);
            for (int i = 0; i < 3; i++) p.UpgradeFin(FinType.Fireball, i);   // something worth refunding, so the plate isn't a "1"

            g.SpawnRespecStone(at);
            await WaitFrames(80);
            var stone = g.RespecStone;
            if (stone == null || !GodotObject.IsInstanceValid(stone)) { _errors.Add("no stone spawned for the ceremony pass"); return; }
            if (stone.DebugGrooveCount != 8) _errors.Add($"{stone.DebugGrooveCount} grooves for a 5+3 warden — the carve does not reach the ceiling");
            p.GlobalPosition = EyeSpot(2.2f); p.LookAtForTest(lookAt);
            await WaitFrames(30);
            await Capture("01_idle_near");   // three lit grooves, five dark ones, motes rising, hat crooked

            // The idle ambience is charm, not information: past 22u it must switch ITSELF off, because the stone stands
            // for 60s in the middle of a live fight and the game is fill-rate bound at 4K.
            p.GlobalPosition = EyeSpot(34f); p.LookAtForTest(at + Vector3.Up * 0.9f);
            await WaitFrames(30);
            await Capture("02_idle_far");
            p.GlobalPosition = EyeSpot(2.2f); p.LookAtForTest(lookAt);
            await WaitFrames(20);

            g.OpenRespec();
            await WaitFrames(115);   // 0.30 hat lift + 0.55 peek + 0.75 descend, plus slack
            _warnings.Add($"spider after emerge: state={stone.DebugSpiderState} hatLifted={stone.HatLifted}");
            // Gated on the hat actually existing. It is switched off while the crown is reserved for the spider,
            // and an assertion about a part that is deliberately absent is a false failure, not a caught regression.
            if (RespecShrine.ShowHat && !stone.HatLifted) _errors.Add("the hat never lifted — nothing lives under it");
            await Capture("03_spider_out");

            g.DoRespec(0);   // ARM slot 0: the thread leaves THAT groove in Fireball's own colour and runs through the spider
            await WaitFrames(30);
            _warnings.Add($"armed: RespecArmed={g.RespecArmed} spider={stone.DebugSpiderState}");
            await Capture("04_thread_armed");

            g.DoRespec(0);   // COMMIT
            await WaitFrames(4);
            if (!stone.Unravelling) _errors.Add("the commit did not start the ceremony on the stone — nothing unweaves in the world");
            await WaitFrames(23); await Capture("05_unravel");      // ~0.45s: thread parted at the rune end, sigil coming apart
            await WaitFrames(40); await Capture("06_motes_dead_groove");   // ~1.1s: motes inbound, groove 0 dark and UNTIED beside seven tied ones
            // 1200 frames, not 300. This is a HANG GUARD, not a schedule: the ceremony is event-driven end to end and
            // its length is derived from the weaver's leg length and Froude cadence, so no frame count is ever "the
            // right" one — walk down, 0.45s grab, the full climb home, 1.0s present, 0.85s burst runs to about 380
            // frames on its own. At 300 this asserted that a healthy performance had failed, and it had been sitting
            // one small change away from doing so all along. Budget for the worst case and let the EVENT end the wait.
            if (!await WaitUntil(() => g.RespecCeremony <= 0f, 1200)) _errors.Add("the ceremony never ended");
            await WaitFrames(4);
            _warnings.Add($"after the ceremony: state={g.State} echo={g.RespecEchoOn} refund={g.RespecRefund} stoneValid={GodotObject.IsInstanceValid(stone)}");
            g.State = GameState.Playing;
            await WaitFrames(4);
        }

        private async Task GrimoireScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(20);

            p.Level = 14;
            p.EquipUlt(Player.UltKind.MeteorDescent);
            p.UltTier = 2; p.UltCharge = 0.65f; p.ModMeteorDesc = true;   // Ember's ult + its legendary mod

            p.EquipFinisher(FinType.Fireball, 3, 1f, Rarity.Epic);
            p.EquipFinisher(FinType.EmberFervor, 4, 1f, Rarity.Rare);
            p.EquipModifier(ModType.Meteor, 1f, Rarity.Legendary);
            p.EquipModifier(ModType.Sunder, 1f, Rarity.Uncommon);
            p.AddMinor(MinorType.MoonMote); p.AddMinor(MinorType.MoonMote);
            p.AddMinor(MinorType.ArcaneDart);

            // mixed ranks, including one path deliberately MAXED so the "no more offers" end-state is visible
            int[,] want = { { 4, 2, 0, 1, 0 }, { 1, 0, 3, 0, 0 } };
            for (int path = 0; path < 5; path++)
            {
                for (int k = 0; k < want[0, path]; k++) p.UpgradeMod(ModType.Meteor, path);
                for (int k = 0; k < want[1, path]; k++) p.UpgradeFin(FinType.Fireball, path);
            }
            await WaitFrames(10);

            _warnings.Add($"witch={RunStats.WitchName(p.WitchIndex)} ult={Hud.UltName(p.Ult)} T{p.UltTier + 1} " +
                          $"fins={p.Fin.Count} mods={p.Mods.Count} minors={p.Minors.Count}");
            _warnings.Add($"Meteor ranks: {p.ModUpg(ModType.Meteor, 0)}/{p.ModUpg(ModType.Meteor, 1)}/{p.ModUpg(ModType.Meteor, 2)}" +
                          $" evo {p.ModUpg(ModType.Meteor, 3)}/{p.ModUpg(ModType.Meteor, 4)}");
            if (p.ModUpg(ModType.Meteor, 0) != 4) _errors.Add("the maxed path didn't take — the sheet can't be showing a real tree");
            bool umod = Hud.UltModInfo(p, out string umodName);
            _warnings.Add($"ult legendary mod: {umodName} = {umod}");
            if (!umod) _errors.Add("the ult's legendary mod flag didn't read back — UltModInfo is mapped wrong for this ult");

            g.State = GameState.Stats;
            await WaitFrames(12);
            await Capture("00_grimoire");
            g.State = GameState.Playing;
            await WaitFrames(4);

            // ---- STRESS: every slot full, every path maxed, mastery stacked. This is the layout's worst case — each
            // ability costs 6 lines, so a full board is roughly double the mid-run sheet above. Overflow off the bottom
            // of the screen is the failure this is looking for.
            p.S.FinSlots = 4; p.S.ModSlots = 3;
            p.EquipFinisher(FinType.SeedMine, 1, 1f, Rarity.Legendary);
            p.EquipFinisher(FinType.Updraft, 2, 1f, Rarity.Epic);
            p.EquipModifier(ModType.Eruption, 1f, Rarity.Legendary);
            foreach (var f in p.Fin)
            {
                if (!AbilityUpg.IsFin(f.Type)) continue;
                for (int path = 0; path < 5; path++) for (int k = 0; k < Player.UpgCap; k++) p.UpgradeFin(f.Type, path);
                p.MasterFin(f.Type, 3);
            }
            foreach (var m in p.Mods)
            {
                if (!AbilityUpg.IsMod(m.Type)) continue;
                for (int path = 0; path < 5; path++) for (int k = 0; k < Player.UpgCap; k++) p.UpgradeMod(m.Type, path);
                p.MasterMod(m.Type, 5);
            }
            foreach (MinorType mt in System.Enum.GetValues<MinorType>()) { p.AddMinor(mt); p.AddMinor(mt); }
            await WaitFrames(6);

            _warnings.Add($"STRESS fins={p.Fin.Count}/{p.S.FinSlots} mods={p.Mods.Count}/{p.S.ModSlots} minors={p.Minors.Count}");
            int maxedF = 0, maxedM = 0;
            foreach (var f in p.Fin) if (p.FinMaxed(f.Type)) maxedF++;
            foreach (var m in p.Mods) if (p.ModMaxed(m.Type)) maxedM++;
            _warnings.Add($"maxed: {maxedF} finishers, {maxedM} modifiers · mastery now offered for each");
            if (maxedF == 0 || maxedM == 0) _errors.Add("nothing reached the max cap — the mastery offer can never appear");

            // the payoff check: a maxed ability must still have offers, and they must be MASTERY ones
            var pool = UpgradePool.DebugAbilityOffers(p);
            int mastery = 0; foreach (var t in pool) if (t.Contains("Mastery")) mastery++;
            _warnings.Add($"ability offers for a fully-maxed build: {pool.Count} (of which mastery: {mastery})");
            if (mastery == 0) _errors.Add("a fully-maxed build offers NO mastery cards — the ability pool is dead again");

            g.State = GameState.Stats;
            await WaitFrames(12);
            await Capture("01_grimoire_stress");
            g.State = GameState.Playing;
            await WaitFrames(4);

            // ---- (MASTERY PROOF) does a mastery stack actually reach the SPELL, or does it just sit in the data? ----
            // Volley's bolt count is literally `5 + SVal(1) + Evo[0]`, so counting the bolts it spawns is an exact,
            // unarguable integer read of whether Mastery made it through the formula.
            Game.I.ClearEnemies();
            await WaitFrames(4);

            p.S.FinSlots = 5;
            p.EquipFinisher(FinType.Volley, 5, 1f, Rarity.Common);   // fresh: every path 0, mastery 0
            await WaitFrames(4);

            // Bolt keeps no static registry, so count them as live children of Game.
            int Bolts() { int n = 0; foreach (var ch in Game.I.GetChildren()) if (ch is Bolt bb && GodotObject.IsInstanceValid(bb)) n++; return n; }
            void ClearBolts() { foreach (var ch in Game.I.GetChildren()) if (ch is Bolt bb && GodotObject.IsInstanceValid(bb)) bb.QueueFree(); }

            ClearBolts(); await WaitFrames(3);
            if (!p.DebugFireFinisher(FinType.Volley)) { _errors.Add("Volley didn't equip — the mastery proof can't run"); return; }
            await WaitFrames(2);
            int before = Bolts();
            ClearBolts(); await WaitFrames(3);

            p.MasterFin(FinType.Volley, 3);   // exactly what a Legendary mastery card grants
            if (p.FinMastery(FinType.Volley) != 3) _errors.Add($"mastery didn't store: {p.FinMastery(FinType.Volley)}");
            p.DebugFireFinisher(FinType.Volley);
            await WaitFrames(2);
            int after = Bolts();
            ClearBolts();

            _warnings.Add($"MASTERY PROOF — Volley bolts: {before} at mastery 0 → {after} at mastery 3 (expect +3)");
            if (after != before + 3)
                _errors.Add($"mastery did NOT reach the spell: {before} → {after}, expected {before + 3}. SVal is not feeding the formula.");
        }

        private async Task PinHold(Enemy e, Vector3 pos, int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                if (e != null && GodotObject.IsInstanceValid(e)) e.GlobalPosition = new Vector3(pos.X, e.GlobalPosition.Y, pos.Z);
                await NextFrame(); _frame++;
            }
        }

        // A lineup of enemy types + affixes/elite to verify the affix aura, elite ring, name labels, other-type models and size
        // scaling all still work with the goblin model in. Inspect the capture + the per-actor state JSON.
        private async Task EnemyAffixShowcase()
        {
            var p = Game.I?.Player; if (p == null) { _errors.Add("no Player"); return; }
            Game.I.NoSpawn = true; Game.I.ClearEnemies();
            await WaitFrames(20);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            Vector3 right = p.GlobalTransform.Basis.X; right.Y = 0f; right = right.Normalized();
            Vector3 c = p.GlobalPosition + fwd * 13f;
            Game.I.SpawnEnemyForTest("shade", c - right * 8f);           // plain goblin
            Game.I.SpawnEnemyForTest("shade", c - right * 4f, 1);        // affix 1 (shielded)
            Game.I.SpawnEnemyForTest("shade", c, 3);                     // affix 3 (vampiric)
            Game.I.SpawnEnemyForTest("shade", c + right * 4f, 0, true);  // elite
            Game.I.SpawnEnemyForTest("brute", c + right * 8f);           // orc (its own model, unchanged)
            Game.I.SpawnEnemyForTest("archer", c + right * 11f);         // archer (Goblin kind + bow overlay)
            await WaitFrames(70);
            await Capture("00_lineup");
        }

        // Lineup the authored Meshy props/structures in front of the player (uniform preview height, grounded) to eyeball look.
        private async Task PropPreview()
        {
            var p = Game.I?.Player; if (p == null) { _errors.Add("no Player"); return; }
            Game.I.NoSpawn = true; Game.I.ClearEnemies();
            await WaitFrames(20);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            // (name, preview height) — exercises the REAL PropGlb pipeline (baked-normalised mesh + prop_instanced shader + tint)
            (string name, float h)[] props = { ("leaf_a", 0.6f), ("leaf_b", 0.6f), ("leaf_c", 0.6f), ("leafpile_a", 1.2f), ("leafpile_b", 1.0f) };
            foreach (var lf in new[] { "leaf_a", "leaf_b", "leaf_c" })   // (LAYFLAT CHECK) a flat leaf must have its THINNEST axis vertical (Y) — else it stands on edge
            {
                var sz = PropGlb.GetMesh(lf).GetAabb().Size;
                bool flat = sz.Y <= sz.X && sz.Y <= sz.Z;
                _warnings.Add($"LEAF {lf} aabb=({sz.X:0.00},{sz.Y:0.00},{sz.Z:0.00}) thinAxis={(flat ? "Y (flat ✓)" : "NOT Y — stands on edge!")}");
                if (!flat) _errors.Add($"{lf} does not lie flat: thinnest axis is not vertical (aabb {sz.X:0.00},{sz.Y:0.00},{sz.Z:0.00})");
            }
            for (int i = 0; i < props.Length; i++)   // clean centered close-up of each, one at a time
            {
                var m = PropGlb.Instance(props[i].name, props[i].h, seed: 12345 + i);
                Game.I.AddChild(m);
                Vector3 pos = p.GlobalPosition + fwd * (5.0f + props[i].h * 1.7f);   // step back proportional to height so it frames whole
                pos.Y = Game.I.SurfaceHeight(pos, 1e9f);
                m.GlobalPosition = pos;
                await WaitFrames(6);
                await Capture($"{i:00}_{props[i].name}");
                m.QueueFree();
                await WaitFrames(2);
            }
        }

        // Scatter a representative Grove patch IN-WORLD (real placement path: instanced mushroom/fern/reeds + flower/pumpkin
        // nodes + ruin & staircase) a few metres ahead, then capture. This validates the shipping scatter — including the
        // MultiMesh instanced path — not a hand-placed lineup.
        private async Task GroveShowcase()
        {
            var p = Game.I?.Player; if (p == null) { _errors.Add("no Player"); return; }
            Game.I.NoSpawn = true; Game.I.ClearEnemies();
            await WaitFrames(30);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            Vector3 center = p.GlobalPosition + fwd * 11f;
            center.Y = Game.I.SurfaceHeight(center, 1e9f);
            Game.I.DebugGrovePatch(center);
            await WaitFrames(12);                 // let the MultiMesh flush + a frame render
            await Capture("00_patch");
            await WaitFrames(30);                 // settle (any node tweens / particles)
            await Capture("01_settled");
            // (WIND GUST) force several downwind leaf gusts in front of the camera so the tumbling-leaf color reads (should be warm autumn, not white)
            for (int i = 0; i < 5; i++) { Game.I.SpawnWindGust(center); await WaitFrames(3); }
            await WaitFrames(8);  await Capture("02_windgust");
            await WaitFrames(14); await Capture("03_windgust_mid");
        }

        // NERFER shrine: the reworked single-shrine loop. Verifies (a) the top-left HUD toll line + hold-E prompt, (b) the
        // escalating soul cost, (c) the Summoning's stand-in-the-circle gate — the countdown MUST freeze when you walk out and
        // resume when you walk back in (the bug being fixed), and (d) that a SPENT shrine drops off the minimap.
        private async Task NerfShrineScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(40);

            // --- toll escalation is pure arithmetic; assert it before touching the world ---
            g.DebugPlaceNerfer(NerfKind.Sanctuary, p.GlobalPosition + new Vector3(0, 0, 6f), 0);
            int c0 = g.NerferCostEach;
            g.DebugPlaceNerfer(NerfKind.Sanctuary, p.GlobalPosition + new Vector3(0, 0, 6f), 1);
            int c1 = g.NerferCostEach;
            g.DebugPlaceNerfer(NerfKind.Sanctuary, p.GlobalPosition + new Vector3(0, 0, 6f), 2);
            int c2 = g.NerferCostEach;
            _warnings.Add($"TOLL/warden: use0={c0} use1={c1} use2={c2} (expect 100/200/400)");
            if (c0 != 100 || c1 != 200 || c2 != 400) _errors.Add($"soul toll doesn't double: {c0}/{c1}/{c2}");

            // lift the fog wide (map pins are fog-gated) and park one foe far away so the boot INTERMISSION overlay stops
            // painting over the middle of the frame — we need that band clear to judge the Summoning timer.
            g.DebugRevealAround(p.GlobalPosition, 260f);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            var farFoe = p.GlobalPosition + fwd * 420f; farFoe.Y = g.SurfaceHeight(farFoe, 1e9f);
            g.SpawnEnemyForTest("shade", farFoe);

            // --- (1) a DORMANT Summoner shrine ahead: read the whole thing, its minimap pin, and the top-left toll line ---
            // NOTE: DebugPlaceNerfer drops the shrine on a RAW point (only Y is grounded) — it may land in water here. Real
            // placement goes through SpreadPointInWorld; the wet framing is a harness artifact, not a placement bug.
            Vector3 spot = p.GlobalPosition + fwd * 12f;
            var sh = g.DebugPlaceNerfer(NerfKind.Summoner, spot, 0);
            g.Souls = 100;
            await WaitFrames(40);
            await Capture("00_shrine_view");

            // step into interaction reach (NerfShrine.Radius) so the hold-E prompt + soul price show
            Vector3 near = sh.GlobalPosition - fwd * 3f;
            p.GlobalPosition = new Vector3(near.X, g.SurfaceHeight(near, 1e9f) + 0.2f, near.Z);
            await WaitFrames(20);
            await Capture("01_dormant_prompt");
            _warnings.Add($"DORMANT: hud='{g.NerferHudLine()}' state={sh.State} souls={g.Souls} cost={g.NerferCostEach} holdE={g.HoldEActive} prompt='{g.HoldEPrompt}'");
            if (!g.HoldEActive) _errors.Add("in reach of a dormant shrine but no hold-E action offered");

            // --- (2) pay the toll → the Summoning begins; stand IN the circle and let it tick ---
            g.DebugPayNerfer();
            await WaitFrames(20);
            float tA = g.SummonerTimeLeft; bool heldA = g.SummonerHeld;
            await WaitFrames(60);                     // ~1s inside the ward
            float tB = g.SummonerTimeLeft;
            await Capture("02_inside_ticking");
            _warnings.Add($"INSIDE: state={sh.State} held={heldA}->{g.SummonerHeld} t {tA:0.00}->{tB:0.00} (must DROP)");
            if (sh.State != 1) _errors.Add($"paying the toll didn't start the Summoning (state={sh.State})");
            if (!g.SummonerHeld) _errors.Add("standing in the circle but SummonerHeld=false");
            if (tB >= tA - 0.4f) _errors.Add($"countdown didn't run while held ({tA:0.00}->{tB:0.00})");

            // --- (3) THE FIX: back well outside the ward (still facing it) → the countdown must FREEZE ---
            Vector3 far = sh.GlobalPosition - fwd * (NerfShrine.WardRadius + 20f);
            p.GlobalPosition = new Vector3(far.X, g.SurfaceHeight(far, 1e9f) + 0.2f, far.Z);
            await WaitFrames(20);
            float tC = g.SummonerTimeLeft;
            await WaitFrames(90);                     // ~1.5s stood well outside
            float tD = g.SummonerTimeLeft;
            await Capture("03_outside_frozen");
            _warnings.Add($"OUTSIDE: held={g.SummonerHeld} t {tC:0.00}->{tD:0.00} (must be FROZEN)");
            if (g.SummonerHeld) _errors.Add("outside the ward but SummonerHeld=true");
            if (Mathf.Abs(tD - tC) > 0.05f) _errors.Add($"BUG: countdown kept running with nobody in the circle ({tC:0.00}->{tD:0.00})");

            // --- (4) walk back in → it resumes ---
            Vector3 back = sh.GlobalPosition - fwd * 6f;
            p.GlobalPosition = new Vector3(back.X, g.SurfaceHeight(back, 1e9f) + 0.2f, back.Z);
            await WaitFrames(20);
            float tE = g.SummonerTimeLeft;
            await WaitFrames(60);
            float tF = g.SummonerTimeLeft;
            await Capture("04_back_inside_resumed");
            _warnings.Add($"RESUME: held={g.SummonerHeld} t {tE:0.00}->{tF:0.00} (must DROP again)");
            if (tF >= tE - 0.4f) _errors.Add($"countdown didn't resume after re-entering ({tE:0.00}->{tF:0.00})");

            // --- (5) a SPENT (armed) shrine: HUD flips to "spent" and its minimap pin is gone ---
            sh.SetState(2);
            Vector3 away = sh.GlobalPosition - fwd * 26f;
            p.GlobalPosition = new Vector3(away.X, g.SurfaceHeight(away, 1e9f) + 0.2f, away.Z);
            await WaitFrames(24);
            await Capture("05_spent_no_minimap_pin");
            _warnings.Add($"SPENT: state={sh.State} hud='{g.NerferHudLine()}' uses={g.NerferUses}");

            // --- (6) minimap gale-pad clamping: pads must NOT ring the rim any more ---
            _warnings.Add($"GALEPADS in world={g.GalePads.Count} (rim should be clear of pad ticks in every capture)");
        }

        // CRIMSON RITE (Sacrifice nerfer payoff): stand up a real boss fight, light the blood sigil(s), watch the pentagram
        // draw itself over the boss, then verify the detonation's rules — every non-boss foe dies (INCLUDING the special
        // Taker), the boss and the miniboss SURVIVE, and spawns stall for 20s/warden.
        // DIVINE HIDDEN ROUTES. The Archon reach ring was previously only ever rendered inside the CRIMSON scenario,
        // where her blood aura draws a ring in the same place and overlapped it in every capture — the look could not
        // be judged at all. This puts it on the witch it belongs to, on ground with nothing else painted on it.
        //
        // The GATING still cannot be tested here: the real condition needs a live MP peer to be DOWNED, which a solo
        // run cannot produce, so the ring is forced on via DebugForceReachRing. Geometry and colour only.
        private async Task DivineRoutesScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            if (p.WitchIndex != 1) { _errors.Add($"expected Divine (1), got witch {p.WitchIndex}"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            p.GodMode = true;
            await WaitFrames(40);
            g.DebugClearLevelUp();
            p.ToggleThirdPersonPlay();
            await WaitFrames(20);

            var fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();

            // ---- ARCHON reach ring ----
            p.Archon = true; p.Interventions = 1;
            await Capture("00_no_ring_nobody_down");   // route on, nobody down: there must be NOTHING on the ground
            p.DebugForceReachRing = true;
            await WaitFrames(45);
            p.LookAtForTest(p.GlobalPosition + fwd * 16f - Vector3.Up * 6f);   // pitch down so the whole disc is in frame
            await WaitFrames(6);
            await Capture("01_archon_reach_ring");
            _warnings.Add($"ARCHON ring: reach={Player.ArchonReach:0}u, forced on (solo cannot down an ally)");
            p.DebugForceReachRing = false;
            await WaitFrames(90);
            await Capture("02_archon_ring_gone");

            // ---- SUN CLERIC chip + the great mote at 30 Combo ----
            g.DebugClearLevelUp();
            p.LookAtForTest(p.GlobalPosition + fwd * 14f + Vector3.Up * 1.2f);
            var mark = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 9f);
            await WaitFrames(25);
            p.LookAtForTest(mark.GlobalPosition + Vector3.Up * 1.2f);
            p.SunCleric = true;
            p.Combo = 0; p.DebugResetComboRoutes();
            await WaitFrames(3);
            p.DebugAddCombo(18);
            await WaitFrames(2);
            var meters = new System.Collections.Generic.List<(string name, float frac, DamageType col, int count)>();
            p.RouteMeters(meters);
            float f = -1f; foreach (var m in meters) if (m.name == "SUNMOTE") f = m.frac;
            await Capture("03_sunmote_chip");
            _warnings.Add($"SUNMOTE chip at combo {p.Combo}: frac={f:0.00}");
            if (f < 0f) _errors.Add("the SUNMOTE chip did not appear with Sun Cleric unlocked");
            float mh0 = mark.Hp;
            p.DebugAddCombo(15);   // crosses 30
            await WaitFrames(8);
            await Capture("04_great_mote");
            _warnings.Add($"SUN CLERIC: combo={p.Combo} foeHp {mh0:0.0} -> {mark.Hp:0.0}");
            if (mark.Hp >= mh0 - 0.01f) _errors.Add("crossing 30 Combo fired no great mote");

            p.Archon = false; p.SunCleric = false;
            g.ClearEnemies(); await WaitFrames(10);
        }

        // VERDANT HIDDEN ROUTES. All three were stat bundles that near-duplicated a visible keystone; they are
        // mechanics now, and each one lives on the GROVE rather than on her, which is what makes it worth asserting:
        // the plating is per-ent and rolled, the damage share needs a live ent in reach, and the needler is a spawn
        // mix. None of that is observable from her own stat block.
        private async Task VerdantRoutesScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            if (p.WitchIndex != 3) { _errors.Add($"expected Verdant (3), got witch {p.WitchIndex}"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            p.GodMode = true;
            await WaitFrames(40);
            g.DebugClearLevelUp();
            // STAY IN FIRST PERSON. Every tell this scenario judges is world-space and sits on the ENTS � in tp3 the
            // witch is a large translucent green body parked directly between the camera and the grove, and two
            // reframings could not get the thorn barbs into a countable state past her. FP has no body to occlude.
            await WaitFrames(20);
            var fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();

            // ---- (1) GROVEKEEPER: every ent rises plated, 1-3, rolled ----
            p.Grovekeeper = true;
            foreach (var t in p.Ents.ToArray()) if (t != null && GodotObject.IsInstanceValid(t)) t.QueueFree();
            p.Ents.Clear();
            await WaitFrames(10);
            for (int i = 0; i < 6; i++) { p.DebugSummonEnt(); await WaitFrames(3); }
            await WaitFrames(30);
            int plated = 0, bad = 0, lo = 99, hi = 0;
            foreach (var t in p.Ents.ToArray())
            {
                if (t == null || !GodotObject.IsInstanceValid(t)) continue;
                if (t.ThornArmor >= 1 && t.ThornArmor <= 3) plated++; else bad++;
                lo = Mathf.Min(lo, t.ThornArmor); hi = Mathf.Max(hi, t.ThornArmor);
            }
            _warnings.Add($"GROVEKEEPER: {plated} ents plated in 1-3 ({bad} outside the range), roll spread {lo}..{hi}");
            if (plated == 0) _errors.Add("Grovekeeper is on but no ent came up plated");
            if (bad > 0) _errors.Add($"{bad} ents rolled thorn plating outside 1-3");
            // LINE THEM UP TO THE SIDE. In tp3 the camera sits behind the witch, and she is a large translucent green
            // figure � a capture aimed "at an ent" put her body squarely between the lens and the thing being judged,
            // so the barbs could not be counted at all. Three ents abreast, offset off her shoulder, is judgeable.
            var right3 = fwd.Rotated(Vector3.Up, Mathf.Pi * 0.5f);
            var stash0 = p.GlobalPosition + fwd * 300f;
            var row = new System.Collections.Generic.List<Thornling>();
            foreach (var t in p.Ents.ToArray()) if (t != null && GodotObject.IsInstanceValid(t)) row.Add(t);
            for (int i = 0; i < row.Count; i++)
                row[i].GlobalPosition = i < 3 ? p.GlobalPosition + fwd * 5f + right3 * ((i - 1) * 2.2f) : stash0;
            await WaitFrames(8);
            p.LookAtForTest(p.GlobalPosition + fwd * 5f + Vector3.Up * 1.9f);
            await WaitFrames(8);
            string rowPlate = ""; for (int i = 0; i < Mathf.Min(3, row.Count); i++) rowPlate += row[i].ThornArmor + " ";
            _warnings.Add($"GROVEKEEPER row on camera (left?right): {rowPlate}");
            await Capture("00_ent_thorn_pips");

            // a plated ent must EAT a hit outright — HP untouched, one charge spent, and the burst hurts what is near
            var victim = p.Ents.Count > 0 ? p.Ents[0] : null;
            if (victim != null && GodotObject.IsInstanceValid(victim))
            {
                // ISOLATE THE VICTIM. The witness foe has to survive long enough to be measured, and eight other
                // plated ents will happily beat it to death first � an earlier run read the burst against a corpse
                // (`foe hp -8.4 -> -8.4`) and called the route broken. Park the rest of the grove far away.
                var stash = p.GlobalPosition + fwd * 300f;
                foreach (var t in p.Ents.ToArray())
                    if (t != null && GodotObject.IsInstanceValid(t) && t != victim) t.GlobalPosition = stash;
                victim.GlobalPosition = p.GlobalPosition + fwd * 6f;
                await WaitFrames(10);
                // The witness stands OUTSIDE the ent's melee contact reach (~3.9u) but well inside the thorn burst, so
                // the two cannot trade blows while the measurement is being set up � the foe was otherwise spending
                // the ent's plating for us and the assertion read `charges 0->0`.
                var foe = g.SpawnEnemyForTest("brute", victim.GlobalPosition + fwd * 4.2f);
                await WaitFrames(12);
                if (foe != null) foe.Root(60f);
                float fhp0 = foe != null ? foe.Hp : 0f;
                if (foe == null || foe.Dead || fhp0 <= 0f) _errors.Add("the thorn-burst witness foe died before it could be measured");
                victim.ThornArmor = 2;   // pin the plating: the ROLL is asserted above, this measures what BREAKING one does
                int plate0 = victim.ThornArmor; float ehp0 = victim.Hp;
                victim.Hurt(victim.MaxHp * 0.5f);
                await WaitFrames(4);
                _warnings.Add($"GROVEKEEPER plate: charges {plate0}->{victim.ThornArmor}, ent hp {ehp0:0.0}->{victim.Hp:0.0}, foe hp {fhp0:0.0}->{(foe != null ? foe.Hp : 0f):0.0}");
                if (victim.ThornArmor != plate0 - 1) _errors.Add("a plated ent taking a hit did not spend exactly one thorn charge");
                if (victim.Hp < ehp0 - 0.01f) _errors.Add("the thorn charge did not absorb the hit — the ent lost HP through its plating");
                if (foe != null && foe.Hp >= fhp0 - 0.01f) _errors.Add("the thorn charge broke without bursting (nearby foe took nothing)");
                await Capture("01_thorn_burst");
                g.ClearEnemies(); await WaitFrames(10);
            }
            p.Grovekeeper = false;

            // ---- (2) ANCIENT WARDEN: the grove eats its cut, and NEVER makes her worse off ----
            p.AncientWarden = true;
            var near = p.Ents.Count > 0 ? p.Ents[0] : null;
            if (near != null && GodotObject.IsInstanceValid(near))
            {
                near.ThornArmor = 0;   // plating would eat the share instead of taking it as damage
                near.GlobalPosition = p.GlobalPosition + fwd * 3f;
                await WaitFrames(6);
                float ehp0 = near.Hp;
                float left = p.EntShare(100f);
                await WaitFrames(3);
                float taken = ehp0 - near.Hp;
                _warnings.Add($"ANCIENT WARDEN: 100 dmg -> she takes {left:0.0}, ent takes {taken:0.0} (share {Player.WardenShare:0.00})");
                if (Mathf.Abs(left - 70f) > 0.5f) _errors.Add($"the warden share left {left:0.0} of a 100 blow, expected 70");
                if (Mathf.Abs(taken - 30f) > 0.5f) _errors.Add($"the ent absorbed {taken:0.0} of a 100 blow, expected 30");
                await Capture("02_warden_tether");
            }
            else _errors.Add("no ent survived to test the Ancient Warden share");
            // …and with the whole grove out of reach she takes the FULL blow rather than a reduced one
            foreach (var t in p.Ents.ToArray()) if (t != null && GodotObject.IsInstanceValid(t)) t.GlobalPosition = p.GlobalPosition + fwd * 400f;
            await WaitFrames(6);
            float alone = p.EntShare(100f);
            _warnings.Add($"ANCIENT WARDEN with no ent in reach: she takes {alone:0.0} of 100");
            if (Mathf.Abs(alone - 100f) > 0.01f) _errors.Add($"with no ent in reach the warden share still altered the blow ({alone:0.0} of 100)");
            p.AncientWarden = false;

            // ---- (3) WORLDTREE: one ent in three is a needler, and it shoots from range ----
            foreach (var t in p.Ents.ToArray()) if (t != null && GodotObject.IsInstanceValid(t)) t.QueueFree();
            p.Ents.Clear(); p.EntsSpawned = 0;
            p.Worldtree = true;
            await WaitFrames(10);
            for (int i = 0; i < 9; i++) { p.DebugSummonEnt(); await WaitFrames(3); }
            await WaitFrames(25);
            int needlers = 0, total = 0;
            foreach (var t in p.Ents.ToArray()) { if (t == null || !GodotObject.IsInstanceValid(t)) continue; total++; if (t.Needler) needlers++; }
            _warnings.Add($"WORLDTREE: {needlers} needlers of {total} ents (1 in 3 expected)");
            if (needlers == 0) _errors.Add("Worldtree is on but no ent spawned as a needler");
            if (needlers == total && total > 1) _errors.Add("EVERY ent spawned as a needler — the 1-in-3 mix is broken");

            // a needler must actually reach out and hit something it is standing well away from
            var nd = p.Ents.Find(t => t != null && GodotObject.IsInstanceValid(t) && t.Needler);
            if (nd != null)
            {
                var mark = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 26f);
                await WaitFrames(15);
                if (mark != null)
                {
                    mark.Root(60f);   // hold it still so the shot is the only thing that can change its HP
                    nd.GlobalPosition = mark.GlobalPosition - fwd * 16f;   // inside NeedleRange, far outside melee Reach
                    float sep = nd.GlobalPosition.DistanceTo(mark.GlobalPosition);
                    float h0 = mark.Hp;
                    await WaitFrames(150);
                    float sepEnd = nd.GlobalPosition.DistanceTo(mark.GlobalPosition);
                    _warnings.Add($"NEEDLER: standoff {sep:0.0}u -> {sepEnd:0.0}u, foe hp {h0:0.0} -> {mark.Hp:0.0}, poisoned={mark.IsPoisoned}");
                    int nearMark = 0; foreach (var t in p.Ents.ToArray()) if (t != null && GodotObject.IsInstanceValid(t) && t.GlobalPosition.DistanceTo(mark.GlobalPosition) < 6f) nearMark++;
                    _warnings.Add($"NEEDLER geom: isNeedler={nd.Needler}, witch->mark {p.GlobalPosition.DistanceTo(mark.GlobalPosition):0.0}u, witch->needler {p.GlobalPosition.DistanceTo(nd.GlobalPosition):0.0}u, markMoved={(mark.GlobalPosition - (p.GlobalPosition + fwd * 26f)).Length():0.0}u, ents={p.CountEnts()}, entsWithin6uOfMark={nearMark}, standoff={Thornling.NeedleStandoff:0}, dbgCombat={nd.DbgCombat}, dbgHerd={nd.DbgHerd}, dbgGoalFromTgt={nd.DbgGoalFromTgt:0.0}u");
                    if (mark.Hp >= h0 - 0.01f) _errors.Add("a needler ent never damaged a foe it had a clear line to");
                    if (sepEnd < 5f) _errors.Add($"the needler closed to {sepEnd:0.0}u — it is walking into melee instead of holding its firing line");
                    p.LookAtForTest(nd.GlobalPosition + Vector3.Up * 1.4f);
                    await WaitFrames(6);
                    await Capture("03_needler");
                }
            }
            p.Worldtree = false;
            g.ClearEnemies(); await WaitFrames(10);
        }

        // CURTAIN CALL, REWORKED. An instant cone became a slow piercing orb that spends a Doom BUDGET by proximity.
        // Three things can silently fail and all three are asserted: it must actually travel, it must STALL when it
        // reaches a foe (the stall is what makes a single-target shot worth casting), and the seeding must fall off
        // with distance rather than treating everything in reach the same.
        private async Task DoomOrbScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            if (p.WitchIndex != 6) { _errors.Add($"expected Forsaken (6), got witch {p.WitchIndex}"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            p.GodMode = true;
            await WaitFrames(40);
            g.DebugClearLevelUp();
            await WaitFrames(20);
            var fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();

            // ---- (1) it travels, on empty ground, at full speed ----
            p.LookAtForTest(p.GlobalPosition + fwd * 30f + Vector3.Up * 1.2f);
            await WaitFrames(6);
            p.DevCastFinisher(FinType.Cortege);
            await WaitFrames(4);
            if (DoomOrb.All.Count == 0) { _errors.Add("casting Curtain Call spawned no orb"); return; }
            var orb = DoomOrb.All[0];
            float budget0 = orb.Budget;
            var at0 = orb.GlobalPosition;
            await WaitFrames(30);
            float freeRun = orb.GlobalPosition.DistanceTo(at0);
            float freeSpeedMul = orb.SpeedMulNow;
            _warnings.Add($"ORB free flight: travelled {freeRun:0.0}u in 30 frames, speedMul={freeSpeedMul:0.00}, budget {budget0:0.0}");
            if (freeRun < 1.5f) _errors.Add($"the orb barely moved on empty ground ({freeRun:0.0}u)");
            if (freeSpeedMul < 0.99f) _errors.Add($"the orb was slowed with nothing near it (speedMul {freeSpeedMul:0.00})");
            // AIM AT IT, and capture while it is still in the air. The first pass photographed empty ground because
            // the shot was taken after the orb had drifted out of frame — the body of the thing was never judged.
            if (GodotObject.IsInstanceValid(orb))
            {
                p.LookAtForTest(orb.GlobalPosition);
                await WaitFrames(6);
                _warnings.Add($"ORB framing: {orb.GlobalPosition.DistanceTo(p.GlobalPosition):0.0}u from the camera");
            }
            await Capture("00_orb_flight");
            foreach (var o in DoomOrb.All.ToArray()) o.QueueFree();
            await WaitFrames(10);

            // ---- (2) contact STALLS it to half speed, and it recovers once clear ----
            var wall = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 8f);
            await WaitFrames(20);
            if (wall != null) wall.Root(60f);
            p.LookAtForTest((wall != null ? wall.GlobalPosition : p.GlobalPosition + fwd * 8f) + Vector3.Up * 0.8f);
            await WaitFrames(6);
            p.DevCastFinisher(FinType.Cortege);
            await WaitFrames(4);
            if (DoomOrb.All.Count == 0) { _errors.Add("no orb for the stall test"); return; }
            var orb2 = DoomOrb.All[0];
            float slowest = 1f; bool shot = false;
            for (int i = 0; i < 70; i++)
            {
                await WaitFrames(2);
                if (!GodotObject.IsInstanceValid(orb2)) break;
                slowest = Mathf.Min(slowest, orb2.SpeedMulNow);
                // Capture the moment it is ACTUALLY stalled beside the foe — that is the frame worth judging, and it
                // only exists mid-loop. Waiting until afterwards photographs whatever is left once the orb has gone.
                if (!shot && orb2.SpeedMulNow <= 0.55f)
                {
                    shot = true;
                    p.LookAtForTest(orb2.GlobalPosition);
                    await WaitFrames(4);
                    await Capture("01_orb_stalled");
                }
            }
            _warnings.Add($"ORB stall: lowest speedMul seen near a foe = {slowest:0.00} (floor is 0.50)");
            if (!shot) await Capture("01_orb_stalled");
            if (slowest > 0.99f) _errors.Add("the orb never slowed despite piercing a foe — the stall is the whole reason a single-target shot works");
            if (slowest < 0.49f) _errors.Add($"the orb slowed past its floor ({slowest:0.00} < 0.50)");
            foreach (var o in DoomOrb.All.ToArray()) o.QueueFree();
            g.ClearEnemies(); await WaitFrames(12);

            // ---- (3) seeding falls off with distance, and the budget is a real cap ----
            // Two foes on the orb's line: one it will pass through, one parked well out to the side.
            var close = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 10f);
            var side = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 10f + fwd.Rotated(Vector3.Up, 1.57f) * 5.0f);
            await WaitFrames(25);
            if (close != null) close.Root(60f);
            if (side != null) side.Root(60f);
            p.LookAtForTest((close != null ? close.GlobalPosition : p.GlobalPosition + fwd * 10f) + Vector3.Up * 0.8f);
            await WaitFrames(6);
            p.DevCastFinisher(FinType.Cortege);
            await WaitFrames(4);
            var orb3 = DoomOrb.All.Count > 0 ? DoomOrb.All[0] : null;
            float budgetStart = orb3 != null ? orb3.Budget : 0f;
            await WaitFrames(220);
            float spent = orb3 != null && GodotObject.IsInstanceValid(orb3) ? orb3.Spent : budgetStart;
            float dClose = close != null && GodotObject.IsInstanceValid(close) ? close.DoomShownBank : 0f;
            float dSide  = side  != null && GodotObject.IsInstanceValid(side)  ? side.DoomShownBank  : 0f;
            _warnings.Add($"ORB seeding: budget {budgetStart:0.0}, spent {spent:0.0} | near-line foe banked {dClose:0.0}, 5u-off foe banked {dSide:0.0}");
            await Capture("02_orb_seeding");
            if (dClose <= 0.01f) _errors.Add("the orb passed a foe and seeded it no Doom at all");
            if (dClose <= dSide) _errors.Add($"distance banding is not working — the far foe banked as much as the near one ({dSide:0.0} vs {dClose:0.0})");
            if (spent > budgetStart + 0.01f) _errors.Add($"the orb spent {spent:0.0} of a {budgetStart:0.0} budget — the cap is not holding");
            foreach (var o in DoomOrb.All.ToArray()) if (GodotObject.IsInstanceValid(o)) o.QueueFree();
            g.ClearEnemies(); await WaitFrames(10);

            // ---- (4) BEAUTY SHOT — the only leg that exists to be LOOKED at ----
            // The three legs above are mechanical assertions and they frame the orb wherever the world happens to put
            // it. That made the visuals unjudgeable: the grove reseeds every run, so the shot landed behind a rock, or
            // inside fog, or against a cliff, and three separate "the orb is invisible" readings turned out to be the
            // backdrop rather than the effect. This leg removes the world from the question — it lifts the witch well
            // above the terrain and shoots the orb against open SKY, where a silhouette either reads or it does not.
            var sky = p.GlobalPosition + Vector3.Up * 60f;
            p.GlobalPosition = sky;
            await WaitFrames(20);
            p.LookAtForTest(sky + fwd * 30f);      // level, out at the horizon
            await WaitFrames(6);
            p.DevCastFinisher(FinType.Cortege);
            await WaitFrames(30);                  // let it clear the muzzle and settle into its drift
            var beauty = DoomOrb.All.Count > 0 ? DoomOrb.All[0] : null;
            if (beauty != null && GodotObject.IsInstanceValid(beauty))
            {
                p.LookAtForTest(beauty.GlobalPosition);
                await WaitFrames(4);
                _warnings.Add($"ORB beauty shot: {beauty.GlobalPosition.DistanceTo(p.GlobalPosition):0.0}u from the camera, against sky");
            }
            else _errors.Add("beauty shot: no orb to photograph");
            await Capture("03_orb_beauty");
            // …and again once it has given away a chunk of the pool, because "visibly empties" is a claim about the
            // SHADER (threshold + intensity ride `fill`) that no assertion above can check.
            if (beauty != null && GodotObject.IsInstanceValid(beauty))
            {
                beauty.Budget *= 0.25f;
                await WaitFrames(8);
                p.LookAtForTest(beauty.GlobalPosition);
                await WaitFrames(4);
                await Capture("04_orb_nearly_spent");
            }
            foreach (var o in DoomOrb.All.ToArray()) if (GodotObject.IsInstanceValid(o)) o.QueueFree();
            await WaitFrames(10);
        }

        // HARVEST MOON. Three things can silently fail and all three are asserted: only ONE may exist however many
        // times the key is pressed, the flight must actually pierce, and the retrigger must both move her and settle
        // the blade. The retrigger is the ability, so it gets the closest look.
        private async Task HarvestMoonScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            p.GodMode = true;
            await WaitFrames(40);
            g.DebugClearLevelUp();
            await WaitFrames(20);
            var fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();

            // ---- (0) THE FLIGHT ITSELF, ON OPEN GROUND, HITTING NOTHING ----
            // Every other leg photographs the blade in a crowd, mid-pierce, or from inside the storm. None of them
            // shows the thing a thrown crescent is mostly doing: FLYING. Empty ground, no foes, camera tilted DOWN the
            // travel line so its flat face and its spin are both visible, and three frames across the whole 10u so the
            // travel actually reads as travel.
            g.ClearEnemies();
            await WaitFrames(10);
            p.LookAtForTest(p.GlobalPosition + fwd * 14f - Vector3.Up * 2.6f);   // look DOWN the lane, not level with it
            await WaitFrames(6);
            p.DevCastFinisher(FinType.HarvestMoon);
            await WaitFrames(8);
            await Capture("00a_flight_near");
            await WaitFrames(16);
            await Capture("00b_flight_mid");
            await WaitFrames(16);
            await Capture("00c_flight_far");
            var f0 = HarvestMoon.All.Count > 0 ? HarvestMoon.All[0] : null;
            _warnings.Add($"HM open flight: {(f0 != null && GodotObject.IsInstanceValid(f0) ? "still airborne, orbiting=" + f0.Orbiting : "already settled")}");
            foreach (var h in HarvestMoon.All.ToArray()) if (GodotObject.IsInstanceValid(h)) h.QueueFree();
            await WaitFrames(8);

            // ---- (1) it flies, it pierces a line, and only ONE can exist ----
            for (int i = 0; i < 4; i++)
            {
                var e = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * (5f + i * 2.5f));
                if (e != null) e.Root(60f);
            }
            await WaitFrames(25);
            p.LookAtForTest(p.GlobalPosition + fwd * 20f + Vector3.Up * 1.0f);
            await WaitFrames(6);
            p.DevCastFinisher(FinType.HarvestMoon);
            await WaitFrames(6);
            if (HarvestMoon.All.Count == 0) { _errors.Add("casting Harvest Moon spawned no crescent"); return; }
            var hm = HarvestMoon.All[0];
            int after1 = HarvestMoon.All.Count;
            p.DevCastFinisher(FinType.HarvestMoon);   // a SECOND cast while one is live
            await WaitFrames(4);
            _warnings.Add($"HM one-at-a-time: {after1} live after one cast, {HarvestMoon.All.Count} after two");
            if (HarvestMoon.All.Count > 1) _errors.Add($"a second crescent spawned while one was live ({HarvestMoon.All.Count})");
            await WaitFrames(20);
            await Capture("00_crescent_flight");
            int cutsFlight = hm.Cuts;
            _warnings.Add($"HM flight: {cutsFlight} cuts while travelling, orbiting={hm.Orbiting}");
            if (cutsFlight == 0) _errors.Add("the crescent flew through a rooted line and cut nothing");

            // ---- (2) the RETRIGGER, on a FRESH cast ----
            // The second cast above is correctly swallowed as a retrigger, which settles that blade — so it cannot
            // also be the subject of the retrigger test. Clear and cast again, then trigger it deliberately mid-flight.
            foreach (var h0 in HarvestMoon.All.ToArray()) if (GodotObject.IsInstanceValid(h0)) h0.QueueFree();
            await WaitFrames(6);
            p.LookAtForTest(p.GlobalPosition + fwd * 20f + Vector3.Up * 1.0f);
            await WaitFrames(4);
            p.DevCastFinisher(FinType.HarvestMoon);
            await WaitFrames(10);
            if (HarvestMoon.All.Count == 0) { _errors.Add("the second cast spawned no crescent"); return; }
            hm = HarvestMoon.All[0];
            var wasAt = p.GlobalPosition;
            var bladeAt = hm.GlobalPosition;
            if (GodotObject.IsInstanceValid(hm) && !hm.Orbiting)
            {
                hm.Retrigger();
                await WaitFrames(4);
                float moved = p.GlobalPosition.DistanceTo(wasAt);
                float toBlade = new Vector3(p.GlobalPosition.X - bladeAt.X, 0f, p.GlobalPosition.Z - bladeAt.Z).Length();
                _warnings.Add($"HM retrigger: she moved {moved:0.0}u, landed {toBlade:0.0}u from the blade, orbiting={hm.Orbiting}");
                if (moved < 1f) _errors.Add($"the retrigger did not move her ({moved:0.0}u)");
                if (toBlade > 3f) _errors.Add($"the retrigger did not land her at the blade ({toBlade:0.0}u away)");
                if (!hm.Orbiting) _errors.Add("the retrigger did not settle the crescent into its orbit");
            }
            else _errors.Add("the crescent had already settled before the retrigger could be tested");
            await WaitFrames(20);
            await Capture("01_orbiting");

            // ---- (3) the orbit keeps cutting what stands in it ----
            int cutsAtSettle = hm.Cuts;
            await WaitFrames(70);
            int cutsNow = GodotObject.IsInstanceValid(hm) ? hm.Cuts : cutsAtSettle;
            _warnings.Add($"HM orbit: cuts {cutsAtSettle} -> {cutsNow}");
            if (cutsNow <= cutsAtSettle) _errors.Add("the orbiting scythe cut nothing while foes stood in it");
            foreach (var h in HarvestMoon.All.ToArray()) if (GodotObject.IsInstanceValid(h)) h.QueueFree();
            g.ClearEnemies(); await WaitFrames(10);

            // ---- (4) BEAUTY: the blade against open sky, where its layering can actually be judged ----
            // Clear the level-up FIRST: the cuts above are enough to level her, and the card panel drew straight over
            // the previous attempt at this shot.
            g.DebugClearLevelUp();
            await WaitFrames(10);
            var sky = p.GlobalPosition + Vector3.Up * 60f;
            p.GlobalPosition = sky;
            await WaitFrames(20);
            // BELOW the camera, so the shot looks DOWN onto the blade's face. Photographing a flat spinning disc from
            // its own height only ever produces a line, which is how three earlier passes "proved" it looked thin.
            var at = sky + fwd * 5f - Vector3.Up * 2.2f;
            var pretty = new HarvestMoon { Src = p, Dir = fwd, Dmg = 1f, MaxDist = 400f, Area = 6f, Linger = 9f };
            g.AddChild(pretty); pretty.GlobalPosition = at;
            await WaitFrames(6);
            if (GodotObject.IsInstanceValid(pretty)) p.LookAtForTest(pretty.GlobalPosition);
            await WaitFrames(2);
            await Capture("02_blade_beauty");
            foreach (var h in HarvestMoon.All.ToArray()) if (GodotObject.IsInstanceValid(h)) h.QueueFree();
            await WaitFrames(6);

            // ---- (5) THE SETTLED STORM, FROM OUTSIDE ----
            // Every previous look at the orbit phase was taken from the MIDDLE of it, because the retrigger puts her
            // there — and from inside, a zone this size is just a wall of blade. That says nothing about whether the
            // storm is the right shape or the right SIZE. MaxDist ~0 makes it settle on the spot; the camera stands
            // well back so the whole thing is in frame at once.
            var far = sky + fwd * 22f;
            var storm = new HarvestMoon { Src = p, Dir = fwd, Dmg = 1f, MaxDist = 0.05f, Area = 6f, Linger = 9f };
            g.AddChild(storm); storm.GlobalPosition = far;
            await WaitFrames(14);
            if (GodotObject.IsInstanceValid(storm)) p.LookAtForTest(storm.GlobalPosition);
            await WaitFrames(2);
            _warnings.Add($"HM storm framing: {far.DistanceTo(p.GlobalPosition):0.0}u from the camera, orbiting={(GodotObject.IsInstanceValid(storm) && storm.Orbiting)}");
            await Capture("03_storm_outside");
            foreach (var h in HarvestMoon.All.ToArray()) if (GodotObject.IsInstanceValid(h)) h.QueueFree();
            await WaitFrames(10);
        }

        // THE TWO REPLACEMENT DOOM MODS. Pincushion replaced Turncoat, Dust Devil replaced Fray. Both are brand-new
        // entities, so both are asserted on effects out in the world AND photographed against open sky — a compile
        // says nothing about whether pins actually come down or a whirl actually stands.
        private async Task DoomModsScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            if (p.WitchIndex != 6) { _errors.Add($"expected Forsaken (6), got witch {p.WitchIndex}"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            p.GodMode = true;
            await WaitFrames(40);
            g.DebugClearLevelUp();
            await WaitFrames(20);
            var fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();

            // ---- (1) PINCUSHION: the pierce ramp is the mechanic, so it has to escalate with a crowd ----
            var at = p.GlobalPosition + fwd * 10f;
            for (int i = 0; i < 6; i++)
            {
                var e = g.SpawnEnemyForTest("brute", at + new Vector3(Mathf.Cos(i * 1.05f) * 3.2f, 0f, Mathf.Sin(i * 1.05f) * 3.2f));
                if (e != null) e.Root(60f);
            }
            await WaitFrames(25);
            p.LookAtForTest(at + Vector3.Up * 0.8f);
            await WaitFrames(4);
            var pf = new PinFall { Src = p, Radius = 7f, DoomEach = 6f, HitDmg = 4f, Pins = 10 };
            g.AddChild(pf); pf.GlobalPosition = new Vector3(at.X, 0.02f, at.Z);
            await WaitFrames(14);
            await Capture("00_pins_falling");        // mid-volley: pins must be in the AIR, not all landed
            await WaitFrames(90);
            _warnings.Add($"PINS: {pf.Landed} landed, {pf.Pierced} pierces, {pf.Crits} crit");
            if (pf.Landed == 0) _errors.Add("no pin ever landed");
            if (pf.Pierced == 0) _errors.Add("the volley landed in a packed circle and pierced nothing");
            await Capture("01_pins_landed");
            g.ClearEnemies(); await WaitFrames(10);

            // ---- (2) DUST DEVIL: it must bank Doom across the circle and fling only what enters the eye ----
            var at2 = p.GlobalPosition + fwd * 10f;
            var mid = g.SpawnEnemyForTest("swarmer", at2);                                   // in the eye
            var rim = g.SpawnEnemyForTest("brute", at2 + fwd.Rotated(Vector3.Up, 1.57f) * 6.5f);  // in the circle, outside the eye
            var far = g.SpawnEnemyForTest("brute", at2 + fwd.Rotated(Vector3.Up, 1.57f) * 16f);   // well outside
            if (rim != null) rim.Root(60f);
            if (far != null) far.Root(60f);
            await WaitFrames(25);
            var dd = new DustDevil { Src = p, Radius = 8f, DoomRate = 4f, Dur = 6f };
            g.AddChild(dd); dd.GlobalPosition = new Vector3(at2.X, 0.02f, at2.Z);
            await WaitFrames(6);
            p.LookAtForTest(at2 + Vector3.Up * 1.2f);
            await WaitFrames(30);
            await Capture("02_dust_devil");
            await WaitFrames(120);
            float dRim = rim != null && GodotObject.IsInstanceValid(rim) ? rim.DoomShownBank : 0f;
            float dFar = far != null && GodotObject.IsInstanceValid(far) ? far.DoomShownBank : 0f;
            _warnings.Add($"DUST DEVIL: banked {dd.Banked:0.0} total, {dd.Flung} flung | in-circle foe {dRim:0.0}, outside foe {dFar:0.0}");
            if (dd.Banked <= 0.01f) _errors.Add("the dust devil stood in a crowd and banked no Doom");
            if (dFar > 0.01f) _errors.Add($"a foe {16f:0}u away banked {dFar:0.0} — the circle is not bounding it");
            foreach (var d in DustDevil.All.ToArray()) if (GodotObject.IsInstanceValid(d)) d.QueueFree();
            g.ClearEnemies(); await WaitFrames(10);

            // ---- (3) BEAUTY: both against open sky, where a silhouette either reads or it does not ----
            var sky = p.GlobalPosition + Vector3.Up * 60f;
            p.GlobalPosition = sky;
            await WaitFrames(20);
            var bAt = sky + fwd * 12f;
            p.LookAtForTest(bAt);
            var dd2 = new DustDevil { Src = p, Radius = 8f, DoomRate = 1f, Dur = 8f };
            g.AddChild(dd2); dd2.GlobalPosition = bAt - Vector3.Up * 2.5f;
            var pf2 = new PinFall { Src = p, Radius = 7f, DoomEach = 1f, HitDmg = 1f, Pins = 10 };
            g.AddChild(pf2); pf2.GlobalPosition = bAt - Vector3.Up * 2.5f;
            await WaitFrames(16);
            await Capture("03_beauty_sky");
            foreach (var d in DustDevil.All.ToArray()) if (GodotObject.IsInstanceValid(d)) d.QueueFree();
            foreach (var f in PinFall.All.ToArray()) if (GodotObject.IsInstanceValid(f)) f.QueueFree();
            await WaitFrames(10);
        }

        // FAE HIDDEN ROUTES. The last three of the ten witches. Ringmistress hangs off her ring's EXPIRY, which
        // nothing else in the game keys on, and Fatespinner casts abilities she does not own — both are the kind of
        // thing that can silently do nothing, so both are asserted on effects out in the world.
        private async Task FaeRoutesScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            if (p.WitchIndex != 9) { _errors.Add($"expected Fae (9), got witch {p.WitchIndex}"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            p.GodMode = true;
            await WaitFrames(40);
            g.DebugClearLevelUp();
            await WaitFrames(20);
            var fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();

            // ---- (1) RINGMISTRESS: an ending revel looses its guardians outward ----
            p.Ringmistress = true;
            // A RING of foes, all well outside the orbit but inside the 28u loose. Placed all round her because the
            // volley is RADIAL — a line of targets in one direction would only prove one lane fired.
            var ring = new System.Collections.Generic.List<Enemy>();
            for (int i = 0; i < 6; i++)
            {
                var e = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd.Rotated(Vector3.Up, i * 1.047f) * 13f);
                if (e != null) { e.Root(60f); ring.Add(e); }
            }
            await WaitFrames(30);
            p.DevFirePrimary(1f);   // a FULL charge: summon the whole ring
            await WaitFrames(10);
            int orbs = p.FaeGuardianCount;
            int loosed0 = p.GuardiansLoosed;
            float rh0 = 0f; foreach (var e in ring) rh0 += e.Hp;
            await Capture("00_ring_up");
            _warnings.Add($"RINGMISTRESS: ring summoned {orbs} guardians (dur {p.FaeGuardianDur:0.0}s, loose {Player.RingLoose:0}u)");
            if (orbs <= 0) _errors.Add("the charged summon produced no guardians — nothing can be loosed");
            // wait out the whole revel, then a moment for the volley to fly
            int waited = 0;
            while (p.FaeGuardianCount > 0 && waited < 900) { await WaitFrames(10); waited += 10; }
            await Capture("01_ring_looses");
            await WaitFrames(60);
            float rh1 = 0f; int hurt = 0;
            for (int i = 0; i < ring.Count; i++)
            {
                if (ring[i] == null || !GodotObject.IsInstanceValid(ring[i])) { hurt++; continue; }
                rh1 += ring[i].Hp;
            }
            _warnings.Add($"RINGMISTRESS volley: loosed {loosed0} -> {p.GuardiansLoosed} over {waited} frames, ring hp {rh0:0.0} -> {rh1:0.0}");
            if (p.GuardiansLoosed <= loosed0) _errors.Add("the revel ended and loosed no guardians");
            if (rh1 >= rh0 - 0.01f) _errors.Add("the volley flew but struck nothing in its path");
            p.Ringmistress = false;
            g.ClearEnemies(); await WaitFrames(15);

            // ---- (2) FATESPINNER: every 60 combo, a whole finisher at a rolled level ----
            p.Fatespinner = true;
            p.Combo = 0; p.DebugResetComboRoutes();
            var witness = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 7f);
            await WaitFrames(25);
            if (witness != null) witness.Root(60f);
            int spun0 = p.FatesSpun;
            p.DebugAddCombo(Player.FateEvery - 20);
            await WaitFrames(4);
            bool early = p.FatesSpun > spun0;
            var meters = new System.Collections.Generic.List<(string name, float frac, DamageType col, int count)>();
            p.RouteMeters(meters);
            float fateFrac = -1f; foreach (var m in meters) if (m.name == "FATE") fateFrac = m.frac;
            await Capture("02_fate_chip");
            float wh0 = witness != null ? witness.Hp : 0f;
            p.DebugAddCombo(30);
            await WaitFrames(30);
            await Capture("03_fate_spun");
            _warnings.Add($"FATESPINNER: chip={fateFrac:0.00} early={early} spun {spun0} -> {p.FatesSpun} at level {p.LastFateLevel}");
            if (fateFrac < 0f) _errors.Add("the FATE chip did not appear with Fatespinner unlocked");
            if (early) _errors.Add($"fate spun short of its {Player.FateEvery} threshold");
            if (p.FatesSpun <= spun0) _errors.Add($"{Player.FateEvery} combo gain spun no finisher");
            if (p.LastFateLevel < 0 || p.LastFateLevel > 4) _errors.Add($"fate rolled an out-of-range level ({p.LastFateLevel})");
            // …and the level distribution must be top-heavy-rare rather than uniform
            // ROLL WITHOUT CASTING. Driving 300 real spins buried the arena in finishers — fields, wisp roads, novas
            // — which is a property of the TEST, not of a route that fires once per 60 Combo. The level table is a
            // pure function; sample it directly.
            int[] hist = new int[5];
            for (int i = 0; i < 300; i++) { int L = p.DebugRollFateLevel(); if (L >= 0 && L < 5) hist[L]++; }
            _warnings.Add($"FATE levels over 300 spins: L0={hist[0]} L1={hist[1]} L2={hist[2]} L3={hist[3]} L4={hist[4]} (luck {p.S.Luck:0.00})");
            if (hist[0] <= hist[4]) _errors.Add("the fate level table is not top-heavy-rare — level 4 came up at least as often as level 0");
            p.Fatespinner = false;
            g.ClearEnemies(); await WaitFrames(15);

            // ---- (3) THORNRUNNER: a longer dash that lays briars ----
            // CLEAR THE LEVEL-UP FIRST. The two sections above kill things, and the level-up screen takes the game
            // out of GameState.Playing — which stops Player.Combat entirely, so the dash's own movement never runs.
            // An earlier run read "travelled 0.5u" and "laid no briars" on completely working code.
            g.DebugClearLevelUp();
            await WaitFrames(10);
            p.Thornrunner = true;
            float reach = p.DashReach;
            var walker = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 5f);
            await WaitFrames(25);
            int briars0 = p.BriarsLaid;
            var from = p.GlobalPosition;
            // DebugDash, not the input. The real gate refuses to dash while she is wading, and these arenas are laced
            // with shallow water — an earlier run had her simply walk 2.9u and the route looked broken. Gale's
            // scenario already covers the input path; what this asserts is what the dash DOES.
            p.DashStock = Mathf.Max(p.DashStock, 2);
            g.DebugClearLevelUp();   // again, immediately before the dash — XP from the section above can re-open it
            Input.ActionPress("move_forward"); await WaitFrames(4);
            g.DebugClearLevelUp();
            p.DebugDash();
            await WaitFrames(24);
            Input.ActionRelease("move_forward");
            float travelled = new Vector2(p.GlobalPosition.X - from.X, p.GlobalPosition.Z - from.Z).Length();
            // LOOK BACK DOWN THE TRAIL. The briars are laid BEHIND her, so a capture facing her travel direction
            // frames whatever she dashed into — the first attempt photographed a tree trunk.
            p.LookAtForTest(from + Vector3.Up * 0.4f);
            await WaitFrames(8);
            await Capture("04_briar_trail");
            _warnings.Add($"THORNRUNNER: DashReach={reach:0.00}x, travelled {travelled:0.0}u (base dash {p.S.DashDist:0.0}), briars {briars0} -> {p.BriarsLaid}");
            if (Mathf.Abs(reach - 1.5f) > 0.01f) _errors.Add($"Thornrunner's dash multiplier is {reach:0.00}, expected 1.50");
            // Separate "the dash never ran" from "the route is broken". They are indistinguishable downstream, and
            // conflating them had this section blaming Thornrunner for a level-up screen freezing Player.Combat.
            bool dashRan = travelled > p.S.DashDist * 0.5f;
            if (!dashRan) _errors.Add($"the dash never ran (travelled {travelled:0.0}u) — the briar assertions below prove nothing");
            else if (p.BriarsLaid <= briars0) _errors.Add("the dash laid no briars");
            // THE BITE — the actual point of the route. A FRESH foe is spawned in the trail rather than reusing the
            // one from the top of the section: that one can already be dead, and the whole check then skipped in
            // silence, leaving "prick and slow" completely unasserted while the scenario still reported passed.
            // Placed on the MEASURED path (its midpoint), not at a guessed offset from the start — the dash direction
            // comes from InputDir and the start point drifts while she walks into it, so `from + fwd * 2` is not
            // reliably on the trail at all.
            var trailMid = from.Lerp(p.GlobalPosition, 0.5f);
            var pricked = g.SpawnEnemyForTest("brute", trailMid);
            if (pricked == null) { _errors.Add("could not spawn a foe to stand in the briar trail"); }
            else
            {
                // FORCE the position: SpawnEnemyForTest adjusts where it puts a foe, and a witness that lands a few
                // metres off the line silently proves nothing — this test failed and passed at random until it was
                // pinned to the actual trail.
                pricked.GlobalPosition = trailMid;
                pricked.Root(60f);
                // A FRESHLY SPAWNED FOE IS BRIEFLY INVULNERABLE, and every briar tick lands inside that window if the
                // measurement starts immediately — the check then reads "took no damage" against working briars.
                await WaitFrames(40);
                pricked.GlobalPosition = trailMid;   // re-pin: it drifts while the spawn grace runs
                float wh = pricked.Hp;
                await WaitFrames(100);
                // The briars can KILL it outright, which frees the node — reading GlobalPosition afterwards threw an
                // ObjectDisposedException and took the whole scenario down. Treat "gone" as the strongest possible pass.
                bool alive = GodotObject.IsInstanceValid(pricked) && !pricked.Dead;
                float wh1 = alive ? pricked.Hp : 0f;
                _warnings.Add($"BRIAR bite: foe hp {wh:0.0} -> {(alive ? $"{wh1:0.0}" : "dead")}, path {travelled:0.0}u");
                if (dashRan && alive && wh1 >= wh - 0.01f) _errors.Add("a foe standing in the briar trail took no damage");
                await Capture("05_briar_bite");
            }
            p.Thornrunner = false;
            g.ClearEnemies(); await WaitFrames(10);
        }

        // FORSAKEN HIDDEN ROUTES. All three act on things OTHER than her stat block — a bank changing hands on a
        // corpse, a raised ghost, and a ring that banks Doom without her doing anything — so none of it is visible
        // from her own numbers and all of it needs the world simulated.
        private async Task ForsakenRoutesScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            if (p.WitchIndex != 6) { _errors.Add($"expected Forsaken (6), got witch {p.WitchIndex}"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            p.GodMode = true;
            await WaitFrames(40);
            g.DebugClearLevelUp();
            await WaitFrames(20);
            var fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();

            // ---- (1) HEXER: a doomed foe's bank outlives it ----
            p.Hexer = true;
            var host = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 10f);
            var heir = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 13f);
            await WaitFrames(25);
            if (host != null && heir != null)
            {
                host.Root(60f); heir.Root(60f);
                host.AddDoom(40f, g.LocalPeer);
                await WaitFrames(6);
                bool heirBefore = heir.Doomed;
                float bank = host.DoomShownBank;
                host.Hurt(host.MaxHp * 5f, DamageType.Curse, false);   // kill it outright
                await WaitFrames(10);
                _warnings.Add($"HEXER: host banked {bank:0.0}, heir doomed before={heirBefore} after={heir.Doomed} (bank {heir.DoomShownBank:0.0})");
                if (heirBefore) _errors.Add("the heir was already doomed — the Hexer assertion proves nothing");
                if (!heir.Doomed) _errors.Add("a doomed foe died and passed its bank to nobody");
                await Capture("00_hexer_inherit");
            }
            else _errors.Add("could not stand up the Hexer pair");
            p.Hexer = false;
            g.ClearEnemies(); await WaitFrames(12);

            // ---- (2) SOUL EATER: the beam raises what it kills ----
            p.SoulEater = true;
            // A SHADE, and NOT pre-damaged. Softening the target first was killing it outright during setup — the
            // wraith was raised before the measurement even started, which read as the route never firing. Let the
            // beam do the whole job on something frail enough to die inside the window.
            var meal = g.SpawnEnemyForTest("shade", p.GlobalPosition + fwd * 9f);
            var bystander = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 13f);
            await WaitFrames(25);
            if (meal != null && bystander != null)
            {
                meal.Root(60f); bystander.Root(60f);
                p.LookAtForTest(meal.GlobalPosition + Vector3.Up * 1.0f);
                await WaitFrames(6);
                p.WraithsRaised = 0;   // exact, not a diff — the teardown above can raise wraiths of its own
                int raised0 = p.WraithsRaised;
                float bh0 = bystander.Hp;
                Input.ActionPress("cast");
                await WaitFrames(120);
                Input.ActionRelease("cast");
                await WaitFrames(4);
                // NOTE the trigger is "a Doomed foe of hers died", not "her beam landed the last hit" — her beam's
                // direct tick is tiny by design and the Doom bank is what kills, so the latter almost never happens.
                _warnings.Add($"SOUL EATER: wraiths {raised0} -> {p.WraithsRaised} (meal dead={meal == null || !GodotObject.IsInstanceValid(meal) || meal.Dead})");
                await Capture("01_wraith");
                if (p.WraithsRaised <= raised0) _errors.Add("her beam killed a Doomed foe and raised no wraith");
                await WaitFrames(150);   // let it fly to the bystander and burst
                float bh1 = GodotObject.IsInstanceValid(bystander) ? bystander.Hp : 0f;
                _warnings.Add($"SOUL EATER burst: bystander hp {bh0:0.0} -> {bh1:0.0} (wraith burst = {Player.WraithHpFrac * 100f:0}% of the host's max HP)");
                if (bh1 >= bh0 - 0.01f) _errors.Add("the wraith never reached a foe or never detonated");
                await Capture("02_wraith_burst");
            }
            p.SoulEater = false;
            g.ClearEnemies(); await WaitFrames(12);

            // ---- (3) DOOM HERALD: standing near her IS the curse ----
            p.DoomHerald = true;
            var near = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 4f);
            var far = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 40f);
            await WaitFrames(25);
            if (near != null && far != null)
            {
                near.Root(60f); far.Root(60f);
                await WaitFrames(90);   // ~1.5s of aura ticks
                _warnings.Add($"DOOM HERALD: inside {Player.HeraldAura:0}u doomed={near.Doomed} (bank {near.DoomShownBank:0.0}) | outside doomed={far.Doomed} (bank {far.DoomShownBank:0.0})");
                if (!near.Doomed) _errors.Add("a foe standing inside the herald aura banked no Doom");
                if (far.Doomed) _errors.Add("a foe 40u away banked Doom — the aura has no radius");
                p.LookAtForTest(p.GlobalPosition + fwd * 10f - Vector3.Up * 5f);
                await WaitFrames(6);
                await Capture("03_herald_aura");
            }
            p.DoomHerald = false;
            await WaitFrames(60);
            await Capture("04_herald_ring_gone");
            g.ClearEnemies(); await WaitFrames(10);
        }

        // EMBER HIDDEN ROUTES. Two of the three were near-copies of visible keystones. Cataclysm spawns a whole new
        // entity that MOVES, so it is asserted on what it did (burned, flung, travelled) rather than on existing.
        private async Task EmberRoutesScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            if (p.WitchIndex != 7) { _errors.Add($"expected Ember (7), got witch {p.WitchIndex}"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            p.GodMode = true;
            await WaitFrames(40);
            g.DebugClearLevelUp();
            await WaitFrames(20);
            var fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();

            // ---- (1) FIRESTARTER: fire jumps from the burning to the near ----
            p.Firestarter = true;
            var lit = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 12f);
            var touching = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 12f + fwd.Rotated(Vector3.Up, 1.57f) * 2.5f);
            var apart = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 12f + fwd.Rotated(Vector3.Up, 1.57f) * 30f);
            await WaitFrames(25);
            if (lit != null && touching != null && apart != null)
            {
                lit.Root(60f); touching.Root(60f); apart.Root(60f);
                lit.AddBurn(4f, 2f, 20f, 0f, (int)g.LocalPeer);
                await WaitFrames(4);
                bool t0 = touching.Burning, a0 = apart.Burning;
                await WaitFrames(70);
                _warnings.Add($"FIRESTARTER: source burning={lit.Burning} | neighbour {t0} -> {touching.Burning} | 30u away {a0} -> {apart.Burning}");
                if (!touching.Burning) _errors.Add("fire did not spread to a foe standing beside a burning one");
                if (apart.Burning) _errors.Add("fire spread to a foe 30u away — the spread has no radius");
                await Capture("00_fire_spread");
            }
            p.Firestarter = false;
            g.ClearEnemies(); await WaitFrames(12);

            // ---- (2) SKYFIRE: the meteor is chased by a rain ----
            // Measured as TOTAL damage across a ring of foes: the extra strikes land across the aimed circle, so the
            // route has to hurt a spread-out ring meaningfully harder than the single rock does.
            async Task<float> RingDamage(string tag)
            {
                var ring = new System.Collections.Generic.List<Enemy>();
                for (int i = 0; i < 6; i++)
                {
                    var e = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 14f + fwd.Rotated(Vector3.Up, i * 1.05f) * 4.5f);
                    if (e != null) { e.Root(60f); ring.Add(e); }
                }
                await WaitFrames(25);
                p.LookAtForTest(p.GlobalPosition + fwd * 14f - Vector3.Up * 2f);
                await WaitFrames(6);
                float h0 = 0f; foreach (var e in ring) h0 += e.Hp;
                p.Mana = p.S.ManaMax;
                Input.ActionPress("charge"); await WaitFrames(150); Input.ActionRelease("charge");
                await WaitFrames(200);   // the staggered rain lands well after the main rock
                float h1 = 0f; foreach (var e in ring) if (e != null && GodotObject.IsInstanceValid(e)) h1 += e.Hp;
                await Capture(tag);
                g.ClearEnemies(); await WaitFrames(15);
                return h0 - h1;
            }
            p.Skyfire = false;
            float plain = await RingDamage("01_meteor_plain");
            p.Skyfire = true;
            float rain = await RingDamage("02_meteor_rain");
            _warnings.Add($"SKYFIRE: ring damage plain={plain:0.0} with rain={rain:0.0}");
            if (rain <= plain + 0.01f) _errors.Add($"Skyfire's rain added no damage across the ring ({plain:0.0} -> {rain:0.0})");
            p.Skyfire = false;

            // ---- (3) CATACLYSM: the 75-combo firenado ----
            p.Cataclysm = true;
            p.Combo = 0; p.DebugResetComboRoutes();
            var crowd = new System.Collections.Generic.List<Enemy>();
            for (int i = 0; i < 5; i++)
            {
                var e = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 11f + fwd.Rotated(Vector3.Up, i * 1.25f) * 2.2f);
                if (e != null) crowd.Add(e);
            }
            await WaitFrames(25);
            p.LookAtForTest(p.GlobalPosition + fwd * 11f + Vector3.Up * 0.5f);
            await WaitFrames(6);
            int called0 = p.TornadoesCalled;
            float ch0 = 0f; foreach (var e in crowd) ch0 += e.Hp;
            p.DebugAddCombo(Player.TornadoEvery - 20);
            await WaitFrames(4);
            bool early = p.TornadoesCalled > called0;
            var meters = new System.Collections.Generic.List<(string name, float frac, DamageType col, int count)>();
            p.RouteMeters(meters);
            float nadoFrac = -1f; foreach (var m in meters) if (m.name == "FIRENADO") nadoFrac = m.frac;
            await Capture("03_firenado_chip");
            p.DebugAddCombo(30);
            await WaitFrames(30);
            // SAMPLE THE BURN WHILE THEY ARE STILL ALIVE. The funnel cleared a five-brute crowd outright inside two
            // seconds, so counting burning foes after it finished counted corpses: `burning=0` on a working tornado.
            int burning = 0, aliveMid = 0;
            foreach (var e in crowd) if (e != null && GodotObject.IsInstanceValid(e) && !e.Dead) { aliveMid++; if (e.Burning) burning++; }
            await Capture("04_firenado");
            await WaitFrames(120);
            float ch1 = 0f;
            foreach (var e in crowd) if (e != null && GodotObject.IsInstanceValid(e)) ch1 += e.Hp;
            _warnings.Add($"CATACLYSM: chip={nadoFrac:0.00} early={early} called {called0} -> {p.TornadoesCalled}, crowd hp {ch0:0.0} -> {ch1:0.0}, burning {burning}/{aliveMid} alive mid-storm");
            if (nadoFrac < 0f) _errors.Add("the FIRENADO chip did not appear with Cataclysm unlocked");
            if (early) _errors.Add($"the firenado fired short of its {Player.TornadoEvery} threshold");
            if (p.TornadoesCalled <= called0) _errors.Add($"{Player.TornadoEvery} combo gain called no firenado");
            if (ch1 >= ch0 - 0.01f) _errors.Add("the firenado did no damage to the crowd it was standing in");
            if (aliveMid > 0 && burning == 0) _errors.Add("the firenado applied no burn to the foes still standing in it");
            p.Cataclysm = false;
            g.ClearEnemies(); await WaitFrames(10);
        }

        // ARCANE HIDDEN ROUTES. Phase Walker is the one worth the harness: "immune to everything until she attacks"
        // is a claim with two halves, and the CANCEL half is the one that silently fails.
        private async Task ArcaneRoutesScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            if (p.WitchIndex != 8) { _errors.Add($"expected Arcane (8), got witch {p.WitchIndex}"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            p.GodMode = true;
            await WaitFrames(40);
            g.DebugClearLevelUp();
            await WaitFrames(20);
            var fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();

            // ---- (1) SPELLBLADE: the 25-combo sword ----
            p.Spellblade = true;
            p.Combo = 0; p.DebugResetComboRoutes();
            var mark = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 10f);
            await WaitFrames(25);
            if (mark != null)
            {
                mark.Root(60f);
                int thrown0 = p.SwordsThrown; float mh0 = mark.Hp; bool marked0 = mark.ArcaneMarked;
                p.DebugAddCombo(Player.SwordEvery - 10);
                await WaitFrames(4);
                bool early = p.SwordsThrown > thrown0;
                var meters = new System.Collections.Generic.List<(string name, float frac, DamageType col, int count)>();
                p.RouteMeters(meters);
                float swFrac = -1f; foreach (var m in meters) if (m.name == "SWORD") swFrac = m.frac;
                await Capture("00_sword_chip");
                p.DebugAddCombo(15);
                await WaitFrames(8);
                await Capture("01_sword_windup");
                await WaitFrames(70);
                _warnings.Add($"SPELLBLADE: chip={swFrac:0.00} early={early} thrown {thrown0} -> {p.SwordsThrown}, foe hp {mh0:0.0} -> {mark.Hp:0.0}, marked {marked0} -> {mark.ArcaneMarked}");
                if (swFrac < 0f) _errors.Add("the SWORD chip did not appear with Spellblade unlocked");
                if (early) _errors.Add($"the sword fired short of its {Player.SwordEvery} threshold");
                if (p.SwordsThrown <= thrown0) _errors.Add($"{Player.SwordEvery} combo gain threw no sword");
                if (mark.Hp >= mh0 - 0.01f) _errors.Add("the sword never struck its target");
                if (!mark.ArcaneMarked) _errors.Add("the sword struck but left no mark");
                await Capture("02_sword_hit");
            }
            p.Spellblade = false;
            g.ClearEnemies(); await WaitFrames(12);

            // ---- (2) PHASE WALKER: untouchable after a dash, until SHE attacks ----
            p.PhaseWalker = true;
            p.GodMode = false;   // GodMode would swallow the damage test whole
            var hitter = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 5f);
            await WaitFrames(25);
            p.DashStock = Mathf.Max(p.DashStock, 2);
            Input.ActionPress("dash"); await WaitFrames(2); Input.ActionRelease("dash");
            await WaitFrames(6);
            bool phasing = p.Phasing;
            _warnings.Add($"PHASE WALKER: after dash phasing={phasing} t={p.PhaseT:0.00}/{p.PhaseMax:0.00} immune={p.FullyImmune}");
            if (!phasing) _errors.Add("dashing did not start a phasewalk");
            if (!p.FullyImmune) _errors.Add("she is phased but not registering as immune");
            var chips = new System.Collections.Generic.List<(string name, float frac, DamageType col, int count)>();
            p.RouteMeters(chips);
            float phFrac = -1f; foreach (var m in chips) if (m.name == "PHASE") phFrac = m.frac;
            if (phFrac <= 0f) _errors.Add("the PHASE chip did not read while she was phased");
            await Capture("03_phasing");
            // damage, stun and snare must ALL bounce
            float hp0 = p.Hp; float stun0 = p.StunT;
            p.Hurt(40f, hitter != null ? hitter.GlobalPosition : (Vector3?)null);
            p.Stun(2f); p.SnareMe(2f);
            await WaitFrames(4);
            _warnings.Add($"PHASE WALKER immunity: hp {hp0:0.0} -> {p.Hp:0.0}, stun {stun0:0.00} -> {p.StunT:0.00}");
            if (p.Hp < hp0 - 0.01f) _errors.Add("she took damage while phased");
            if (p.StunT > stun0 + 0.01f) _errors.Add("she was stunned while phased");
            // …and attacking ends it
            Input.ActionPress("cast"); await WaitFrames(3); Input.ActionRelease("cast");
            await WaitFrames(4);
            _warnings.Add($"PHASE WALKER cancel: after a primary press phasing={p.Phasing} (t={p.PhaseT:0.00})");
            if (p.Phasing) _errors.Add("attacking did not cancel the phasewalk");
            p.GodMode = true;
            p.PhaseWalker = false; p.EndPhase();
            g.ClearEnemies(); await WaitFrames(12);

            // ---- (3) SINGULARITY: a marked foe collapses on death ----
            p.Singularity = true;
            // SMALLER FOES on purpose: a brute is tall and wide enough to stand directly in front of the collapse and hide
            // the whole effect, which is exactly what the first captures of this leg photographed.
            var doomed = g.SpawnEnemyForTest("swarmer", p.GlobalPosition + fwd * 12f);
            var pulled = new System.Collections.Generic.List<Enemy>();
            for (int i = 0; i < 4; i++)
            {
                var e = g.SpawnEnemyForTest("swarmer", p.GlobalPosition + fwd * 12f + fwd.Rotated(Vector3.Up, i * 1.57f) * 6f);
                if (e != null) pulled.Add(e);
            }
            await WaitFrames(30);
            if (doomed != null && pulled.Count > 0)
            {
                var origin = doomed.GlobalPosition;
                float d0 = 0f; foreach (var e in pulled) d0 += e.GlobalPosition.DistanceTo(origin);
                d0 /= pulled.Count;
                float ph0 = 0f; foreach (var e in pulled) ph0 += e.Hp;
                int formed0 = p.SingularitiesFormed;
                doomed.SetArcaneMark(true, g.LocalPeer);
                await WaitFrames(4);
                doomed.Hurt(doomed.MaxHp * 5f, DamageType.Arcane, false);
                await WaitFrames(20);
                await Capture("04_singularity");
                await WaitFrames(90);
                float d1 = 0f; int alive = 0; float ph1 = 0f;
                foreach (var e in pulled) if (e != null && GodotObject.IsInstanceValid(e)) { d1 += e.GlobalPosition.DistanceTo(origin); ph1 += e.Hp; alive++; }
                d1 /= Mathf.Max(1, alive);
                _warnings.Add($"SINGULARITY: formed {formed0} -> {p.SingularitiesFormed}, mean distance {d0:0.0} -> {d1:0.0}u ({alive} alive), pack hp {ph0:0.0} -> {ph1:0.0}");
                if (p.SingularitiesFormed <= formed0) _errors.Add("a marked foe died and formed no singularity");
                if (alive > 0 && d1 >= d0 - 0.3f) _errors.Add($"the singularity dragged nobody inward (mean {d0:0.0} -> {d1:0.0}u)");
                if (ph1 >= ph0 - 0.01f) _errors.Add("the singularity imploded without damaging the pack it gathered");
                await Capture("05_singularity_after");
            }
            p.Singularity = false;
            g.ClearEnemies(); await WaitFrames(10);

            // ---- (4) SPELLBLADE BEAUTY SHOT — the blade in PROFILE, against sky ----
            // The legs above photograph the sword end-on, because it aims at its target and the camera is behind it:
            // a sword pointing away from you is a cross, and its shape and surface cannot be judged from that. With no
            // foe in range ArcaneSword.Nearest() returns null and the blade just spins in place, which is exactly the
            // turntable this needs. Up in the air so the warm grove floor stops competing with a violet weapon.
            var skyA = p.GlobalPosition + Vector3.Up * 60f;
            p.GlobalPosition = skyA;
            await WaitFrames(20);
            var fwdA = -p.GlobalTransform.Basis.Z; fwdA.Y = 0f; fwdA = fwdA.Normalized();
            var swordAt = skyA + fwdA * 5f;   // close enough to judge; at 7u the blade was ~60px, at 3.4u it overflowed the frame
            p.LookAtForTest(swordAt);
            // DETERMINISTIC TURNTABLE. ArcaneSword hunts the nearest foe within 70u and leaves at 62u/s, so the first
            // two attempts at this shot photographed empty sky: any straggler anywhere in the grove pulled it out of
            // frame before the capture. Clearing the field is what makes Nearest() return null, which is what makes it
            // hover and spin in place instead of flying.
            g.ClearEnemies();
            await WaitFrames(8);
            var sw = new ArcaneSword { Src = p, Dmg = 1f, MarkDur = 1f, Radius = 1f };
            g.AddChild(sw); sw.GlobalPosition = swordAt;
            sw.Rotation = new Vector3(0f, Mathf.Pi * 0.5f, 0f);   // broadside to the camera: a SWORD, not a cross
            await WaitFrames(8);
            // RE-AIM IMMEDIATELY BEFORE THE SHUTTER. She is stood on nothing 60u up and falls the whole time, so an
            // aim taken at spawn has drifted by the time the frame is grabbed — which is how the last attempt caught
            // the blade half out of the top of the screen.
            if (GodotObject.IsInstanceValid(sw)) p.LookAtForTest(sw.GlobalPosition);
            await WaitFrames(2);
            await Capture("06_sword_profile");
            if (GodotObject.IsInstanceValid(sw)) sw.QueueFree();
            await WaitFrames(10);
        }

        // GALE HIDDEN ROUTES. Two of the three were literal near-copies of visible keystones (Skydancer vs
        // Windwalker ★). All three now key off her ALTITUDE and her DASH, so every assertion here has to actually get
        // her off the ground rather than reading a stat.
        private async Task GaleRoutesScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            if (p.WitchIndex != 4) { _errors.Add($"expected Gale (4), got witch {p.WitchIndex}"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            p.GodMode = true;
            await WaitFrames(40);
            g.DebugClearLevelUp();
            p.ToggleThirdPersonPlay();
            await WaitFrames(20);
            var fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();

            // ---- (1) DUELIST: on the ground her crit is her crit; in the air every roll is a crit ----
            p.Duelist = true;
            p.S.CritChance = 0f;   // so ANY crit observed can only have come from the route
            await WaitFrames(20);
            int groundCrits = 0;
            for (int i = 0; i < 200; i++) if (p.RollCritPublic()) groundCrits++;
            bool wasAir = p.Airborne;
            var chips = new System.Collections.Generic.List<(string name, float frac, DamageType col, int count)>();
            p.RouteMeters(chips);
            float aloftGround = -1f; foreach (var m in chips) if (m.name == "ALOFT") aloftGround = m.frac;
            await Capture("00_aloft_chip_grounded");
            // GET HER OFF THE GROUND BY POSITION. A scripted "jump" press did not take (she read air=False for the
            // whole window), and what this assertion is about is ALTITUDE — driving it through the jump input would
            // test two things at once and blame this route whenever the other one broke.
            p.GlobalPosition += Vector3.Up * 7f;
            await WaitFrames(3);
            int airCrits = 0;
            for (int i = 0; i < 200; i++) if (p.RollCritPublic()) airCrits++;
            chips.Clear(); p.RouteMeters(chips);
            float aloftAir = -1f; foreach (var m in chips) if (m.name == "ALOFT") aloftAir = m.frac;
            _warnings.Add($"DUELIST: grounded(air={wasAir}) crits {groundCrits}/200 chip={aloftGround:0.00} | airborne(air={p.Airborne}) crits {airCrits}/200 chip={aloftAir:0.00}");
            await Capture("01_aloft_chip_airborne");
            if (aloftGround < 0f) _errors.Add("the ALOFT chip did not appear with Duelist unlocked");
            if (!p.Airborne) _errors.Add("could not get her airborne — the Duelist assertions below are meaningless");
            else
            {
                if (airCrits != 200) _errors.Add($"airborne hits are not all crits ({airCrits}/200)");
                if (groundCrits != 0) _errors.Add($"grounded hits crit at 0% crit chance ({groundCrits}/200) — the route is leaking onto the ground");
                if (aloftAir < 0.99f) _errors.Add("the ALOFT chip did not light while she was airborne");
            }
            await WaitFrames(70);   // land
            p.Duelist = false;

            // ---- (2) SKYDANCER: the dash cuts everything it passes through, once each ----
            p.Skydancer = true;
            var line = new System.Collections.Generic.List<Enemy>();
            for (int i = 0; i < 3; i++)
            {
                var e = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * (4f + i * 3f));
                if (e != null) { e.Root(60f); line.Add(e); }   // hold them still: only the dash may move their HP
            }
            await WaitFrames(25);
            var hp0 = new System.Collections.Generic.List<float>(); foreach (var e in line) hp0.Add(e.Hp);
            p.LookAtForTest(p.GlobalPosition + fwd * 20f + Vector3.Up * 1.2f);
            await WaitFrames(4);
            p.DashStock = Mathf.Max(p.DashStock, 2);
            Input.ActionPress("move_forward"); await WaitFrames(4);
            Input.ActionPress("dash"); await WaitFrames(2); Input.ActionRelease("dash");
            await WaitFrames(30);
            Input.ActionRelease("move_forward");
            int cut = 0; string tally = "";
            for (int i = 0; i < line.Count; i++)
            {
                if (line[i] == null || !GodotObject.IsInstanceValid(line[i])) { cut++; tally += "dead "; continue; }
                if (line[i].Hp < hp0[i] - 0.01f) cut++;
                tally += $"{hp0[i]:0.0}->{line[i].Hp:0.0} ";
            }
            _warnings.Add($"SKYDANCER: {cut}/{line.Count} foes cut by one dash [{tally}]");
            if (cut == 0) _errors.Add("a Skydancer dash through a line of foes cut none of them");
            await Capture("02_skydancer_cut");
            p.Skydancer = false;
            g.ClearEnemies(); await WaitFrames(15);

            // ---- (3) STORM SOVEREIGN: a full slam throws them UP and gives her the jumps to follow ----
            p.StormSovereign = true;
            g.DebugClearLevelUp();
            var pack = new System.Collections.Generic.List<Enemy>();
            for (int i = 0; i < 4; i++)
            {
                var e = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd.Rotated(Vector3.Up, i * 1.57f) * 4f);
                if (e != null) pack.Add(e);
            }
            await WaitFrames(30);
            float y0 = 0f; foreach (var e in pack) y0 += e.GlobalPosition.Y;
            y0 /= Mathf.Max(1, pack.Count);
            p.Mana = p.S.ManaMax;
            Input.ActionPress("charge"); await WaitFrames(140); Input.ActionRelease("charge");   // hold to a FULL charge
            await WaitFrames(10);
            float y1 = 0f; int alive = 0;
            foreach (var e in pack) if (e != null && GodotObject.IsInstanceValid(e)) { y1 += e.GlobalPosition.Y; alive++; }
            y1 /= Mathf.Max(1, alive);
            _warnings.Add($"STORM SOVEREIGN: pack mean Y {y0:0.00} -> {y1:0.00} ({alive} alive), her airborne={p.Airborne}");
            await Capture("03_storm_launch");
            if (alive > 0 && y1 <= y0 + 0.4f) _errors.Add($"the full slam did not launch the pack skyward (mean Y {y0:0.00} -> {y1:0.00})");
            p.StormSovereign = false;
            g.ClearEnemies(); await WaitFrames(10);
        }

        // FROST HIDDEN ROUTES. Absolute Zero is the one worth the harness: it is a three-step chain (bank a charge →
        // a shot freezes in mid-air within 10u → frost damage shatters it into an area freeze) and every step can
        // fail silently. The 10u gate is asserted in BOTH directions — a route that quietly ate charges on shots
        // across the map would look identical in play until she needed one.
        private async Task FrostRoutesScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            if (p.WitchIndex != 5) { _errors.Add($"expected Frost (5), got witch {p.WitchIndex}"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            p.GodMode = true;
            await WaitFrames(40);
            g.DebugClearLevelUp();
            // FIRST PERSON, for the same reason as verdant_routes: the frozen shot hangs in the air in front of her
            // and in tp3 her own body (plus her ambient snow) sits between the lens and it.
            await WaitFrames(20);
            var fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();

            // ---- (1) FROZEN SNIPER: the same spear must hit harder from further away ----
            p.FrozenSniper = true;
            p.S.CritChance = 0f;   // crit variance would swamp a distance comparison
            async Task<float> SpearAt(float dist)
            {
                var e = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * dist);
                if (e == null) return -1f;
                e.Root(60f);
                await WaitFrames(20);
                p.LookAtForTest(e.GlobalPosition + Vector3.Up * 1.0f);
                await WaitFrames(6);
                float h0 = e.Hp;
                p.Mana = p.S.ManaMax;
                Input.ActionPress("charge"); await WaitFrames(140); Input.ActionRelease("charge");
                await WaitFrames(90);   // let it fly the whole way
                float dealt = h0 - (GodotObject.IsInstanceValid(e) ? e.Hp : 0f);
                g.ClearEnemies(); await WaitFrames(12);
                return dealt;
            }
            float nearDmg = await SpearAt(6f);
            float farDmg  = await SpearAt(34f);
            _warnings.Add($"FROZEN SNIPER: spear at 6u dealt {nearDmg:0.0}, at 34u dealt {farDmg:0.0} (+{Player.SniperPerMetre * 100f:0.0}%/m, cap +{Player.SniperMaxBonus * 100f:0}%)");
            if (nearDmg <= 0f || farDmg <= 0f) _errors.Add("a spear failed to land at all — the distance comparison is meaningless");
            else if (farDmg <= nearDmg * 1.15f) _errors.Add($"the far spear was not meaningfully harder ({nearDmg:0.0} -> {farDmg:0.0})");
            p.FrozenSniper = false;

            // ---- (2) FROST FORTRESS: a shatter plates her in RIME ----
            p.FrostFortress = true;
            while (p.ArmorCount > 0) p.Armor.RemoveAt(p.Armor.Count - 1);
            var ice = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 8f);
            await WaitFrames(20);
            if (ice != null)
            {
                ice.AddFreeze(ice.FreezeThreshold * 1.2f, 1f, 3f);
                await WaitFrames(10);
                int armor0 = p.ArmorCount, rime0 = p.RimeCount;
                ice.ShatterInstant(g.LocalPeer);
                await WaitFrames(10);
                _warnings.Add($"FROST FORTRESS: armor {armor0}->{p.ArmorCount}, rime {rime0}->{p.RimeCount} (frozen={ice != null && GodotObject.IsInstanceValid(ice) && ice.Frozen})");
                if (p.RimeCount <= rime0) _errors.Add("shattering a frozen foe granted no rime charge");
                await Capture("00_rime_armor");
            }
            g.ClearEnemies(); await WaitFrames(12);

            // the rime plate must BITE when it breaks: a foe pressing her gets frozen buildup, not just a pop
            var presser = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 2.5f);
            await WaitFrames(20);
            if (presser != null && p.RimeCount > 0)
            {
                presser.Root(60f);
                float ph0 = presser.Hp; float pf0 = presser.FreezeStacks;
                p.GodMode = false;
                p.Hurt(10f, presser.GlobalPosition);
                await WaitFrames(8);
                p.GodMode = true;
                // BOTH halves are asserted separately. An earlier version passed on the damage clause alone and hid
                // the fact that the freeze reads 0.00 afterwards — "the rime bites back" IS the freeze, so a burst
                // that only deals damage is the route half-working, not working.
                bool froze = presser.Frozen || presser.FreezeStacks > pf0 + 0.001f;
                _warnings.Add($"RIME BURST: foe hp {ph0:0.0}->{presser.Hp:0.0}, freeze {pf0:0.00}->{presser.FreezeStacks:0.00}, frozen={presser.Frozen}, threshold={presser.FreezeThreshold:0.00}");
                if (presser.Hp >= ph0 - 0.01f) _errors.Add("the rime plate broke without dealing its burst damage");
                if (!froze) _errors.Add("the rime plate broke without seeding any freeze on the attacker");
                await Capture("01_rime_burst");
            }
            p.FrostFortress = false;
            g.ClearEnemies(); await WaitFrames(12);

            // ---- (3) ABSOLUTE ZERO: bank -> intercept inside 10u -> shatter -> area freeze ----
            p.AbsoluteZero = true;
            p.Combo = 0; p.DebugResetComboRoutes(); p.ZeroCharges = 0;
            p.DebugAddCombo(Player.ZeroEvery + 4);
            await WaitFrames(4);
            var chips = new System.Collections.Generic.List<(string name, float frac, DamageType col, int count)>();
            p.RouteMeters(chips);
            int chipCount = -99; foreach (var m in chips) if (m.name == "INTERCEPT") chipCount = m.count;
            _warnings.Add($"ABSOLUTE ZERO: {Player.ZeroEvery} combo gain banked {p.ZeroCharges} charge(s), chip reports {chipCount}");
            if (p.ZeroCharges < 1) _errors.Add($"{Player.ZeroEvery} combo gain banked no intercept charge");
            if (chipCount != p.ZeroCharges) _errors.Add($"the INTERCEPT chip reports {chipCount} but she has {p.ZeroCharges}");
            await Capture("02_intercept_chip");

            // a shot from WELL outside the reach must be ignored — the charge is not spent on it
            int held = p.ZeroCharges;
            SpawnTestBoltAt(p, p.GlobalPosition + fwd * 34f, -fwd);
            await WaitFrames(12);
            _warnings.Add($"ABSOLUTE ZERO far shot (34u): charges {held} -> {p.ZeroCharges}, frozen shots={FrozenShot.All.Count}");
            if (p.ZeroCharges < held) _errors.Add("a shot 34u away spent an intercept charge — the 10u reach gate is not holding");
            foreach (var b in EnemyBolt.All.ToArray()) if (b != null && GodotObject.IsInstanceValid(b)) b.QueueFree();
            await WaitFrames(6);

            // ...and one inside the reach freezes in mid-air
            held = p.ZeroCharges;
            SpawnTestBoltAt(p, p.GlobalPosition + fwd * 7f, -fwd);
            await WaitFrames(12);
            int frozenShots = FrozenShot.All.Count;
            _warnings.Add($"ABSOLUTE ZERO near shot (7u): charges {held} -> {p.ZeroCharges}, frozen shots={frozenShots}, live bolts={EnemyBolt.All.Count}");
            if (frozenShots < 1) _errors.Add("a threatening shot inside 10u was not frozen");
            if (p.ZeroCharges >= held) _errors.Add("the intercept fired without spending a charge");
            p.LookAtForTest(p.GlobalPosition + fwd * 7f + Vector3.Up * 1.0f);
            await WaitFrames(6);
            await Capture("03_frozen_shot");

            // frost damage shatters it, and everything in the area freezes solid
            var caught = new System.Collections.Generic.List<Enemy>();
            for (int i = 0; i < 3; i++)
            {
                var e = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 7f + fwd.Rotated(Vector3.Up, 1.9f + i) * 3f);
                if (e != null) caught.Add(e);
            }
            await WaitFrames(25);
            int frozenBefore = 0; foreach (var e in caught) if (e != null && GodotObject.IsInstanceValid(e) && e.Frozen) frozenBefore++;
            bool broke = FrozenShot.FrostTouch(p.GlobalPosition + fwd * 7f, 2f);
            await WaitFrames(10);
            int frozenAfter = 0; foreach (var e in caught) if (e != null && GodotObject.IsInstanceValid(e) && e.Frozen) frozenAfter++;
            _warnings.Add($"ABSOLUTE ZERO shatter: touched={broke}, foes frozen {frozenBefore} -> {frozenAfter} of {caught.Count}, frozen shots left={FrozenShot.All.Count}");
            await Capture("04_area_freeze");
            if (!broke) _errors.Add("frost damage on the frozen shot did not shatter it");
            if (frozenAfter <= frozenBefore) _errors.Add("the frozen shot shattered but froze nothing in its area");
            p.AbsoluteZero = false;
            g.ClearEnemies(); await WaitFrames(10);
        }

        // A stand-in for an enemy caster's shot, aimed at her. Real casters have their own wind-ups and ranges; the
        // intercept only cares that a live EnemyBolt is heading her way, so this fires one directly and keeps the
        // assertions about the ROUTE rather than about whichever foe happened to be in range.
        private void SpawnTestBoltAt(Player p, Vector3 at, Vector3 dir)
        {
            var g = Game.I; if (g == null) return;
            var b = new EnemyBolt { Vel = dir.Normalized() * 12f, Dmg = 5f, Radius = 0.5f, Life = 6f };
            g.AddChild(b);
            b.GlobalPosition = at + Vector3.Up * 1.2f;
        }

        // LUNAR HIDDEN ROUTES. Everything here was previously only ever exercised from the CRIMSON scenario, where
        // `LiveCrescents` could not do anything but return 0 — Crimson has no crescents. This runs it on the witch
        // that actually throws them.
        //
        // A recallable crescent comes ONLY from the full-charge sweep (or her blade-fan finisher): `horizontal: true`
        // is set in exactly one place. A tapped primary produces bolts the recall correctly ignores, which is itself
        // worth asserting — the count must mean "blades I can pull back", not "things I have fired".
        private async Task LunarRoutesScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            if (p.WitchIndex != 0) { _errors.Add($"expected Lunar (0), got witch {p.WitchIndex}"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            p.GodMode = true;
            await WaitFrames(40);
            p.ToggleThirdPersonPlay();
            await WaitFrames(20);
            g.DebugClearLevelUp();

            var fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            p.LookAtForTest(p.GlobalPosition + fwd * 25f + Vector3.Up * 1.2f);
            await WaitFrames(6);

            // ---- SILVER REAPER: the chip is route-gated, and the count must be REAL ----
            var meters = new System.Collections.Generic.List<(string name, float frac, DamageType col, int count)>();
            p.SilverReaper = false;
            p.RouteMeters(meters);
            if (meters.Exists(m => m.name == "BLADES")) _errors.Add("the BLADES chip is showing with Silver Reaper OFF");

            // a TAPPED primary first: those bolts are not horizontal, so the count must stay at zero
            p.SilverReaper = true;
            Input.ActionPress("cast"); await WaitFrames(60); Input.ActionRelease("cast"); await WaitFrames(6);
            int afterTaps = p.LiveCrescents();
            _warnings.Add($"BLADES after tapped primaries: {afterTaps} (tapped bolts are not recallable)");
            if (afterTaps != 0) _errors.Add($"tapped primaries counted as recallable blades ({afterTaps})");

            // now FULL-CHARGE sweeps — these are the crescents the recall is for
            int fired = 0;
            for (int i = 0; i < 3 && p.LiveCrescents() < 3; i++)
            {
                g.DebugClearLevelUp();
                p.LookAtForTest(p.GlobalPosition + fwd.Rotated(Vector3.Up, -0.3f + i * 0.3f) * 25f + Vector3.Up * 1.2f);
                Input.ActionPress("charge"); await WaitFrames(150); Input.ActionRelease("charge");
                await WaitFrames(4);
                fired++;
                if (p.LiveCrescents() > 0) break;
            }
            int live = p.LiveCrescents();
            meters.Clear(); p.RouteMeters(meters);
            int chipCount = -99; foreach (var m in meters) if (m.name == "BLADES") chipCount = m.count;
            _warnings.Add($"BLADES live={live} after {fired} full-charge sweep(s); chip reports {chipCount}");
            await Capture("00_blades_chip_live");
            if (live <= 0) _errors.Add("no recallable crescent in the air after a full-charge sweep — the count is unproven");
            if (chipCount != live) _errors.Add($"the chip reports {chipCount} but there are {live} live blades");

            // ---- the RECALL itself: pressing charge turns them around ----
            Input.ActionPress("charge"); await WaitFrames(3);
            await Capture("01_recall_pressed");
            int afterRecall = p.LiveCrescents();
            Input.ActionRelease("charge"); await WaitFrames(4);
            _warnings.Add($"RECALL: live {live} -> {afterRecall} (a recalled blade leaves the recallable set)");
            if (afterRecall >= live) _errors.Add($"the recall did not claim the live blades ({live} -> {afterRecall})");

            // ---- LUNAR COLOSSUS: the chip, and the orb on crossing 50 ----
            g.DebugClearLevelUp();
            var mark = g.SpawnEnemyForTest("brute", p.GlobalPosition + fwd * 9f);
            await WaitFrames(25);
            p.LookAtForTest(mark.GlobalPosition + Vector3.Up * 1.2f);
            p.LunarColossus = true;
            p.Combo = 0; p.DebugResetComboRoutes();
            await WaitFrames(3);
            p.DebugAddCombo(30);
            await WaitFrames(2);
            meters.Clear(); p.RouteMeters(meters);
            float orbFrac = -1f; foreach (var m in meters) if (m.name == "ORB") orbFrac = m.frac;
            await Capture("02_orb_chip_partial");
            _warnings.Add($"ORB chip at combo {p.Combo}: frac={orbFrac:0.00} (expect ~0.60)");
            if (orbFrac < 0f) _errors.Add("the ORB chip did not appear with Lunar Colossus unlocked");
            float mh0 = mark.Hp;
            p.DebugAddCombo(25);   // crosses 50
            await WaitFrames(8);
            await Capture("03_colossus_orb");
            _warnings.Add($"COLOSSUS: combo={p.Combo} foeHp {mh0:0.0} -> {mark.Hp:0.0}");
            if (mark.Hp >= mh0 - 0.01f) _errors.Add("crossing 50 Combo fired no colossus orb");

            p.SilverReaper = false; p.LunarColossus = false;
            g.ClearEnemies(); await WaitFrames(10);
        }

        // CRIMSON BLOOD-STACK DUMP. Four claims, each asserted rather than eyeballed:
        //   (1) a light tap spends NOTHING (it used to always spend >=1, so her main AoE bled the bank);
        //   (2) a full hold cashes the WHOLE bank (the spend ceiling was a hard-coded 6 against a cap of 12);
        //   (3) the HUD previews the spend live while she holds, so the tap/hold split is learnable;
        //   (4) overflow at the cap MENDS instead of being silently voided.
        private async Task BloodDumpScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            if (!p.CrimsonWitch) { _errors.Add($"expected Crimson, got witch {p.WitchIndex}"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            p.GodMode = true;
            await WaitFrames(40);
            p.ToggleThirdPersonPlay();
            await WaitFrames(20);

            int cap = p.MaxBloodStacks;
            _warnings.Add($"CAP: MaxBloodStacks={cap} DumpCharge={Player.DumpCharge:0.00} AuraRadius={p.AuraRadius:0.0}");

            // ---- the BLOOD AURA read: idle (nobody inside) vs occupied vs the kill flare ----
            // It used to be a constantly-burning torus. These three captures are the whole point of the change: the
            // idle frame should be a faint stain, the occupied frame should light its boundary, and the flare should
            // be unmistakable. Judge them by eye — an assertion cannot tell you a ring is ugly.
            // FRAMED FOR JUDGEMENT, not for realism. At her base 5.4u the ring sits inside her own robe bloom and the
            // capture cannot answer "does this look good" at all — the first run of this scenario was unjudgeable for
            // exactly that reason. Widen the aura and pitch the camera down so the band is clear of her.
            float auraKeep = p.AuraBonusR;
            p.AuraBonusR = auraKeep + 7f;
            var afwd = -p.GlobalTransform.Basis.Z; afwd.Y = 0f; afwd = afwd.Normalized();
            p.LookAtForTest(p.GlobalPosition + afwd * 4f - Vector3.Up * 7f);   // steep down-pitch: the ground ring fills frame
            await WaitFrames(30);
            await Capture("a0_aura_idle_empty");
            for (int i = 0; i < 3; i++) g.SpawnEnemyForTest("shade", p.GlobalPosition + afwd.Rotated(Vector3.Up, -0.4f + i * 0.4f) * (p.AuraRadius * 0.55f));
            await WaitFrames(50);
            p.LookAtForTest(p.GlobalPosition + afwd * 4f - Vector3.Up * 7f);
            await Capture("a1_aura_occupied");
            p.FlashAura(); await WaitFrames(3);
            await Capture("a2_aura_kill_flare");
            g.ClearEnemies(); await WaitFrames(110);
            p.LookAtForTest(p.GlobalPosition + afwd * 4f - Vector3.Up * 7f);
            await Capture("a3_aura_settled_back");
            p.AuraBonusR = auraKeep;
            await WaitFrames(10);

            // ---- (1) a light tap must NOT drain the bank ----
            p.BloodStacks = cap;
            await Capture("00_full_bank_idle");
            Input.ActionPress("charge"); await WaitFrames(12);        // ~short hold, under the dump threshold
            float tapCharge = p.ChargeAmt;
            await Capture("01_tap_hold_no_preview");
            Input.ActionRelease("charge"); await WaitFrames(30);
            int afterTap = p.BloodStacks;
            _warnings.Add($"TAP: charge={tapCharge:0.00} stacks {cap} -> {afterTap}");
            if (tapCharge >= Player.DumpCharge) _warnings.Add($"tap reached {tapCharge:0.00} — over the dump threshold, claim (1) not exercised");
            else if (afterTap != cap) _errors.Add($"a tap drained the bank: {cap} -> {afterTap} (should be untouched)");

            // ---- (2)+(3) a FULL hold previews the spend, then cashes the whole bank ----
            // NO FOES FOR THIS ONE. The first cut of this scenario dumped into five shades and read the bank back as
            // 5 of 12 still banked — the nova had KILLED them, and every kill inside her aura banks a stack
            // (OnBloodAuraKill). The dump had in fact cashed all 12 and instantly earned 5 back. The spend assertion
            // now runs against an empty arena; the armed dump below is what proves the nova.
            p.BloodStacks = cap;
            Input.ActionPress("charge");
            await WaitFrames(45);                                     // partway: the preview should be lit but partial
            int midPrev = PreviewCount(p, cap);
            await Capture("02_hold_partial_preview");
            _warnings.Add($"MID-HOLD: charge={p.ChargeAmt:0.00} previewed={midPrev}");
            await WaitFrames(120);                                    // …to a full charge
            float fullCharge = p.ChargeAmt;
            int fullPrev = PreviewCount(p, cap);
            await Capture("03_hold_full_preview");
            _warnings.Add($"FULL-HOLD: charge={fullCharge:0.00} previewed={fullPrev} of {cap}");
            Input.ActionRelease("charge"); await WaitFrames(30);
            int afterDump = p.BloodStacks;
            await Capture("04_after_dump");
            _warnings.Add($"DUMP (empty arena): stacks {cap} -> {afterDump}");
            if (fullCharge < 0.95f) _errors.Add($"never reached a full charge ({fullCharge:0.00}) — claim (2) not exercised");
            else
            {
                // A full-charge hold immediately re-banks ONE stack by design (the `_charge >= 0.95f` rebate in the
                // release path), so a cashed bank settles at 1, not 0. Anything above that is unspent.
                if (afterDump > 1) _errors.Add($"a full hold left {afterDump} stacks banked; it must cash the whole bank (1 is the full-charge rebate)");
                if (fullPrev < cap) _errors.Add($"HUD previewed {fullPrev} of {cap} at full charge — preview disagrees with the spend");
                if (midPrev <= 0 || midPrev >= cap) _warnings.Add($"partial preview was {midPrev} (expected between 1 and {cap - 1})");
            }

            // ---- the armed dump: the nova must actually kill, and the kills must bank back through the aura ----
            var fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            for (int i = 0; i < 5; i++) g.SpawnEnemyForTest("shade", p.GlobalPosition + fwd.Rotated(Vector3.Up, -0.5f + i * 0.25f) * 6f);
            await WaitFrames(25);
            int foesBefore = g.DebugAliveCount(false);
            p.BloodStacks = cap;
            await Capture("05_armed_before_dump");
            Input.ActionPress("charge"); await WaitFrames(165);
            await Capture("06_armed_full_hold");
            Input.ActionRelease("charge"); await WaitFrames(6);
            await Capture("07_armed_nova");
            await WaitFrames(40);
            int foesAfter = g.DebugAliveCount(false);
            _warnings.Add($"ARMED DUMP: foes {foesBefore} -> {foesAfter}, stacks now {p.BloodStacks} (aura re-banks on each kill)");
            if (foesAfter >= foesBefore) _errors.Add($"the stack-dump nova killed nothing ({foesBefore} -> {foesAfter})");

            // ---- BLOODLETTER: the lash must open wounds, and ONLY with the route ----
            // Her primary applies Bleed through no other path, so this is a clean before/after: same swing, same
            // foe, route off then on.
            //
            // THE TARGET IS PINNED EVERY FRAME. Earlier cuts just spawned a brute and held the fire button, and the
            // lash landed nothing at all — a brute is a live AI that walks out of her ~57-degree arc, and the swing
            // cadence was slowed globally this session, so a fixed press window is a coin flip on whether she
            // connects. Pinning the foe in front of her and re-aiming each frame makes the test measure the ROUTE
            // rather than the pathing.
            g.ClearEnemies(); await WaitFrames(20);
            // BACK TO FIRST PERSON for the swing test. FireBloodLash measures its arc from `_cam`, and in tp3 the
            // camera sits several units BEHIND her — a foe pinned 4u in front of the witch is nearly 9u from the
            // camera, right at the 8.6u reach limit, so the lash swung at empty air all run. In FP the camera is at
            // her head, which is the geometry the ability was tuned against.
            // CLEAR ANY PENDING LEVEL-UP FIRST. The armed dump above kills five shades, and that XP opens the
            // level-up card screen — which takes the game out of GameState.Playing, so Player.Combat never runs and
            // every swing in this section silently did nothing. The scenario reported "the lash landed no damage"
            // and I chased the arc, the reach, the camera and the AI pathing before checking the game state.
            g.DebugClearLevelUp();
            p.ToggleThirdPersonPlay();
            await WaitFrames(20);
            p.Bloodletter = false;
            var bfwd = -p.GlobalTransform.Basis.Z; bfwd.Y = 0f; bfwd = bfwd.Normalized();
            var be = g.SpawnEnemyForTest("brute", p.GlobalPosition + bfwd * 3f);
            await WaitFrames(25);
            p.LookAtForTest(be.GlobalPosition + Vector3.Up * 1.2f);
            await WaitFrames(6);

            async Task<float> Swing(int frames)
            {
                Input.ActionPress("cast");
                await NextFrame(); _frame++;
                _warnings.Add($"  swing state: state={g.State} castPressed={Input.IsActionPressed("cast")} charging={p.Charging} primary={DamageTypes.Name(p.PrimaryType)}");
                for (int f = 0; f < frames; f++)
                {
                    if (be != null && GodotObject.IsInstanceValid(be) && !be.Dead)
                    {
                        var pin = p.GlobalPosition + bfwd * 3f;
                        be.GlobalPosition = new Vector3(pin.X, g.SurfaceHeight(pin, 1e9f), pin.Z);
                        p.LookAtForTest(be.GlobalPosition + Vector3.Up * 1.2f);
                    }
                    await NextFrame(); _frame++;
                }
                Input.ActionRelease("cast");
                await NextFrame(); _frame++;
                return be != null && GodotObject.IsInstanceValid(be) ? be.Hp : -1f;
            }

            _warnings.Add($"BLOODLETTER target: brute hp={be.Hp:0.0} ward={be.WardArmor}/{be.WardArmorMax} — a warded foe eats hits without losing HP");
            int combo0 = p.Combo;
            float hp0 = be.Hp;
            float hpAfterOff = await Swing(70);
            bool bledOff = be != null && GodotObject.IsInstanceValid(be) && be.Bleeding;
            _warnings.Add($"BLOODLETTER off: bleeding={bledOff} foeHp {hp0:0.0} -> {hpAfterOff:0.0} combo {combo0} -> {p.Combo} ward={be.WardArmor}");
            if (bledOff) _errors.Add("the lash bled WITHOUT the route — some other path is applying it");
            bool swungOff = p.Combo > combo0 || Mathf.Abs(hp0 - hpAfterOff) > 0.01f;   // combo rises on every landed hit, even one a ward absorbs
            if (!swungOff) _errors.Add("the control pass landed NO HIT at all (combo did not move) — the test never swung");

            await WaitFrames(80);   // let any wound lapse before arming the route (a non-crit wound lasts 1s)
            p.Bloodletter = true;
            int combo1 = p.Combo;
            float hp1 = be != null && GodotObject.IsInstanceValid(be) ? be.Hp : -1f;
            float hpAfterOn = await Swing(70);
            bool bledOn = be != null && GodotObject.IsInstanceValid(be) && be.Bleeding;
            _warnings.Add($"BLOODLETTER on:  bleeding={bledOn} foeHp {hp1:0.0} -> {hpAfterOn:0.0} combo {combo1} -> {p.Combo} ward={be.WardArmor}");
            bool swungOn = p.Combo > combo1 || Mathf.Abs(hp1 - hpAfterOn) > 0.01f;
            if (!swungOn) _errors.Add("the route pass landed NO HIT at all — the bleed claim is unproven");
            else if (!bledOn) _errors.Add("Bloodletter did not apply Bleed on a landed lash");
            await Capture("09_bloodletter_bleed");

            // ---- the wound must DEEPEN with each hit, and stop at the cap ----
            float woundAfterFirst = be != null && GodotObject.IsInstanceValid(be) ? be.BleedRemaining : -1f;
            be.Hp = be.MaxHp;   // keep the target alive long enough to stack a full wound onto it
            g.DebugClearLevelUp();
            await Swing(150);
            float woundLong = be != null && GodotObject.IsInstanceValid(be) ? be.BleedRemaining : -1f;
            _warnings.Add($"BLOODLETTER stack: wound {woundAfterFirst:0.00}s -> {woundLong:0.00}s (cap {Enemy.BleedStackCap:0})");
            if (woundLong <= woundAfterFirst + 0.01f) _errors.Add($"the wound did not deepen with repeated hits ({woundAfterFirst:0.00} -> {woundLong:0.00})");
            if (woundLong > Enemy.BleedStackCap + 0.01f) _errors.Add($"the wound ran past its {Enemy.BleedStackCap:0}s cap ({woundLong:0.00}s)");

            // THE CAP ITSELF, proven directly. The swing above only reached ~5s — she lands 4-5 hits in that window at
            // the current cadence — so the cap was asserted against but never actually exercised.
            var ce = g.SpawnEnemyForTest("brute", p.GlobalPosition + bfwd * 6f);
            await WaitFrames(10);
            for (int i = 0; i < 25; i++) ce.Bleed(1f, 1f, false, 0, 1f, false, true);
            float capped = ce.BleedRemaining;
            _warnings.Add($"BLOODLETTER cap: 25 stacking hits -> {capped:0.00}s (cap {Enemy.BleedStackCap:0})");
            if (Mathf.Abs(capped - Enemy.BleedStackCap) > 0.05f) _errors.Add($"25 stacking hits gave {capped:0.00}s, expected exactly the {Enemy.BleedStackCap:0}s cap");

            // The wound must READ: a shallow wound and a deep one must not look the same on the nameplate.
            var shallow = g.SpawnEnemyForTest("brute", p.GlobalPosition + bfwd.Rotated(Vector3.Up, -0.45f) * 6f);
            var deep = g.SpawnEnemyForTest("brute", p.GlobalPosition + bfwd.Rotated(Vector3.Up, 0.45f) * 6f);
            await WaitFrames(20);
            shallow.Bleed(1f, 1f, false, 0, 1f, false, true);
            for (int i = 0; i < 25; i++) deep.Bleed(1f, 1f, false, 0, 1f, false, true);
            p.LookAtForTest((shallow.GlobalPosition + deep.GlobalPosition) * 0.5f + Vector3.Up * 1.6f);
            await WaitFrames(2);
            _warnings.Add($"WOUND DEPTH: shallow={shallow.BleedRemaining:0.00}s deep={deep.BleedRemaining:0.00}s (pip bar = t/{Enemy.BleedStackCap:0})");
            await Capture("17_wound_depth");
            if (deep.BleedRemaining <= shallow.BleedRemaining + 0.5f) _errors.Add("the two wounds are not actually different depths — the capture proves nothing");

            // SANCTUARY must show as an ally chip. Its 12% damage reduction was an invisible stat before it was a
            // registered keyword — nothing anywhere told you it was on.
            p.SanctuaryT = 6f;
            await WaitFrames(2);
            bool sancOn = StatusReg.ByName("Sanctuary") != null && StatusReg.ByName("Sanctuary").Ally(p).On;
            _warnings.Add($"SANCTUARY chip: registered={StatusReg.ByName("Sanctuary") != null} reads on={sancOn} t={p.SanctuaryT:0.0}s");
            if (!sancOn) _errors.Add("Sanctuary is not reading as an active ally buff");
            await Capture("18_sanctuary_chip");
            p.SanctuaryT = 0f;

            // ---- SILVER REAPER's blade count + ARCHON's reach ring ----
            // Both are route-gated UI: nothing on screen unless the path is on.
            var meters = new System.Collections.Generic.List<(string name, float frac, DamageType col, int count)>();
            p.RouteMeters(meters);
            int before = meters.Count;
            p.SilverReaper = true;
            meters.Clear(); p.RouteMeters(meters);
            bool blades = meters.Exists(mm => mm.name == "BLADES");
            _warnings.Add($"SILVER REAPER chip: meters {before} -> {meters.Count}, BLADES present={blades}, live={p.LiveCrescents()}");
            if (!blades) _errors.Add("the BLADES chip did not appear with Silver Reaper unlocked");
            await WaitFrames(2);
            await Capture("19_blades_chip");
            p.SilverReaper = false;
            meters.Clear(); p.RouteMeters(meters);
            if (meters.Exists(mm => mm.name == "BLADES")) _errors.Add("the BLADES chip is still there with the path OFF");

            p.DebugForceReachRing = true;
            await WaitFrames(30);
            p.LookAtForTest(p.GlobalPosition + bfwd * 14f - Vector3.Up * 5f);
            await WaitFrames(4);
            await Capture("20_archon_reach_ring");
            p.DebugForceReachRing = false;
            await WaitFrames(60);
            await Capture("21_archon_reach_gone");

            // A stacking hit must never SHORTEN a longer wound from another source. Blood Rot runs 14s+, well past
            // the 10s stack cap, so a naive Min() would cut it every time she swung.
            be.Bleed(1f, 14f, true, 0);
            float rotBefore = be.BleedRemaining;
            be.Bleed(1f, 1f, false, 0, 1f, false, true);
            float rotAfter = be.BleedRemaining;
            _warnings.Add($"BLOODLETTER vs long wound: {rotBefore:0.00}s -> {rotAfter:0.00}s after a stacking hit");
            if (rotAfter < rotBefore - 0.01f) _errors.Add($"a stacking hit CUT a longer wound ({rotBefore:0.00} -> {rotAfter:0.00}) — the cap must never shorten one");

            // VFX LOAD: every bleeding foe flicks a crimson slash every 0.3s. She is melee and hits several at once,
            // so this is the one thing about the route that could read as spam — judge the crowd frame by eye.
            // BRUTES, not shades: a shade dies to two lash hits, so every earlier version of this counted ZERO foes
            // bleeding and captured an empty field — the crowd it was meant to photograph had already been killed.
            var crowd = new System.Collections.Generic.List<Enemy>();
            for (int i = 0; i < 5; i++) crowd.Add(g.SpawnEnemyForTest("brute", p.GlobalPosition + bfwd.Rotated(Vector3.Up, -0.5f + i * 0.25f) * 4.5f));
            await WaitFrames(25);
            g.DebugClearLevelUp();
            // sweep the arc so the whole rank takes a hit, pinning each in turn
            for (int i = 0; i < crowd.Count; i++)
            {
                be = crowd[i];
                if (be == null || !GodotObject.IsInstanceValid(be) || be.Dead) continue;
                p.LookAtForTest(be.GlobalPosition + Vector3.Up * 1.2f);
                await Swing(26);
            }
            int bleeding = 0;   // counted BEFORE the capture: a Capture costs ~0.26s of real time, most of a wound's life
            foreach (var en in g.Enemies) if (en != null && GodotObject.IsInstanceValid(en) && !en.Dead && en.Bleeding) bleeding++;
            // back out to tp3 and stand off, or the capture is a close-up of one torso and the slash flicks — the
            // whole point of the frame — are not in shot.
            g.DebugClearLevelUp();   // the sweep itself levels her again; without this the capture is the card screen
            p.ToggleThirdPersonPlay();
            p.GlobalPosition = p.GlobalPosition - bfwd * 7f;
            await WaitFrames(4);
            g.DebugClearLevelUp();
            p.LookAtForTest(p.GlobalPosition + bfwd * 10f + Vector3.Up * 0.6f);
            await WaitFrames(4);
            await Capture("10_bloodletter_crowd_vfx");
            p.ToggleThirdPersonPlay();
            _warnings.Add($"BLOODLETTER crowd: {bleeding} foes bleeding at once (each flicks a slash every 0.3s)");
            p.Bloodletter = false;
            g.ClearEnemies();
            p.ToggleThirdPersonPlay();   // restore the view the rest of the scenario captures in
            await WaitFrames(20);

            // ---- SANGUINE LORD: brimming the bar grants armor and fires a free full Tide, WITHOUT spending it ----
            g.DebugClearLevelUp();
            p.SanguineLord = true;
            var sfwd = -p.GlobalTransform.Basis.Z; sfwd.Y = 0f; sfwd = sfwd.Normalized();
            var ring = new System.Collections.Generic.List<Enemy>();
            for (int i = 0; i < 4; i++) ring.Add(g.SpawnEnemyForTest("brute", p.GlobalPosition + sfwd.Rotated(Vector3.Up, i * 1.57f) * 5f));
            await WaitFrames(30);
            while (p.ArmorCount > 0) p.Armor.RemoveAt(p.Armor.Count - 1);   // empty the pool so the grant is visible
            p.BloodStacks = p.MaxBloodStacks - 1;                            // one short of the brim
            int armorBefore = p.ArmorCount; int brim0 = p.BrimCount; int grants0 = p.ArmorGrants;
            float ringHp0 = 0f; foreach (var en in ring) if (en != null && GodotObject.IsInstanceValid(en)) ringHp0 += en.Hp;
            // Set the combo IMMEDIATELY before each capture: it decays on its own timer, and an earlier version set
            // it several frames (and a 0.26s PNG write) ahead of the shot, so the chip photographed empty and looked
            // like a broken fill bar.
            p.CrimsonGod = true;
            p.Combo = 27; await WaitFrames(1);
            await Capture("11_brim_before");
            p.BloodReward(1f);                                               // …and over it goes
            p.Combo = 27; await WaitFrames(2);
            await Capture("11b_brim_meter_tell");   // NO banner: the Blood meter itself must carry the event
            await WaitFrames(3);
            float ringHp1 = 0f; foreach (var en in ring) if (en != null && GodotObject.IsInstanceValid(en)) ringHp1 += en.Hp;
            await Capture("12_brim_fires");
            _warnings.Add($"BRIM: stacks={p.BloodStacks}/{p.MaxBloodStacks} armor {armorBefore} -> {p.ArmorCount} (grants +{p.ArmorGrants - grants0}) ringHp {ringHp0:0.0} -> {ringHp1:0.0}");
            if (p.BrimCount != brim0 + 1) _errors.Add($"brimming fired {p.BrimCount - brim0} times, expected exactly 1");
            // Counted as a GRANT, not as a pool level — the surrounding rank breaks her charges, and across the two
            // PNG writes between the brim and this read a brute would routinely pop the very charge being asserted.
            if (p.ArmorGrants <= grants0) _errors.Add("brimming granted no armor charge");
            if (ringHp1 >= ringHp0 - 0.01f) _errors.Add("brimming fired no Tide — the surrounding rank took no damage");
            if (p.BloodStacks < p.MaxBloodStacks) _errors.Add($"brimming SPENT the bank ({p.BloodStacks}/{p.MaxBloodStacks}) — it must leave it full");

            // …and it must NOT re-fire while she simply sits at the cap. Counted via BrimCount, NOT armor: the ring
            // of brutes breaks her charges, so armor can fall even as the brim re-fires, and an earlier version of
            // this check passed on a NET DECREASE that would have hidden exactly that.
            int brimAtCap = p.BrimCount;
            for (int i = 0; i < 5; i++) { p.BloodReward(1f); await WaitFrames(40); }
            _warnings.Add($"BRIM at cap: 5 more banked stacks -> brims {brimAtCap} -> {p.BrimCount} (must not move)");
            if (p.BrimCount != brimAtCap) _errors.Add($"the brim re-fired {p.BrimCount - brimAtCap}x while already at the cap");
            p.SanguineLord = false;
            g.ClearEnemies(); await WaitFrames(20);

            // the TAB page must name the paths she found and say what they do — that is where an unlocked mechanic
            // is explained now that nothing announces itself on the HUD.
            p.DebugMarkRoutesDone();
            g.State = GameState.Stats;
            await WaitFrames(12);
            await Capture("16_grimoire_hidden_paths");
            g.State = GameState.Playing;
            await WaitFrames(6);

            // ---- CRIMSON GOD: the 50-Combo blood lashing ----
            g.DebugClearLevelUp();
            p.CrimsonGod = true;
            var lfwd = -p.GlobalTransform.Basis.Z; lfwd.Y = 0f; lfwd = lfwd.Normalized();
            p.LookAtForTest(p.GlobalPosition + lfwd * 20f + Vector3.Up * 1.0f);
            await WaitFrames(6);
            // a file of foes down the aim line (in range), plus one well past the 30u reach and one off to the side —
            // "pierces ALL in its path" has to mean the path, not the whole field.
            var line = new System.Collections.Generic.List<Enemy>();
            for (int i = 0; i < 4; i++) line.Add(g.SpawnEnemyForTest("brute", p.GlobalPosition + lfwd * (6f + i * 5f)));
            var farFoe = g.SpawnEnemyForTest("brute", p.GlobalPosition + lfwd * (30f * p.S.SpellRange + 14f));
            var sideFoe = g.SpawnEnemyForTest("brute", p.GlobalPosition + lfwd.Rotated(Vector3.Up, 1.4f) * 9f);
            await WaitFrames(30);
            p.LookAtForTest(p.GlobalPosition + lfwd * 20f + Vector3.Up * 1.0f);
            await WaitFrames(4);
            var lineHp0 = new System.Collections.Generic.List<float>(); foreach (var en in line) lineHp0.Add(en.Hp);
            float farHp0 = farFoe.Hp, sideHp0 = sideFoe.Hp;
            await Capture("13_lashing_before");
            // The X flies from her to the end of the lash in 0.16s, so WHEN the frame is grabbed decides what is in
            // it. Catch it early (still near her, reading as a clean X) and late (out among the rank).
            p.FireBloodLashing();
            await WaitFrames(2);
            await Capture("14_lashing_x_near");
            // FROM THE SIDE. Judging a red VFX from behind the caster is hopeless here — her robe, her aura band and
            // the crit numbers are all the same red and all sit exactly where the X spawns. The VFX nodes are placed
            // in WORLD space, so firing and then swinging the camera 80 degrees photographs the same effect against
            // ground that is not red. This is the only frame in the set that can actually answer "does it read".
            p.FireBloodLashing();
            p.LookAtForTest(p.GlobalPosition + lfwd.Rotated(Vector3.Up, 1.4f) * 12f + Vector3.Up * 2f);
            await WaitFrames(3);
            await Capture("15_lashing_x_side");
            int struck = 0, bled = 0;
            for (int i = 0; i < line.Count; i++)
            {
                var en = line[i];
                if (en == null || !GodotObject.IsInstanceValid(en)) continue;
                if (en.Hp < lineHp0[i] - 0.01f) struck++;
                if (en.Bleeding) bled++;
            }
            _warnings.Add($"LASHING: struck {struck}/{line.Count} in the file, bleeding {bled}/{line.Count}; far foe {farHp0:0.0}->{farFoe.Hp:0.0}; side foe {sideHp0:0.0}->{sideFoe.Hp:0.0}");
            if (struck < line.Count) _errors.Add($"the lashing pierced only {struck} of {line.Count} foes in its path — it must pierce all");
            if (bled < line.Count) _errors.Add($"the lashing bled only {bled} of {line.Count} foes it struck");
            if (farFoe.Hp < farHp0 - 0.01f) _errors.Add("the lashing hit a foe beyond its 30u reach");
            if (sideFoe.Hp < sideHp0 - 0.01f) _errors.Add("the lashing hit a foe off its aim line — it is a lash, not a nova");

            // the milestone must fire on CROSSING 50 combo, and only once per 50
            g.ClearEnemies(); await WaitFrames(15);
            var mark = g.SpawnEnemyForTest("brute", p.GlobalPosition + lfwd * 7f);
            await WaitFrames(20);
            // RE-AIM. The side capture above left the camera swung 80 degrees off the line, so the milestone lash
            // fired correctly but into empty ground — and this test infers "it fired" from the target taking damage,
            // so it read as a miss as a failure to fire.
            p.LookAtForTest(mark.GlobalPosition + Vector3.Up * 1.2f);
            await WaitFrames(4);
            // THE CANTRIP CONTRACT. This route charges the way a minor does (accumulate combo gain, fire at the
            // threshold, zero) — NOT off the live Combo counter. That distinction is the whole point of the test:
            // the counter resets to 0 whenever the combo window lapses, so keying on it silently demanded 50 hits in
            // one unbroken chain, which no actual cantrip in the game requires. So: charge partway, BREAK the chain,
            // and the banked progress must survive and still pay out.
            p.Combo = 0; p.DebugResetComboRoutes();
            float mh0 = mark.Hp;
            p.DebugAddCombo(30);   await WaitFrames(3);
            bool firedEarly = mark.Hp < mh0 - 0.01f;
            p.Combo = 0;           await WaitFrames(3);   // the chain BREAKS — progress toward the lashing must not
            bool firedOnBreak = mark.Hp < mh0 - 0.01f;
            p.DebugAddCombo(30);   await WaitFrames(3);   // ...and the second half still gets there
            bool firedOnFill = mark.Hp < mh0 - 0.01f;
            _warnings.Add($"LASHING charge: fired at 30={firedEarly}, fired on chain break={firedOnBreak}, fired at 60 across a break={firedOnFill} (combo={p.Combo})");
            if (firedEarly) _errors.Add("the lashing fired at 30 combo gain, short of its 50 threshold");
            if (firedOnBreak) _errors.Add("the lashing fired merely because the combo chain broke");
            if (!firedOnFill) _errors.Add("banked lashing charge was LOST when the combo chain broke (it must accumulate like a minor)");
            p.CrimsonGod = false;
            g.ClearEnemies(); await WaitFrames(20);

            // ---- (4) overflow at the cap must MEND, not vanish ----
            p.BloodStacks = cap;
            p.Hp = p.S.MaxHp * 0.5f;
            float hpBefore = p.Hp;
            for (int i = 0; i < 6; i++) { p.BloodReward(1f); await NextFrame(); _frame++; }
            float hpAfter = p.Hp;
            _warnings.Add($"OVERFLOW: hp {hpBefore:0.0} -> {hpAfter:0.0} over 6 banked stacks at cap");
            if (hpAfter <= hpBefore + 0.01f) _errors.Add("overflow at cap healed nothing — banked stacks are still being voided");
            await Capture("08_overflow_mend");
        }

        // Mirror of Hud.DrawBloodStacks' preview maths, so the assertion checks what is actually DRAWN rather than
        // re-deriving the rule from the same constants the HUD might have got wrong.
        private static int PreviewCount(Player p, int max)
        {
            if (!p.Charging || p.ChargeAmt < Player.DumpCharge || p.BloodStacks <= 0) return 0;
            float ct = Mathf.InverseLerp(Player.DumpCharge, 1f, Mathf.Clamp(p.ChargeAmt, 0f, 1f));
            return Mathf.Min(p.BloodStacks, 1 + Mathf.FloorToInt(ct * (max - 1)));
        }

        private async Task CrimsonRiteScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            p.GodMode = true;                              // a live boss + horde would otherwise flatten her mid-scenario
            await WaitFrames(40);
            g.DebugRevealAround(p.GlobalPosition, 260f);

            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            Vector3 arena = p.GlobalPosition + fwd * 34f;
            g.DebugArmCrimsonRite(arena, 26);
            await WaitFrames(45);
            int addsBefore = g.DebugAliveCount(false), bossBefore = g.DebugAliveCount(true);
            await Capture("00_sigils_open");
            _warnings.Add($"OPEN: sigils={g.RiteTotal} lit={g.RiteLit} riteOpen={g.RiteOpen} adds={addsBefore} bossTier={bossBefore}");
            if (g.RiteTotal < 1) _errors.Add("no rite sigils spawned");
            if (bossBefore < 2) _errors.Add($"expected boss + miniboss alive, got {bossBefore}");

            // --- light every sigil by standing in each for its fill time (any warden, any sigil) ---
            int guard = 0;
            while (g.RiteLit < g.RiteTotal && guard++ < 8)
            {
                var sg = g.DebugFirstUnlitSigil(); if (sg == null) break;
                var stand = sg.GlobalPosition;
                p.GlobalPosition = new Vector3(stand.X, g.SurfaceHeight(stand, 1e9f) + 0.2f, stand.Z);
                await WaitFrames(30);
                await Capture($"01_charging_{guard}");   // mid-fill: rim teeth + minimap arc should be partly lit
                _warnings.Add($"CHARGING sigil#{guard}: charge={sg.Charge:0.00} lit={sg.Lit}");
                int f2 = 0;
                for (; f2 < 400 && !sg.Lit; f2++) { p.GlobalPosition = new Vector3(stand.X, g.SurfaceHeight(stand, 1e9f) + 0.2f, stand.Z); await NextFrame(); _frame++; }
                if (!sg.Lit)
                {
                    _errors.Add($"sigil {guard} never lit ({f2} frames, charge={sg.Charge:0.00}, state={g.State}, downed={p.Downed}, grabbed={p.GrabbedBy}, dist={p.GlobalPosition.DistanceTo(sg.GlobalPosition):0.0})");
                    break;
                }
            }
            // BeginRiteDraw clears the sigil set the instant it fires, so RiteTotal is 0 here by design — the fact that the
            // pentagram is drawing IS the proof every sigil lit.
            _warnings.Add($"LIT: drawing={g.RiteDrawing} (sigils cleared on fire, so Rite{{Lit,Total}} read 0)");
            if (!g.RiteDrawing) { _errors.Add("all sigils lit but the pentagram never started drawing"); return; }

            // --- back off AND up so the whole 52u figure is in frame (pinned each frame against gravity) ---
            Vector3 view = arena - fwd * 52f;
            void Perch() { p.GlobalPosition = new Vector3(view.X, g.SurfaceHeight(view, 1e9f) + 26f, view.Z); }
            // Pace these by the DRAW's own progress, not by frame counts — this scene runs 40-110fps depending on horde size,
            // so a fixed frame count landed all three captures inside the first second of a 3.4s draw.
            async Task PerchUntil(float prog, int maxFrames)
            {
                for (int i = 0; i < maxFrames && g.RiteDrawing && g.RiteDrawProgress < prog; i++) { Perch(); await NextFrame(); _frame++; }
            }
            Perch();
            await PerchUntil(0.30f, 900); await Capture("02_pentagram_early");   // circle sweeping
            await PerchUntil(0.65f, 900); await Capture("03_pentagram_mid");     // chords striking
            await PerchUntil(0.97f, 900); await Capture("04_pentagram_full");    // figure closed / about to dispel
            _warnings.Add($"DRAW: progress at final capture={g.RiteDrawProgress:0.00} (want ~1.0)");

            // the draw is a wall-clock timer (DrawDur), and screenshot readbacks stretch wall time unpredictably — so wait on
            // the ACTUAL detonation rather than a frame count, then let the metered kill queue drain.
            bool fired = await WaitUntil(() => g.SpawnStalled, 900);
            if (!fired) { _errors.Add("the pentagram never detonated"); return; }
            await WaitFrames(30);   // kill queue drains at 8/frame
            int addsAfter = g.DebugAliveCount(false), bossAfter = g.DebugAliveCount(true);
            await Capture("05_after_detonation");
            _warnings.Add($"AFTER: adds {addsBefore}->{addsAfter} (want 0) · bossTier {bossBefore}->{bossAfter} (want unchanged) · stall={g.SpawnStallT:0.0}s");
            if (addsAfter != 0) _errors.Add($"{addsAfter} non-boss foes survived the rite (expected 0)");
            if (bossAfter != bossBefore) _errors.Add($"boss-tier foes died to the rite: {bossBefore}->{bossAfter} (boss + miniboss must survive)");
            if (g.SpawnStallT < 15f) _errors.Add($"spawn stall too short: {g.SpawnStallT:0.0}s (expect ~20s solo, minus drain time)");

            // --- the silence: nothing new may arrive while the stall runs ---
            // 30 kills pops the level-up pick-3, which soft-pauses the sim — so the stall would sit frozen and "0 spawned"
            // would be a FALSE pass. Force Playing every frame so the directors actually run against the stall.
            g.NoSpawn = false;                       // re-arm the real spawn path; the stall alone must hold the line
            float stallAtStart = g.SpawnStallT;
            for (int i = 0; i < 240; i++)
            {
                if (g.State != GameState.Playing) { g.State = GameState.Playing; Input.MouseMode = Input.MouseModeEnum.Captured; }
                await NextFrame(); _frame++;
            }
            int during = g.DebugAliveCount(false);
            await Capture("06_silence_countdown");
            _warnings.Add($"SILENCE: spawned during stall={during} (want 0) · stall {stallAtStart:0.0}s -> {g.SpawnStallT:0.0}s (must TICK DOWN)");
            if (during != 0) _errors.Add($"{during} foes spawned during the silence — a director isn't gated on SpawnStallT");
            if (g.SpawnStallT >= stallAtStart - 0.5f) _errors.Add($"the silence timer isn't running ({stallAtStart:0.0} -> {g.SpawnStallT:0.0})");

            // --- and once it lapses, the world starts sending foes again ---
            // The countdown itself is just `SpawnStallT -= dt` and it's already proven to tick; sitting through the remaining
            // ~17s would blow the global frame budget, so fast-forward the clock. What's actually under test here is that no
            // director stays wedged off once the stall clears.
            g.SpawnStallT = 0.2f;
            for (int i = 0; i < 200; i++)
            {
                if (g.State != GameState.Playing) g.State = GameState.Playing;
                await NextFrame(); _frame++;
            }
            int after = g.DebugAliveCount(false);
            await Capture("07_spawns_resume");
            _warnings.Add($"RESUMED (lapse fast-forwarded): stalled={g.SpawnStalled} adds back={after} (want >0 — no director may stay wedged off)");
            if (g.SpawnStalled) _errors.Add("the silence never lapsed");
            else if (after == 0) _errors.Add("spawns never resumed after the silence — SpawnStallT left a director wedged off");
        }

        // Pause menu: open the ESC pause overlay (PAUSED + Options / Quit Run / Restart Run + spell-combo rebinder), then the
        // Options overlay (the full main-menu options page) transparently over the paused game, then back out. Eyeball layout.
        private async Task PauseMenu()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(40);                 // let the run settle + grounding relocate onto open ground

            g.State = GameState.Pause;            // enter pause exactly as Esc does (soft-pause + mouse visible)
            Input.MouseMode = Input.MouseModeEnum.Visible;
            await WaitFrames(10);
            await Capture("00_pause");
            _warnings.Add($"PAUSE: canRestart(solo)={g.CanRestartRun()} combos={p.Fin.Count} inGameOptions={g.InGameOptions}");

            g.OpenInGameOptions();               // the exact main-menu options page, transparent over the paused game
            await WaitFrames(24);                // Lobby rebuilds the panel + renders
            await Capture("01_options");
            _warnings.Add($"OPTIONS: inGameOptions={g.InGameOptions} lobbyVisible={(g.LobbyUi != null && g.LobbyUi.Visible)}");

            g.CloseInGameOptions();              // Back → pause menu
            await WaitFrames(16);
            await Capture("02_back_to_pause");
            _warnings.Add($"BACK: inGameOptions={g.InGameOptions} lobbyVisible={(g.LobbyUi != null && g.LobbyUi.Visible)} state={g.State}");

            g.State = GameState.Playing;         // resume
            Input.MouseMode = Input.MouseModeEnum.Captured;
        }

        // Force the GRAFTED taker action clips (standup/fall/climb/run) onto the SMALL goblin rig (and a swarmer) — these were
        // deforming before the per-rig translation retarget, since the taker rig is authored ~18% taller with different bone rests.
        private async Task GraftRetarget()
        {
            var p = Game.I?.Player; if (p == null) { _errors.Add("no Player"); return; }
            Game.I.NoSpawn = true; Game.I.ClearEnemies();
            await WaitFrames(20);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            Vector3 pin = p.GlobalPosition + fwd * 6f;      // small goblin — frame it close
            Game.I.SpawnEnemyForTest("shade", pin);          // shade → CreatureKind.Goblin (grafts the taker action clips)
            await WaitFrames(40);
            var g = FindGoblin();
            if (g == null) { _errors.Add("no goblin spawned"); return; }
            _warnings.Add($"GOBLIN clips={g.DebugClipCount} (grafted + retargeted to the small rig)");

            g.DebugBiped("walk");  await PinHold(g, pin, 20); await Capture("00_gob_walk");     // own clip (control)
            g.DebugBiped("run");   await PinHold(g, pin, 20); await Capture("01_gob_run");      // grafted
            g.DebugBiped("climb"); await PinHold(g, pin, 24); await Capture("02_gob_climb");    // grafted
            g.DebugBipedStart("fall"); await PinHold(g, pin, 16); await Capture("03_gob_fall"); // grafted
            g.DebugBipedStart("standup"); await PinHold(g, pin, 6);  await Capture("04_gob_standup_a");   // grafted — the reported deform
            await PinHold(g, pin, 28); await Capture("05_gob_standup_b");
        }

        // PERF AUDIT — measure true render cost (uncapped, no vsync) at the window's native res. Warms up FIRST (compiles the VFX
        // shaders + loads textures so no one-time stall pollutes a sample), then: (1) isolates WORLD render vs full COMBAT load,
        // and (2) sweeps each graphics lever — including 3D RENDER SCALE (the fill-rate lever, since there's no in-game option yet).
        private async Task PerfHaunt()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            Engine.MaxFps = 0;
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            void SetScale(float s) { g.SetRenderScale(s); }   // route through the REAL shipping API (validates SetRenderScale end-to-end)
            void High() { g.SetGfxQuality(2); g.SetTextureQuality(2); g.UpscaleMode = 0; SetScale(1f); }

            g.NoSpawn = true; g.ClearEnemies();
            // GUARD: kills/XP would pop the level-up pick-3 (soft-pausing the sim → junk fps), and 60 foes would down the player.
            // Force Playing + keep her topped up every frame so nothing interrupts the sweep.
            // GUARD also PANS the camera every frame (mouse-look) so the frustum sweeps the whole scene — a static view culls most
            // of the world and reports optimistically. A continuous ~360° sweep = representative overdraw / draw-call / streaming load.
            void Guard()
            {
                if (g.State != GameState.Playing) { g.State = GameState.Playing; Input.MouseMode = Input.MouseModeEnum.Captured; }
                p.Hp = 100000f;
                Input.ParseInputEvent(new InputEventMouseMotion { Relative = new Vector2(11f, 0f) });   // continuous yaw pan
            }
            async Task GWait(int n) { for (int i = 0; i < n; i++) { await NextFrame(); _frame++; Guard(); } }
            async Task<string> GSample(int n) { float lo = 1e9f, sum = 0f; int cnt = 0; for (int i = 0; i < n; i++) { await NextFrame(); _frame++; Guard(); float f = (float)Engine.GetFramesPerSecond(); if (f > 0) { lo = Mathf.Min(lo, f); sum += f; cnt++; } } return $"min={lo:0} avg={(cnt > 0 ? sum / cnt : 0):0}"; }
            await GWait(40);
            Vector3 c = p.GlobalPosition;
            High();
            var res = DisplayServer.WindowGetSize();

            string[] mix = { "shade", "swarmer", "caster", "archer", "brute", "zapper" };
            int spawned = 0;
            void SpawnRing(int n)
            {
                for (int i = 0; i < n; i++)
                {
                    float a = spawned * 2.399963f, r = 6f + (i % 5) * 6f;
                    var pos = c + new Vector3(Mathf.Cos(a) * r, 0, Mathf.Sin(a) * r); pos.Y = g.SurfaceHeight(pos, 1e9f);
                    var e = g.SpawnEnemyForTest(mix[spawned % mix.Length], pos); if (e != null) e.WakeSilent(); spawned++;
                }
            }
            async Task<string> Measure(string tag) { string f = await GSample(90); _warnings.Add($"PERF {tag}: {f}"); return f; }

            // ---- (1) WORLD-ONLY: just the streamed overworld at High, and at reduced render scale → is fill-rate the wall? ----
            await GWait(150);                       // long warmup: compile shaders + settle streaming
            await Measure($"[{res.X}x{res.Y}] world_only HIGH rs1.0");
            SetScale(0.75f); await GWait(70); await Measure($"[{res.X}x{res.Y}] world_only HIGH rs0.75");
            SetScale(0.5f); await GWait(70); await Measure($"[{res.X}x{res.Y}] world_only HIGH rs0.5");
            High(); await GWait(70);

            // ---- (2) full COMBAT load: haunt VFX + 60 enemies + firing spells ----
            g.SpawnHaunt(c); await GWait(20);
            SpawnRing(60); await GWait(60);
            Input.ActionPress("cast"); await GWait(120);   // warm the spell/VFX shaders under the real load

            var configs = new System.Collections.Generic.List<(string name, System.Action apply)>
            {
                ("HIGH",         () => High()),
                ("ULTRA_SSIL",   () => { g.SetGfxQuality(3); g.SetTextureQuality(2); SetScale(1f); }),   // Ultra now enables SSIL → should be slower than High
                ("rs0.67_FSR2",  () => { High(); g.SetUpscaleMode(2); g.SetRenderScale(0.67f); }),        // DLSS-equivalent temporal upscale
                ("rs0.67_Bilin", () => { High(); g.SetUpscaleMode(0); g.SetRenderScale(0.67f); }),
                ("rs0.75",       () => { High(); SetScale(0.75f); }),
                ("rs0.5",        () => { High(); SetScale(0.5f); }),
                ("minus_SSIL",   () => { High(); g.GfxSsil = false; g.ApplyGraphics(); }),
                ("minus_SSAO",   () => { High(); g.GfxSsao = false; g.ApplyGraphics(); }),
                ("minus_Bloom",  () => { High(); g.GfxBloom = false; g.ApplyGraphics(); }),
                ("Shadow_Low",   () => { High(); g.SetShadowQuality(0); }),
                ("all_post_off", () => { High(); g.GfxSsil = false; g.GfxSsao = false; g.GfxBloom = false; g.ApplyGraphics(); g.SetShadowQuality(0); }),
                ("LOW_preset",   () => { g.SetGfxQuality(0); g.SetTextureQuality(0); SetScale(1f); }),
                ("LOW+rs0.5",    () => { g.SetGfxQuality(0); g.SetTextureQuality(0); SetScale(0.5f); }),
            };
            foreach (var cfg in configs)
            {
                cfg.apply();
                await GWait(110);                 // generous settle so pipeline/texture/FSR2-init stalls don't land in the sample
                await Measure($"[{res.X}x{res.Y}] combat60 {cfg.name}");
            }
            Input.ActionRelease("cast");
            High();
            await GWait(10); await Capture("00_perf_done");   // one capture so the harness marks the run complete
        }

        // Verify the new cross-witch CONDUIT state: any producer can brand a foe (MarkConduit) → it reads ArcaneMarked (feeds
        // ArcaneBlast "Cataclysm") → it self-expires without the Arcane-witch mark manager.
        // FORSAKEN DOOM REWORK — the whole loop end to end, on real input where the game allows it.
        // Proves, in order: the beam banks and the fuse refreshes · Focus survives a target SWITCH (it rides on her, not
        // the target) · a charged release detonates a slice and re-fuses the rest · an untouched fuse goes off on its own ·
        // Danse Macabre turns a pack on itself (including a ranged foe shooting the wrong way) · Rout scatters ·
        // and the execute fires the instant the bank covers a foe's remaining HP, leaving a walking corpse behind.
        private async Task ForsakenDoom()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(30);
            p.ToggleThirdPersonPlay();
            await WaitFrames(60);   // let grounding + the post-spawn structure settle finish before anything is framed

            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            Vector3 right = new Vector3(fwd.Z, 0f, -fwd.X);
            Vector3 c = p.GlobalPosition + fwd * 11f;

            // ---- 1. the channel banks, and the label reads ----
            var a = g.SpawnEnemyForTest("brute", c);                 // tanky enough to survive a long channel
            var b = g.SpawnEnemyForTest("brute", c + right * 5f);
            await WaitFrames(10);
            if (a == null || b == null) { _errors.Add("no enemies spawned"); return; }
            if (a.Doomed) _errors.Add("enemy spawned already carrying Doom");

            Input.ActionPress("cast");
            await WaitFrames(240);                                    // ~4s of channel → Focus should be at its ceiling
            float bank1 = a.DoomBank, focus1 = p.DoomFocus;
            int chained = 0; foreach (var e2 in g.Enemies) if (e2 != null && !e2.Dead && e2 != a && e2.Doomed) chained++;
            _warnings.Add($"channel 4s: bank={bank1:0.0} fuse={a.DoomT:0.00} focus={focus1:0.00} chained-onto-others={chained} (expect 0 — the beam must NOT auto-chain)");
            if (chained > 0) _errors.Add($"the channel silently spread Doom to {chained} foe(s) it was never aimed at");
            if (bank1 <= 0f) _errors.Add("the channel banked NO Doom");
            if (focus1 < 2.0f) _errors.Add($"Focus never wound up (={focus1:0.00}, expect ~2.5)");
            await Capture("01_channel_banking");

            // ---- 2. Focus rides on HER: switching targets must not reset the wind-up ----
            if (b == null || !GodotObject.IsInstanceValid(b) || b.Dead) { _errors.Add("switch target died before the Focus check"); return; }
            p.LookAtForTest(b.GlobalPosition);
            await WaitFrames(45);
            float focus2 = p.DoomFocus;
            _warnings.Add($"after target switch: focus={focus2:0.00} (expect still high — the ramp is on her, not the foe)");
            if (focus2 < 2.0f) _errors.Add($"Focus dropped on a target SWITCH (={focus2:0.00}) — it must only decay when she stops firing");
            Input.ActionRelease("cast");
            await Capture("02_focus_across_switch");

            // ---- 3. the charged release is the DOOM CLOUD: charge depth = coverage ----------------------------
            // The crush this replaces detonated a slice of the bank; the cloud never spends anything, it PLACES a pall
            // that loads whoever stands in it. So the meaningful assertion changed: a full hold must cover meaningfully
            // more ground than a tap. Foes are spread along a line so coverage is measurable rather than assumed.
            g.ClearEnemies();
            await WaitFrames(20);
            var line = new System.Collections.Generic.List<Enemy>();
            Vector3 lineAt = c;
            for (int i = 0; i < 7; i++)
            {
                var q = lineAt + right * ((i - 3) * 3.2f); q.Y = g.SurfaceHeight(q, 1e9f);
                var e = g.SpawnEnemyForTest("brute", q);
                if (e != null) { e.MaxHp = 90000f; e.Hp = 90000f; line.Add(e); }   // NOT woken: they must hold the line to measure coverage
            }
            await WaitFrames(20);
            void PinLine() { for (int i = 0; i < line.Count; i++) if (GodotObject.IsInstanceValid(line[i]) && !line[i].Dead) { var q = lineAt + right * ((i - 3) * 3.2f); line[i].GlobalPosition = new Vector3(q.X, line[i].GlobalPosition.Y, q.Z); } }
            // 7 brutes stand beside her for hundreds of frames here. Without keeping her up and the state pinned, she
            // goes down, the run restarts, and the tree is torn out from under NextFrame() mid-await — which is exactly
            // how this leg crashed the harness.
            void KeepUp() { if (g.State != GameState.Playing) g.State = GameState.Playing; p.Hp = p.S.MaxHp; }
            async Task PinWait(int n) { for (int i = 0; i < n; i++) { KeepUp(); PinLine(); await NextFrame(); _frame++; } }

            int Doomed() { int n = 0; foreach (var e in line) if (GodotObject.IsInstanceValid(e) && !e.Dead && e.Doomed) n++; return n; }
            void ClearBanks() { foreach (var e in line) if (GodotObject.IsInstanceValid(e) && !e.Dead) e.ClearDoomForTest(); }

            // --- a TAP ---
            ClearBanks();
            p.LookAtForTest(lineAt);
            Input.ActionPress("charge"); await PinWait(16); p.LookAtForTest(lineAt); Input.ActionRelease("charge");
            await PinWait(120);
            int tapCover = Doomed();
            float tapCharge = p.ChargeAmt;
            await Capture("03_cloud_tap");

            // --- a FULL hold ---
            ClearBanks();
            await PinWait(30);
            p.LookAtForTest(lineAt);
            Input.ActionPress("charge"); await PinWait(150); p.LookAtForTest(lineAt); Input.ActionRelease("charge");
            await PinWait(120);
            int fullCover = Doomed();
            _warnings.Add($"DOOM CLOUD coverage of a 7-wide line: tap={tapCover} full={fullCover} (tap charge peaked {tapCharge:0.00})");
            if (fullCover == 0) _errors.Add("a full-charge cloud doomed nobody at all");
            if (fullCover <= tapCover) _errors.Add($"a full hold covered no more than a tap ({fullCover} vs {tapCover}) — charge depth does nothing");
            await Capture("03b_cloud_full");

            p.ClearCloudsForTest();   // a lingering cloud from leg 3 would keep dooming the next crowd
            // ---- 4. an untouched fuse goes off on its own (this is what makes Doom portable to other witches) ----
            // Isolate it: leftover foes from the spread test sit closer to her, so the beam locked onto one of THEM and
            // the intended target never got a bank. One enemy, nothing else alive, then leave it alone.
            g.ClearEnemies();
            await WaitFrames(20);
            var fuseTgt = g.SpawnEnemyForTest("brute", c);
            await WaitFrames(12);
            if (fuseTgt == null || !GodotObject.IsInstanceValid(fuseTgt)) { _errors.Add("no fuse-test target"); return; }
            p.LookAtForTest(fuseTgt.GlobalPosition);
            Input.ActionPress("cast");
            await WaitFrames(120);
            Input.ActionRelease("cast");
            await WaitFrames(5);
            float held = fuseTgt.DoomBank;
            if (held < 3f) _errors.Add($"could not bank onto the fuse-test target (held={held:0.0})");
            bool popped = await WaitUntil(() => fuseTgt.Dead || fuseTgt.DoomBank < held * 0.5f, 780);
            _warnings.Add($"left alone ~{Enemy.DoomFuse}s: popped={popped} held={held:0.0} bank={(fuseTgt.Dead ? 0f : fuseTgt.DoomBank):0.0}");
            if (!popped) _errors.Add("the fuse never detonated on its own — non-Forsaken witches would get nothing");
            await Capture("04_fuse_selfdetonates");

            p.ClearCloudsForTest();
            // ---- 5. Danse Macabre: a pack turns on itself, ranged included ----
            g.ClearEnemies();
            await WaitFrames(20);
            // SHADES on purpose — the common case. Danse Macabre used to apply flat Doom that exceeded a shade's whole
            // health, so a trash crowd erased itself before anyone could dance; it now applies a FRACTION of max HP, so
            // this crowd must survive being doomed and actually fight each other.
            for (int i = 0; i < 5; i++) g.SpawnEnemyForTest("shade", c + right * (i * 2.8f - 5.6f));
            g.SpawnEnemyForTest("caster", c + right * 6.5f + fwd * 2f);   // a RANGED foe — its bolt must fly at an ally, tinted curse.
                                                                          // NOT "archer": that spawns a WARDED phalanx archer, which is
                                                                          // untouchable while its bearer's ward stands and so can never be turned.
            await WaitFrames(20);
            _warnings.Add($"spawned for the dance: Enemies.Count={g.Enemies.Count} (expect 6)");
            if (g.Enemies.Count < 5) _errors.Add($"the dance crowd never materialised (Enemies.Count={g.Enemies.Count})");
            p.EquipFinisher(FinType.DanseMacabre, 3, 1f, Rarity.Common);
            p.LookAtForTest(c);
            await WaitFrames(20);
            int dmIdx = p.Fin.FindIndex(f => f.Type == FinType.DanseMacabre);
            if (dmIdx < 0) { _errors.Add("Danse Macabre never equipped"); return; }
            p.TestFireFinisher(dmIdx);
            await WaitFrames(45);
            int turned = 0, doomed = 0;
            foreach (var e in g.Enemies) { if (e == null || e.Dead) continue; if (e.Puppeted) turned++; if (e.Doomed) doomed++; }
            _warnings.Add($"Danse Macabre: turned={turned} doomed={doomed} of {g.Enemies.Count} (trash must SURVIVE to dance)");
            if (g.Enemies.Count < 4) _errors.Add($"the dance wiped its own crowd — only {g.Enemies.Count} left, so nobody can dance");
            if (doomed == 0) _errors.Add("Danse Macabre doomed nobody");
            if (turned == 0) _errors.Add("Danse Macabre turned nobody — the puppet routing never engaged");
            // it must sit clearly UNDER the ult, which takes every foe in its ring uncapped
            int danseCap = Player.DanseBaseDancers + 0;   // no Ballroom stacks on a fresh Common
            if (turned > danseCap) _errors.Add($"Danse turned {turned} with a base cap of {danseCap} — it is encroaching on the ult");
            // the READ, not just the routing: a turned foe used to look identical to a loyal one, so the owner read
            // "enemies attacking each other" as a bug. Every puppeted foe must be carrying marionette strands.
            int rigged = 0; foreach (var e in g.Enemies) if (e != null && !e.Dead && e.Puppeted && e.ShowsPuppetRig) rigged++;
            _warnings.Add($"PUPPET READ: {rigged}/{turned} turned foes are showing strands");
            if (turned > 0 && rigged < turned) _errors.Add($"{turned - rigged} turned foes have NO puppet strands — they're indistinguishable from loyal ones");
            await Capture("05_danse_macabre");
            await WaitFrames(90);
            await Capture("06_danse_infighting");   // mid-brawl: look for foes swinging at each other + a violet bolt

            p.ClearCloudsForTest();
            // ---- 5a. the DOOM CLOUD: her charged release must BUILD, not spend -----------------------------------
            // The crush it replaces detonated a bank the fuse would have cashed in for free, and needed pinpoint aim on
            // a walking target. The cloud is ground-placed and loads a CROWD over time; these assert both halves —
            // banks go UP across several foes at once, and the foes inside start squabbling.
            g.ClearEnemies();
            await WaitFrames(20);
            var cl = new System.Collections.Generic.List<Enemy>();
            Vector3 drop = c;
            for (int i = 0; i < 6; i++)
            {
                float ca = i * Mathf.Tau / 6f;
                var q = drop + new Vector3(Mathf.Cos(ca), 0, Mathf.Sin(ca)) * 3.0f; q.Y = g.SurfaceHeight(q, 1e9f);
                var e = g.SpawnEnemyForTest("brute", q);
                if (e != null) { e.MaxHp = 60000f; e.Hp = 60000f; e.WakeSilent(); cl.Add(e); }   // survive long enough to measure the ramp
            }
            await WaitFrames(30);
            // hold a full charge, aimed at the pack, then release
            p.LookAtForTest(drop);
            Input.ActionPress("charge");
            await WaitFrames(150);          // well past a full charge at base ChargeSpeed
            p.LookAtForTest(drop);
            Input.ActionRelease("charge");
            await WaitFrames(10);
            float bank0 = 0f; foreach (var e in cl) if (GodotObject.IsInstanceValid(e)) bank0 += e.DoomBank;
            await WaitFrames(150);          // let the cloud tick for ~1.3s of its life
            float cloudBank1 = 0f; int stillTurned = 0;
            foreach (var e in cl) { if (!GodotObject.IsInstanceValid(e) || e.Dead) continue; cloudBank1 += e.DoomBank; if (e.Puppeted) stillTurned++; }
            _warnings.Add($"DOOM CLOUD: bank across the pack {bank0:0.0} → {cloudBank1:0.0} · LIVING foes turned {stillTurned} (must be 0 — turning the living is the ULT's alone)");
            if (cloudBank1 <= bank0 + 0.5f) _errors.Add("the cloud did not load any banks — the charged release still isn't building Doom");
            if (stillTurned > 0) _errors.Add($"the cloud flat-possessed {stillTurned} LIVING foes — only the ones it KILLS may rise");
            await Capture("05a_doom_cloud");

            p.ClearCloudsForTest();
            // ---- 5c. HEX CIRCLE: possession for the whole duration, then ONE mass detonation --------------------
            // It must not read as "the cloud but bigger": everyone inside stays taken for the full window, and the ult
            // ENDS by setting off every bank at once — the agency the cloud deliberately gave up.
            g.ClearEnemies();
            await WaitFrames(20);
            var hx = new System.Collections.Generic.List<Enemy>();
            for (int i = 0; i < 8; i++)
            {
                float ha = i * Mathf.Tau / 8f;
                var q = p.GlobalPosition + new Vector3(Mathf.Cos(ha), 0, Mathf.Sin(ha)) * 6.5f; q.Y = g.SurfaceHeight(q, 1e9f);
                var e = g.SpawnEnemyForTest("brute", q);
                if (e != null) { e.MaxHp = 90000f; e.Hp = 90000f; e.WakeSilent(); hx.Add(e); }
            }
            await WaitFrames(30);
            p.Ult = Player.UltKind.HexCircle; p.UltCharge = 1f;
            Input.ActionPress("ult"); await WaitFrames(4); Input.ActionRelease("ult");
            await WaitFrames(120);
            int hexHeld = 0; foreach (var e in hx) if (GodotObject.IsInstanceValid(e) && !e.Dead && e.Puppeted) hexHeld++;
            float hexBank = 0f; foreach (var e in hx) if (GodotObject.IsInstanceValid(e) && !e.Dead) hexBank += e.DoomBank;
            _warnings.Add($"HEX CIRCLE mid-ult: possessed {hexHeld}/{hx.Count} · banked {hexBank:0.0} · {p.UltActiveT:0.0}s left");
            if (hexHeld < hx.Count) _errors.Add($"{hx.Count - hexHeld} foes inside the ring were NOT possessed — it must take the whole crowd, not leash them");
            await Capture("05c_hex_possession");
            // run it out and catch the finale
            bool ended = await WaitUntil(() => !p.UltActive, 60 * 30);
            await WaitFrames(6);
            float afterBank = 0f; foreach (var e in hx) if (GodotObject.IsInstanceValid(e) && !e.Dead) afterBank += e.DoomBank;
            // NOTE: the total bank can RISE across the finale and that is correct — each detonation splashes Doom onto
            // neighbours, and a packed ring re-seeds itself. So assert on how many banks were SET OFF, not on the sum.
            _warnings.Add($"HEX FINALE: ult ended={ended} · popped={Player.HexFinalePopped} · bank {hexBank:0.0} → {afterBank:0.0} (a rise is the splash re-seeding, not a failure)");
            if (!ended) _errors.Add("the Hex Circle never expired, so the finale never fired");
            else if (Player.HexFinalePopped == 0 && hexBank > 1f) _errors.Add("the finale detonated nothing despite a loaded ring");
            await Capture("05d_hex_finale");

            // ---- 6. Rout: the pack scatters ----
            // Rout is a "get off me" button, so test it the way it's used: a tight ring actually ON her, not a crowd
            // loitering at the edge of its radius. The previous framing put every foe 11-12u out, which is not surrounded.
            g.ClearEnemies();
            await WaitFrames(20);
            for (int i = 0; i < 6; i++)
            {
                float ang = i / 6f * Mathf.Tau;
                g.SpawnEnemyForTest("shade", p.GlobalPosition + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * 5f);
            }
            p.EquipFinisher(FinType.Rout, 3, 1f, Rarity.Common);
            await WaitFrames(25);
            int rtIdx = p.Fin.FindIndex(f => f.Type == FinType.Rout);
            if (rtIdx < 0) { _errors.Add("Rout never equipped"); return; }
            p.TestFireFinisher(rtIdx);
            await WaitFrames(30);
            int routed = 0; foreach (var e in g.Enemies) if (e != null && !e.Dead && e.RoutT > 0f) routed++;
            _warnings.Add($"Rout: fleeing={routed}");
            if (routed == 0) _errors.Add("Rout scattered nobody");
            await Capture("07_rout_scatter");

            // ---- 7. the execute + the walking corpse ----
            g.ClearEnemies();
            await WaitFrames(20);
            // ALONE on purpose. The crowd that used to be staged here (for the corpse to walk into) sat close enough to
            // steal CurseAimTarget mid-channel, so the victim's own bank kept fusing off between hits and the execute
            // never fired. The walking corpse is proven with hard numbers in leg 5b; this leg only owes the execute.
            var victim = g.SpawnEnemyForTest("shade", c);
            await WaitFrames(20);
            if (victim == null) { _errors.Add("no execute victim"); return; }
            p.LookAtForTest(victim.GlobalPosition);
            Input.ActionPress("cast");
            // generous frame cap on purpose: banking is dt-based but WaitUntil counts FRAMES, so a cheaper frame (the
            // shader pall replacing 16 alpha spheres measurably raised fps) shortens the same 900 frames in wall-clock
            // and starves the channel. Report the bank vs HP either way so a miss is diagnosable instead of mysterious.
            bool executed = await WaitUntil(() => victim.Dead || !GodotObject.IsInstanceValid(victim), 2600);
            Input.ActionRelease("cast");
            bool vAlive = GodotObject.IsInstanceValid(victim) && !victim.Dead;
            _warnings.Add($"execute: died={executed}" + (vAlive ? $" (bank={victim.DoomBank:0.0} vs hp={victim.Hp:0.0})" : ""));
            if (!executed) _errors.Add("the bank never covered the victim's HP — no execute fired");
            await Capture("08_execute_and_corpse");

            ReleaseAllInputs();
        }

        private async Task ConduitCheck()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(30);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            var e = g.SpawnEnemyForTest("shade", p.GlobalPosition + fwd * 8f);
            await WaitFrames(10);
            if (e == null) { _errors.Add("no enemy"); return; }

            _warnings.Add($"BEFORE: ArcaneMarked={e.ArcaneMarked} (expect False)");
            if (e.ArcaneMarked) _errors.Add("enemy started conduit-marked");
            e.MarkConduit(1.0f);   // a 1s conduit brand
            _warnings.Add($"AFTER MarkConduit(1.0): ArcaneMarked={e.ArcaneMarked} (expect True)");
            if (!e.ArcaneMarked) _errors.Add("MarkConduit did not set ArcaneMarked");
            await WaitFrames(40);   // ~0.6s — still marked
            _warnings.Add($"@~0.6s: ArcaneMarked={e.ArcaneMarked} (expect True)");
            await WaitFrames(80);   // total > 1s — expired
            bool expired = !e.ArcaneMarked;
            _warnings.Add($"@~2s: ArcaneMarked={e.ArcaneMarked} (expect False → self-expired)");
            if (!expired) _errors.Add("conduit brand did NOT self-expire (would linger forever on non-Arcane witches)");
        }

        // Flyer/diver (Mosquito) — inspect the new translucent veined wing membranes + antennae + segmented abdomen. Pins it in
        // frame at eye level and captures several frames so the wing flap + membrane shimmer read.
        private async Task FlyerShowcase()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(30);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            Vector3 pin = p.GlobalPosition + fwd * 3.2f + Vector3.Up * 0.7f;   // close-up so the wing membrane/veins read
            var fl = g.SpawnEnemyForTest("flyer", pin);
            if (fl == null) { _errors.Add("no flyer"); return; }
            async Task Hold(int n) { for (int i = 0; i < n; i++) { if (GodotObject.IsInstanceValid(fl)) fl.GlobalPosition = pin; await NextFrame(); _frame++; } }
            await Hold(20);
            await Hold(2); await Capture("00_hover_a");
            await Hold(3); await Capture("01_hover_b");   // different flap phase
            await Hold(3); await Capture("02_hover_c");
        }

        // PROTOTYPE viewer for the floating disembodied witch avatar. Lines up 3 witches (distinct element colour + hat style)
        // facing the camera (identity read), then walking (procedural stride), then from behind (TP read), then one at the camera
        // (FP hands read). No commitment to the live view yet — this is purely to SEE the look for the critic pass.
        private async Task FloatingAvatarShowcase()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            p.DevSetFpArmsVisible(false);   // clean plate — no FP viewmodel cluttering the portrait
            await WaitFrames(30);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            Vector3 right = p.GlobalTransform.Basis.X; right.Y = 0f; right = right.Normalized();
            // avatar +Z is its FRONT (face/hands/orb). To face the camera it must point back along -fwd → camYaw + PI.
            float camYaw = Mathf.Atan2(fwd.X, fwd.Z) + Mathf.Pi;

            // ---- ONE big avatar, CLOSE, orbited through the key angles so the hands/face read at portrait size ----
            Vector3 pos = p.GlobalPosition + fwd * 8f; pos.Y = g.SurfaceHeight(pos, 1e9f);
            var a = new FloatingAvatar(); g.AddChild(a); a.Build(4);   // Gale (teal) — reads clearly against the warm scene
            a.Scale = Vector3.One * 2.7f; a.GlobalPosition = pos;
            async Task Drive(int frames, float move, float fire = 0f, float charge = 0f)
            {
                for (int f = 0; f < frames; f++) { a.SetCast(fire, charge); a.Animate(0.016f, move); await NextFrame(); _frame++; }
            }
            (float deg, string name)[] views = { (0f, "front"), (45f, "three_quarter"), (90f, "side"), (180f, "behind") };
            for (int i = 0; i < views.Length; i++)
            {
                a.Rotation = new Vector3(0, camYaw + Mathf.DegToRad(views[i].deg), 0);
                await Drive(22, 0f); await Capture($"0{i}_{views[i].name}");
            }
            a.Rotation = new Vector3(0, camYaw + Mathf.DegToRad(35f), 0);
            await Drive(40, 0.9f); await Capture("04_walking");        // 3/4 walking → stride + lean read
            await Drive(28, 0.2f, fire: 1f, charge: 0.85f); await Capture("05_casting");   // orb flares + hands thrust

            // ---- palette check: the 3 hat/hue styles side by side (Lunar / Gale / Arcane) ----
            a.QueueFree();
            int[] idxs = { 0, 4, 8 };
            var avs = new System.Collections.Generic.List<FloatingAvatar>();
            Vector3 c = p.GlobalPosition + fwd * 9f;
            for (int i = 0; i < 3; i++)
            {
                var w = new FloatingAvatar(); g.AddChild(w); w.Build(idxs[i]);
                w.Scale = Vector3.One * 2.2f;
                Vector3 wp = c + right * ((i - 1) * 3.2f); wp.Y = g.SurfaceHeight(wp, 1e9f);
                w.GlobalPosition = wp; w.Rotation = new Vector3(0, camYaw, 0); avs.Add(w);
            }
            for (int f = 0; f < 24; f++) { foreach (var w in avs) w.Animate(0.016f, 0f); await NextFrame(); _frame++; }
            await Capture("06_palette");
            foreach (var w in avs) w.QueueFree();
            p.DevSetFpArmsVisible(true);
        }

        // Preview the raw Meshy avatar pieces (hat/hand/robe) one at a time, front + turned, to judge shape/orientation/quality
        // BEFORE assembling the authored avatar. Uses the PropGlb normalizer (unit-max-dim, based, centred) + baked material.
        private async Task AvatarParts()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(20);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            string[] names = { "hat", "hand", "robe" };
            for (int i = 0; i < names.Length; i++)
            {
                var m = PropGlb.Instance(names[i], 1.8f, seed: 100 + i);
                g.AddChild(m);
                m.GlobalPosition = p.GlobalPosition + fwd * 5f + Vector3.Up * 1.3f;
                var ext = PropGlb.NormExtents(names[i]);
                _warnings.Add($"{names[i]} normExtents=({ext.X:0.00},{ext.Y:0.00}) (× world height = footprint half-widths)");
                await WaitFrames(18); await Capture($"{i}0_{names[i]}_front");
                m.RotationDegrees = new Vector3(0, 145f, 0);
                await WaitFrames(10); await Capture($"{i}1_{names[i]}_turn");
                m.QueueFree(); await WaitFrames(3);
            }
        }

        // THE ARCANE NUKE — the shared detonation bloom (unicorn self-detonation + the arcane bomb), photographed across
        // its whole 2.8s life at three hues. One frame cannot tell you whether an effect HAS body: the flash is gone by
        // 0.35s, the cloud is still inflating at 0.5s and the shockwave is only at full reach around 0.8s. Five beats.
        //
        // The point of the frost/ember legs is the RE-TINT: the ramp is derived from one hue now, so a 100% re-tint to a
        // foreign colour has to keep the same core→body→smoke structure the arcane one has, not flatten into a smear.
        // Wipe = false everywhere — this is a photo shoot, it must not touch the world.
        private async Task ArcaneNukeScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            p.DevSetFpArmsVisible(false);   // clean plate — no FP viewmodel over the cloud
            // The seed-733 Haunt sits right where this shoots. Its purple fog tints and washes the whole backdrop, which
            // is the one thing you must NOT have in frame when the question is "does the blast read dense or see-through".
            if (g.TheHaunt != null && GodotObject.IsInstanceValid(g.TheHaunt)) g.TheHaunt.QueueFree();
            await WaitFrames(30);

            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            Vector3 right = p.GlobalTransform.Basis.X; right.Y = 0f; right = right.Normalized();
            var arc = new ArcaneNuke().Tint;   // the deep arcane the real call sites use, not the flat damage-type swatch
            // the two scenes the authored `fx_arcane_nuke` composition is built from (data/vfx_choices.json)
            const string Boom = "res://assets/vfx/scenes/explosion/VFX_Explosion_C.tscn";
            const string Smoke = "res://assets/vfx/scenes/smoke/VFX_Smoke_G_ring.tscn";

            // RAISED 3/4 VIEW. At eye height the blast sits dead in front of the low sun, and every judgement about
            // whether it reads dense or washed out was really a judgement about the sky behind it. From up here the
            // backdrop is terrain, so the effect is being compared against something that isn't glowing.
            Vector3 at = p.GlobalPosition + fwd * 34f + right * 7f; at.Y = g.SurfaceHeight(at, 1e9f);
            Vector3 eye = p.GlobalPosition - fwd * 10f; eye.Y = g.SurfaceHeight(p.GlobalPosition, 1e9f) + 20f;
            p.GlobalPosition = eye; p.LookAtForTest(at + Vector3.Up * 6f);
            await WaitFrames(12);

            // a pack explosion is over in about a second — the beats have to be tight or every frame is smoke
            (int frames, string name)[] beats = { (6, "ignite"), (8, "bloom"), (12, "peak"), (22, "settle"), (38, "fade") };
            // THE LEGS MUST NOT OVERLAP. The layers are spawned with life = 3s but the five beats only span ~1.4s, so a
            // 35-frame gap left the previous explosion still on screen when the next one lit — by the third leg there
            // were three superimposed, and the additive wash read as "the tinted one erased the effect". Every
            // comparison here is worthless unless each blast is dead and freed before the next is struck.
            const int Gap = 200;   // ~3.3s at 60fps > the 3s life

            // 0% = the artist's own colours. 85% sits just BELOW the hard cliff in VfxLib.TintKeepHdr (amt >= 0.999
            // forces every stop to full saturation); 100% sits on it. If 85 keeps the body and 100 flattens, the
            // cliff is the culprit and not the re-tint in general.
            // the full authored stack (explosion + smoke), as fx_arcane_nuke actually plays it
            async Task Shoot(string tag, float rt)
            {
                VfxScenes.Spawn(g, Boom, at + Vector3.Up * 1.2f, 4f, arc, rt, 3f, singleShot: true);
                VfxScenes.Spawn(g, Smoke, at + Vector3.Up * 1.2f, 4f, arc, rt, 3f, singleShot: true, alpha: 0.6f);
                for (int i = 0; i < beats.Length; i++)
                {
                    await WaitFrames(beats[i].frames);
                    await Capture($"{tag}_{i}_{beats[i].name}");
                }
                await WaitFrames(Gap);
            }

            // ---- STRUCTURE DUMP. Which nodes/materials/ramps does the re-tint walk actually touch? Three code-reading
            // hypotheses have already been wrong; this prints the ground truth to godot.log ([nukedump]).
            void Dump(Node n, int depth)
            {
                string pad = new string(' ', depth * 2);
                string extra = "";
                if (n is GpuParticles3D gp)
                {
                    extra = $" amount={gp.Amount} passes={gp.DrawPasses}";
                    if (gp.ProcessMaterial is ParticleProcessMaterial ppm)
                        extra += $" | PPM color={ppm.Color} ramp={(ppm.ColorRamp == null ? "NULL" : ppm.ColorRamp.GetType().Name)}";
                    else extra += $" | proc={gp.ProcessMaterial?.GetType().Name ?? "NULL"}";
                    var dm = gp.DrawPass1;
                    if (dm != null)
                    {
                        extra += $" | mesh={dm.GetType().Name} surfaces={dm.GetSurfaceCount()}";
                        Material dmat = dm is PrimitiveMesh pmz ? pmz.Material : dm.SurfaceGetMaterial(0);
                        extra += $" drawMat={dmat?.GetType().Name ?? "NULL"}";
                        if (dmat is ShaderMaterial dsm && dsm.Shader != null)
                            foreach (var u in dsm.Shader.GetShaderUniformList())
                            {
                                var ud = u.AsGodotDictionary(); if (!ud.ContainsKey("name")) continue;
                                string un = ud["name"].AsString();
                                GD.Print($"[nukedump]{pad}    uniform '{un}' set={dsm.GetShaderParameter(un).VariantType}");
                            }
                    }
                }
                else if (n is MeshInstance3D mi)
                    extra = $" mesh={mi.Mesh?.GetType().Name ?? "NULL"} override={mi.MaterialOverride?.GetType().Name ?? "NULL"}";
                GD.Print($"[nukedump]{pad}{n.Name} <{n.GetType().Name}>{extra}");
                foreach (var ch in n.GetChildren()) Dump(ch, depth + 1);
            }
            var ps = GD.Load<PackedScene>(Boom);
            if (ps == null) _errors.Add("could not load " + Boom);
            else { var probe = ps.Instantiate(); GD.Print("[nukedump] ---- VFX_Explosion_C ----"); Dump(probe, 0); probe.QueueFree(); }

            // ---- the explosion ALONE (no smoke layer confusing the read), untinted vs 100% arcane
            async Task Solo(string tag, float rt)
            {
                VfxScenes.Spawn(g, Boom, at + Vector3.Up * 1.2f, 4f, arc, rt, 3f, singleShot: true);
                for (int i = 0; i < beats.Length; i++)
                {
                    await WaitFrames(beats[i].frames);
                    await Capture($"{tag}_{i}_{beats[i].name}");
                }
                await WaitFrames(Gap);
            }
            // 0.99 vs 1.00 is the CLIFF A/B, with no code change: TintKeepHdr forces saturation to 1 only at >= 0.999.
            // Below it, a near-white hot core stays near-white; on additive layers that brightness IS opacity, so this
            // is the lever that decides whether the blast reads solid or see-through.
            await Solo("00_solo_untinted", 0f);
            await Solo("01_solo_arcane99", 0.99f);
            await Solo("02_solo_arcane100", 1f);
            await Shoot("03_stack_arcane99", 0.99f);

            // …and the real thing: the ArcaneNuke node as the unicorn fires it, then the smaller copy the arcane bomb
            // uses. Both go through the authored composition now, so these must match the legs above.
            async Task Real(string tag, float size)
            {
                var n = new ArcaneNuke { Tint = arc, Wipe = false, Size = size };
                g.AddChild(n); n.GlobalPosition = at; n.Init(3.4f);
                for (int i = 0; i < beats.Length; i++)
                {
                    await WaitFrames(beats[i].frames);
                    await Capture($"{tag}_{i}_{beats[i].name}");
                }
                await WaitFrames(Gap);
            }
            await Real("04_node_unicorn", 32f);
            await Real("05_node_bomb", 18f);

            p.DevSetFpArmsVisible(true);
        }

        private static void Tap(Key k)
        {
            Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = k, Pressed = true });
            Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = k, Pressed = false });
        }

        // Collider editor: enter, eyeball the model lineup, spawn a collider via the palette, move it, save to res://data, then
        // verify the template round-trips through ColliderTemplates.Emit into real engine colliders.
        // Photograph every authored pack effect, one category at a time, so the whole library can be judged at once
        // and matched to abilities. Touches NOTHING the player authored: vfx_choices.json is backed up and restored.
        private async Task VfxGalleryScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            var lab = g.VfxLab; if (lab == null) { _errors.Add("no VfxLab"); return; }
            const string vpath = "res://data/vfx_choices.json";
            string backup = null;
            if (Godot.FileAccess.FileExists(vpath))
            { using var bf = Godot.FileAccess.Open(vpath, Godot.FileAccess.ModeFlags.Read); backup = bf?.GetAsText(); }

            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(30);
            lab.Enter();
            await WaitFrames(20);
            Tap(Key.G);                                   // into the gallery
            await WaitFrames(40);

            int cats = VfxGallery.Cats.Count;
            _warnings.Add($"gallery: {cats} categories, {VfxScenes.All.Count} scenes");
            // three shots half a second apart: these are ANIMATIONS, and a single frame cannot tell you whether an
            // effect blooms, lingers or has already gone by the time you look at it.
            for (int i = 0; i < cats; i++)
            {
                var cat = VfxGallery.Cats[i];
                int pages = Mathf.Max(1, (cat.Items.Count + 3) / 4);
                for (int pg = 0; pg < pages; pg++)
                {
                    Tap(Key.R);
                    await WaitFrames(14);                  // EARLY: short hit-flashes are over within ~0.2s
                    await Capture($"{i:00}_{Slug(cat.Name)}_p{pg}_early");
                    await WaitFrames(50);                  // and again mid-burn for the ones that bloom slowly
                    await Capture($"{i:00}_{Slug(cat.Name)}_p{pg}_mid");
                    if (pg < pages - 1) { Tap(Key.Pagedown); await WaitFrames(14); }
                }
                _warnings.Add($"cat {i}: {cat.Name} — {cat.Items.Count} effects, {pages} pages");
                Tap(Key.Bracketright);
                await WaitFrames(14);
            }

            Tap(Key.Escape);                              // leave the gallery
            await WaitFrames(10);
            lab.Exit();
            await WaitFrames(10);

            // restore the authored compositions exactly as they were
            if (backup != null)
            {
                using var wf = Godot.FileAccess.Open(vpath, Godot.FileAccess.ModeFlags.Write);
                wf?.StoreString(backup);
                _warnings.Add("vfx_choices.json restored");
            }
        }

        private static string Slug(string s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var ch in s.ToLower())
                sb.Append(char.IsLetterOrDigit(ch) ? ch : '_');
            return sb.ToString().Trim('_');
        }

        private async Task ColliderEditorScenario()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            var ed = g.ColEditor; if (ed == null) { _errors.Add("no ColEditor"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            // BACK UP any real authored data before the test (the test writes/deletes colliders.json) — restored at the end so we NEVER destroy the user's work
            const string cpath = "res://data/colliders.json";
            string backup = null;
            if (Godot.FileAccess.FileExists(cpath)) { using var bf = Godot.FileAccess.Open(cpath, Godot.FileAccess.ModeFlags.Read); backup = bf?.GetAsText(); }
            if (Godot.FileAccess.FileExists(cpath)) Godot.DirAccess.RemoveAbsolute(cpath);   // clean slate for the test
            ColliderTemplates.Load();
            await WaitFrames(30);

            ed.Enter();
            await WaitFrames(20); await Capture("00_lineup");
            _warnings.Add($"ENTER: active={ed.Active} state={g.State} colliders={ed.SelectedCount}");

            Tap(Key.M);            // open palette
            await WaitFrames(4); await Capture("01_palette");
            _warnings.Add($"PALETTE: open={ed.PaletteOpen} shape={ed.PalShape} kind={ed.PalKind}");

            Tap(Key.Right);        // kind → walk(blue)
            Tap(Key.Enter);        // spawn on the nearest model
            await WaitFrames(6); await Capture("02_spawned");
            _warnings.Add($"SPAWN: colliders={ed.SelectedCount} sel={ed.SelectedIndex} paletteOpen={ed.PaletteOpen}");

            for (int i = 0; i < 4; i++) { Tap(Key.Up); await WaitFrames(1); }     // MOVE mode (default): arrows move -Z
            for (int i = 0; i < 3; i++) { Tap(Key.E); await WaitFrames(1); }      // Q/E move +Y
            _warnings.Add($"AFTER MOVE: {ed.SelInfo().Replace('\n', ' ')}");
            Tap(Key.T);                                                          // SCALE mode
            for (int i = 0; i < 2; i++) { Tap(Key.E); await WaitFrames(1); }      // scale +Y
            for (int i = 0; i < 2; i++) { Tap(Key.Right); await WaitFrames(1); }  // scale +X
            await WaitFrames(4); await Capture("03_moved");
            _warnings.Add($"AFTER SCALE (mode={ed.ModeName}): {ed.SelInfo().Replace('\n', ' ')}");

            Tap(Key.G);            // back to MOVE mode
            Tap(Key.C);            // cycle color → ramp(green)
            Tap(Key.V);            // cycle shape → cyl
            await WaitFrames(4); await Capture("04_recolored");

            Tap(Key.K);            // SAVE to res://data/colliders.json
            await WaitFrames(6);
            bool fileOk = Godot.FileAccess.FileExists("res://data/colliders.json");
            _warnings.Add($"SAVE: fileExists={fileOk}  status='{ed.Status}'");

            // round-trip: reload the template and emit it into fresh engine lists to prove the spawn path consumes it
            ColliderTemplates.Load();
            var bl = new System.Collections.Generic.List<Blocker>();
            var dk = new System.Collections.Generic.List<Deck>();
            var rm = new System.Collections.Generic.List<Ramp>();
            string near = ed.NearestModelName();
            bool emitted = ColliderTemplates.Emit(near, new Vector3(0, 0, 0), 0f, 12f, 0f, bl, dk, rm);
            _warnings.Add($"EMIT {near}: template={emitted} → blockers={bl.Count} decks={dk.Count} ramps={rm.Count}");

            // ROTATION ALIGNMENT: emit the same template at yaw 0 and yaw 0.9; every collider must be the yaw-0 one rotated by the
            // model's Basis (i.e. it tracks the rotated model). Catches the sign/handedness bug where colliders swung the wrong way.
            var d0 = new System.Collections.Generic.List<Deck>(); var b0 = new System.Collections.Generic.List<Blocker>(); var r0 = new System.Collections.Generic.List<Ramp>();
            var d1 = new System.Collections.Generic.List<Deck>(); var b1 = new System.Collections.Generic.List<Blocker>(); var r1 = new System.Collections.Generic.List<Ramp>();
            ColliderTemplates.Emit(near, Vector3.Zero, 0f, 12f, 0f, b0, d0, r0);
            ColliderTemplates.Emit(near, Vector3.Zero, 0f, 12f, 0.9f, b1, d1, r1);
            var rot = Basis.FromEuler(new Vector3(0, 0.9f, 0));
            float maxErr = 0f;
            for (int i = 0; i < d0.Count && i < d1.Count; i++) maxErr = Mathf.Max(maxErr, (rot * d0[i].Center - d1[i].Center).Length());
            for (int i = 0; i < b0.Count && i < b1.Count; i++) maxErr = Mathf.Max(maxErr, (rot * b0[i].Pos - b1[i].Pos).Length());
            _warnings.Add($"ROTATE ALIGN: maxErr={maxErr:0.0000} (expect ~0 — colliders track the rotated model)");
            if (maxErr > 0.01f) _errors.Add($"rotation misalignment: colliders don't track model rotation (err {maxErr:0.00})");

            ed.Exit();
            await WaitFrames(10);
            _warnings.Add($"EXIT: active={ed.Active} state={g.State}");
            // RESTORE the user's real authored data (or clear if there was none) — the test must never leave its own data behind
            if (Godot.FileAccess.FileExists(cpath)) Godot.DirAccess.RemoveAbsolute(cpath);
            if (backup != null) { using var wf = Godot.FileAccess.Open(cpath, Godot.FileAccess.ModeFlags.Write); wf?.StoreString(backup); }
            ColliderTemplates.Load();
            _warnings.Add($"RESTORE: backup={(backup != null ? "restored" : "none")}");
        }

        // A/B the painterly shaders on the SAME framing: ours at Full, then the off-the-shelf Acerola/Calrsdr port, then back to
        // ours — after changing the setting to Half mid-comparison, to prove switching back HONOURS the current Off/Half/Full setting.
        // Validate the new structures behave: (1) walk UP the climbable keep's stairs and confirm we reach the roof grounded,
        // (2) sample REAL fps in a dense prop/structure cluster (no capture during the sample → not capture-bound), (3) capture
        // a real pedestal+effigy and a ritual circle to eyeball floating / clipping. Findings go to _warnings (→ result.json).
        private async Task StructureStress()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(45);

            // ---- (1) climbable keep walk-up — DENSE captures so the climb path / any clipping is visible frame-by-frame ----
            p.Rotation = new Vector3(0, 0, 0);                                   // face -Z (forward), stairs are on +Z of the keep
            Vector3 anchor = p.GlobalPosition;
            Vector3 keepCenter = new Vector3(anchor.X, 0, anchor.Z - 28f);
            keepCenter.Y = g.SurfaceHeight(keepCenter, 1e9f);
            Vector3 geo = g.DebugSpawnClimbableKeep(keepCenter);                 // (roofY, xStairWorld, stairFarZ) — stairs on the +Z face
            float roofY = geo.X, xStair = geo.Y, stairFarZ = geo.Z;
            await WaitFrames(25);                                               // let the deck/ramp re-flush into collision
            Vector3 startPos = new Vector3(xStair, 0, stairFarZ + 5f);
            startPos.Y = g.SurfaceHeight(startPos, 1e9f) + 1.2f;
            p.GlobalPosition = startPos; p.Rotation = new Vector3(0, 0, 0);      // face -Z, toward the keep + its +Z staircase
            await WaitFrames(12);
            await Capture("00_climb");
            float baseY = p.GlobalPosition.Y, peakY = baseY; bool everRoof = false;
            Input.ActionPress("move_forward");
            for (int i = 1; i <= 12; i++)
            {
                await WaitFrames(9);
                float y = p.GlobalPosition.Y; peakY = Mathf.Max(peakY, y);
                if (y > roofY - 1.0f && p.Grounded) everRoof = true;
                _warnings.Add($"climb {i:00}: z={p.GlobalPosition.Z - keepCenter.Z:0.0} y={y:0.00} grounded={p.Grounded}");
                await Capture($"{i:00}_climb");
            }
            Input.ActionRelease("move_forward");
            _warnings.Add($"KEEP: baseY={baseY:0.00} peakY={peakY:0.00} roofY={roofY:0.00} finalY={p.GlobalPosition.Y:0.00} REACHED_ROOF={everRoof}");

            // ---- collision-bounds VIZ — draw the keep's deck (blue) / ramp (green) / rail (red) vs the visual model ----
            g.ColDebug?.Toggle();
            p.GlobalPosition = new Vector3(xStair, roofY + 3f, stairFarZ + 13f); p.Rotation = new Vector3(0, 0, 0);
            await WaitFrames(18); await Capture("collision_keep");
            // (DIAG) top-down view of the keep colliders, matching the cedit authoring angle, to compare authored vs in-game
            p.GlobalPosition = new Vector3(keepCenter.X, roofY + 22f, keepCenter.Z + 16f); p.Rotation = new Vector3(0, 0, 0); p.EditorLookPitch(-0.95f);
            await WaitFrames(18); await Capture("collision_keep_top");
            p.EditorLookPitch(0f);
            g.ColDebug?.Toggle();

            // ---- (1b) THIRD-PERSON grounding checks — teleport the witch onto the roof + a mid-stair and let her settle, so we
            //      SEE the character's feet vs the surface (drive-climb doesn't reground reliably right after the tp3 toggle) ----
            p.ToggleThirdPersonPlay();
            await WaitFrames(45);                                               // tp3 authored-witch grounding is deferred
            p.GlobalPosition = new Vector3(keepCenter.X, roofY + 1.0f, keepCenter.Z); p.Rotation = new Vector3(0, 0, 0);
            await WaitFrames(30); await Capture("tp3_roof");
            _warnings.Add($"TP3 roof: roofY={roofY:0.00} restY={p.GlobalPosition.Y:0.00} grounded={p.Grounded}");
            float midZ = (keepCenter.Z + stairFarZ) * 0.5f;
            float g2 = g.SurfaceHeight(new Vector3(xStair, 0, midZ), 1e9f);
            float midY = Mathf.Lerp(roofY, g2, 0.5f);
            p.GlobalPosition = new Vector3(xStair, midY + 1.0f, midZ); p.Rotation = new Vector3(0, 0, 0);
            await WaitFrames(30); await Capture("tp3_stair");
            _warnings.Add($"TP3 stair: approxRampY={midY:0.00} restY={p.GlobalPosition.Y:0.00}");
            p.ToggleThirdPersonPlay();                                          // back to FP for the rest

            // ---- (2) EDGE-OF-MAP test — walk straight at the boundary and see where you stop vs where the cliff rock is ----
            g.ClearEnemies();
            float R = World.WorldRadius;
            Vector3 estart = new Vector3(R - 22f, 0, 0);
            estart.Y = g.SurfaceHeight(estart, 1e9f) + 1.5f;
            p.GlobalPosition = estart;
            p.Rotation = new Vector3(0, -Mathf.Pi / 2f, 0);                      // face +X (outward toward the rim)
            await WaitFrames(14);
            _warnings.Add($"EDGE start radius={Mathf.Sqrt(p.GlobalPosition.X * p.GlobalPosition.X + p.GlobalPosition.Z * p.GlobalPosition.Z):0.0} (WorldRadius={R:0})");
            await Capture("e0_edge");
            Input.ActionPress("move_forward");
            float lastRad = 0f;
            for (int i = 1; i <= 8; i++)
            {
                await WaitFrames(16);
                lastRad = Mathf.Sqrt(p.GlobalPosition.X * p.GlobalPosition.X + p.GlobalPosition.Z * p.GlobalPosition.Z);
                _warnings.Add($"edge {i}: radius={lastRad:0.0}");
                await Capture($"e{i}_edge");
            }
            Input.ActionRelease("move_forward");
            _warnings.Add($"EDGE stopped at radius={lastRad:0.0} (WorldRadius={R:0}, expected clamp ~{R + 10f:0})");

            // ---- (3) real pedestal+effigy & ritual grounding (spawned by PopulateMap) ----
            var ped = NearestPedestal(p.GlobalPosition);
            if (ped != null)
            {
                Vector3 pv = ped.GlobalPosition;
                g.ColDebug?.Toggle();                                            // collision viz on
                Vector3 eye = pv + new Vector3(0, 3f, 8f);
                p.GlobalPosition = new Vector3(eye.X, g.SurfaceHeight(eye, 1e9f) + 3f, eye.Z); p.Rotation = new Vector3(0, 0, 0);
                await WaitFrames(14); await Capture("10_pedestal_collision");
                p.ToggleThirdPersonPlay(); await WaitFrames(35);                 // stand ON it in tp3
                p.GlobalPosition = new Vector3(pv.X, pv.Y + Pedestal.TopH + 1f, pv.Z); p.Rotation = new Vector3(0, 0, 0);
                await WaitFrames(30); await Capture("10b_pedestal_tp3");
                _warnings.Add($"PEDESTAL top y={pv.Y + Pedestal.TopH:0.00} restY={p.GlobalPosition.Y:0.00} grounded={p.Grounded}");
                p.ToggleThirdPersonPlay(); g.ColDebug?.Toggle();
            }
            else _warnings.Add("no pedestal found");
            var rit = NearestRitual(p.GlobalPosition);
            if (rit != null)
            {
                Vector3 rv = rit.GlobalPosition;
                p.GlobalPosition = new Vector3(rv.X, g.SurfaceHeight(rv + new Vector3(0, 0, 12f), 1e9f) + 3f, rv.Z + 12f);
                p.Rotation = new Vector3(0, 0, 0);
                await WaitFrames(12); await Capture("11_ritual_circle");
            }
            else _warnings.Add("no ritual found");
        }

        // Average/min fps over `frames` plain frames (no capture in between → representative render cost on this machine).
        // GROVE ENTS — the raised Verdant ceiling (12 -> ~20) and the three costs that had to be cheapened to allow it.
        //
        // The order matters. A frame counter cannot tell you WHY a build is fast, and on a machine that is fill-rate
        // bound at 4K it can hide a real regression behind vsync. So the DETERMINISTIC evidence runs first:
        //   (A) the curve actually reaches ~20, read off Player.MaxEnts at a spread of raw grants.
        //   (B) MESH + MATERIAL DEDUP as counts. Every ent used to allocate ~20 of its own 64x32 primitives and nine of
        //       its own materials; a full grove should now report a couple of dozen DISTINCT meshes and nine distinct
        //       materials TOTAL. That is the cheapening, proven as an integer rather than inferred from a frame time.
        //   (C) the light pool. The ent light bypassed Game's dynamic-light budget entirely, so twenty ents meant twenty
        //       permanent lights outside the system. DynLightsUsed must stay inside DynLightCap.
        // Only then the fps ladder (empty -> grove -> +haunt -> +horde), and only then the captures.
        private async Task GroveEnts()
        {
            var g = Game.I; var p = g?.Player;
            if (p == null) { _errors.Add("no Player"); return; }
            if (!p.VerdantWitch) _warnings.Add("not the Verdant witch — ents are hers; registry says witch 3");
            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(20);

            // FRAMING. The first run failed all of this at once and the look captures were worthless: she stood in a
            // pond, the FP gloves filled the middle of frame, and the Haunt spawned 10u away so the camera sat INSIDE
            // its funnel. Fix all four before judging a material.
            p.DevSetFpArmsVisible(false);                 // the gloves sit right over the subject
            p.ToggleThirdPersonPlay(7f, 3.4f, 0.6f);      // ents gather at her FEET — first person cannot see them at all
            await WaitFrames(20);

            // Flat DRY ground, tested on a CROSS not a point: a single InWater sample passes happily on a spit between
            // two arms of a river, which is exactly where the last run put her.
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            Vector3 start = p.GlobalPosition; bool dry = false;
            for (int ring = 1; ring <= 14 && !dry; ring++)
                for (int i = 0; i < 16 && !dry; i++)
                {
                    float a = i / 16f * Mathf.Tau;
                    var cand = start + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (ring * 7f);
                    float gy = Game.I.SurfaceHeight(cand, start.Y + 6f);
                    if (Game.I.InWater(cand, gy)) continue;
                    bool ok = true; float lo = gy, hi = gy;
                    for (int k = 0; k < 8 && ok; k++)     // a 10u dry, level apron all the way around her
                    {
                        float ka = k / 8f * Mathf.Tau;
                        var probe = cand + new Vector3(Mathf.Cos(ka), 0f, Mathf.Sin(ka)) * 10f;
                        float py = Game.I.SurfaceHeight(probe, start.Y + 6f);
                        if (Game.I.InWater(probe, py)) { ok = false; break; }
                        lo = Mathf.Min(lo, py); hi = Mathf.Max(hi, py);
                    }
                    if (!ok || hi - lo > 2.5f) continue;
                    p.GlobalPosition = new Vector3(cand.X, gy + 1f, cand.Z); dry = true;
                }
            if (!dry) _errors.Add("found no dry, level 10u apron within 98u — the look pass cannot be judged");
            await WaitFrames(20);
            Vector3 home = p.GlobalPosition;

            // ---- (A) THE CURVE. Read MaxEnts straight off the property at a spread of raw grants. ----
            int rawWas = p.GroveBonusEnts;
            var ladder = new int[] { 0, 4, 8, 12, 20, 40, 80 };
            var read = new System.Text.StringBuilder();
            foreach (int raw in ladder) { p.GroveBonusEnts = raw; read.Append($"{raw}->{p.MaxEnts}  "); }
            _warnings.Add($"ENT CURVE (raw grant -> MaxEnts): {read}");
            p.GroveBonusEnts = 80;                       // deep past the knee: this is the asymptote
            int cap = p.MaxEnts;
            if (cap < 18) _errors.Add($"MaxEnts tops out at {cap} — the curve is not reaching the intended ~20");
            if (cap > 20) _errors.Add($"MaxEnts reached {cap} — past the 20 the limit is supposed to approach");
            if (p.MaxEnts <= 12) _errors.Add("MaxEnts never moved past the OLD hard cap of 12 — the curve is not wired");

            // LONG WARMUP before the first sample. The previous run read empty=41 < grove=52 < haunt=62, i.e. frames
            // going UP as load went up — the baseline was measuring shader compilation and terrain streaming, not an
            // empty world. perf_haunt waits 150 frames for exactly this reason.
            await WaitFrames(150);
            string fpsEmpty = await SampleFps(90);
            _warnings.Add($"PERF empty (no ents): {fpsEmpty}");
            await Capture("00_before_grove");

            // ---- fill the grove ----
            int guard = 0;
            while (p.CountEnts() < cap && guard++ < 200) { p.DebugSummonEnt(); await NextFrame(); }
            await WaitFrames(45);
            int live = p.CountEnts();
            _warnings.Add($"GROVE: {live}/{cap} ents standing");
            if (live < cap) _errors.Add($"only {live} of {cap} ents spawned — the cap is not actually reachable in play");

            // ---- (B) DEDUP, as counts. This is the whole cheapening, and it is an integer, not a frame time. ----
            var meshes = new System.Collections.Generic.HashSet<ulong>();
            var mats = new System.Collections.Generic.HashSet<ulong>();
            int meshInstances = 0, lights = 0;
            void Walk(Node n)
            {
                if (n is MeshInstance3D mi)
                {
                    meshInstances++;
                    if (mi.Mesh != null) meshes.Add(mi.Mesh.GetInstanceId());
                    if (mi.MaterialOverride != null) mats.Add(mi.MaterialOverride.GetInstanceId());
                }
                if (n is OmniLight3D) lights++;
                foreach (var c in n.GetChildren()) Walk(c);
            }
            foreach (var t in p.Ents) if (t != null && GodotObject.IsInstanceValid(t)) Walk(t);
            _warnings.Add($"DEDUP over {live} ents: {meshInstances} mesh instances · {meshes.Count} DISTINCT meshes · {mats.Count} DISTINCT materials · {lights} lights");
            // Per-ent allocation would put both counts in the hundreds. The exact numbers are art-dependent, so assert
            // the SHAPE (shared, not per-instance) rather than a magic constant.
            if (live > 2 && meshes.Count > meshInstances / 2)
                _errors.Add($"{meshes.Count} distinct meshes for {meshInstances} instances — the Vis cache is NOT deduping ent primitives");
            // ONE material per ent is expected and correct: the HP-bar FILL is deliberately per-instance because
            // UpdateHpBar writes AlbedoColor on it every frame to tint green->red, so sharing it would repaint every
            // bar in the grove. Everything else must be shared, so the budget is "a small fixed set, plus one each".
            if (live > 2 && mats.Count > live + 16)
                _errors.Add($"{mats.Count} distinct materials for {live} ents — more than the shared set plus one HP fill each; something is still allocating per-instance");

            // ---- (C) THE LIGHT BUDGET ----
            _warnings.Add($"LIGHTS: pool {Game.DynLightsUsed}/{Game.DynLightCap} used · {lights} ent lights live");
            if (Game.DynLightsUsed > Game.DynLightCap)
                _errors.Add($"dynamic-light pool overdrawn ({Game.DynLightsUsed}/{Game.DynLightCap}) — ents are not respecting the budget");
            if (lights > Game.DynLightCap)
                _errors.Add($"{lights} ent lights for a cap of {Game.DynLightCap} — the pool check is not gating them");

            // Let the newly-spawned ents COMPILE before sampling. The first run read grove=51 but grove+haunt=59 —
            // frames going up as load went up — because this sample landed on shader/material compilation for twenty
            // bodies that had just appeared. The steady-state number is the one that means anything.
            await WaitFrames(120);
            string fpsGrove = await SampleFps(90);
            _warnings.Add($"PERF grove ({live} ents): {fpsGrove}");
            await Capture("01_grove_wide");

            // THE MATERIAL SHOT. Ents follow the witch and pile at her feet, so a wide grove capture can never show
            // one clearly. Park three of them in a line at a judgeable distance in front of the camera instead —
            // this is the frame that actually answers "does painterly bark read as bark, and are the outlines gone".
            var posed = new System.Collections.Generic.List<Thornling>();
            foreach (var t in p.Ents) { if (t != null && GodotObject.IsInstanceValid(t)) posed.Add(t); if (posed.Count == 3) break; }
            for (int i = 0; i < posed.Count; i++)
            {
                var at = home + fwd * 7f + new Vector3(fwd.Z, 0f, -fwd.X) * ((i - 1) * 2.6f);
                posed[i].GlobalPosition = new Vector3(at.X, Game.I.SurfaceHeight(at, home.Y + 6f), at.Z);
            }
            await WaitFrames(8);
            await Capture("02_grove_close");

            // ---- (B2) THE AUTHORED BODY. Two failure modes, both silent, both numeric: the GLB quietly failing to
            //           load (Thornling falls back to its hand-built body and nothing errors), and the Meshy two-clip
            //           trap picking the empty 0.07s stub over the real 3s skip (the body just stands frozen).
            int authored = 0; float walkLen = 0f;
            foreach (var t in p.Ents) if (t != null && GodotObject.IsInstanceValid(t) && t.AuthoredBody) { authored++; walkLen = Mathf.Max(walkLen, t.DebugWalkLen); }
            _warnings.Add($"AUTHORED BODY: {authored}/{live} ents on the GLB · walk clip {walkLen:0.00}s");
            if (authored == 0) _errors.Add("no ent loaded the authored GLB — every one fell back to the procedural body");
            else if (authored < live) _errors.Add($"only {authored} of {live} ents loaded the GLB — the rest fell back");
            if (authored > 0 && walkLen < 1f)
                _errors.Add($"walk clip is {walkLen:0.00}s — that is the empty Meshy stub, not the 3.03s skip; the body will stand frozen");

            // the chop, mid-swing. Fired twice so the ALTERNATION is visible across two frames rather than asserted.
            foreach (var t in posed) if (t != null && GodotObject.IsInstanceValid(t)) t.DebugStrike();
            await WaitFrames(6);
            await Capture("02b_chop_a");
            foreach (var t in posed) if (t != null && GodotObject.IsInstanceValid(t)) t.DebugStrike();
            await WaitFrames(6);
            await Capture("02c_chop_b");

            // ---- (C2) FORMATION + SWARM. The thing a screenshot argues about and a number settles: are twenty ents
            //           actually standing apart, both idling at her side and piled onto ONE foe? Closest-pair distance
            //           is the whole answer — it was ~0 when every ent steered at the same point.
            float MinGap()
            {
                float m = 1e9f; var l = p.Ents;
                for (int i = 0; i < l.Count; i++)
                    for (int j = i + 1; j < l.Count; j++)
                    {
                        if (l[i] == null || l[j] == null || !GodotObject.IsInstanceValid(l[i]) || !GodotObject.IsInstanceValid(l[j])) continue;
                        float dx = l[i].GlobalPosition.X - l[j].GlobalPosition.X, dz = l[i].GlobalPosition.Z - l[j].GlobalPosition.Z;
                        m = Mathf.Min(m, Mathf.Sqrt(dx * dx + dz * dz));
                    }
                return m > 1e8f ? 0f : m;
            }
            await WaitFrames(120);                       // let the herd settle into its slots
            float idleGap = MinGap();
            _warnings.Add($"FORMATION idle: closest pair {idleGap:0.00}u (separation floor {Thornling.SepDist:0.00})");
            if (idleGap < 0.6f) _errors.Add($"idling ents are {idleGap:0.00}u apart — they are still standing inside each other");
            await Capture("02d_formation_idle");

            var lone = g.SpawnEnemyForTest("brute", home + fwd * 16f);
            if (lone != null) lone.DebugWalk(-1f);       // hold it still so the ring is judged, not a chase
            await WaitFrames(180);                       // swarm it
            float swarmGap = MinGap();
            _warnings.Add($"FORMATION swarm (20 ents on ONE foe): closest pair {swarmGap:0.00}u");
            if (swarmGap < 0.6f) _errors.Add($"swarming ents are {swarmGap:0.00}u apart — the formation collapses onto the target");
            await Capture("02e_formation_swarm");
            g.ClearEnemies(); await WaitFrames(60);

            // ---- (D) IN THE HAUNT — what was actually asked for. Its purple fog tints everything, which is exactly
            //          where SHARED materials would show up if sharing broke something.
            // 34u, not 10: the Haunt's funnel is ~42u across and a 10u offset put the camera INSIDE it, so the last
            // run's "in the haunt" capture was a screenful of cyclone with the grove invisible behind it.
            g.SpawnHaunt(home + fwd * 34f);
            await WaitFrames(90);
            _warnings.Add($"HAUNT: active={g.HauntActive} r={g.HauntRadius:0}");
            string fpsHaunt = await SampleFps(90);
            _warnings.Add($"PERF grove + haunt: {fpsHaunt}");
            await Capture("03_grove_in_haunt");

            // ---- (E) the real worst case: grove + haunt + a horde ----
            g.NoSpawn = false;
            for (int i = 0; i < 40; i++)
            {
                float a = i / 40f * Mathf.Tau;
                g.SpawnEnemyForTest("brute", home + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (12f + (i % 5) * 3f));
            }
            await WaitFrames(60);
            string fpsAll = await SampleFps(120);
            _warnings.Add($"PERF grove + haunt + 40 foes: {fpsAll}");
            _warnings.Add($"LIGHTS under load: pool {Game.DynLightsUsed}/{Game.DynLightCap}");
            await Capture("04_grove_haunt_combat");
            await WaitFrames(40);
            await Capture("05_grove_haunt_combat_b");

            // ---- (F) THE CONTROL. Drop the grove and re-measure the same scene. A single "empty" reading taken at
            //          boot proves nothing; two readings of the same world with and without ents, taken minutes apart
            //          on a warm renderer, are the only honest measure of what a grove actually costs.
            g.ClearEnemies(); g.NoSpawn = true;
            foreach (var t in p.Ents.ToArray()) if (t != null && GodotObject.IsInstanceValid(t)) t.QueueFree();
            await WaitFrames(90);
            _warnings.Add($"CONTROL: {p.CountEnts()} ents left · lights {Game.DynLightsUsed}/{Game.DynLightCap}");
            string fpsCtrl = await SampleFps(90);
            _warnings.Add($"PERF haunt, grove REMOVED (control vs 'grove + haunt'): {fpsCtrl}");
            if (Game.DynLightsUsed > 4)
                _errors.Add($"{Game.DynLightsUsed} light slots still held after the grove was freed — _ExitTree is not returning them");
            p.GroveBonusEnts = rawWas;
        }

        private async Task<string> SampleFps(int frames)
        {
            float lo = 1e9f, sum = 0f; int n = 0;
            for (int i = 0; i < frames; i++) { await NextFrame(); _frame++; float f = (float)Engine.GetFramesPerSecond(); if (f > 0) { lo = Mathf.Min(lo, f); sum += f; n++; } }
            return $"min={lo:0} avg={(n > 0 ? sum / n : 0):0} (windowed; vsync may cap)";
        }

        private Pedestal NearestPedestal(Vector3 from)
        {
            Pedestal best = null; float bd = 1e18f;
            foreach (var pd in Game.I.Pedestals)
                if (pd != null && GodotObject.IsInstanceValid(pd)) { float d = (pd.GlobalPosition - from).LengthSquared(); if (d < bd) { bd = d; best = pd; } }
            return best;
        }
        private RitualCircle NearestRitual(Vector3 from)
        {
            RitualCircle best = null; float bd = 1e18f;
            foreach (var r in Game.I.Rituals)
                if (r != null && GodotObject.IsInstanceValid(r)) { float d = (r.GlobalPosition - from).LengthSquared(); if (d < bd) { bd = d; best = r; } }
            return best;
        }

        // Line up every structure, turn the collision viz ON, and capture each so its collision (red solid / blue deck / green
        // ramp) can be audited against the visual model.
        private async Task CollisionAudit()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            await WaitFrames(30);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            Vector3 center = p.GlobalPosition + fwd * 45f;
            center.Y = g.SurfaceHeight(center, 1e9f);
            var pts = g.DebugStructureAudit(center);
            if (pts.Count == 0) { _errors.Add("no chunk for audit"); return; }
            await WaitFrames(20);
            g.ColDebug?.Toggle();
            await WaitFrames(10);
            string[] names = { "cottage_a", "cottage_b", "fort", "ruin", "staircase", "altar", "well", "gravestones", "platform", "keep" };
            for (int i = 0; i < pts.Count; i++)
            {
                Vector3 s = pts[i];
                float h = Mathf.Max(2f, s.Y - g.SurfaceHeight(s, 1e9f));
                float back = Mathf.Max(11f, h * 1.5f);
                Vector3 eye = new Vector3(s.X, 0f, s.Z + back);
                eye.Y = g.SurfaceHeight(eye, 1e9f) + Mathf.Max(2.5f, h * 0.45f);
                p.GlobalPosition = eye; p.Rotation = new Vector3(0, 0, 0);
                await WaitFrames(14);
                await Capture($"col_{i:00}_{names[Mathf.Min(i, names.Length - 1)]}");
            }
            // walk-test the standalone staircase (index 4): approach from +Z and walk -Z up it, measure the climb
            if (pts.Count > 4)
            {
                Vector3 st = pts[4]; float sg = g.SurfaceHeight(st, 1e9f);
                p.GlobalPosition = new Vector3(st.X, sg + 1.2f, st.Z + 11f); p.Rotation = new Vector3(0, 0, 0);
                await WaitFrames(14);
                float sbY = p.GlobalPosition.Y, peak = sbY;
                Input.ActionPress("move_forward");
                for (int k = 0; k < 9; k++) { await WaitFrames(13); peak = Mathf.Max(peak, p.GlobalPosition.Y); }
                Input.ActionRelease("move_forward");
                await WaitFrames(10);
                _warnings.Add($"STAIRCASE walk: baseY={sbY:0.00} peakY={peak:0.00} climbed={peak - sbY:0.00} finalGrounded={p.Grounded}");
                await Capture("col_stairwalk");
            }
            g.ColDebug?.Toggle();
        }

        private Enemy FindGoblin()
        {
            var es = Game.I?.Enemies; if (es == null) return null;
            for (int i = es.Count - 1; i >= 0; i--)
                if (es[i] != null && GodotObject.IsInstanceValid(es[i]) && es[i].IsAuthoredGoblin) return es[i];
            return null;
        }

        // Press an action, hold `frames` (speed builds + real travel), capture, then release + ease before the next direction.
        private async Task Hold(string action, int frames, string checkpoint)
        {
            Input.ActionPress(action);
            await WaitFrames(frames);
            await Capture(checkpoint);
            Input.ActionRelease(action);
            await WaitFrames(20);
        }

        // ------------------------------------------------------------------ scenario --------------------------------------
        private async Task WitchCastJump()
        {
            var p = Game.I?.Player;
            if (p == null) { _errors.Add("no Player"); return; }

            await WaitFrames(30);                     // let the world + first render settle
            p.ToggleThirdPersonPlay();                // over-shoulder authored-witch view (the visual subject)
            await WaitFrames(45);                     // grounding is deferred ~0.15s after entering tp3 — wait past it, then settle
            await Capture("00_idle");

            // (1) anticipation: hold the chargeable secondary until it's clearly built
            Input.ActionPress("charge");
            if (!await WaitUntil(() => p.Charging && p.ChargeAmt >= 0.6f, 360))
                _warnings.Add("charge never reached 0.6 (captured whatever built)");
            await Capture("01_charge");

            // (2) release: let go and grab the extension/impact frame
            Input.ActionRelease("charge");
            await WaitFrames(3);
            await Capture("02_release");

            await WaitFrames(45);                     // recover to idle before jumping

            // (3) jump apex: press+release jump, capture when airborne and vertical velocity has topped out
            Input.ActionPress("jump");
            await WaitFrames(2);
            Input.ActionRelease("jump");
            if (!await WaitUntil(() => !p.Grounded && p.VyDebug <= 0.5f, 240))
                _warnings.Add("never detected a jump apex (airborne & vy<=0.5)");
            await Capture("03_jump_apex");

            // (4) recovery: back on the ground, settled
            if (!await WaitUntil(() => p.Grounded, 360))
                _warnings.Add("never returned to grounded");
            await WaitFrames(20);
            await Capture("04_recovery");
        }

        // FIRST-PERSON viewmodel: stay in default FP (do NOT enter tp3) and capture the unified authored glove hands, idle + charging.
        private async Task FpHands()
        {
            var p = Game.I?.Player;
            if (p == null) { _errors.Add("no Player"); return; }
            await WaitFrames(45);
            await Capture("00_fp_idle");
            Input.ActionPress("charge");
            if (!await WaitUntil(() => p.Charging && p.ChargeAmt >= 0.6f, 360)) _warnings.Add("charge never reached 0.6");
            await Capture("01_fp_charge");
            Input.ActionRelease("charge");
            await WaitFrames(4);
            await Capture("02_fp_release");
        }

        // ------------------------------------------------------------------ helpers ----------------------------------------
        private SignalAwaiter NextFrame() => ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        private async Task WaitFrames(int n)
        {
            for (int i = 0; i < n; i++) { await NextFrame(); _frame++; if (Bailed()) return; }
        }

        // Await until `cond` is true or `maxFrames` elapse. Returns whether the condition was met.
        private async Task<bool> WaitUntil(Func<bool> cond, int maxFrames)
        {
            for (int i = 0; i < maxFrames; i++)
            {
                if (Bailed()) return false;
                try { if (cond()) return true; } catch { /* actor may be mid-transition */ }
                await NextFrame(); _frame++;
            }
            return false;
        }

        private bool Bailed()
        {
            if (_frame <= GlobalTimeoutFrames) return false;
            if (!_errors.Contains("global frame timeout")) _errors.Add("global frame timeout");
            return true;
        }

        private async Task Capture(string checkpoint)
        {
            // Snapshot the actor state BEFORE the screenshot — GetImage() forces a GPU→CPU readback that stalls the frame, and a
            // stalled frame perturbs time-based values (e.g. the locomotion blend snaps to that frame's instantaneous speed). We
            // want the state of the real, sustained frame, not the readback-stalled one.
            var actors = AiObservable.CollectActors(GetTree());

            string png = Path.Combine(CapturesDir, $"{_scenario}_{checkpoint}.png");
            var res = await AiCaptureService.Capture(this, png);
            if (res.Ok)
            {
                _capturesWritten++;
                var latest = await AiCaptureService.Capture(this, Path.Combine(CapturesDir, "latest.png"));
                if (!latest.Ok) _warnings.Add($"latest.png: {latest.Error}");
            }
            else _errors.Add($"capture '{checkpoint}': {res.Error}");

            WriteState(checkpoint, res.MeanLuma, actors);
        }

        private void WriteState(string checkpoint, float meanLuma, Godot.Collections.Dictionary actors)
        {
            var state = new Godot.Collections.Dictionary
            {
                { "scenario", _scenario },
                { "scene", GetTree()?.CurrentScene?.SceneFilePath ?? "" },
                { "capture", checkpoint },
                { "timestamp_seconds", (Time.GetTicksMsec() - _startMs) / 1000.0 },
                { "frame", _frame },
                { "fps", Engine.GetFramesPerSecond() },
                { "mean_luma", meanLuma },
                { "errors", _errors.Duplicate() },
                { "actors", actors },
            };
            string json = Json.Stringify(state, "  ");
            TryWrite(Path.Combine(CapturesDir, $"{_scenario}_{checkpoint}.state.json"), json);
            TryWrite(Path.Combine(ArtifactsDir, "latest_state.json"), json);   // convenient single-file mirror
        }

        // HAUNT STORM — the Haunt's lightning. Three things have to hold and each gets its own evidence:
        //   (A) the TELEGRAPH reads: a purple disc ringed in red, sitting flat on the Haunt's uneven ground.
        //   (B) the BOLT lands where the circle was, and foes standing in it are hurt AND frozen in place.
        //   (C) it is NOT friendly — the witch takes the same hit + stun if she doesn't move.
        // Then the director runs free for a stretch so the cadence/concurrency can be read off a real sample
        // instead of trusted from the constants.
        private async Task HauntStorm()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies();
            // silence the free-running storm for parts A-C: a random strike landing near her seconds before the scripted
            // one leaves her i-framed, and the scripted hit then reads as "did no damage" when it was simply mitigated
            g.NoHauntBolts = true;
            await WaitFrames(25);

            // stage on dry, flat-ish ground: she boots into the shallows and a half-submerged strike is unjudgeable
            Vector3 stage = p.GlobalPosition;
            for (float r = 10f; r <= 90f && stage == p.GlobalPosition; r += 8f)
                for (int i = 0; i < 12; i++)
                {
                    float a = i * Mathf.Tau / 12f;
                    var q = p.GlobalPosition + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * r;
                    float y = g.SurfaceHeight(q, 1e9f);
                    if (y >= World.WaterLevel + 1.5f) { stage = new Vector3(q.X, y, q.Z); break; }
                }
            p.GlobalPosition = new Vector3(stage.X, g.SurfaceHeight(stage, 1e9f) + 0.2f, stage.Z);
            // Centre the Haunt WELL ahead of her: its cyclone funnel pinches to a ~2.5u throat at the heart, and a camera
            // standing in that throat films the inside of the cone — a milky wash that makes every capture unjudgeable.
            {
                Vector3 f0 = -p.GlobalTransform.Basis.Z; f0.Y = 0f; f0 = f0.Normalized();
                g.SpawnHaunt(stage + f0 * 26f);
            }
            await WaitFrames(30);
            _warnings.Add($"STAGE {stage.X:0},{stage.Z:0} | haunt r={g.HauntRadius:0} | bolts@stage{g.DiffStage()}={g.HauntBoltCount} | bolt r={Game.HauntBoltRadius}");

            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();
            Vector3 right = p.GlobalTransform.Basis.X; right.Y = 0f; right = right.Normalized();

            // keep her alive + un-interrupted: a strike will hit her on purpose in part (C), and a down/level-up
            // mid-run would soft-pause the sim and poison every later capture.
            void Guard() { if (g.State != GameState.Playing) g.State = GameState.Playing; }
            async Task GW(int n) { for (int i = 0; i < n; i++) { Guard(); await NextFrame(); _frame++; } }

            // ---- (A) + (B): a deterministic strike in front of her, with foes standing in it -----------------
            Vector3 mark = stage + fwd * 13f;
            var foes = new System.Collections.Generic.List<Enemy>();
            for (int i = 0; i < 6; i++)
            {
                float a = i * Mathf.Tau / 6f;
                var q = mark + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * 2.6f; q.Y = g.SurfaceHeight(q, 1e9f);
                var e = g.SpawnEnemyForTest("shade", q);
                // a shade dies outright to a strike, and a dead foe can't be observed as STUNNED — fatten them so the
                // stun is actually readable. The damage assert below compares against their own recorded HP either way.
                if (e != null) { e.MaxHp = 4000f; e.Hp = 4000f; e.WakeSilent(); foes.Add(e); }
            }
            await GW(30);
            // pin them on the mark: a woken shade walks at the witch and would leave the circle before it lands
            async Task PinHold(int n)
            {
                for (int i = 0; i < n; i++)
                {
                    for (int k = 0; k < foes.Count; k++)
                    {
                        var e = foes[k]; if (!GodotObject.IsInstanceValid(e) || e.Dead) continue;
                        float a = k * Mathf.Tau / 6f;
                        var q = mark + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * 2.6f;
                        e.GlobalPosition = new Vector3(q.X, e.GlobalPosition.Y, q.Z);
                    }
                    Guard(); await NextFrame(); _frame++;
                }
            }
            await PinHold(20);
            await Capture("00_before");

            float[] hpBefore = new float[foes.Count];
            for (int i = 0; i < foes.Count; i++) hpBefore[i] = GodotObject.IsInstanceValid(foes[i]) ? foes[i].Hp : 0f;

            g.DebugHauntBolt(mark);
            await PinHold(12); await Capture("01_telegraph_early");   // purple fill + red rim, slow pulse
            await PinHold(35); await Capture("02_telegraph_late");    // same circle, pulsing fast — it is about to land
            // WAIT FOR THE STRIKE rather than counting frames. The telegraph is 1.15 SECONDS and the arc only flashes for
            // ~0.3s; a fixed frame count lands inside or past that window depending on the harness framerate, which is why
            // one run showed the fork and the next showed an empty circle with damage numbers.
            HauntBolt hb = null;
            for (int i = 0; i < 300; i++)
            {
                hb = null; foreach (var ch in g.GetChildren()) if (ch is HauntBolt h2 && GodotObject.IsInstanceValid(h2)) hb = h2;
                if (hb != null && hb.DebugStruck) break;
                await PinHold(1);
            }
            _warnings.Add(hb == null ? "ARC: no HauntBolt alive at the impact capture"
                                     : $"ARC at impact: struck={hb.DebugStruck} segments={hb.DebugArcSegments}");
            if (hb == null || !hb.DebugStruck) _errors.Add("the strike never fired within the wait window");
            else if (hb.DebugArcSegments == 0) _errors.Add("the strike built no arc geometry");
            await PinHold(3); await Capture("03_impact");             // the fork, lit, with the shock ring opening
            await PinHold(30); await Capture("04_after");             // arc gone, rings expanding, foes held mid-stride

            int stunned = 0, hurt = 0;
            for (int i = 0; i < foes.Count; i++)
            {
                var e = foes[i]; if (!GodotObject.IsInstanceValid(e)) { hurt++; continue; }
                if (e.StunT > 0f) stunned++;
                if (e.Dead || e.Hp < hpBefore[i] - 0.01f) hurt++;
            }
            _warnings.Add($"FOES in circle: {foes.Count} | hurt={hurt} | stunned={stunned}");
            if (hurt < foes.Count) _errors.Add($"strike did not damage every foe in its circle ({hurt}/{foes.Count})");
            if (stunned < foes.Count) _errors.Add($"strike did not stun every foe in its circle ({stunned}/{foes.Count})");

            // ---- (C) it hits the witch too ------------------------------------------------------------------
            foreach (var e in foes) if (GodotObject.IsInstanceValid(e)) e.QueueFree();
            await GW(20);
            Vector3 me = stage + right * 9f; me.Y = g.SurfaceHeight(me, 1e9f) + 0.2f;
            p.GlobalPosition = me;
            p.Hp = p.S.MaxHp;
            // Her SHIELD absorbs a hit this size before HP ever moves, and a single ARMOR charge eats one whole hit
            // outright — and both regenerate, so clearing them once and waiting doesn't hold. Strip them EVERY frame
            // through the strike, or "took no damage" is measuring her mitigation instead of the bolt.
            async Task Bare(int n) { for (int i = 0; i < n; i++) { p.Shield = 0f; p.Armor.Clear(); Guard(); await NextFrame(); _frame++; } }
            await Bare(15);
            float hpWas = p.Hp;
            g.DebugHauntBolt(me);
            await Bare(20); await Capture("05_witch_telegraph");   // she is standing in one — this is the "move" moment
            await Bare(60);                                        // must span the whole 69-frame telegraph so the impact
            await GW(20);                                          //   itself lands while her mitigation is stripped
            float hpNow = p.Hp; float stun = p.StunT;
            _warnings.Add($"WITCH hit: hp {hpWas:0.0} -> {hpNow:0.0} (dmg {hpWas - hpNow:0.0}) | StunT={stun:0.00} | shield={p.Shield:0.0} armor={p.Armor.Count} iframing={p.IFraming}");
            if (hpNow >= hpWas - 0.01f) _errors.Add("the strike did not damage the witch standing in it");
            if (stun <= 0f) _errors.Add("the strike did not stun the witch standing in it");
            await Capture("06_witch_struck");
            p.Hp = p.S.MaxHp;

            // ---- the DIRECTOR: let it run and read the real cadence off the counter -------------------------
            p.GlobalPosition = new Vector3(stage.X, g.SurfaceHeight(stage, 1e9f) + 0.2f, stage.Z);
            g.NoHauntBolts = false;
            int fired0 = g.HauntBoltsFired;
            const int sampleFrames = 60 * 24;   // ~24s at 60fps — long enough that a 2-10s cadence averages out
            int peak = 0;
            for (int i = 0; i < sampleFrames; i++)
            {
                Guard(); await NextFrame(); _frame++;
                if (i % 300 == 0) { p.Hp = p.S.MaxHp; }   // the storm is hitting her; don't let the sample down her
                int live = 0; foreach (var ch in g.GetChildren()) if (ch is HauntBolt lb && GodotObject.IsInstanceValid(lb)) live++;
                if (live > peak) peak = live;
                if (i == sampleFrames / 2) await Capture("07_storm_running");
            }
            int fired = g.HauntBoltsFired - fired0;
            float secs = sampleFrames / 60f;
            _warnings.Add($"DIRECTOR over {secs:0}s: strikes={fired} ({secs / Mathf.Max(1, fired):0.0}s apart avg) | emitters={g.HauntBoltCount} | peak concurrent={peak}");
            if (fired == 0) _errors.Add("the storm fired no strikes at all while a warden stood in the Haunt");
            await Capture("08_storm_end");
        }

        // THE ASK — the standing objective that gives the lull somewhere to point you. Almost all of this feature is
        // about what the generator REFUSES to offer, and a refusal is invisible in a screenshot, so this asserts on the
        // candidate pool rather than on the HUD:
        //   (A) at run start the pool must hold WORLD objectives and NOT ONE measured objective — nothing has been
        //       observed yet, so any damage/combo target would be a number pulled out of thin air.
        //   (B) firing a finisher 10× must UNLOCK a FinisherDamage objective whose goal is derived from what that
        //       finisher actually did, not from a constant.
        //   (C) removing the pumpkins must REMOVE the smash objective — the generator may never ask for what isn't there.
        //   (D) progress and the payout have to actually land.
        private async Task WorldTask()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies(); g.NoHauntBolts = true;
            await WaitFrames(30);
            void Guard() { if (g.State != GameState.Playing) g.State = GameState.Playing; p.Hp = p.S.MaxHp; }
            async Task GW(int n) { for (int i = 0; i < n; i++) { Guard(); await NextFrame(); _frame++; } }

            bool PoolHas(ObjFamily f, string kind) { foreach (var s in g.DebugObjPool(f)) if (s.StartsWith(kind + ":")) return true; return false; }
            string PoolStr(ObjFamily f) => string.Join(", ", g.DebugObjPool(f));

            // ---- (0) the asks must EXIST from the start of a run ------------------------------------------------
            // They used to be reachable only through BreakHaunt, so a fresh run had none at all until the first Haunt
            // fell. A pool full of candidates proves nothing if nothing ever rolls one.
            await GW(180);   // past the 2s bootstrap tick
            _warnings.Add($"BOOTSTRAP (no Haunt broken): world={(g.ObjWorld != null ? g.ObjWorld.Text : "none")} · self={g.ObjSelf.Count}");
            if (g.ObjWorld == null) _errors.Add("no shared task at run start — the asks never bootstrap without a Haunt break");
            if (g.ObjSelf.Count < 1) _errors.Add("no personal task at run start");
            g.ObjWorld = null; g.ObjSelf.Clear();   // clear so the legs below control what's active

            // ---- (A) nothing measured may be offered before anything has been measured ----------------------
            _warnings.Add($"EXPLORE pool at start: [{PoolStr(ObjFamily.Explore)}]");
            _warnings.Add($"COMBAT  pool at start: [{PoolStr(ObjFamily.Combat)}]");
            foreach (var m in new[] { "FinisherDamage", "ComboPeak", "Flings", "Airtime", "UltKills" })
                if (PoolHas(ObjFamily.Combat, m)) _errors.Add($"'{m}' was offered with no calibration behind it — the goal would be invented");
            bool anyWorld = PoolHas(ObjFamily.Explore, "SmashPumpkins") || PoolHas(ObjFamily.Explore, "OpenChests") || PoolHas(ObjFamily.Explore, "ClaimEffigies") || PoolHas(ObjFamily.Explore, "CompleteRite");
            // ritual circles are scattered 5-per-warden and come in three types, so a per-TYPE ask must be offerable
            int riteAsks = 0; foreach (var s2 in g.DebugObjPool(ObjFamily.Explore)) if (s2.StartsWith("CompleteRite:")) riteAsks++;
            _warnings.Add($"RITE asks offered: {riteAsks} (circles on map: {g.Rituals.Count}) · shrine ask: {(PoolHas(ObjFamily.Explore, "CompleteShrine") ? "yes" : "no")}");
            if (g.Rituals.Count > 0 && riteAsks == 0) _errors.Add("ritual circles exist on the map but no rite objective was offerable");
            if (!anyWorld) _errors.Add("no EXPLORE objective was rollable on a fresh map — the ask would never appear");
            // a Taker objective solo would never resolve: the special director returns early below 2 wardens
            if (PoolHas(ObjFamily.Combat, "KillSpecial") && g.WardenCount < 2)
                foreach (var s in g.DebugObjPool(ObjFamily.Combat))
                    if (s.StartsWith("KillSpecial") && !s.Contains("phalanx") && !s.Contains("sorceress"))
                        _warnings.Add($"solo special ask: {s} (only the Phalanx and the Sorceress resolve solo — never the Taker)");
            _warnings.Add($"WORLD inventory: pumpkins={g.Smashables.Count} chests={g.Chests.Count} effigies={g.Effigies.Count} ritualCircles={g.Rituals.Count} shrine={(g.CurrentNerfer != null ? NerfShrine.KindName(g.CurrentNerfer.Kind) : "none")}");

            // ---- (B) calibration: 10 casts must unlock a damage objective sized off the real number -----------
            p.EquipFinisher(FinType.Volley, 1, 1f, Rarity.Common);
            await GW(10);
            for (int i = 0; i < 12; i++)
            {
                var q = p.GlobalPosition + (-p.GlobalTransform.Basis.Z) * 12f; q.Y = g.SurfaceHeight(q, 1e9f);
                var foe = g.SpawnEnemyForTest("brute", q);
                if (foe != null) { foe.MaxHp = 90000f; foe.Hp = 90000f; foe.WakeSilent(); }   // a punching bag: it must survive all 12 casts
                await GW(6);
                p.Mana = p.S.ManaMax; foreach (var s in p.Fin) { s.Armed = true; }
                p.LookAtForTest(q);
                p.TestFireFinisher(0);
                await GW(24);
                if (i < 11) g.ClearEnemies();
            }
            _warnings.Add($"COMBAT pool after 12 casts: [{PoolStr(ObjFamily.Combat)}]");
            if (!PoolHas(ObjFamily.Combat, "FinisherDamage"))
                _errors.Add("12 casts of a damaging finisher did not unlock a FinisherDamage objective");
            else
            {
                foreach (var s in g.DebugObjPool(ObjFamily.Combat))
                    if (s.StartsWith("FinisherDamage:"))
                    {
                        float goal = float.Parse(s.Substring(15));
                        _warnings.Add($"CALIBRATED goal = {goal:0} (≈6 casts' worth of observed damage)");
                        if (goal <= 1f) _errors.Add("the calibrated damage goal came out at zero — attribution is not landing");
                    }
            }
            g.ClearEnemies();
            await GW(10);

            // ---- (D) a world objective must track and pay out --------------------------------------------------
            if (!g.DebugForceObjective(ObjKind.SmashPumpkins)) _warnings.Add("no pumpkin objective available to drive — skipping the payout leg");
            else
            {
                int souls0 = g.Souls, gold0 = g.Gold;
                float goal = g.ObjWorld.Goal;
                await Capture("01_task_shown");
                int smashed = 0;
                foreach (var pk in g.Smashables.ToArray())
                {
                    if (smashed >= (int)goal) break;
                    if (pk == null || !GodotObject.IsInstanceValid(pk)) continue;
                    g.SmashPumpkinAt(pk.GlobalPosition); smashed++;
                    await GW(4);
                }
                await GW(20);
                _warnings.Add($"SMASHED {smashed}/{goal:0} · souls {souls0}→{g.Souls} · gold {gold0}→{g.Gold}");
                if (g.Souls <= souls0) _errors.Add("completing the task paid no souls");
                if (g.Gold <= gold0) _errors.Add("completing the task paid no gold");
                await Capture("02_task_complete");
            }

            // ---- (C) the generator must never ask for what the world no longer has ------------------------------
            foreach (var pk in g.Smashables.ToArray()) if (pk != null && GodotObject.IsInstanceValid(pk)) pk.QueueFree();
            g.Smashables.Clear();
            await GW(360);   // let the roll banner fade — it sits over the task block and makes the gutter unjudgeable
            _warnings.Add($"EXPLORE pool with 0 pumpkins: [{PoolStr(ObjFamily.Explore)}]");
            if (PoolHas(ObjFamily.Explore, "SmashPumpkins")) _errors.Add("a smash objective was still offered with zero pumpkins in the world");
            await Capture("03_task_after");
        }

        // THE BREATH — breaking a Haunt now collapses the storm onto everything ordinary inside it and buys the coven a
        // stretch of genuine quiet. Three claims, each of which has a way of being quietly false:
        //   (A) the collapse kills ordinary foes INSIDE and spares those outside, plus bosses/minibosses/specials. A
        //       radius-vs-exemption mistake reads as "it worked" on a screenshot either way, so this asserts on the
        //       specific nodes it staged rather than on a body count.
        //   (B) the lull ACTUALLY stops the stream. Sampled against a measured pre-break baseline, because "no spawns"
        //       proves nothing if the director wasn't spawning in the first place.
        //   (C) the hold-to-skip arms and ends it early, and the world resumes + a fresh Haunt lights afterwards.
        private async Task HauntLull()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies(); g.NoHauntBolts = true;   // strikes would kill my staged foes for me
            await WaitFrames(25);

            // dry, flat-ish ground — the same staging haunt_storm needs, for the same reason
            Vector3 stage = p.GlobalPosition;
            for (float r = 10f; r <= 90f && stage == p.GlobalPosition; r += 8f)
                for (int i = 0; i < 12; i++)
                {
                    float a = i * Mathf.Tau / 12f;
                    var q = p.GlobalPosition + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * r;
                    float y = g.SurfaceHeight(q, 1e9f);
                    if (y >= World.WaterLevel + 1.5f) { stage = new Vector3(q.X, y, q.Z); break; }
                }
            p.GlobalPosition = new Vector3(stage.X, g.SurfaceHeight(stage, 1e9f) + 0.2f, stage.Z);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();

            void Guard() { if (g.State != GameState.Playing) g.State = GameState.Playing; p.Hp = p.S.MaxHp; }
            async Task GW(int n) { for (int i = 0; i < n; i++) { Guard(); await NextFrame(); _frame++; } }

            // centre the zone ahead of her so the camera isn't inside the funnel throat
            Vector3 hc = stage + fwd * 30f;
            g.SpawnHaunt(hc);
            await GW(30);
            hc = g.HauntCenter;   // SpawnHaunt clamps + grounds it, so re-read rather than assuming
            float hr = g.HauntRadius;
            _warnings.Add($"HAUNT c={hc.X:0},{hc.Z:0} r={hr:0} | goal={Game.HauntGoalBase}+stage | stage={g.DiffStage()} | lull={g.LullDur:0}s");

            // ---- stage the three populations, held by reference ------------------------------------------------
            var inside = new System.Collections.Generic.List<Enemy>();
            var outside = new System.Collections.Generic.List<Enemy>();
            for (int i = 0; i < 8; i++)   // ordinary, well inside the rim
            {
                float a = i * Mathf.Tau / 8f;
                var q = hc + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * (hr * 0.55f); q.Y = g.SurfaceHeight(q, 1e9f);
                var e = g.SpawnEnemyForTest("shade", q); if (e != null) { e.WakeSilent(); inside.Add(e); }
            }
            for (int i = 0; i < 4; i++)   // ordinary, comfortably OUTSIDE — these are the stragglers that must survive
            {
                float a = i * Mathf.Tau / 4f + 0.4f;
                var q = hc + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * (hr * 1.6f); q.Y = g.SurfaceHeight(q, 1e9f);
                var e = g.SpawnEnemyForTest("shade", q); if (e != null) { e.WakeSilent(); outside.Add(e); }
            }
            var mini = g.SpawnEnemyForTest("miniboss", hc + fwd * 4f);   // an authored fight, dead centre — must survive
            if (mini == null) _errors.Add("could not stage a miniboss inside the zone");
            await GW(40);
            // they walk at the witch once woken; pin them so the populations are still where I put them at break time
            var pinIn = new System.Collections.Generic.List<Vector3>(); foreach (var e in inside) pinIn.Add(e.GlobalPosition);
            var pinOut = new System.Collections.Generic.List<Vector3>(); foreach (var e in outside) pinOut.Add(e.GlobalPosition);
            Vector3 pinMini = mini != null ? mini.GlobalPosition : Vector3.Zero;
            void Pin()
            {
                for (int i = 0; i < inside.Count; i++) if (GodotObject.IsInstanceValid(inside[i]) && !inside[i].Dead) inside[i].GlobalPosition = pinIn[i];
                for (int i = 0; i < outside.Count; i++) if (GodotObject.IsInstanceValid(outside[i]) && !outside[i].Dead) outside[i].GlobalPosition = pinOut[i];
                if (mini != null && GodotObject.IsInstanceValid(mini) && !mini.Dead) mini.GlobalPosition = pinMini;
            }
            async Task PW(int n) { for (int i = 0; i < n; i++) { Guard(); Pin(); await NextFrame(); _frame++; } }
            await PW(20);
            await Capture("01_before_break");

            // ---- (B, first half) measure what the stream does when it is NOT lulled ----------------------------
            // Without this baseline, "0 spawns during the lull" is unfalsifiable — the director might simply be idle.
            g.NoSpawn = false;
            int before = g.Enemies.Count;
            await PW(60 * 8);
            int baseline = g.Enemies.Count - before;
            _warnings.Add($"BASELINE stream over 8s (no lull): +{baseline} foes");
            if (baseline <= 0) _warnings.Add("WARNING: the director spawned nothing pre-break, so the lull assert below is weak");

            // ---- (A) the collapse -----------------------------------------------------------------------------
            int queued = g.DebugBreakHaunt();
            _warnings.Add($"BREAK queued {queued} foes for the collapse (staged inside={inside.Count}, outside={outside.Count}, +miniboss)");
            if (!g.Lulled) _errors.Add("the break did not start a lull");
            // the storm must still be ON SCREEN mid-sweep. Freeing it on the break frame made the entire zone vanish in
            // one frame at the exact moment that's supposed to be the payoff, and no assert here would have caught it.
            Haunt dying = null; foreach (var ch in g.GetChildren()) if (ch is Haunt hh && GodotObject.IsInstanceValid(hh)) dying = hh;
            if (dying == null) _errors.Add("the storm disappeared on the break frame — nothing left to watch collapse");
            else if (!dying.Collapsing) _errors.Add("the storm node survived the break but is not collapsing");
            await PW(12); await Capture("02_collapse_mid");      // ~0.15s into a 0.6s sweep — storm + foes both partway
            if (dying != null && !GodotObject.IsInstanceValid(dying)) _errors.Add("the storm was gone before the sweep finished");
            await PW(90); await Capture("03_collapse_done");
            foreach (var ch in g.GetChildren()) if (ch is Haunt hh2 && GodotObject.IsInstanceValid(hh2)) _errors.Add("a collapsed storm never freed itself");

            int inDead = 0; foreach (var e in inside) if (!GodotObject.IsInstanceValid(e) || e.Dead) inDead++;
            int outAlive = 0; foreach (var e in outside) if (GodotObject.IsInstanceValid(e) && !e.Dead) outAlive++;
            bool miniAlive = mini != null && GodotObject.IsInstanceValid(mini) && !mini.Dead;
            _warnings.Add($"COLLAPSE inside-dead={inDead}/{inside.Count} · outside-alive={outAlive}/{outside.Count} · miniboss-alive={miniAlive}");
            if (inDead < inside.Count) _errors.Add($"the collapse spared {inside.Count - inDead} ordinary foes INSIDE the zone");
            if (outAlive < outside.Count) _errors.Add($"the collapse killed {outside.Count - outAlive} foes OUTSIDE the zone — stragglers must survive");
            if (!miniAlive) _errors.Add("the collapse killed the MINIBOSS — authored fights must be exempt");
            if (g.HauntActive) _errors.Add("the Haunt is still active after the break");
            if (g.TheHaunt != null) _errors.Add("Game still tracks the spent storm — a fresh SpawnHaunt would collide with the dying one");

            await Capture("04_lull_hud");

            // ---- (B, second half) the lull must actually gate the stream ---------------------------------------
            int lullBefore = g.Enemies.Count;
            float lullAtStart = g.LullT;
            await PW(60 * 8);
            int during = g.Enemies.Count - lullBefore;
            _warnings.Add($"LULL stream over 8s: +{during} foes (was +{baseline} unlulled) | LullT {lullAtStart:0.0}→{g.LullT:0.0}");
            if (during > 0) _errors.Add($"the stream spawned {during} foes DURING the lull — it is not gated");
            if (g.LullT >= lullAtStart) _errors.Add("the lull clock is not counting down");
            if (g.HauntActive) _errors.Add("a fresh Haunt lit up DURING the lull — it must wait for the breath to finish");

            // ---- (C) hold to skip ------------------------------------------------------------------------------
            // Wait on GAME STATE, never on a frame count: this harness runs well above 60fps, and counting frames for
            // something measured in seconds under-holds by nearly half.
            async Task<bool> PWUntil(System.Func<bool> cond, int capFrames)
            {
                for (int i = 0; i < capFrames; i++) { if (cond()) return true; Guard(); Pin(); await NextFrame(); _frame++; }
                return cond();
            }
            // the skip rides the game's EXISTING vote-to-skip, which reads the raw key rather than an InputMap action —
            // so this drives Key.Backspace directly, exactly as a player's keyboard would.
            var bs = new InputEventKey { PhysicalKeycode = Key.Backspace, Keycode = Key.Backspace, Pressed = true };
            Input.ParseInputEvent(bs);
            bool gotPartial = await PWUntil(() => g.SkipHoldFrac >= 0.45f, 1200);
            _warnings.Add($"HOLD partial: skipFrac={g.SkipHoldFrac:0.00}, lulled={g.Lulled}, votes={g.SkipVotes}/{g.SkipNeeded}");
            if (!gotPartial) _errors.Add("holding Backspace did not accumulate a skip vote during the lull");
            if (!g.Lulled) _errors.Add("the hold ended the lull less than halfway through — the 2s threshold is not being honoured");
            await Capture("05_hold_partial");
            bool ended = await PWUntil(() => !g.Lulled, 1200);
            Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.Backspace, Keycode = Key.Backspace, Pressed = false });
            _warnings.Add($"AFTER hold: lulled={g.Lulled} votes={g.SkipVotes}/{g.SkipNeeded}");
            if (!ended) _errors.Add("a full hold did not end the lull for a solo warden");

            // ---- the world comes back --------------------------------------------------------------------------
            int afterBefore = g.Enemies.Count;
            await PW(60 * 10);
            int resumed = g.Enemies.Count - afterBefore;
            _warnings.Add($"RESUME stream over 10s: +{resumed} foes | haunt back={g.HauntActive}");
            if (resumed <= 0) _errors.Add("the stream did not resume after the lull ended");
            if (!g.HauntActive) _errors.Add("no fresh Haunt lit after the lull + beat");
            await Capture("06_after_resume");
        }

        // HAUNT VFX — the zone's own dressing, framed close enough to judge. Three things were primitives that shipped:
        //   (A) the whirling leaves were flat untextured cards → must now be the authored Meshy leaf GLBs.
        //   (B) the spectral wisps were 1.5m hard-edged additive quads that plastered the screen when one spawned on the
        //       camera → must now have no visible square edge at ANY range.
        //   (C) the phantoms were a sphere with three hemispheres stuck to it → must now read as torn cloth.
        // The wisp/leaf shot deliberately stands at radius*0.7 from the heart — the exact emission ring, i.e. the worst
        // case that produced the screen-covering card.
        private async Task HauntVfx()
        {
            var g = Game.I; var p = g?.Player; if (p == null) { _errors.Add("no Player"); return; }
            g.NoSpawn = true; g.ClearEnemies(); g.NoHauntBolts = true;   // no strikes: this run is about the dressing
            await WaitFrames(25);

            Vector3 stage = p.GlobalPosition;
            for (float r = 10f; r <= 90f && stage == p.GlobalPosition; r += 8f)
                for (int i = 0; i < 12; i++)
                {
                    float a = i * Mathf.Tau / 12f;
                    var q = p.GlobalPosition + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * r;
                    float y = g.SurfaceHeight(q, 1e9f);
                    if (y >= World.WaterLevel + 1.5f) { stage = new Vector3(q.X, y, q.Z); break; }
                }
            p.GlobalPosition = new Vector3(stage.X, g.SurfaceHeight(stage, 1e9f) + 0.2f, stage.Z);
            Vector3 fwd = -p.GlobalTransform.Basis.Z; fwd.Y = 0f; fwd = fwd.Normalized();

            void Guard() { if (g.State != GameState.Playing) g.State = GameState.Playing; p.Hp = p.S.MaxHp; }
            async Task GW(int n) { for (int i = 0; i < n; i++) { Guard(); await NextFrame(); _frame++; } }

            // (C) PHANTOMS — haunt centred far enough that the funnel haze isn't over the lens, then stage the lineup
            // close in front of her so the silhouette fills the frame.
            g.SpawnHaunt(stage + fwd * 60f);
            await GW(40);
            var h = g.TheHaunt;
            if (h == null) { _errors.Add("no Haunt spawned"); return; }
            _warnings.Add($"phantoms={h.GhostCount} | haunt r={g.HauntRadius:0}");
            // the leaf cards became REAL geometry — make sure a Meshy leaf isn't thousands of tris × 34 particles × 4 bands
            foreach (var lm in new[] { "leaf_a", "leaf_b", "leaf_c" })
            {
                var m = PropGlb.GetMesh(lm);
                if (m == null) { _errors.Add($"leaf model '{lm}' missing — the Haunt would have no leaves"); continue; }
                int tris = 0;
                for (int s = 0; s < m.GetSurfaceCount(); s++)
                {
                    var arr = m.SurfaceGetArrays(s);
                    var idx = arr[(int)Mesh.ArrayType.Index];
                    tris += idx.VariantType != Variant.Type.Nil ? idx.As<int[]>().Length / 3
                                                                : arr[(int)Mesh.ArrayType.Vertex].As<Vector3[]>().Length / 3;
                }
                _warnings.Add($"LEAF {lm}: {tris} tris × 34 particles = {tris * 34} tris for that band");
            }
            if (h.GhostCount == 0) _errors.Add("the Haunt built no phantoms");

            // anchor is LOCAL to the haunt: put the lineup just in front of the witch, at her eye level
            Vector3 anchorWorld = stage + fwd * 17f + new Vector3(0f, 2.6f, 0f);
            h.DebugGhostAnchor = anchorWorld - h.GlobalPosition;
            h.DebugStageGhosts = true;
            await GW(30);
            await Capture("00_phantoms");

            // a second, closer pass on one phantom — silhouette, torn hem, sleeve tendrils, eye slits
            h.DebugGhostAnchor = (stage + fwd * 8.5f + new Vector3(0f, 2.2f, 0f)) - h.GlobalPosition;
            await GW(25);
            await Capture("01_phantom_close");
            h.DebugStageGhosts = false;

            // (A)+(B) LEAVES + WISPS — stand ON the emission ring (radius*0.7), the worst case for near-camera quads
            {
                Vector3 c = g.HauntCenter;
                Vector3 toHeart = (c - stage); toHeart.Y = 0f; toHeart = toHeart.Normalized();
                Vector3 onRing = c - toHeart * (g.HauntRadius * 0.7f);
                onRing.Y = g.SurfaceHeight(onRing, 1e9f) + 0.2f;
                p.GlobalPosition = onRing;
            }
            await GW(120);   // let the emitters fill in around her
            await Capture("02_wisps_and_leaves");
            await GW(90);
            await Capture("03_wisps_and_leaves_b");   // a second draw of the RNG — one frame can flatter or libel a particle system

            // look UP at the storm deck. The cloud puffs only betray themselves as faceted slabs from underneath, which
            // is exactly the angle a witch fighting in the zone has and the one a forward-facing capture never shows.
            for (int i = 0; i < 34; i++)
            { Input.ParseInputEvent(new InputEventMouseMotion { Relative = new Vector2(0f, -9f) }); Guard(); await NextFrame(); _frame++; }
            await GW(25);
            await Capture("04_sky_deck");
        }

        private void Finish()
        {
            // The captures>0 rule catches the real hazard — a scenario that silently photographed nothing and passed
            // on an empty strip. A live-watch run has nothing to photograph BY DESIGN: it exists so a human can see
            // the thing at shipping speed, and writing PNGs is precisely what makes that impossible. Only scenarios
            // that declare themselves capture-free are exempt. (perf_hold is left alone deliberately — changing an
            // unrelated scenario's pass criterion is not this change's business.)
            bool captureFree = _scenario == "respec_live";
            bool passed = _errors.Count == 0 && (_capturesWritten > 0 || captureFree);
            var result = new Godot.Collections.Dictionary
            {
                { "scenario", _scenario },
                { "status", passed ? "passed" : "failed" },
                { "captures_written", _capturesWritten },
                { "errors", _errors },
                { "warnings", _warnings },
            };
            TryWrite(Path.Combine(ArtifactsDir, "result.json"), Json.Stringify(result, "  "));
            GD.Print($"[AiTestRunner] scenario '{_scenario}' {(passed ? "PASSED" : "FAILED")} — {_capturesWritten} captures, {_errors.Count} errors");
            GetTree().Quit(passed ? 0 : 1);
        }

        private void TryWrite(string absPath, string contents)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(absPath));
                File.WriteAllText(absPath, contents);
            }
            catch (Exception e) { _errors.Add($"write '{Path.GetFileName(absPath)}': {e.Message}"); }
        }

        // Every simulated press MUST be released — including on failure — so a killed run leaves no stuck inputs.
        private void ReleaseAllInputs()
        {
            foreach (var a in new[] { "charge", "cast", "jump", "move_forward", "move_back", "move_left", "move_right" })
                if (InputMap.HasAction(a)) Input.ActionRelease(a);
        }
    }
}
