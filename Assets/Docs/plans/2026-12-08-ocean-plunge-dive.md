# Ocean Plunge Dive & Autonomous Free-Swim Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add an autonomous 3D mathematical flight/swim pilot and a clock-independent, sight-line aligned high-speed water-plunge VFX system so the performer dives head-first from space into the ocean and swims horizontally/vertically without needing a hand tracker or the 60s Timeline clock.

**Architecture:** `MathFlightPilot` drives `PerformerMotion` along smooth analytic 3D trajectories (aerial figure-eight soar -> high-speed plunge -> wide horizontal/vertical underwater swim -> surface breach, plus on-demand `P` plunge) while `VelocityFacing` pitches head-first during dives and underwater swimming. `OceanPlungeController` monitors altitude/downward velocity across `waterSurfaceY = 3.8 m` (with hysteresis) to drive `ShowSceneState`, project the sight-line entry point onto `SH_OceanBackdropFlow.shader` (`_StagePlunge`), fire a GPU cavitation bubble column in `ParticleField.compute` (`_PlungeBurst`) + optical-flow water streaks in `StageEnvironment`, and trigger radial shockwave scatter + velocity-following on `FishBoids`.

**Tech Stack:** Unity 6 (HDRP Forward-only `StageHDRP_Performant`), C#, HLSL shaders & compute shaders, uGUI (`LiveControlPanel`), NUnit (`UnityEditor.TestRunner` via `Assembly-CSharp-Editor`).

**Spec:** `Assets/Docs/specs/2026-12-08-ocean-plunge-dive-design.md`

## Global Constraints

- Rendering pipeline: Unity 6 HDRP (`StageHDRP_Performant.asset`), Forward-only, SSR/Refraction/Transparent Prepass disabled, Fixed Exposure `EV100 = 9`, layer `StageWorld` (index 8).
- Zero per-frame GC allocation in all runtime `Update` / `LateUpdate` / rendering paths.
- Audience sight-line alignment: all LED wall reactions must project along the `Cam_LED` `(0, 3.6, -13)` -> `PerformerState.Position` ray rather than unprojected world XY.
- Backwards compatibility: `FlightSource.Auto` yields automatically to live OSC packets (`OscPerformerReceiver.IsTracking`), and toggling off `OceanPlungeController.InteractiveMode` restores `TL_Show_60s` `PlayableDirector` playback cleanly.

## Review Focus

1. **Horizontal swimming near `waterSurfaceY` (`y ∈ [3.45, 4.25] m`):** Undulating vertically inside the hysteresis band while swimming across the stage must keep `_inOcean == true` without flickering back to Space or re-triggering plunge splashes (tested in Task 3).
2. **`TriggerPlungeNow()` invoked while deep underwater (`y ≈ 1.3 m`):** Must blend smoothly over `~0.6 s` to the dive apex without a single-frame teleport velocity spike (e.g. `> 25 m/s`) that would blow up optical flow and particle wakes (tested in Task 1).
3. **Off-center plunge (`x = ±4.5 m`) projected onto `OceanBackdrop` sphere (`center = (0, 4, 0)`, `radius = 45 m`):** Ray-sphere intersection from `Cam_LED` must return the forward (`t > 0`) exit direction on the backdrop behind the performer, and safely fall back to `(0, 0, 1)` if `Cam_LED` is null (tested in Task 3).
4. **Toggling `InteractiveMode` off mid-plunge (`_plungeEnvelope > 0`):** Must immediately reset `StageEnvironment` plunge globals (`_StagePlunge.w = 0`), `ParticleField.PlungeBurst = 0`, and resume `PlayableDirector` so `Timeline 60s` mode is never polluted by stuck splash state (tested in Task 3).
5. **Steep downward dive vs. gentle aerial hover in `PerformerMotion`:** Downward plunge (`v.y = -6 m/s`) must pitch head-first (`pitch > +60°`, `uprightness < 0.2`), whereas stationary or gentle aerial hover in Space (`oceanMix = 0`, `speed < 0.2 m/s`) must remain upright facing the audience (`pitch < -75°`) (tested in Task 1).

---

### Task 1: Mathematical Flight Pilot & Head-First Dive/Swim Attitude

**Files:**
- Create: `Assets/_StageCore/Filters/MathFlightPilot.cs`
- Modify: `Assets/_VFX/Scripts/StageEnvironment.cs`
- Modify: `Assets/_StageCore/Filters/PerformerMotion.cs`
- Create: `Assets/_StageCore/Editor/Tests/OceanPlungeTests.cs`

