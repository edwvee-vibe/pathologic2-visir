# Visir for Pathologic 2

A small [BepInEx](https://github.com/BepInEx/BepInEx) plugin that brings back the **Visir** (also known as
Plaguefinder), a device that was cut from Pathologic 2. It makes plague clouds visible; in the first Pathologic the
Bachelor had one.

The mod takes the original model, colour filter and sound left in the game (the sound is off by default, as it gets
annoying), and the bones the model was rigged with for folding and unfolding, which no animation ever used, and
adds what they were missing:

1. The Visir unfolds and folds. Press `5` and it appears on screen folded, as on its inventory icon, then opens: the
   flaps part and the lens turns up between them. Put away, it folds again as it goes down.
2. Hold the right mouse button (block) and the Visir is raised to the eye and switched on.
3. While it is on, plague clouds are highlighted, and, to make it worth using, the moving ones slow down. All plague
   clouds are also seen from farther away through the Visir (configurable).
4. By default using it costs stamina, to make up for what the player gains (configurable, or can be turned off).

There are no hand animations, and there won't be: the hands are hidden while the Visir is out, and only the Visir
itself is seen. The game's own hand animations for it were made for an older rig and move nothing, and it is not
clear how to show the unfolding with the hands in the way (one hand would have to turn the lens on its pin).

## Requirements

- **Pathologic 2** for Windows. Written for game version 2.1.31648 (Unity 2022.3).
- **BepInEx 5, 64-bit (x64)**, tested with 5.4.23. BepInEx 6 is not supported.

## Installation

1. Install BepInEx 5 x64 into the game folder (next to `Pathologic.exe`) and start the game once.
2. Extract `Pathologic2Visir-<version>.zip` into the game folder. The plugin ends up in
   `BepInEx\plugins\pathologic2-visir\Pathologic2Visir.dll`.
3. Start the game. `BepInEx\LogOutput.log` should contain the lines
   `Pathologic 2 Visir 1.0.0: DrawKey=Alpha5, ThanksMessage=True, StaminaDrainRelativeToRunning=0,5, HandPose=Knife, RightArmPose=True (...), ...`.

The mod doesn't modify game files. To uninstall, delete the `BepInEx\plugins\pathologic2-visir` folder
(see "Saves" below).

## Usage

The Visir is not an inventory item and takes no slot: press **5** to draw it. It comes out folded and opens in a
second: the flaps part and the lens turns up between them (`Unfold`). Put away, it folds as it goes down. The first time in a game you get the
game's "item received" notification with the Visir's icon and, outside The Marble Nest, "Thanks, Daniel" in big
letters in the middle of the screen (`ThanksMessage`).

| Key | Action |
|---|---|
| `5` | Draw / holster the Visir |
| Block (right mouse button), held | Raise the Visir to the eye and look through it; let go to lower it |
| `1`-`4` | With the Visir drawn: draw that slot's weapon (as from any other weapon) |
| Holster key (`Q`) | Put the Visir away; pressed again, bring it back (as the game does with the weapon in the hands) |
| `Ctrl + 5` | Re-read the config file and apply the `Animation` / `Aim` / `Model` settings at once (to tune the pose and the grip while the Visir is drawn) |

Looking through the Visir tires you: it uses half the stamina running would (`StaminaDrainRelativeToRunning`), and
stamina doesn't recover meanwhile. When it runs out the Visir comes down; press the button again once you've caught
your breath.

While the Visir is drawn you move at the weapon-drawn pace, as with any weapon. Holster it with the same key, the
game's holster key or by choosing another weapon. Picking up, using or losing items (a worn-out piece of clothing,
say) and closing the inventory leave it in your hands. The Visir can be raised to the eye once the weapon switch has
finished; the block button follows the game's key bindings, the gamepad included.

