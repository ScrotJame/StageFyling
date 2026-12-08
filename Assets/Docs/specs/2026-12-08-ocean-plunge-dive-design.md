# Ocean Plunge Dive & Autonomous Free-Swim Design

Date: 2026-12-08
Branch: `feat/ocean-plunge-dive`

## 1. Intent and Why

StageFlying needs a signature aerial moment that immediately distinguishes a live 3D flying stage show from a walk-through floor/wall exhibition (like LumiPark), while removing two practical pain points during desk/boss demos:
1. **No clock lock required for interactive demo:** Entering the ocean and triggering dramatic underwater motion must be driven directly by the performer's physical plunge into the sea rather than waiting for a fixed `00:20–00:25` Timeline curve.
2. **No hand-tracker fatigue or dropped swipe events:** Controlling swimming via the hand tracker causes arm fatigue, awkward steering, and missed swipe events. The performer should fly and swim smoothly along an autonomous 3D mathematical trajectory (both vertically and horizontally), and all water/bubble/fish reactions should respond directly to the performer's 3D body position and velocity without requiring hand tracking.

## 2. Goals, Non-Goals, and Anti-Goals

### Goals
- **Autonomous 3D mathematical flight & swimming** inside Unity (runs immediately on Play without launching external Python scripts), featuring vertical ascents, high-speed vertical plunges into the sea, and wide horizontal + vertical underwater swimming.
- **On-demand demo control:** Operators can let the mathematical cycle run continuously or trigger an immediate plunge on cue (`P` key or `LiveControlPanel` `F2` button), and can switch back to the 60s Timeline show mode at any time.
- **High-speed water-plunge VFX** triggered when the performer dives downward through the virtual sea surface (`waterSurfaceY`):
  1. Sight-line aligned water breach shockwave/flash at the performer's actual entry position on `OceanBackdrop`.
  2. High-velocity cavitation bubble & spray plume erupting upward along the diving body (`ParticleField.compute`).
  3. Surge in upward optical-flow water streaks (`StageEnvironment` + `SH_OceanBackdropFlow.shader`) that decays naturally under simulated water drag.
  4. Radial shockwave scatter of the `FishBoids` school on impact, followed by automatic slipstream following during horizontal/vertical swimming (no hand gestures needed).
- **Natural diving & swimming body attitude:** Fix `PerformerMotion.VelocityFacing` so steep downward plunges pitch the performer **head-first** along the dive vector (and horizontal/vertical swimming banks/pitches smoothly along the velocity vector) instead of forcing an upright `-90°` standing pose.

### Non-Goals
- Replacing or breaking external OSC body/hand tracking when a real stage tracker is connected (`Auto` flight source yields to live OSC packets automatically).
- Full fluid-dynamics / Navier-Stokes water mesh simulation.
- Re-authoring the existing 60-second `TL_Show_60s.playable` audio/timeline show (kept intact as a selectable mode).

### Anti-Goals (Failure Conditions Even If Code Runs)
- Any per-frame GC allocation in the simulation or rendering loop, or dropping below 60 FPS on `RT_LED` (1920x1080 Spout output).
- Flickering rapidly between Space and Ocean when the performer swims horizontally near the water surface.
- Requiring any external Python terminal or hand gesture to demonstrate plunging and swimming.
- Visually placing the water-breach ring at the center of the LED wall when the performer actually dives on the left or right side of the stage.

## 3. Constraints

- **Rendering pipeline:** Unity 6 HDRP (`StageHDRP_Performant.asset`), Forward-only, SSR/Refraction/Transparent Prepass disabled, Fixed Exposure `EV100 = 9`, ACES tonemapping on `Cam_LED` (`LayerWorld` = layer 8).
- **Audience parallax (`StageProjection.hlsl`):** The virtual performer flies in front of the LED wall (`z ≈ -2.5 .. +2.5 m`) while LED content renders behind the flight plane (`nearClipPlane ≈ 13.3 m` from `Cam_LED` at `(0, 3.6, -13)`). Every impact ring, bubble plume, and fish reaction must align along the `Cam_LED -> Performer` sight line.
- **Zero per-frame garbage:** Preallocate structs/buffers; update shaders via `Shader.SetGlobalVector` / `ComputeShader.SetFloat` / `MaterialPropertyBlock`.

## 4. Approaches Considered