**Interfaces:**
- Consumes: `StageCoordinateMapper.NormalisedToWorld(Vector3)`
- Produces:
  - `StageFlying.VFX.StageEnvironment.CurrentOceanMix` (`public static float`, `0..1`)
  - `StageFlying.MathFlightPilot`:
    - `public enum Pattern { DiveAndSwimCycle, UnderwaterSwimOnly }`
    - `public Pattern CurrentPattern { get; set; }`
    - `public bool IsPrePlungeLift { get; }`
    - `public void TriggerPlungeNow(Vector3 currentNormalised)`
    - `public void CyclePattern()`
    - `public Vector3 SampleNormalised(float dt)`
  - `StageFlying.PerformerMotion`:
    - `public enum FlightSource { Auto, TrackerOnly, MathPilot }`
    - `public FlightSource Source { get; set; }`
    - `public MathFlightPilot Pilot { get; }`
    - `public void CycleSource()`
    - `public static Quaternion ComputeVelocityAttitude(Quaternion stageRot, Vector3 worldVel, float dt, Attitude mode, bool uprightWhenHovering, float hoverSpeed, float flySpeed, Vector2 verticalRange, float maxFlightPitch, float maxDivePitch, float uprightSmoothing, float faceAudienceSpeed, bool streamlined, ref float upright, ref float headingYaw, ref float bankRoll)`

- [ ] **Step 1: Write failing EditMode unit tests in `Assets/_StageCore/Editor/Tests/OceanPlungeTests.cs`**

Create `OceanPlungeTests` with NUnit `[Test]` cases:
- `MathPilot_DiveCycle_VisitsHighApexPlungesFastAndSwimsWide()`: steps `MathFlightPilot` (`DiveAndSwimCycle`) at `dt = 1f / 60f` over `30 s`; asserts normalised positions stay within `[-1, 1]^3`, reaches `y > 0.75f` (aerial apex), achieves downward normalised speed `< -1.1f / s` (`> 3.8 m/s` world downward) while crossing `y = 0f`, and sweeps `x < -0.65f` and `x > 0.65f` while `y < -0.05f` (horizontal underwater swim).
- `MathPilot_TriggerPlungeNow_FromDeepWater_IsContinuousWithoutTeleport()`: steps in `UnderwaterSwimOnly` to `y < -0.4f`, calls `TriggerPlungeNow(pos)`, steps `2.2 s` at `60 Hz`; asserts max frame-to-frame normalised step `<= 0.12f` (no teleport spike), reaches `y > 0.75f`, then plunges below `y = -0.3f`.
- `VelocityAttitude_SteepPlungePitchesHeadFirst_WhileSpaceHoverStaysUpright()`: calls `PerformerMotion.ComputeVelocityAttitude(...)` over `0.8 s` (`60 Hz`) with `worldVel = (0.4f, -6.5f, 0.2f)`, `streamlined = true`, `maxDivePitch = 82f`, asserting forward vector `rot * Vector3.forward` has `y < -0.85f` (head-first downward pitch `> 58°`); then tests `worldVel = Vector3.zero`, `streamlined = false`, asserting `(rot * Vector3.forward).y > 0.92f` (upright).

- [ ] **Step 2: Refresh Unity and verify compilation / test failure**

Run MCP `unityMCP.refresh_unity` (`compile: "request"`, `wait_for_ready: true`) and `unityMCP.read_console` (`types: ["error"]`).
Expected: Compile errors for missing `MathFlightPilot` and `ComputeVelocityAttitude`.

- [ ] **Step 3: Expose `StageEnvironment.CurrentOceanMix`, implement `MathFlightPilot.cs`, and update `PerformerMotion.cs`**