Every step is logged to `BepInEx\LogOutput.log` (`Switch-on: ...`, `VisirGeometry shown ...`, `Visir model: ...` with the
mesh, materials and cameras, `Right arm pose: ...`, `Visir rest pose from bind poses: ...`, `[place] ...`,
`[check] Visir model is / is NOT on screen ...` with viewport coordinates and the Visir's bones, `[held] ...` with the
layer weights, animator states and the model's visibility, `Aim: at the eye ...`, `Aim: lowered from the eye`,
`Switch-off completed ...`).

### Settings

Stored in `BepInEx\config\pathologic2.visir.cfg` (created on the first start). Modifiers are written like
`Alpha5 + LeftAlt`, vectors like `{"x":0.12,"y":-0.1,"z":0.34}`. Edit the file while the game runs and press
`Ctrl + 5` to apply.

The settings you may want to change are at the top of the file, in the section `[1. Main]`: the sound, the
unfolding and folding of the Visir (when, how fast, with what delay), how fast it is raised to the eye, stamina
and the plague clouds.

| Key | Default | Description |
|---|---|---|
| `Sound` | `false` | Play the game's unused `vizir_on_off_sound` when the Visir starts to unfold and to fold. Off by default because the sound is really grating: you can turn it on, but you'd better not. |
| `SoundVolume` | `1` | Volume of that sound. |
| `Unfold` | `OnDraw` | When the Visir opens. It is drawn folded (flaps closed over the lens, as on the inventory icon). `OnDraw`: it unfolds a moment after drawing (`UnfoldDelay`). `OnAim`: folded in the hand, it unfolds while being raised to the eye and folds when lowered. `AlwaysOpen`: always open, no folding. |
| `UnfoldDelay` | `0.5` | With `OnDraw`: seconds after drawing before it starts to unfold (by then the hand has brought it into view). |
| `UnfoldTime` | `1` | Seconds to unfold. Raising it to the eye speeds this up so it is open by the time it gets there. |
| `FoldTime` | `0.5` | Seconds to fold; with `FoldOnHolster = Lower` also how long it takes to go down out of view. |
| `FoldOnHolster` | `Lower` | How it folds when holstered (the draw key, the holster key or another weapon). The hand's holster animation takes it out of view within a few frames, so folding along with it is not seen. `Lower`: the mod itself lowers the Visir out of view over `FoldTime`, slowly at first, while it folds; then the hand's animation plays unseen. `FoldFirst`: it folds in the hand, then the hand goes down. `WithHand`: it folds while the hand goes down (mostly unseen). `Lower` and `FoldFirst` make holstering about `FoldTime` longer. |
| `AimTime` | `0.45` | Seconds to raise the Visir from the hand to the eye (and to lower it back). |
| `StaminaDrainRelativeToRunning` | `0.5` | Stamina drain while looking through the Visir (and raising it), as a part of the drain while running: 0.5 = half, 1 = the same. Running drains 0.04 of the bar per second (0.02 in The Marble Nest) times the difficulty's `Stamina_Drain`, so this follows the difficulty too. Stamina doesn't recover meanwhile. When it runs out the Visir is lowered as if you let go of the button; with no stamina it can't be raised. `0` = no stamina use. |
| `StaticCloudDistance` | `50` | Standing plague clouds show up when the player is closer than this: static ones (the game: 10 m, and only with the lamp off; the lamp rule stays) and waiting ambush ones (the game: invisible until they attack from 6 m; they still attack only from 6 m). |
| `FlyingCloudRevealScale` | `2` | Flying plague clouds show up from this many times farther: waiting bullet ones (the game: when they hear the player within 50 m, and then they fly at him; they still do that only from 50 m) and patrolling ones (the game: 15 m). |
| `FlyingCloudSlowdown` | `1.5` | Moving plague clouds (patrolling, hunting, attacking) go this many times slower. |
| `CloudTint` | `true` | While looking through the Visir, tint the plague clouds (flying and static). No cost when not looking. |
| `CloudTintColor` | `1, 0.6, 0.6` (`FF9999FF`) | Hue of the clouds as seen on screen through the false colour (converted for the shader's red / blue swap). Green and blue below 1 darken. |
| `CloudTintBrightness` | `1.4` | Multiplies the red of `CloudTintColor`. The clouds' shader multiplies the scene by `lerp(1, texture * colour, alpha)` with no clamping, and overlapping particles multiply too: below 1 they only darken (black with a tinted rim), above 1 they light up, and a little goes a long way (1.2-2). |

The rest, in the other sections, tunes the model, the animations and the effects; you shouldn't need them.

| Section | Key | Default | Description |
|---|---|---|---|
| General | `ThanksMessage` | `true` | On the first draw in a game, show "Thanks, Daniel" in the middle of the screen besides the item notification (never in The Marble Nest). |
| General | `ShowMessages` | `true` | On-screen messages. |
| General | `VerboseLog` | `true` | Log every step of drawing and holstering. |
| Debug | `SpawnCloudKey` | none | Put a `plaguecloud_static` prefab (visual only, Attack look) in front of the camera for 60 s, to try `CloudTint`. |
| Debug | `DumpMotionVectorsKey` | `Alpha5 + LeftAlt` | Save the main camera's motion vectors of the next frame to `BepInEx/visir-debug/motion-*.png` (0.5 grey = still, red / green = x / y motion x40). |
| Keys | `DrawKey` | `Alpha5` | Draw / holster the Visir. |
| Keys | `ReloadKey` | `Alpha5 + LeftControl` | Re-read the config and apply the model / pose settings. |
| Keys | `AimAction` | `Block` | Game action that raises the Visir to the eye while held: `Block` (right mouse button, or whatever it is bound to), `Fire` or `None`. |
| Keys | `AimKey` | none | An extra key that does the same while held. |
| Animation | `HandPose` | `Knife` | Hand animations used under the right arm pose: `Knife` (the left hand stays low), `Scalpel`, `Lockpick`, `Hands` (fists: both hands up) or `VisirLayer` (the cut layer: the hands stay out of view). |
| Animation | `RightArmPose` | `true` | Raise the right arm into a pose taken from `RightArmClip`. Only the right arm's bones are touched. |
| Animation | `RightArmClip` | `1st_Burakh_Hands_Block_Loop` | Clip of the hands animator the pose comes from: the block clips are `1st_Burakh_Hands_Block_Loop` (fists), `1st_Burakh_Knife_Block`, `1st_Burakh_Scalpel_Block_Loop`, `1st_Burakh_Lockpick_Block`. |
| Animation | `RightArmAmount` | `0.5` | How far into that pose: 0 = the `HandPose` animations only, 1 = the full block (the fist in the middle of the screen). |
| Animation | `RightArmRaiseTime` | `0.35` | Seconds to raise / lower the arm when drawing / holstering. |
| Aim | `AimArmAmount` | `1` | How far the right arm goes into the `RightArmClip` pose with the Visir at the eye. |
| Aim | `EyeOffset` | `0, 0.025, 0.1` | Raised: `z` is the eyepiece's distance from the camera, metres; `x`, `y` (right, up) only with `LensScreenY` below 0. |
| Aim | `LensScreenY` | `0.5` | Raised, the Visir lies along the line of sight through the centre of its lens, and that centre is at this screen height in the middle across: 0.5 = the centre of the screen, where the eyepiece view is (0 bottom, 1 top). Below 0: `EyeOffset` instead, the Visir pointing straight ahead. |
| Aim | `HideVisirAtEye` | `true` | Hide the Visir once raised (you look through it). |
| Aim | `EyeRotation` | `0, 0, 0` | Rotation of the Visir at the eye relative to the camera, degrees (`0, 0, 0`: the lens straight ahead). |
| Model | `HideHands` | `true` | Hide the hands and sleeves while the Visir is drawn. |
| Model | `GlassRenderQueue` | `2450` | Render queue of the lens glass (3000 in the game). Transparent objects get no motion vectors, so DLSS / DLAA smeared the glass with the motion of what is behind it; at 2450 the glass is drawn in the camera's motion vector pass with the Visir's motion. 0 = as in the game. |
| Model | `Placement` | `Auto` | `Hand`: on the right hand's bone, where the game rigged it. `Camera`: in front of the camera. `Auto`: in the hand, or in front of the camera if it is not on screen there. |
| Model | `HandlePoint` | `0, 0, -0.065` | The point of the Visir held in the fist, in the model's units: along `z` from -0.10 (eyepiece) to +0.10 (lens); -0.065 is the middle of the narrow handle between the eyepiece cup and the knurled ring. |
| Model | `FistPoint` | `0, 0, 0.01` | Where that point is on the hand bone, in the bone's units (scaled by about 0.45: 0.1 is about 4.5 cm; `z` runs along the grip like the knife's blade). |
| Model | `GripAngles` | `150, 0, 0` | Rotation relative to the hand bone about `HandlePoint`, degrees. `180, 0, 0`: in reverse along the fist (the lens end mostly behind the wrist in the knife pose); 150 tilts the lens end forward into view; `0, 0, 0`: the other way round. |
| Model | `CameraOffset` | `x 0.12, y -0.1, z 0.34` | Position relative to the camera, metres (right, up, forward). |
| Model | `CameraRotation` | `x 5, y -25, z 0` | Rotation relative to the camera, degrees (`0, 0, 0`: lens forward). |
| Model | `Scale` | `1` | Model scale. |
| Effects | `CameraEffect` | `true` | Apply the Vizir camera shader while looking through the Visir. |
| Effects | `CameraEffectIntensity` | `1` | Strength of the shader, 0..1 (1 is its default). |
| Effects | `Overlay` | `true` | Draw the eyepiece view (circle, reticle, markers) while looking through the Visir. |
| Effects | `OverlaySize` | `1.1` | Diameter of its circle in screen heights (1 = touching the top and bottom). |
| Clouds | `ActiveWhen` | `Looking` | When `StaticCloudDistance`, `FlyingCloudRevealScale` and `FlyingCloudSlowdown` apply: `Looking` (while looking through the Visir), `InHands` (while it is drawn) or `Off`. The game's values come back as soon as this ends. |