1. **Approach A (Selected): Multi-Phase Mathematical Flight Pilot in Unity + 3-Layer GPU Plunge System (`OceanPlungeController` + Backdrop Shader + GPU Bubble Plume + Velocity-Driven FishBoids)**
   - *How it works:* Adds an analytic multi-phase trajectory generator in Unity (soar -> apex -> high-speed Hermite plunge -> 3D horizontal/vertical underwater Lissajous swim -> breach ascent), altitude/velocity hysteresis state driver overriding `ShowSceneState` in interactive mode, sight-line projected impact ring on `SH_OceanBackdropFlow`, GPU cavitation burst in `ParticleField.compute`, and automatic velocity-driven `Scatter` + `FollowFlight` on `FishBoids`.
   - *Trade-offs:* Touches several existing components cleanly, zero extra draw calls, zero GC, runs immediately on Play in Unity, respects HDRP Forward-only constraints.
2. **Approach B (Rejected): Continuous Curl/Perlin Wander + 3D Horizontal Water Surface Mesh (`WaterSurfaceMesh`)**
   - *Trade-offs:* Split-level water mesh looks harsh in Forward-only HDRP without SSR/Refraction, cuts across global `Volume_Space` / `Volume_Ocean` sky blending, and pure noise trajectories rarely produce crisp, dramatic apex-to-bottom plunges.
3. **Approach C (Rejected): External Python Trajectory Only (`mock_performer_sender.py`) + Higher `velocityGain`**
   - *Trade-offs:* Still requires launching an external Python process during boss demos and keeps the portal ring fixed at screen center rather than reacting to where/when the performer plunges.

## 5. Detailed Design

### 5.1 Autonomous Mathematical Flight & Swim (`MathFlightPilot` / `PerformerMotion`)
- **Builder call — Component placement:** Implement `MathFlightPilot` (`Assets/_StageCore/Filters/MathFlightPilot.cs`, namespace `StageFlying`) referenced by (or attached alongside) `PerformerMotion` on `Stage/Performer`.
- **Flight source selection (`PerformerMotion`):**
  - `enum FlightSource { Auto, TrackerOnly, MathPilot }` (default `Auto`: uses live OSC tracker if packets are arriving, otherwise runs `MathFlightPilot`; selecting `MathPilot` on `F2` forces mathematical flight even if OSC is open).
- **Analytic Trajectory Modes (`MathFlightPilot.Pattern`):**
  1. `DiveAndSwimCycle` (default, ~28 s period, smooth `C¹` position & analytical/finite-difference velocity in normalised `[-1, 1]^3` mapped via `StageCoordinateMapper`):
     - **Soar & Climb (`0 .. 7 s`):** Wide aerial figure-eight above water (`x = 0.72 sin(ω t)`, `z = 0.35 cos(2 ω t)`, `y` climbing smoothly from `+0.30` to apex `+0.88`, world `y ≈ 4.9 .. 7.1 m`).
     - **High-Speed Plunge (`7 .. 8.3 s`):** Quintic smoothstep drop `s(u) = 6u^5 - 15u^4 + 10u^3` (or asymmetric fast-entry curve peaking right at `waterSurfaceY`) from `y = +0.88` down to `y = -0.78` (world `y ≈ 7.1 m -> 1.25 m`, peak downward speed `~7.0 m/s`), with gentle lateral arc `x` so the head-first dive profile is clearly visible.
     - **Underwater Horizontal & Vertical Swim (`8.3 .. 23.5 s`):** Compound harmonic swim underwater:
       - Horizontal (`x`): wide sweeps `-0.85 .. +0.85` (`~10 m` span across the LED wall) with smooth turns.
       - Vertical (`y`): undulating dives & climbs between `-0.82` and `-0.05` (world `y ≈ 1.1 .. 3.8 m`, staying below the surface hysteresis ceiling).
       - Depth (`z`): gentle `-0.45 .. +0.45` figure-eight weave.
     - **Breach Ascent (`23.5 .. 28 s`):** Fast upward surge from `y = -0.5` through the water surface back to `y = +0.45` (`v.y > +3.5 m/s`), returning to Space.
  2. `UnderwaterSwimOnly`: Continuous horizontal + vertical 3D Lissajous swimming underwater (`y` in `-0.82 .. -0.05`) for uninterrupted swimming demos.
  3. **Instant Demo Trigger (`TriggerPlungeNow()`, hotkey `P` and `F2` button):**
     - Smoothly blends (`~0.6 s`) the performer up to the high-dive apex (`y_norm = +0.88`, forcing Space state if needed) and immediately executes the `High-Speed Plunge` phase on cue.