1. In `StageEnvironment.cs`: add `public static float CurrentOceanMix { get; private set; } = 1f;`, reset to `1f` in `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]`, and set `CurrentOceanMix = oceanMix;` at the top of `Update()`.
2. Create `Assets/_StageCore/Filters/MathFlightPilot.cs` (`namespace StageFlying`, `MonoBehaviour`):
   - `DiveAndSwimCycle` (`cycleDuration = 28f`):
     - `0..7 s` (soar/climb): `x = 0.72f * sin(t * 0.9f)`, `z = 0.35f * sin(t * 1.8f)`, `y` smoothly climbing to `+0.88f` at `t = 7 s` with zero vertical derivative at the apex.
     - `7..8.3 s` (plunge): quintic smoothstep `u` from `y = +0.88f` to `y = -0.78f` (peak downward speed at `u = 0.5`, `y ≈ 0.05f`), gentle lateral `x` arc.
     - `8.3..23.5 s` (underwater 3D swim): `C¹`-blended entry into wide horizontal `x = 0.84f * sin(...)` sweeps, vertical undulations `y ∈ [-0.80f, -0.08f]`, and `z = 0.42f * cos(...)`.
     - `23.5..28 s` (breach ascent): smooth surge from underwater back up to `+0.35f` matching phase-0 position/slope.
   - `UnderwaterSwimOnly`: continuous 3D Lissajous (`x` amplitude `0.85f`, `y ∈ [-0.80f, -0.10f]`, `z` amplitude `0.42f`).
   - `TriggerPlungeNow(Vector3 currentNormalised)`: starts a `0.65 s` smooth Hermite blend (`IsPrePlungeLift = true`) from `currentNormalised` to the `t = 7.0 s` apex state, then continues directly into `t = 7.0 s` plunge.
3. In `PerformerMotion.cs`:
   - Add `[SerializeField] FlightSource flightSource = FlightSource.Auto;`, `[SerializeField] MathFlightPilot pilot;`, `[SerializeField] float maxDivePitch = 82f;`, `[SerializeField] float diveSpeedThreshold = 1.8f;`, `[SerializeField] float swimBankAngle = 22f;`.
   - When `flightSource == FlightSource.MathPilot || (flightSource == FlightSource.Auto && !trackerLive)` and `pilot` is active: sample `Vector3 norm = pilot.SampleNormalised(dtFrame)`, map `renderPos = mapper.NormalisedToWorld(norm)`, compute smoothed finite-difference world velocity, and compute `renderRot` via `ComputeVelocityAttitude(...)` (filtered through `_rotFilter`).
   - Extract `ComputeVelocityAttitude(...)` with `bool streamlined = StageFlying.VFX.StageEnvironment.CurrentOceanMix > 0.5f || v.y < -diveSpeedThreshold;`: when `streamlined` is true, target `upright = 0f`, allow pitch up to `maxDivePitch` (`82°`), update `headingYaw` whenever horizontal speed `h > 0.05f`, and add subtle roll banking proportional to yaw rate.

- [ ] **Step 4: Run Unity EditMode tests to verify Task 1 passes**

Run MCP `unityMCP.refresh_unity` (`compile: "request"`, `wait_for_ready: true`), verify 0 errors in `unityMCP.read_console`, then run `unityMCP.run_tests` (`mode: "EditMode"`, `test_names: ["OceanPlungeTests"]`) and `unityMCP.get_test_job` (`wait_timeout: 30`, `include_failed_tests: true`).
Expected: All 3 tests in `OceanPlungeTests` PASS.

- [ ] **Step 5: Commit Task 1**

```powershell
git -C "e:\Cuong\StageFyling" add Assets/_StageCore/Filters/MathFlightPilot.cs Assets/_StageCore/Filters/MathFlightPilot.cs.meta Assets/_StageCore/Filters/PerformerMotion.cs Assets/_VFX/Scripts/StageEnvironment.cs Assets/_StageCore/Editor/Tests
git -C "e:\Cuong\StageFyling" -c user.name="CuongNg" -c user.email="nguyencuong2112bghg@gmail.com" commit -m "feat: add MathFlightPilot and head-first dive/swim attitude"
```

---

### Task 2: 3-Layer GPU Plunge VFX & Slipstream Fish Hooks

**Files:**
- Modify: `Assets/_VFX/Scripts/StageEnvironment.cs`
- Modify: `Assets/_Shaders/SH_OceanBackdropFlow.shader`
- Modify: `Assets/_VFX/Scripts/ParticleField.cs`
- Modify: `Assets/_VFX/ParticleField.compute`
- Modify: `Assets/_VFX/Scripts/FishBoids.cs`
- Modify: `Assets/_StageCore/Editor/Tests/OceanPlungeTests.cs`