## What is left of the Visir in the game

The Visir was cut, but most of it is still in the game files; only the part that would have shown the plague is gone.

- **The item** `Visir_Entity` (templates, `Data\Templates.xml.gz`) with its name and description, in English
  "Plaguefinder": *"A mysterious device that allows me to better see signs of sand pest."* / *"Disregard the how;
  **why** was this made at all? And by whom?"*, and its inventory icons. Nothing in the game or its scripts gives it,
  and its template (a `StorableComponent` with no groups) can't be equipped.
- **The model** `Visir_Geo`, rigged to the player's right hand (bones under `Object_jnt_R`, where the knife is held):
  an eyepiece cup with two flaps, a narrow handle, a knurled ring and a frame with the lens. It is made to fold:
  the flaps and the lens have bones of their own, the flaps have cut-outs for the lens' pins, and the inventory icons
  (`visir_close_4_*`) show it folded. No animation ever folds it, and the mesh itself is open.
- **Two hand animations**, `Visor_Enter` / `Visor_Exit`, in the hands animator layer `Visir Layer`. They were made
  for an older hands rig and move nothing on the current one.
- **A weapon in the code**: `WeaponKind.Visir` with its own `PlayerVisirWeaponController`, which shows the model and
  turns on the animator layer, but never finishes a weapon switch.
