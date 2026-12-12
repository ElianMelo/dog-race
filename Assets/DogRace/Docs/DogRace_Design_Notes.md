# Dog Race – design & feel notes

## Build
`DogRace > Build Everything` (or `DogRace.EditorTools.DogRaceSetup.BuildAll` from CLI) regenerates:
URP materials, the rig-fixed dog mesh, all baked gait clips, `AC_DogRacer` / `AC_SharkRider`,
`DogRacer` + `Shark_Rider` prefabs and `Scenes/Backyard.unity`.

## Controls
Retro arcade-racer layout (Need for Speed Most Wanted / Simpsons Hit & Run style): one job per button.
| Action | Keyboard | Gamepad |
|---|---|---|
| Run | W / ↑ | RT |
| Decelerate → reverse (hold at a standstill to back up) | S / ↓ | LT |
| Steer | A / D (← / →) | Left stick |
| Drift (press to start, hold to build the slide up to 45°) | Left Shift | RB |
| Handbrake (hard stop / handbrake turn) | Space | X |
| Jump (dedicated; buffered 0.12 s) | E / J | A |
| Side "chase-car" camera (reference-video view) | C | Y |

## Animation pipeline (no new models, all clips generated)
* Gait source of truth: `Animation/Source/*.json` (semantic channels: pitch/roll/yaw about the dog's
  own forward/up/left, phase-offset curve terms, overlays + L/R mirroring).
* Previewed headless in Blender (`Tools/Blender/preview_gait.py`), baked in Unity (`GaitClipBaker`).
* Reference video (sighthound with plush rider): rotary gallop, double suspension, ~3.5 strides/s,
  extended flight ↔ gathered flight, stable head. `gallop.json` period 0.2857 s matches it.
* Clips: Gallop_L/R (leads), Gallop_TurnL/R (inside-lead turn: C-bend, inside shoulder tuck, tail
  rudder), Gallop_L_CrossR / R_CrossL (counter-lead bend), Drift_L/R (crouched power-slide), Skid,
  Leap, Launch (hind-leg drive wheelie), Land (absorb), Scrabble (splayed claws at the grip limit),
  Shark_Ride, Shark_Air (fins up), Shark_Brace (hug & tuck in slides).
* Lead change happens at the extended-flight phase (exit time 0.92) like a real flying change.

## Foot IK (`DogFootIK`, runs after the Animator and body lean, before footfall FX)
* **Body follows the terrain:** pitches to the slope between the front and hind paws (80 %), so paws don't
  sink into ramps, the hump or jump pads.