**Interfaces:**
- Consumes: `PerformerState.Position`, `PerformerState.Velocity`, `PerformerState.Speed`, `GestureBus.Pose`, `FishBehaviourMixer`
- Produces:
  - `StageFlying.VFX.StageEnvironment`:
    - `public float PlungeEnvelope { get; set; }` (`0..1`, drives high-speed optical flow surge)
    - `public float PlungeIntensity { get; set; }` (`0..1`, scales ring brightness & streak stretch)
    - `public Vector3 PlungeDirection { get; set; }` (object-space direction on `OceanBackdrop`, defaults to `Vector3.forward`)
    - `public void ClearPlunge()`
    - Shader global `_StagePlunge` (`xyz` = normalized `PlungeDirection`, `w` = `PlungeIntensity`)
  - `StageFlying.VFX.ParticleField`:
    - `public float PlungeBurst { get; set; }` (`0..1`, pushed to compute as `_PlungeBurst`)
  - `StageFlying.VFX.FishBoids`:
    - `public void TriggerPlungeShockwave(float intensity)`
    - `public bool FollowSwimmerWhenNoGesture { get; set; }`

- [ ] **Step 1: Add failing EditMode tests for VFX plunge hooks in `OceanPlungeTests.cs`**

Add tests:
- `StageEnvironment_PlungeGlobals_SetAndClearCleanly()`: creates a temporary `GameObject` with `StageEnvironment`, sets `PlungeDirection = new Vector3(0.5f, 0.1f, 0.8f)`, `PlungeIntensity = 0.85f`, `PlungeEnvelope = 0.9f`, invokes `Update` (or `ApplyGlobals`), asserts `Shader.GetGlobalVector("_StagePlunge").w == 0.85f` and `xyz` is normalized; calls `ClearPlunge()` and asserts `_StagePlunge.w == 0f`.
- `FishBoids_PlungeShockwaveAndSlipstream_WorkWithoutHandGesture()`: verifies `FishBoids` activates radial scatter (`FlowAmount > 0`) after `TriggerPlungeShockwave(0.9f)` and activates `PerformerVelocity` flow when `GestureBus.Pose` is empty and `PerformerState.Speed > 1.5f`.

- [ ] **Step 2: Refresh Unity to confirm failure**

Run MCP `unityMCP.refresh_unity` (`compile: "request"`, `wait_for_ready: true`).
Expected: Compile failure for missing `PlungeEnvelope`, `ClearPlunge`, `PlungeBurst`, and `TriggerPlungeShockwave`.

- [ ] **Step 3: Implement backdrop plunge shader, cavitation bubble burst, and velocity-driven fish hooks**

1. `StageEnvironment.cs`:
   - Add `[SerializeField] float plungeFlowBoost = 15f;`, properties `PlungeEnvelope`, `PlungeIntensity`, `PlungeDirection = Vector3.forward`, and `ClearPlunge()` (zeros `PlungeEnvelope`, `PlungeIntensity`, `Portal`).
   - Push `static readonly int IdPlunge = Shader.PropertyToID("_StagePlunge");` in `Update()`: `Vector3 pd = PlungeDirection.sqrMagnitude > 1e-4f ? PlungeDirection.normalized : Vector3.forward; Shader.SetGlobalVector(IdPlunge, new Vector4(pd.x, pd.y, pd.z, PlungeIntensity));`.
   - In `UpdateOpticalFlow`: add `plungeFlowBoost * PlungeIntensity * PlungeEnvelope` to `diveRate`.
2. `SH_OceanBackdropFlow.shader`:
   - Declare `float4 _StagePlunge;`.
   - Increase `streak` during plunge: `float streak = (saturate(abs(_StageFlow.z) * 0.25) + _StagePlunge.w * 1.35) * _StreakLength;`.
   - In `PortalGlow(float3 dir, float2 uv, float phase)`: use `float3 axis = _StagePlunge.w > 0.001 ? normalize(_StagePlunge.xyz) : float3(0, 0, 1);`, compute `ang = acos(clamp(dot(dir, axis), -1.0, 1.0));`, and when `_StagePlunge.w > 0.001` add radial splash foam rays around `axis` (`atan2` in the tangent plane of `axis`) scaled by `_StagePlunge.w`.