- **A camera shader**, `Ice-Pick Lodge/Effects/Camera/Vizir`: a false-colour view (red and blue swapped and doubled).
- **A sound**, `vizir_on_off_sound` (UI sounds, head-up display).
- **A player parameter** `Visir` (a flag in every player template), read by nothing. The mod keeps "received in this
  game" in it.

Not from the game: the eyepiece view drawn over the screen is made for the mod, after the Visir of the first
Pathologic; the highlighted, slower and farther-seen plague clouds are the mod's own.

## How it works

- **No item.** `5` asks the game's weapon service (`PlayerWeaponServiceNew.SetWeapon`) for `WeaponKind.Visir` with no
  item: its controller never uses one. The item template `Visir_Entity` (`Data\Templates\5.xml.gz`, only a
  `StorableComponent` with no groups) gives just the icon of the "item received" notification. "Received in this game"
  is the player's boolean parameter `Visir`: it exists in `Player_Entity` (and every player variant) and nothing in the
  game or its scripts reads it. Player parameters are saved by name when they differ from the template, so the flag
  stays with the save. The Marble Nest is told by the game data name (`GameDataService`, `MarbleNest`).
- **Keeping it drawn.** On every item added to or removed from the player's storage outside an inventory window, and
  when an inventory window closes, `AttackerPlayerComponent.ApplyInventoryChange` re-applies the weapon of the current
  slot if a weapon is drawn: a worn-out piece of clothing used to swap the Visir for the knife or the fists. While the
  Visir is drawn (or being drawn) the mod lets it update the slots but not re-apply them. The number keys toggle
  (holster) when their slot is already the current one; with the Visir drawn the mod draws that slot's weapon instead.
  When the game resets the hands animator (`ResetWeaponNode` in blueprints), the mod raises the hand again. The
  holster key (`ControllerComponent.UnholsterListener`) holsters whatever is drawn and, with empty hands, calls
  `HandsUnholster`, which draws the current slot's weapon: the mod remembers that the Visir was the last one (until
  another weapon is drawn) and draws it instead.