- **Diving & 3D Swimming Attitude Fix (`PerformerMotion.VelocityFacing`):**
  - *(Builder call)* Separate **climbing/hovering in air** from **diving / underwater swimming**:
    - Introduce `bool streamlined = StageEnvironment.CurrentOceanMix > 0.5f || v.y < -1.8f;`.
    - When `streamlined` is true: target `_upright = 0f` (horizontal/diving body alignment), allow `maxDivePitch = 82f` (up from `45f`) so a steep plunge pitches head-first (`+70°..+82°`), align `_headingYaw` smoothly even during steep dives, and add subtle banking roll (`±22°`) proportional to horizontal yaw turn rate while swimming.
    - When `streamlined` is false (aerial hover / gentle vertical climb in Space): retain existing upright audience-facing behaviour (`pitch -> -90°`).

### 5.2 Interactive Plunge & Altitude State (`OceanPlungeController` + `ShowSceneState`)
- **Component:** `OceanPlungeController` (`Assets/_StageCore/Show/OceanPlungeController.cs`, attached to `_Show`, `[DefaultExecutionOrder(50)]` right before `ShowSceneState` at `60`).
- **Mode switch (`interactiveMode`, default `true` in `Main_StageFlying_PoC_HDRP.unity` on this branch):**
  - When `interactiveMode == true`: pauses `PlayableDirector` (if playing) so `TL_Show_60s` does not overwrite `ShowSceneState`, and drives `ShowSceneState` directly every frame.
  - When toggled off (`Timeline 60s` on `F2`): clears plunge overrides and resumes `PlayableDirector` / `ShowTimecodeSync`.
- **Surface Crossing & Hysteresis:**
  - `waterSurfaceY = 3.8f` m (stage world Y; stage height is `0..8 m`).
  - `hysteresis = 0.35f` m (`enterOceanY = 3.45f`, `exitOceanY = 4.25f`).
  - `minPlungeSpeed = 2.2f` m/s (downward `-PerformerState.Velocity.y`).
  - **Plunge event (Space -> Ocean):** Fires the moment `PerformerState.Position.y` crosses downward past `waterSurfaceY` with `Velocity.y <= -minPlungeSpeed` (or transitions smoothly without a big splash if the performer sinks slowly below `enterOceanY`).
    - Computes `impactIntensity = Mathf.Clamp01((-Velocity.y - 1.5f) / 5.5f)` (`0.2 .. 1.0`).
    - Sets `_inOcean = true`, starts `_plungeEnvelope = 1.0f` (decays exponentially with time constant `~0.85 s`, zeroed after `2.5 s`), and drives `oceanMix` from `0 -> 1` in `0.40 s`.
    - Computes sight-line ray from `Cam_LED.transform.position` through `PerformerState.Position`, intersects with the `OceanBackdrop` sphere (`center = (0, 4, 0)`, `radius = 45 m`), and stores the normalized object-space direction `_impactDirOS` so the splash ring appears directly behind the performer from the audience's perspective.
  - **Breach event (Ocean -> Space):** Fires when crossing upward past `exitOceanY` (`4.25 m`): sets `_inOcean = false`, drives `oceanMix` `1 -> 0` in `0.65 s`, with a smaller surface-exit ring (`impactIntensity * 0.5f`).
  - **Presence mapping in Interactive Mode:**
    - `starPresence = 1f - oceanMix`, `moonPresence = oceanMix < 0.95f ? 1f : 0f`, `asteroidPresence = Mathf.Clamp01(1f - oceanMix * 1.4f)`.
    - `bubblePresence = Mathf.SmoothStep(0.15f, 0.75f, oceanMix)` (boosted immediately to `1f` during `_plungeEnvelope > 0.05f` so the plunge bubble column is visible from the first frame of impact!).
    - `fishPresence = Mathf.SmoothStep(0.35f, 0.95f, oceanMix)`.
    - `rayPresence = Mathf.SmoothStep(0.45f, 1.0f, oceanMix)`.