3. `ParticleField.cs` & `ParticleField.compute`:
   - Add `public float PlungeBurst { get => _plungeBurst; set => _plungeBurst = Mathf.Clamp01(value); }` on `ParticleField`, pass `compute.SetFloat("_PlungeBurst", _plungeBurst);` in `SetParams`.
   - In `ParticleField.compute`: declare `float _PlungeBurst;`. In `Spawn` (`_Mode == 0`), blend trail spawn chance `float trailChance = lerp(_TrailFraction * saturate(speed / max(_TrailSpeedRef, 1e-3)), 0.94, _PlungeBurst);`; when `trail` triggers with `_PlungeBurst > 0.05`, add upward cavitation velocity `float3(0, 5.2 * _PlungeBurst, 0)` plus radial spray outward from `c` (`2.6 * _PlungeBurst`), scale `p.size *= lerp(0.8, 1.45, _PlungeBurst)`, and shorten `p.maxLife *= lerp(0.6, 0.38, _PlungeBurst)`. In `Simulate`, scale `_WakeStrength * (1.0 + _PlungeBurst * 2.5)`.
4. `FishBoids.cs`:
   - Add `[SerializeField] bool followSwimmerWhenNoGesture = true;` and `[SerializeField] float swimFollowSpeedThreshold = 1.1f;`.
   - Create two additional runtime `FishBehaviour` instances in `CreateBuiltins()` (destroyed in `DestroyBuiltins()` using `Application.isPlaying ? Destroy : DestroyImmediate`): `_builtinPlungeScatter` (`Movement.Flow`, `FlowDirection.AwayFromPerformer`, `blendIn = 0.06f`, `blendOut = 0.75f`, `duration = 1.15f`) and `_builtinFollowSwim` (`Movement.Flow`, `FlowDirection.PerformerVelocity`, `flowSpeed = 3.2f`, `flowSteer = 1.8f`, `flowEdge = 0.88f`, `blendIn = 0.45f`, `blendOut = 0.9f`).
   - Implement `public void TriggerPlungeShockwave(float intensity)`: sets `_builtinPlungeScatter.flowSpeed = Mathf.Lerp(4.2f, 8.8f, Mathf.Clamp01(intensity))`, `_builtinPlungeScatter.flowSteer = Mathf.Lerp(3.5f, 7f, Mathf.Clamp01(intensity))`, and calls `_mixer.Trigger(_builtinPlungeScatter, Vector3.zero)`.
   - In `UpdateGesture(float dt)`: if `pose == null && followSwimmerWhenNoGesture && presence > 0.2f && PerformerState.Valid && PerformerState.Speed >= swimFollowSpeedThreshold`, use `pose = _builtinFollowSwim`.

- [ ] **Step 4: Compile and run EditMode tests**

Run MCP `unityMCP.refresh_unity` (`compile: "request"`, `wait_for_ready: true`), check `unityMCP.read_console` for 0 shader/C# errors, and run `unityMCP.run_tests` + `unityMCP.get_test_job` (`OceanPlungeTests`).
Expected: 0 shader/script errors, all `OceanPlungeTests` PASS.

- [ ] **Step 5: Commit Task 2**

```powershell
git -C "e:\Cuong\StageFyling" add Assets/_VFX/Scripts/StageEnvironment.cs Assets/_Shaders/SH_OceanBackdropFlow.shader Assets/_VFX/Scripts/ParticleField.cs Assets/_VFX/ParticleField.compute Assets/_VFX/Scripts/FishBoids.cs Assets/_StageCore/Editor/Tests/OceanPlungeTests.cs
git -C "e:\Cuong\StageFyling" -c user.name="CuongNg" -c user.email="nguyencuong2112bghg@gmail.com" commit -m "feat: add sight-line water breach shader, plunge bubble burst, and slipstream fish"
```

---

### Task 3: Interactive Altitude & Plunge Controller (`OceanPlungeController.cs`)

**Files:**
- Create: `Assets/_StageCore/Show/OceanPlungeController.cs`
- Modify: `Assets/_StageCore/Editor/Tests/OceanPlungeTests.cs`

**Interfaces:**
- Consumes: `PerformerState`, `MathFlightPilot.IsPrePlungeLift`, `ShowSceneState`, `StageEnvironment`, `ParticleField`, `FishBoids`, `PlayableDirector`
- Produces:
  - `StageFlying.Show.OceanPlungeController` (`[DefaultExecutionOrder(50)]`):
    - `public bool InteractiveMode { get; set; }`
    - `public bool InOcean { get; }`
    - `public float WaterSurfaceY { get; set; }` (default `3.8f`)
    - `public float PlungeEnvelope { get; }`
    - `public static Vector3 ComputeBackdropImpactDirection(Vector3 viewerPos, bool hasViewer, Vector3 performerPos, Vector3 backdropCenter, float backdropRadius)`
    - `public void StepSimulation(float dt)`