- **Drawing.** `PlayerWeaponServiceNew` already has a `PlayerVisirWeaponController` for `WeaponKind.Visir`: it shows
  the hand model `Visir_Geo` (`PivotPlayer.VisirGeometry`, skinned to bones under the right hand's `Object_jnt_R`) and
  raises the weight of the hands animator layer `Visir Layer`. But the weapon service finishes a weapon switch only
  when an animator state with `PlayerWeaponSwitchAnimatorBehaviour` ends, and the Visir layer has none, so the first
  switch would never finish and the weapons would hang. The mod reports the switch as done itself (after 0.7 s on
  drawing, after the holster animation on holstering).
- **Animation.** `Visir Layer` (`Default -> Unholster (Visor_Enter) -> Idle (no clip) -> Holster (Visor_Exit)`) can't
  be used on the 2.1 hands: none of the 68 bone paths of its clips exists in the player prefab `Burakh_Hands_2018`
  (they match old clips like `1st_Hands_Idle`), and at weight 1 the override layer with "write defaults" puts the
  hands into the bind pose, below the camera. That is why the mod's first builds showed only the camera filter. The mod keeps that
  layer at 0 (it skips the controller's `Update`) and instead raises a working right-hand layer (`Knife Layer` by
  default) and fires the hands state machine's `Triggers/Unholster` / `Triggers/Holster`, as the knife does; the
  Visir model, being on the right hand's bones (`Object_jnt_R`, the bone the knife is attached to), comes up with the
  hand. Walk / run and stamina blends are driven as the other hand weapons do.
- **Right arm.** The block of the hand weapons is not a state but a `BlockStance` blend inside the `Idle` state, and the
  animator's layers have no avatar masks, so a block always moves both arms. The mod plays the block clip with its own
  `PlayableGraph` on a bare copy of the right arm's bones (an empty hierarchy with the same names from `Camera_Base`
  down, the paths the hands clips use, and its own `Animator`), and in `LateUpdate`, after the game's animator, blends
  the real bones from `Scapula_R` down towards that copy by `RightArmAmount`. (`AnimationClip.SampleAnimation` moves
  nothing in the built game.)