* **Stance planting:** a paw whose *animated* height (in the body frame, so lean and pitch don't count) is
  under 8 cm is pinned to the real ground, releasing smoothly by 17 cm. Swinging paws keep their animated
  clearance over the real ground. Planted paws track the ground with no smoothing, because a gallop stance
  only lasts about 0.1 s.
* **Per-end body drop:** the front or hind end of the body lowers by exactly the reach shortfall of its
  planted legs (at most 12 cm), so legs never lock straight and the body rocks with the stride like a real gallop.
* **No V-shaped legs in leans and drifts:** the inside paws of a hard lean sit far closer to the body than the
  animation expects. Raising a paw folds its leg, but only until the leg is at 85 % of full length; past that,
  the paw is allowed to sink up to 12 cm into the ground instead of the leg folding into a V. In a full
  right drift, the inside legs now stay at about the same bend as the animation (inside front leg averages
  90 % of its length, up from 81 %); the outside paws are unaffected.
* **Legs:** a two-bone solve on thigh + shin to the ankle keeps the knee on its animated side; the foot keeps
  its animated angle, and the toe tilts to the ground normal while planted. The IK blends out in the air.
* Measured over 25 s of racing: a paw on the ground in 71 % of grounded frames (35 % with the animation
  alone), each paw planted 40–44 % of the stride, and no paw sunk more than 2 cm (before: up to 15 cm into ramps).

## Rig fixes
* Dog: tail vertex groups are offset one joint toward the body → remapped; hind-thigh weight on high
  flank verts eased onto the pelvis (stops the flank spiking at full reach).
* Shark plush: static 19-part mesh → rigged (Root/Hips/Spine/Head/Dorsal/Fin.L/R/Leg.L/R/Tail/TailTip),
  rigid part weights + gradient body weights (`Tools/Blender/rig_shark.py`).

## Handling – retro arcade car, played by a dog
Old-school arcade handling (NFS Most Wanted 2005, Simpsons Hit & Run): the car feels *glued to the road*,
you lift off the throttle to turn in, the brakes are a light touch, the handbrake swings the tail round
and drifts don't fight you. The dog keeps its animal look (lean, gallop leads, slide pose) as the
**result** of that handling rather than its cause.
| Arcade-car behaviour | Dog interpretation | Numbers |
|---|---|---|
| Direct, speed-sensitive steering | stick sets the turn rate at once (eased in over ~80 ms): sharp when slow, calmer at full gallop | 150°/s still → 125°/s at 5 m/s → 64°/s at top |
| "Glued" grip, lift-off grip | turn rate capped by grip; easing off the throttle adds grip so you can lift to turn in. Past the cap: paw scrabble + speed scrub | 1.55 g (+15 % off-throttle), 1.1 g on grass |
| Body lean is visual | balanced-turn bank, lean = atan(v·ω/g), soft-clipped for the model | ≤ 40° (34° shown) |
| Drift starts on press, builds while held (no hop, no charge) | press drift + steer: a gentle kick-out right away, then the slide angle and turn rate build smoothly while you hold it. Steering into the slide tightens it, counter-steering opens it, throttle adds angle. Let go and the hind paws hook up and drive out where the nose points | 15° on press → 32 ± 10° (+5° on throttle) after 0.8 s, **capped at 45°**; 2.0 g slide grip, 60 % hook-up |
| Handbrake | paws planted: rear grip gone, the dog pivots round its front paws for hairpins and 180s. Braking fades once the slide is set, so you don't lose all your speed; under 5 m/s it just stops hard | 18 m/s², 60° slip, ×1.8 turn rate |
| Decelerate / reverse | gentle brake. Hold it at a standstill for 0.2 s and the dog walks backwards (reversed walk clip); the steering flips like a car's in reverse | 10 m/s², reverse to −4.5 m/s, 60 % steering |
| Jump | its own button: a 0.65 m leap clears the log hurdles. Tap just after a ramp lip for a pre-loaded bigger jump | 5.4 m/s (+2.6 pre-load) |
| Launch wheelie / brake dive | rears up from a standstill, chest dives under the handbrake | — |
| Crests & ramps launch you (ballistic test) | track drops faster than gravity → airborne; crooked landings wobble | g 22 m/s² |
| Speed pads | 3 boost strengths; the only boost source now that drifts aren't charged | +20/30/40 % top speed |
| Rider weight shift | plush is driven by the dog's real accelerations (not the spine bone) | body 3.2 Hz / head 2.6 Hz |

## Track – "Backyard Rally" (POLYGON Starter Pack)
Built by `TrackBuilder` (menu `DogRace/Build Track Scene`, also part of Build Everything) from Starter
Pack prototype pieces only: Floor 5×5 / 1×1 slabs (road, pads, checkers), Block 1×1 (kerbs, walls,
embankments, gantry), Ramp 25 (kicker), Tube (tyre walls), Cylinder (log hurdles, pad springs), Column,
Icon Arrow, Target, Plane Ring (boost hoops), Crate, Cone, Ground Flat, Mountains, Sky Dome, Cloud Ring,
trees/rocks/stumps, house, car, stunt plane. Solid URP colours (the Starter atlas is one blue swatch).
* 558 m lap, 9 m wide, counter-clockwise, 24 control points: a fast kink over the hump on the start
  straight, a climbing left-right-left flick up the east side, the straight run-up to the jump, a hairpin
  built for handbrake turns / drifts, a chicane, then a crate slalom (crates on the outside of each bend)
  into the long final corner.
* Rhythm: technical section → breather → technical. Speed pads come *after* slow corners, never before.
* Elevation: crest hump on the back straight (launches at speed), 4.5 m climb to a walled plateau,
  a **mandatory full-width jump pad** over a 14 m gap (a minimum exit speed means even a slow dog clears it),
  landing on a long flat.
* Optional skill: kicker ramp on the start straight, log hurdles to leap, crate slalom, a hairpin-exit pad on the inside line.
* Readability: red/white kerbs on every corner, tyre walls on the outside of tight ones, centre dashes on
  straights for speed sense, glowing pads with scrolling arrows and pulsing hoops.

## Camera
Close bike-style chase: 1.75 → 2.25 m behind, FOV 56 → 68 (+7 on boost). Its *offset* from the dog is
smoothed rather than its world position, so it doesn't fall behind at speed. It follows the travel
direction, so slides show the dog crossed up, rolls with 35 % of the lean, and its vertical follow lags so
jumps read big. C / gamepad Y toggles the side "chase car" view.

## Game juice
Footstep dust (paw-contact detected from toe bones), drift spray + skid marks in the track
(ring-buffer mesh, 9 s fade), slide sparks graded by slide angle (also on handbrake turns), landing ring, leaves + hitstop on bush bumps, trauma²
camera shake with Perlin noise, FOV 60→77 + boost kick, camera roll 22 % of lean, speed lines,
time-dip on the strongest pad boost, gamepad rumble, squash & stretch on landing.

## Research sources
* Jan Willem Nijman – "The Art of Screenshake" (Vlambeer)
* Jonasson & Purho – "Juice it or lose it" (GDC Europe 2012)
* Squirrel Eiserloh – "Math for Game Programmers: Juicing Your Cameras With Math" (GDC 2016, trauma² shake)
* Usherwood & Wilson, "Biomechanics: No force limit on greyhound sprint speed", Nature 2005 (turning keeps stride frequency, inside lead, body lean)
* GamePressure NFS Most Wanted (2005) guide – "The basics: car handling" (cars "glued" to the track, lift
  off to corner, brakes rarely needed): https://www.gamepressure.com/needforspeedmostwanted/the-basics-car-handling/zb1fd
* StrategyWiki / almarsguides – The Simpsons: Hit & Run controls (combined brake/reverse, B-tap powerslide)
* Factokyo Drift mod notes (handbrake braking fades as the slide builds, minimum speed before it breaks
  traction) and Unity / Unreal forum threads on arcade drift (separate drift vector, handbrake swaps grip)
* Motorcycle dynamics: lean angle tan θ = v²/(r·g) (Wikipedia "Bicycle and motorcycle dynamics"), counter-steering,
  roll inertia and the steer→lean→yaw chain (Cossalter, *Motorcycle Dynamics*), squat/dive under throttle/brake
* Track design: "A Rational Approach to Racing Game Track Design" (Game Developer), SuperTuxKart
  "Making Tracks: Gameplay" guide (landing space, slow-player-safe jumps, sparse pads, recovery room)