- [ ] **Step 1: Write failing EditMode tests for `OceanPlungeController` in `OceanPlungeTests.cs`**

Add tests covering all Review Focus cases:
- `PlungeController_FastDownwardCrossing_TriggersOceanImpactAndSightLineDir()`: sets performer above surface (`y = 4.3f`), steps with performer plunging to `y = 3.5f` at `Velocity = (0f, -6.5f, 0f)` and `x = -4.2f` with `viewerPos = (0f, 3.6f, -13f)`; asserts `InOcean == true`, `PlungeEnvelope > 0.8f`, `impactDir.x < -0.15f` and `impactDir.z > 0.8f` (projected onto left side of forward backdrop, not center or behind camera).
- `PlungeController_HorizontalSwimInHysteresisBand_DoesNotFlicker()`: once `InOcean == true`, oscillates `PerformerState.Position.y` between `3.50f` and `4.15f` (`waterSurfaceY = 3.8f`, `hysteresis = 0.35f`, `exitY = 4.25f`) over 120 frames; asserts `InOcean` stays `true` on every frame and no second splash triggers.
- `PlungeController_DisableInteractiveMode_ClearsPlungeOverrides()`: triggers a plunge (`PlungeEnvelope > 0.5f`), sets `InteractiveMode = false`, steps once; asserts `PlungeEnvelope == 0f`, `bubbles.PlungeBurst == 0f`, and `environment.PlungeIntensity == 0f`.
- `PlungeController_MissingViewer_FallsBackSafelyWithoutNaN()`: calls `ComputeBackdropImpactDirection(Vector3.zero, false, new Vector3(2f, 3.8f, 1f), new Vector3(0f, 4f, 0f), 45f)`; asserts result is finite and unit length (`z > 0f`).

- [ ] **Step 2: Refresh Unity to confirm failure**

Run MCP `unityMCP.refresh_unity` (`compile: "request"`, `wait_for_ready: true`).
Expected: Compile failure (`OceanPlungeController` does not exist).

- [ ] **Step 3: Implement `Assets/_StageCore/Show/OceanPlungeController.cs`**

Implement `OceanPlungeController` (`namespace StageFlying.Show`, `[DefaultExecutionOrder(50)]`):
- Serialized fields: `bool interactiveMode = true;`, `ShowSceneState sceneState;`, `PlayableDirector director;`, `StageEnvironment environment;`, `ParticleField bubbles;`, `FishBoids fish;`, `Transform viewer;` (`Cam_LED`), `Transform backdrop;` (`OceanBackdrop`, fallback center `(0, 4, 0)`, radius `45f`), `MathFlightPilot pilot;`, `float waterSurfaceY = 3.8f;`, `float hysteresis = 0.35f;`, `float minPlungeSpeed = 2.2f;`, `float oceanEnterTime = 0.40f;`, `float oceanExitTime = 0.65f;`, `float splashRingDuration = 1.15f;`, `float plungeDecayRate = 1.35f;`.
- `ComputeBackdropImpactDirection(...)`: builds unit ray `d = normalize(performerPos - viewerPos)` (or `normalize(new Vector3(performerPos.x, performerPos.y - backdropCenter.y, Mathf.Max(8f, performerPos.z + 15f)))` when `!hasViewer`), solves quadratic `|viewerPos + t*d - backdropCenter|^2 = R^2` for positive exit root `t = -b + sqrt(max(0, b^2 - c))`, and returns `normalize(hit - backdropCenter)` (fallback `Vector3.forward` if degenerate).
- `StepSimulation(float dt)` (called from `Update()` when `Application.isPlaying`):
  - If `!interactiveMode`: if previously interactive, clear plunge state on `environment`/`bubbles`, set `sceneState.portal = 0f`, and call `director.Play()` if paused by us; return.
  - While `interactiveMode`: pause `director` if `director && director.state == PlayState.Playing` (remember `_pausedDirectorByUs = true`).
  - Track previous `PerformerState.Position.y`:
    - If `pilot && pilot.IsPrePlungeLift && y > waterSurfaceY`: smoothly ensure `_inOcean = false` so the pre-plunge climb starts cleanly from Space.
    - When `!_inOcean`:
      - Fast plunge: `prevY >= waterSurfaceY && y < waterSurfaceY && vy <= -minPlungeSpeed` -> `_inOcean = true`, `intensity = Mathf.Clamp01((-vy - 1.5f) / 5.5f)` (at least `0.3f`), start `_ringTime = 0f`, `_ringActive = true`, `_plungeEnvelope = 1f`, `_impactIntensity = intensity`, `_impactDir = ComputeBackdropImpactDirection(...)`, `fish?.TriggerPlungeShockwave(intensity)`.
      - Gentle sink: `y < waterSurfaceY - hysteresis` -> `_inOcean = true` (smooth blend, small `0.25f` ripple).
    - When `_inOcean`:
      - Upward breach: `y > waterSurfaceY + hysteresis + 0.1f` -> `_inOcean = false`; if `vy >= 1.8f`, trigger a light exit ring (`intensity = 0.45f`).
  - Smooth `_oceanMix = Mathf.MoveTowards(_oceanMix, _inOcean ? 1f : 0f, dt / Mathf.Max(0.05f, _inOcean ? oceanEnterTime : oceanExitTime))`.
  - Decay `_plungeEnvelope = _plungeEnvelope > 1e-3f ? _plungeEnvelope * Mathf.Exp(-plungeDecayRate * dt) : 0f;`.
  - Advance `_ringTime` over `splashRingDuration` -> `ringPhase = _ringActive ? Mathf.Clamp01(_ringTime / splashRingDuration) : 0f` (when `_ringTime >= splashRingDuration`, `_ringActive = false`, `PlungeIntensity = 0f`).
  - Drive `sceneState` (`oceanMix`, `portal = _ringActive ? ringPhase : 0f`, `starPresence`, `moonPresence`, `asteroidPresence`, `bubblePresence = _plungeEnvelope > 0.05f ? 1f : Mathf.SmoothStep(0.15f, 0.75f, _oceanMix)`, `fishPresence`, `rayPresence`), `environment` (`PlungeDirection`, `PlungeIntensity = (_ringActive || _plungeEnvelope > 0.02f) ? _impactIntensity : 0f`, `PlungeEnvelope = _plungeEnvelope`), and `bubbles.PlungeBurst = _plungeEnvelope * _impactIntensity`.