- **Visir bones.** The knife clips (`1st_Burakh_Knife_Idle`, `..._TakeOut`, ...) still animate the Visir's bones
  (`Visir_base_jnt`, `Lens_jnt`) with values from an older rig, which put the model about 0.8 m off the hand, above
  the screen, and the animator writes `Visir_Deformation`'s default transform back every frame. That is why the
  mod's first builds never showed the model. After the animator the mod puts the Visir's bones back into their rest pose, computed
  from the mesh's bind poses, and puts the model's `HandlePoint` at the hand bone's `FistPoint`, turned by
  `GripAngles` about it. Along the mesh's `z`: the eyepiece cup and the flaps `Top_lnt` / `Bot_lnt` at -0.10, the narrow
  handle (radius ~0.02) to -0.04, the knurled ring (~0.05) at -0.03..-0.01, the frame with the lens (`Lens_jnt`,
  ~0.07) at +0.03..+0.10.
- **Folding.** The flaps `Top_lnt` / `Bot_lnt` are open by 18 degrees in the rest pose (`Bot_lnt`'s rest rotation is
  17.9 degrees about `x`); turned back about their hinges (the bones' origins) they close on the mesh's axis. The
  lens, turned 90 degrees about its pins (`Lens_jnt`), then lies flat between them. After the rest pose the mod puts
  these turns, scaled by how far the Visir is unfolded, before the bones' rest rotations (their parent,
  `Visir_base_jnt`, is in the mesh's own frame). The flaps and the lens move together on one smoothstep curve: worked
  out from the mesh, the lens then clears the flaps all the way (closest around the middle), while a lens ahead of the
  flaps goes through them.
- **Raising to the eye.** The mod listens to the game action `Block` (`GameActionService`, as the weapon controllers
  do), so the game's bindings apply. While it is held, over `AimTime`, the right arm goes from `RightArmAmount` to
  `AimArmAmount` of the block pose, and the model leaves the hand and moves, in world space, to its place at the eye:
  the eyepiece at `EyeOffset` from the camera, the lens pointing ahead (of the two ways up the one closer to the hand
  is taken, so it doesn't spin). With `LensScreenY` the end pose lies along the ray from the camera through the
  lens centre, which is seen at that height (the screen's centre by default). The pose is computed from the bone the
  camera copies (`PivotPlayer.AnimatedCameraBone`), not from the camera: the mouse pitch goes to `Camera_Base`, an
  ancestor of the hands, in the camera update, which may come after the mod's `LateUpdate`, and then a pose computed
  from the camera got the pitch twice (in earlier builds the Visir ended up higher or lower depending on the vertical angle).
  The hands shader draws the body with its own field of view (`ProtagonistShadersSettings`), the lens glass is drawn
  with the camera's; in the centre of the screen the two agree. Then the camera effect fades in. Hands are
  hidden by disabling their renderers (`Renderer.enabled`, enabled back only by the mod), with `HideHands` for as long
  as the Visir is drawn.
- **Model.** A moment after drawing, the mod checks `isVisible` (and, as a fallback, the camera frustum); with
  `Placement = Auto` a model that is not on screen is moved, with its own skeleton (`Visir_Deformation`), from the hand
  bone to the camera at `CameraOffset`. It goes back to the hand when holstered. The mesh, materials (the same shader as
  the sleeves and the revolver) and layer (18, like all hand meshes) are fine.
- **Stamina.** Running drains stamina through the ability `StaminaRun_Ability` (templates, `Data\Templates\2.xml.gz`):
  every 0.05 s of real time `Stamina -= 0.002 * difficulty(Stamina_Drain)` while `Walk` and `Run` (0.001 in
  `StaminaRun_MarbleNest_Ability`); `Stamina` is 0..1. When not running the same ability adds 0.0015 per 0.05 s (more
  with `LowStamina`), which is more than a third of the running drain, so while looking the mod undoes those small
  increases and subtracts its own share every frame. Bigger jumps (a drink, a script) are kept.
- **Preloading.** A few frames after the game starts (splash / main menu) the mod loads the camera shader, decodes the
  eyepiece picture and draws the shader once into a tiny render texture; on the first look these took ~0.35 s in one
  frame (almost all of it `Resources.Load` of the shader). The log says how long it took (`Preloaded for the first
  look ...`), and with `VerboseLog` the frame times right after the first look.
- **Camera effect.** The shader `Ice-Pick Lodge/Effects/Camera/Vizir` (`Resources/shaders/effects/camera/vizir`) is a
  single pass: `lerp(color, (2 * blue, green, 2 * red), _Intensity)`. The mod blits it at the end of the main
  camera's image effects while looking through the Visir; the component is disabled otherwise.
- **Eyepiece view.** The picture is `assets/visir-overlay.png` (2048 x 2048, a 2000 px circle; drawn in GIMP, source
  `assets/visir-overlay.xcf`), built into the DLL. Put your own `visir-overlay.png` next to the DLL to replace it
  (`Ctrl + 5` reloads it). It is drawn with `OnGUI` over the whole screen, faded with the camera effect, and the screen
  outside it is filled with black.
- **Plague clouds.** Flying and static plague clouds are drawn by `PlagueCloudParticles` (GPU particles, material
  `PlagueCloud`, shader `Pathologic/GPU Paricles/Quad Multiplied`, `_Color` 1, 1, 1, 0.635). Every one of them applies
  the same static `MaterialPropertyBlock` in its `Update`; while looking, the mod puts a tinted `_Color` into that block
  (one call per frame, whatever the number of clouds) and clears it afterwards.
- **Seeing clouds from farther away.** When a plague cloud shows up is decided by its behaviour tree
  (`behaviourtrees/plaguecloud_ai/...` in `resources.assets`): a static cloud turns visible when the player is within
  10 m and the lamp is off, a patrolling one within 15 m (an ambushing one stays invisible until it attacks from 6 m,
  a hunting one is always visible, a bullet one shows up and flies at the player once it hears him within 50 m). While
  the Visir is in use (`ActiveWhen`), the mod changes the distance of the static and patrol `IsDistanceLess` checks for
  the duration of each check (the tree is told by the name of its asset). Ambush and bullet distances also start the
  attack, so those are left alone: instead, a cloud still waiting (`IsAttack`, `Removing` and `Detonate` false) is given
  the Visible look while the player is within reach and Invisible again after; the street layout puts 3-4 static, 3-4
  ambush and 2-3 bullet clouds per infected area, patrolling ones only come from quests. Moving clouds are slowed the same way: the
  `NavMeshAgent` speed in `PlagueCloudMovementController.Move`, the speed of the obstacle-ignoring patrol states
  (`NpcStateMoveCloud`, `NpcStateMoveByPathCloud`) and `PlagueCloud.MovementSpeed`. Nothing stays changed; with the
  Visir not in use each patch returns at its first check.

## Saves

- A save made after the first draw has the player's parameter `Visir` = true; the game ignores it, so loading such a
  save without the mod is safe.

## Known limitations

- Besides the plague clouds (above), the Visir has no effect on the game: no code reads it besides the hands and camera.
- Clouds far from the player may be in the game's NPC LOD state, where the `NavMeshAgent` moves them by itself at a
  fixed speed; those are not slowed.
- A cloud shown only thanks to the Visir goes back to the Invisible look when it hides, which looks like a cloud
  falling apart: the same thing the game shows when you walk away from a static cloud. It is not an attack.
- The pose is borrowed from the knife and the fists' block, so the fingers are a fist around the Visir, not a
  dedicated grip, and on the way to the eye the Visir leaves the fist (the hand doesn't follow it exactly); tune
  `FistPoint` / `GripAngles`, `RightArmAmount`, `AimArmAmount` and `EyeOffset` with `Ctrl + 5`. In front of the
  camera (`Placement = Camera`) the model is not in a hand and the raised arm may cover it. Fire does nothing with
  the Visir.
- Not tested with the Marble Nest DLC or the prologue. The reset of the hands animator is not tested in the game.
- Scripts may still take the Visir out of your hands on purpose (cutscenes, dialogues, the Suok circle holster or
  draw weapons through `SetWeapon` / `HandsHolster` / `HandsUnholster`).