### 5.3 3-Layer High-Speed Water Plunge & Free-Swim VFX
1. **Backdrop Water Breach & Speed Streaks (`StageEnvironment.cs` + `SH_OceanBackdropFlow.shader`):**
   - `StageEnvironment` exposes static `CurrentOceanMix` (for `PerformerMotion`) and properties `PlungePhase` (`0..1`), `PlungeIntensity` (`0..1`), `PlungeDirection` (`Vector3`), pushing global `Shader.SetGlobalVector("_StagePlunge", new Vector4(dir.x, dir.y, dir.z, intensity))` and using `portal` / plunge progress for ring expansion.
   - In `SH_OceanBackdropFlow.shader`:
     - Add `float4 _StagePlunge;` (`xyz` = impact direction on backdrop sphere, `w` = plunge intensity `0 = use default +Z axis`).
     - In `PortalGlow`: compute `float3 centerDir = _StagePlunge.w > 0.001 ? normalize(_StagePlunge.xyz) : float3(0, 0, 1);` and `ang = acos(clamp(dot(dir, centerDir), -1.0, 1.0));`. Add radial high-speed splash streaks radiating from `centerDir` and increase `_StreakLength` multiplier during `_StagePlunge.w` so background water particles stretch into crisp vertical rush lines!
   - In `StageEnvironment.UpdateOpticalFlow`: add `plungeFlowBoost * PlungeIntensity * PlungeEnvelope` (default `plungeFlowBoost = 14f`) to `diveRate` so water rushes rapidly upward past the performer on entry, decelerating naturally as the envelope decays.
2. **Cavitation Bubble & Spray Plume (`ParticleField.cs` + `ParticleField.compute`):**
   - Add `public float PlungeBurst { get; set; }` (`0..1`) on `ParticleField` (pushed to `ParticleField.compute` as `float _PlungeBurst`).
   - In `ParticleField.compute` (`Mode == 0` bubbles):
     - Spawn: effective trail fraction becomes `lerp(_TrailFraction * speedFactor, 0.94, _PlungeBurst)`. When spawned during `_PlungeBurst > 0.05`, bubbles spawn tightly around the performer's sight-line silhouette (`_TrailRadius * lerp(1.0, 1.45, _PlungeBurst)`), with strong upward cavitation + radial splash velocity (`float3(0, lerp(0, 5.5, _PlungeBurst), 0) + radial * (2.8 * _PlungeBurst)`), shorter punchy lifetime, and slightly brighter/larger foam-bubble sizes.
     - Simulate: wake strength scales by `(1.0 + _PlungeBurst * 2.5)` so existing ambient bubbles also violently churn around the plunging flyer.
3. **Velocity-Driven Fish School (`FishBoids.cs`):**
   - Add `public void TriggerPlungeShockwave(float intensity)` on `FishBoids`: triggers a runtime `Scatter` (`FlowDirection.AwayFromPerformer`, `flowSpeed = Mathf.Lerp(4f, 8.5f, intensity)`, `duration = 1.1f`, `blendIn = 0.08f`, `blendOut = 0.7f`) via `_mixer.Trigger(...)` so fish burst radially away from the performer's splash point!
   - Add `[SerializeField] bool followSwimmerWhenNoGesture = true;` and `[SerializeField] float swimFollowSpeedThreshold = 1.1f;`: in `UpdateGesture`, when `presence > 0.2f`, `string.IsNullOrEmpty(GestureBus.Pose)`, and `PerformerState.Speed >= swimFollowSpeedThreshold`, pass a built-in `FollowFlight` preset (`FlowDirection.PerformerVelocity`, `flowSpeed = 3.2f`, `flowSteer = 1.8f`) as the active pose to `_mixer.Update(...)`. When the performer slows down, `_mixer` smoothly blends back to free boids milling.

### 5.4 Live Control UI (`LiveControlPanel.cs`) & Scene Setup (`StageFlyingSetup.cs` + `Main_StageFlying_PoC_HDRP.unity`)
- Add references `MathFlightPilot flightPilot` and `OceanPlungeController plunge` to `LiveControlPanel`.
- Add a **"Flight & Plunge Demo"** row near the top of `F2`:
  - Button `Mode: Free Plunge` ↔ `Mode: Timeline 60s`
  - Button `Path: Dive+Swim` ↔ `Path: Swim Only` ↔ `Path: Tracker`
  - Button **`Plunge Now [P]`**
- Wire `MathFlightPilot` onto `Stage/Performer` and `OceanPlungeController` onto `_Show` in both `Main_StageFlying_PoC_HDRP.unity` and `StageFlyingSetup.cs` (so rebuilding the scene preserves the feature).

## 6. What Is Left to the Builder

- Exact harmonic frequencies and amplitudes in `MathFlightPilot` so the 3D loop looks graceful and stays comfortably within `StageCoordinateMapper` margins.
- Fine-tuning shader constants (splash streak frequency, ring thickness, bubble cavitation speed, optical-flow decay constant) for Fixed Exposure `EV100 = 9`.
- Exact layout/labels of the 3 compact buttons in `LiveControlPanel`.