- [ ] **Step 4: Compile and run EditMode tests**

Run MCP `unityMCP.refresh_unity` (`compile: "request"`, `wait_for_ready: true`), verify 0 console errors, and run `unityMCP.run_tests` + `unityMCP.get_test_job` (`OceanPlungeTests`).
Expected: All tests in `OceanPlungeTests` PASS.

- [ ] **Step 5: Commit Task 3**

```powershell
git -C "e:\Cuong\StageFyling" add Assets/_StageCore/Show/OceanPlungeController.cs Assets/_StageCore/Show/OceanPlungeController.cs.meta Assets/_StageCore/Editor/Tests/OceanPlungeTests.cs
git -C "e:\Cuong\StageFyling" -c user.name="CuongNg" -c user.email="nguyencuong2112bghg@gmail.com" commit -m "feat: add OceanPlungeController with hysteresis and sight-line water breach"
```

---

### Task 4: Live Control Demo UI, Setup Tooling & Main Scene Wiring

**Files:**
- Modify: `Assets/_StageCore/Show/LiveControlPanel.cs`
- Modify: `Assets/_StageCore/Editor/StageFlyingSetup.cs`
- Modify: `Assets/_Scenes/Main_StageFlying_PoC_HDRP.unity`
- Modify: `Assets/_StageCore/Editor/Tests/OceanPlungeTests.cs`

**Interfaces:**
- Consumes: `MathFlightPilot`, `PerformerMotion`, `OceanPlungeController`, `StageFlyingSetup`
- Produces:
  - `LiveControlPanel`: `P` hotkey + 3 demo buttons (`Mode: Free Plunge / Timeline 60s`, `Path: Dive+Swim / Swim Only / Tracker`, `Plunge Now [P]`)
  - `StageFlyingSetup.AddPlungeDemoToOpenScene()` (`[MenuItem("StageFlying/Setup/6. Add Ocean Plunge & Math Pilot to open scene")]`) and `BuildScene()` wiring
  - Updated `Assets/_Scenes/Main_StageFlying_PoC_HDRP.unity` ready to Play immediately

- [ ] **Step 1: Add failing scene-wiring verification test in `OceanPlungeTests.cs`**

Add test `MainScene_HasWiredMathPilotAndOceanPlungeController()`:
- Opens `Assets/_Scenes/Main_StageFlying_PoC_HDRP.unity` in `OpenSceneMode.Single` (if not already open), finds `PerformerMotion`, `MathFlightPilot`, `OceanPlungeController`, and `LiveControlPanel`, and asserts all four exist, `OceanPlungeController.InteractiveMode == true`, and `PerformerMotion.Pilot != null`.

- [ ] **Step 2: Run test to verify it fails before scene wiring**

Run MCP `unityMCP.refresh_unity` (`compile: "request"`, `wait_for_ready: true`) and `unityMCP.run_tests` + `unityMCP.get_test_job` (`MainScene_HasWiredMathPilotAndOceanPlungeController`).
Expected: FAIL (`MathFlightPilot` / `OceanPlungeController` not yet on scene objects).

- [ ] **Step 3: Update `LiveControlPanel.cs` and `StageFlyingSetup.cs`, then run menu item to wire & save `Main_StageFlying_PoC_HDRP.unity`**

1. In `LiveControlPanel.cs`:
   - Add `[SerializeField] OceanPlungeController plunge;`, `[SerializeField] MathFlightPilot flightPilot;`, `[SerializeField] Key plungeKey = Key.P;`.
   - In `Update()`: when `kb != null && kb[plungeKey].wasPressedThisFrame`, trigger instant plunge (`TriggerInstantPlunge()`).
   - `TriggerInstantPlunge()`: enables `plunge.InteractiveMode = true`, ensures `performer.Source != PerformerMotion.FlightSource.TrackerOnly`, sets `flightPilot.CurrentPattern = MathFlightPilot.Pattern.DiveAndSwimCycle`, and calls `flightPilot.TriggerPlungeNow( CurrentNormalised() )`.
   - In `Build()` right below the Play/Restart/Clock row, add a **"Plunge & Flight Demo"** row with 3 buttons:
     - `_modeLabel`: toggles `plunge.InteractiveMode` (`"Free Plunge"` vs `"Timeline 60s"`).
     - `_pathLabel`: cycles `Dive+Swim` -> `Swim Only` -> `Tracker` (`PerformerMotion.FlightSource` + `MathFlightPilot.CurrentPattern`).
     - `"Plunge [P]"`: calls `TriggerInstantPlunge()`.
   - Update `RefreshStatus()` to keep `_modeLabel` and `_pathLabel` in sync without per-frame allocations when unchanged.
2. In `StageFlyingSetup.cs`:
   - Add helper `AddPlungeDemo(GameObject performerGo, PerformerMotion motion, GameObject showGo, ShowSceneState state, PlayableDirector director, StageEnvironment env, ParticleField bubbles, FishBoids fish, Transform camLed, Transform backdrop, LiveControlPanel panel)` and call it in `BuildScene()`.
   - Add `[MenuItem("StageFlying/Setup/6. Add Ocean Plunge & Math Pilot to open scene", priority = 16)] public static void AddPlungeDemoToOpenScene()` that wires all serialized references on `Stage/Performer` and `_Show` in the open scene and saves the scene.
3. Execute `StageFlying/Setup/6. Add Ocean Plunge & Math Pilot to open scene` via MCP `unityMCP.execute_menu_item` (or `manage_scene` save) so Unity serializes `Main_StageFlying_PoC_HDRP.unity` natively.

- [ ] **Step 4: Run full EditMode test suite and console check**

Run MCP `unityMCP.refresh_unity` (`compile: "request"`, `wait_for_ready: true`), check `unityMCP.read_console` (`types: ["error", "warning"]`), and run `unityMCP.run_tests` + `unityMCP.get_test_job` (`OceanPlungeTests`).
Expected: All tests in `OceanPlungeTests` (including `MainScene_HasWiredMathPilotAndOceanPlungeController`) PASS, 0 console errors.

- [ ] **Step 5: Commit Task 4**

```powershell
git -C "e:\Cuong\StageFyling" add Assets/_StageCore/Show/LiveControlPanel.cs Assets/_StageCore/Editor/StageFlyingSetup.cs Assets/_Scenes/Main_StageFlying_PoC_HDRP.unity Assets/_StageCore/Editor/Tests/OceanPlungeTests.cs Assets/Docs
git -C "e:\Cuong\StageFyling" -c user.name="CuongNg" -c user.email="nguyencuong2112bghg@gmail.com" commit -m "feat: wire ocean plunge demo UI and autonomous flight into main scene"
```
