using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using Engine.Behaviours.Components;
using Engine.Behaviours.Engines.Controllers;
using Engine.Behaviours.Engines.Services;
using Engine.Common;
using Engine.Common.Commons;
using Engine.Common.Components;
using Engine.Common.Components.AttackerPlayer;
using Engine.Common.Components.Parameters;
using Engine.Common.Components.Storable;
using Engine.Common.Services;
using Engine.Source.Audio;
using Engine.Source.Commons;
using Engine.Source.Commons.Parameters;
using Engine.Source.Components;
using Engine.Source.Inventory;
using Engine.Source.Proxies;
using Engine.Source.Services;
using Engine.Source.Services.Inputs;
using Engine.Source.Services.Templates;
using Engine.Source.Utility;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.Rendering;

namespace Pathologic2Visir
{
    // The Visir is a cut "weapon" of Pathologic 2. What is left of it in the game:
    // - the item template Visir_Entity (Data/Templates/5.xml.gz) with only a StorableComponent: a placeholder with
    //   icons, no groups and no parameters, so it fits no weapon slot and has no weapon kind;
    // - WeaponKind.Visir and PlayerVisirWeaponController, registered in PlayerWeaponServiceNew: it shows
    //   PivotPlayer.VisirGeometry (the skinned model Visir_Geo, rigged under the right hand's Object_jnt_R) and fades in
    //   the hands animator layer "Visir Layer";
    // - the camera shader "Ice-Pick Lodge/Effects/Camera/Vizir" and the sound vizir_on_off_sound, used by nothing.
    //
    // Why the vanilla controller shows nothing on the 2.1 player (prefab Burakh_Hands_2018):
    // - the clips of "Visir Layer" (Visor_Enter / Visor_Exit) were made for an older hands rig: none of their 68 bone
    //   paths exists in Burakh_Hands_2018, so they move nothing;
    // - the layer is an override layer with "write defaults", so at weight 1 it writes the default (bind) pose over the
    //   hands, and no other layer lifts the right hand into view: the model is in the hand, but below the camera;
    // - the weapon service finishes a weapon switch only when an animator state with PlayerWeaponSwitchAnimatorBehaviour
    //   ends; the Visir layer has none, so the switch would never finish;
    // - the controller raises the Visir layer weight and nothing ever lowers it.
    //
    // What the mod does:
    // 1. The Visir is not an inventory item: DrawKey asks the weapon service for WeaponKind.Visir with no item (the
    //    controller doesn't use one). The first draw in a game shows the item notification (and "Thanks, Daniel" outside
    //    the Marble Nest) and sets the player's unused boolean parameter Visir, which is saved with the game.
    // 2. Keeps the Visir drawn when the game re-applies the weapon slot (AttackerPlayerComponent.ApplyInventoryChange on
    //    any item added or removed, e.g. a worn-out piece of clothing, and when an inventory window closes), lets the
    //    number keys switch from it to their weapon at once, and raises the hand again after the animator is reset.
    // 3. While the Visir is the current weapon, keeps "Visir Layer" at weight 0 and borrows a working right-hand weapon
    //    layer (the knife one by default: Unholster / Idle / Holster triggers of the hands state machine; the left hand
    //    stays low). Reports the weapon switch as done itself.
    // 4. After the animator, every frame: blends the right arm only (Scapula_R and below) part of the way into the
    //    fists' block pose (RightArmPose), so the right hand is raised in front of the camera.
    // 5. After the animator, every frame: puts the Visir's bones back into their rest pose and the model's HandlePoint at FistPoint
    //    on the hand bone. The hands clips animate the Visir's bones with values from an older rig (~0.8 m off the hand)
    //    and write Visir_Deformation's default transform back, which is why the first builds never showed the model.
    // 6. Checks that the model is really drawn (Renderer.isVisible); if not, moves it in front of the camera
    //    (Placement = Auto / Camera).
    // 7. Holding the game action Block (AimAction) raises the Visir to the eye like a spyglass: the right arm goes into
    //    the full block pose and the model moves from the hand to the camera, eyepiece first. At the eye the hands and
    //    the Visir are hidden and the camera shader and the player's Visir parameter come on; on release it all goes
    //    back.
    // 8. Folds the model (Unfold): the flaps close over the lens and the lens lies flat between them, as on the
    //    inventory icon; it unfolds after drawing (or while being raised) and folds when holstered. Procedural: the
    //    flap and lens bones are turned about the mesh's x on top of the rest pose. The sound (Sound) plays when it
    //    starts to unfold and to fold.
    [BepInPlugin(Guid, Name, Version)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "pathologic2.visir";
        public const string Name = "Pathologic 2 Visir";
        public const string Version = "1.0.0";

        internal static ManualLogSource Log;
        internal static ConfigEntry<bool> ThanksMessage;
        internal static ConfigEntry<KeyboardShortcut> DrawKey;
        internal static ConfigEntry<VisirPose> Pose;
        internal static ConfigEntry<bool> RightArm;
        internal static ConfigEntry<string> RightArmClip;
        internal static ConfigEntry<float> RightArmAmount;
        internal static ConfigEntry<float> RightArmRaiseTime;
        internal static ConfigEntry<VisirUnfold> Unfold;
        internal static ConfigEntry<float> UnfoldDelay;
        internal static ConfigEntry<float> UnfoldTime;
        internal static ConfigEntry<float> FoldTime;
        internal static ConfigEntry<VisirHolsterFold> FoldOnHolster;
        internal static ConfigEntry<VisirPlacement> Placement;
        internal static ConfigEntry<Vector3> HandlePoint;
        internal static ConfigEntry<Vector3> FistPoint;
        internal static ConfigEntry<Vector3> GripRotation;
        internal static ConfigEntry<Vector3> CameraOffset;
        internal static ConfigEntry<Vector3> CameraRotation;
        internal static ConfigEntry<float> ModelScale;
        internal static ConfigEntry<KeyboardShortcut> ReloadKey;
        internal static ConfigEntry<VisirAimAction> AimAction;
        internal static ConfigEntry<KeyboardShortcut> AimKey;
        internal static ConfigEntry<float> AimTime;
        internal static ConfigEntry<float> AimArmAmount;
        internal static ConfigEntry<Vector3> AimEyeOffset;
        internal static ConfigEntry<float> LensScreenY;
        internal static ConfigEntry<float> StaminaDrainRelativeToRunning;
        internal static ConfigEntry<bool> HideHands;
        internal static ConfigEntry<bool> HideVisirAtEye;
        internal static ConfigEntry<bool> Overlay;
        internal static ConfigEntry<int> GlassQueue;
        internal static ConfigEntry<bool> CloudTint;
        internal static ConfigEntry<Color> CloudTintColor;
        internal static ConfigEntry<float> CloudTintBrightness;
        internal static ConfigEntry<CloudBoostMode> CloudBoostWhen;
        internal static ConfigEntry<float> StaticCloudDistance;
        internal static ConfigEntry<float> FlyingCloudRevealScale;
        internal static ConfigEntry<float> FlyingCloudSlowdown;
        internal static ConfigEntry<KeyboardShortcut> SpawnCloudKey;
        internal static ConfigEntry<float> OverlaySize;
        internal static ConfigEntry<Vector3> AimRotation;
        internal static ConfigEntry<bool> CameraEffect;
        internal static ConfigEntry<float> CameraEffectIntensity;
        internal static ConfigEntry<bool> Sound;
        internal static ConfigEntry<float> SoundVolume;
        internal static ConfigEntry<bool> ShowMessages;
        internal static ConfigEntry<bool> VerboseLog;
        internal static ConfigEntry<KeyboardShortcut> DumpMotionVectorsKey;

        private static string osdText;
        private static float osdUntil;
        private static GUIStyle osdStyle;

        private IEntity lastPlayer;
        private float readySince = -1f;
        private bool loadHandled;

        private void Awake()
        {
            Log = Logger;
            // The settings a player may want to change come first, in a section of their own ("1. ..." sorts before the
            // others in the file); the rest is for tuning the model and the animations.
            Sound = Config.Bind(MainSection, "Sound", false, "Play the unused sound vizir_on_off_sound when the Visir starts to unfold and to fold. " +
                "Off by default: it is a grating sound, better left off.");
            SoundVolume = Config.Bind(MainSection, "SoundVolume", 1f, new ConfigDescription("Volume of that sound.", new AcceptableValueRange<float>(0f, 1f)));
            StaminaDrainRelativeToRunning = Config.Bind(MainSection, "StaminaDrainRelativeToRunning", 0.5f, new ConfigDescription(
                "Stamina drain while looking through the Visir (and raising it), as a part of the drain while running: " +
                "0.5 = half of it, 1 = the same. Running drains 0.04 of the bar per second (0.02 in The Marble Nest) " +
                "times the difficulty's Stamina_Drain, so this follows the difficulty setting too. Meanwhile stamina " +
                "does not recover. When it runs out the Visir is lowered as if the button were let go; with no stamina it " +
                "can't be raised (press again once some has come back). 0 = no stamina use.",
                new AcceptableValueRange<float>(0f, 10f)));
            StaticCloudDistance = Config.Bind(MainSection, "StaticCloudDistance", 50f, new ConfigDescription(
                "Standing plague clouds show up when the player is closer than this, metres: static ones (the game: 10 m, and " +
                "only with the lamp off; the lamp rule stays) and waiting ambush ones (the game: invisible until they attack " +
                "from 6 m; they still attack only from 6 m). 10 = as in the game.", new AcceptableValueRange<float>(1f, 200f)));
            FlyingCloudRevealScale = Config.Bind(MainSection, "FlyingCloudRevealScale", 2f, new ConfigDescription(
                "Flying plague clouds show up from this many times farther: waiting bullet ones (the game: when they hear the " +
                "player within 50 m, and then they fly at him; they still do that only from 50 m) and patrolling ones (the " +
                "game: 15 m). 1 = as in the game.",
                new AcceptableValueRange<float>(0.1f, 10f)));
            FlyingCloudSlowdown = Config.Bind(MainSection, "FlyingCloudSlowdown", 1.5f, new ConfigDescription(
                "Moving plague clouds (patrolling, hunting, attacking) go this many times slower. 1 = as in the game.",
                new AcceptableValueRange<float>(1f, 10f)));
            CloudTint = Config.Bind(MainSection, "CloudTint", true,
                "While looking through the Visir, tint the plague clouds (the flying ones and the static ones that show up " +
                "close by) with CloudTintColor. Costs nothing when not looking.");
            CloudTintColor = Config.Bind(MainSection, "CloudTintColor", new Color(1f, 0.6f, 0.6f, 1f),
                "Hue of the plague clouds seen through the Visir's false colour (the mod converts it for the shader's red / " +
                "blue swap). Green and blue stay as they are (below 1 they darken), red is multiplied by CloudTintBrightness. " +
                "Alpha is not used.");
            CloudTintBrightness = Config.Bind(MainSection, "CloudTintBrightness", 1.4f, new ConfigDescription(
                "The clouds' shader multiplies what is behind them by lerp(1, texture * colour, alpha) (no clamping, HDR): " +
                "with a colour below 1 a cloud only darkens (black with a tinted rim), above 1 it lights up. Overlapping " +
                "particles multiply, so small steps matter: 1.2-2. Multiplies the red of CloudTintColor only.", new AcceptableValueRange<float>(0f, 20f)));
            ThanksMessage = Config.Bind("General", "ThanksMessage", true,
                "The first time the Visir is drawn in a game, besides the item notification, show 'Thanks, Daniel' in big " +
                "letters in the middle of the screen (not in The Marble Nest, where the player is Daniel).");
            DrawKey = Config.Bind("Keys", "DrawKey", new KeyboardShortcut(KeyCode.Alpha5),
                "Draw / holster the Visir. It is not an inventory item and takes no slot.");
            // New key name in an early build, which wrote "Pose = Lockpick", and the lockpick pose keeps the right hand below the screen.
            ReloadKey = Config.Bind("Keys", "ReloadKey", new KeyboardShortcut(KeyCode.Alpha5, KeyCode.LeftControl),
                "Re-read this config file and apply the Model / Animation settings at once (also while the Visir is drawn).");
            AimAction = Config.Bind("Keys", "AimAction", VisirAimAction.Block,
                "Game action that raises the Visir to the eye while held (as a spyglass): Block (right mouse button by default, " +
                "with the game's own rebinding and gamepad button), Fire, or None. Released: it goes back down.");
            AimKey = Config.Bind("Keys", "AimKey", KeyboardShortcut.Empty,
                "An extra key that does the same as AimAction while held (none by default).");
            Pose = Config.Bind("Animation", "HandPose", VisirPose.Knife,
                "Which hand animations to use while the Visir is drawn. The Visir's own clips (VisirLayer) were made for an " +
                "older hands rig and move nothing on the 2.1 hands, so the mod borrows the animations of a right-hand weapon: " +
                "Knife (the right hand is held in view, where the knife is), Scalpel, Lockpick (hands low, below the screen) " +
                "or Hands (fists). VisirLayer = vanilla cut layer (for testing).");
            RightArm = Config.Bind("Animation", "RightArmPose", true,
                "Raise the right arm with the Visir into a pose taken from a block animation (RightArmClip), blended in at " +
                "RightArmAmount over the HandPose animations. Only the right arm's bones are touched: the left arm keeps the " +
                "HandPose (out of view with Knife).");
            RightArmClip = Config.Bind("Animation", "RightArmClip", "1st_Burakh_Hands_Block_Loop",
                "Animation clip of the hands animator the right arm pose is taken from. Block clips: 1st_Burakh_Hands_Block_Loop " +
                "(fists), 1st_Burakh_Knife_Block, 1st_Burakh_Scalpel_Block_Loop, 1st_Burakh_Lockpick_Block.");
            RightArmAmount = Config.Bind("Animation", "RightArmAmount", 0.5f, new ConfigDescription(
                "How far the right arm goes into that pose: 0 = not at all (HandPose only), 1 = the full block.",
                new AcceptableValueRange<float>(0f, 1f)));
            RightArmRaiseTime = Config.Bind("Animation", "RightArmRaiseTime", 0.35f, new ConfigDescription(
                "Seconds to raise / lower the right arm when drawing / holstering.", new AcceptableValueRange<float>(0.05f, 2f)));
            Unfold = Config.Bind(MainSection, "Unfold", VisirUnfold.OnDraw,
                "The model is made to fold: its two flaps close over the lens, which lies flat between them on its pins (that is " +
                "how the inventory icon shows it). OnDraw: drawn folded, it unfolds a moment later (UnfoldDelay) and folds " +
                "again when holstered. OnAim: folded in the hand, it unfolds while being raised to the eye and folds when " +
                "lowered. AlwaysOpen: always open, as the mesh is (earlier versions).");
            UnfoldDelay = Config.Bind(MainSection, "UnfoldDelay", 0.5f, new ConfigDescription(
                "Unfold = OnDraw: seconds after drawing before the Visir starts to unfold.", new AcceptableValueRange<float>(0f, 3f)));
            UnfoldTime = Config.Bind(MainSection, "UnfoldTime", 1f, new ConfigDescription(
                "Seconds to unfold: the flaps open and the lens turns up on its pins together, on one curve (on any other the " +
                "lens would go through the flaps). Raising the Visir to the eye speeds it up to finish by the time it is there.",
                new AcceptableValueRange<float>(0.05f, 5f)));
            FoldTime = Config.Bind(MainSection, "FoldTime", 0.5f, new ConfigDescription(
                "Seconds to fold.", new AcceptableValueRange<float>(0.05f, 5f)));
            FoldOnHolster = Config.Bind(MainSection, "FoldOnHolster", VisirHolsterFold.Lower,
                "How the Visir folds when holstered (the draw key, the holster key or another weapon). The hand's holster " +
                "animation takes it out of view within a few frames, so folding along with it is not seen. Lower: the mod " +
                "itself lowers the Visir out of view over FoldTime, slowly at first, while it folds; then the hand's " +
                "animation plays unseen. FoldFirst: it folds in the hand, then the hand goes down. WithHand: it folds while " +
                "the hand goes down (mostly unseen). Lower and FoldFirst make holstering about FoldTime longer.");
            AimTime =Config.Bind(MainSection, "AimTime", 0.45f, new ConfigDescription(
                "Seconds to raise the Visir from the hand to the eye (and to lower it back).", new AcceptableValueRange<float>(0.1f, 3f)));
            AimArmAmount = Config.Bind("Aim", "AimArmAmount", 1f, new ConfigDescription(
                "How far the right arm goes into the RightArmClip pose when the Visir is at the eye (RightArmAmount when it is not).",
                new AcceptableValueRange<float>(0f, 1f)));
            AimEyeOffset = Config.Bind("Aim", "EyeOffset", new Vector3(0f, 0.025f, 0.1f),
                "Where the Visir's eyepiece ends up when raised, relative to the camera, metres (x right, y up, z forward). " +
                "y is used only when LensScreenY is below 0.");
            // New key name (earlier builds had LensBottomScreenY = 0.667: the bottom of the lens at the upper third).
            LensScreenY = Config.Bind("Aim", "LensScreenY", 0.5f, new ConfigDescription(
                "Raised, the Visir lies along the ray from the camera through the centre of its lens (the lens square to the " +
                "view), and that centre is at this height of the screen, in the middle across: 0.5 = the centre of the screen " +
                "(where the eyepiece overlay is), 0 = bottom, 1 = top. Below 0: use EyeOffset instead.",
                new AcceptableValueRange<float>(-1f, 1f)));
            HideHands = Config.Bind("Model", "HideHands", true,
                "Hide the hands (and sleeves) while the Visir is drawn: only the Visir itself is seen.");
            HideVisirAtEye = Config.Bind("Aim", "HideVisirAtEye", true,
                "Hide the Visir too once it is raised (only the camera effect remains).");
            AimRotation = Config.Bind("Aim", "EyeRotation", Vector3.zero,
                "Rotation of the Visir at the eye relative to the camera, Euler degrees (0, 0, 0: the lens points straight ahead).");
            Placement = Config.Bind("Model", "Placement", VisirPlacement.Auto,
                "Where the Visir model is shown. Hand: on the right hand's bone (Object_jnt_R), where the game rigged it. " +
                "Camera: in front of the camera at CameraOffset, whatever the hands do. Auto: in the hand, and if the model is " +
                "not on screen there a moment after drawing, in front of the camera.");
            // New key names (earlier builds had GripOffset / GripRotation: an offset of the model's centre, and a rotation
            // about it, which moved the held part out of the fist).
            HandlePoint = Config.Bind("Model", "HandlePoint", new Vector3(0f, 0f, -0.065f),
                "The point of the Visir held in the fist, in the model's own units (it runs along z from -0.10, the " +
                "eyepiece, to +0.10, the lens; -0.065 is the middle of the narrow handle between the eyepiece cup and the " +
                "knurled ring). Hand placement.");
            FistPoint = Config.Bind("Model", "FistPoint", new Vector3(0f, 0f, 0.01f),
                "Where that point is on the right hand's bone (Object_jnt_R, where the knife is held), in the bone's units " +
                "(scaled by about 0.45, so 0.1 is about 4.5 cm; z runs along the grip, as the knife's blade). Hand placement.");
            GripRotation = Config.Bind("Model", "GripAngles", new Vector3(150f, 0f, 0f),
                "Rotation of the model relative to the right hand's bone, about HandlePoint, Euler degrees. 180, 0, 0: held " +
                "in reverse along the fist, the eyepiece at the thumb, the lens below the little finger (with the knife pose " +
                "mostly behind the wrist); 150 tilts the lens end forward, into view; 0, 0, 0: the other way round. Hand placement.");
            CameraOffset = Config.Bind("Model", "CameraOffset", new Vector3(0.12f, -0.1f, 0.34f),
                "Position of the model relative to the camera, metres (x right, y up, z forward). Camera placement.");
            CameraRotation = Config.Bind("Model", "CameraRotation", new Vector3(5f, -25f, 0f),
                "Rotation of the model relative to the camera, Euler degrees (0, 0, 0: the lens points forward). Camera placement.");
            ModelScale = Config.Bind("Model", "Scale", 1f, new ConfigDescription("Scale of the model.", new AcceptableValueRange<float>(0.1f, 5f)));
            CameraEffect = Config.Bind("Effects", "CameraEffect", true,
                "While looking through the Visir (AimAction held, the Visir at the eye), apply the game's unused camera shader 'Ice-Pick Lodge/Effects/Camera/Vizir' " +
                "(it swaps the red and blue channels and doubles them, a false-colour view).");
            CameraEffectIntensity = Config.Bind("Effects", "CameraEffectIntensity", 1f, new ConfigDescription(
                "_Intensity of the Vizir shader: 0 = no change, 1 = full false colour (the shader's default).",
                new AcceptableValueRange<float>(0f, 1f)));
            Overlay = Config.Bind("Effects", "Overlay", true,
                "While looking through the Visir, draw the eyepiece view over the screen: black around a circle, a reticle and " +
                "four markers (after the Visir of the first Pathologic). The picture is visir-overlay.png next to the DLL if " +
                "there is one, otherwise the one built into the mod.");
            OverlaySize = Config.Bind("Effects", "OverlaySize", 1.1f, new ConfigDescription(
                "Diameter of the overlay's circle, in screen heights (1 = touching the top and the bottom of the screen).",
                new AcceptableValueRange<float>(0.3f, 3f)));
            CloudBoostWhen = Config.Bind("Clouds", "ActiveWhen", CloudBoostMode.Looking,
                "When StaticCloudDistance, FlyingCloudRevealScale and FlyingCloudSlowdown (section 1. Main) apply: Looking - while looking through the Visir (the filter is on); InHands - while the " +
                "Visir is drawn; Off - never. The game's values come back as soon as this ends.");
            SpawnCloudKey = Config.Bind("Debug", "SpawnCloudKey", KeyboardShortcut.Empty,
                "Put a plague cloud prefab (plaguecloud_static, in its Attack look) 1.5 m in front of the camera for a minute, to try CloudTint " +
                "(none by default).");
            GlassQueue = Config.Bind("Model", "GlassRenderQueue", 2450, new ConfigDescription(
                "Render queue of the Visir's lens glass (Glass_[Albedo], a transparent material, 3000 in the game). " +
                "Transparent objects get no motion vectors, so DLSS smears the glass with the motion of what is behind it; " +
                "at 2450 (the last opaque queue) the glass is included in the camera's motion vector pass. 0 = leave it as it is.",
                new AcceptableValueRange<int>(0, 5000)));
            ShowMessages = Config.Bind("General", "ShowMessages", true, "On-screen messages.");
            DumpMotionVectorsKey = Config.Bind("Debug", "DumpMotionVectorsKey", new KeyboardShortcut(KeyCode.Alpha5, KeyCode.LeftAlt),
                "Save the main camera's motion vectors (what DLSS / TAA use) of the next frame as a picture " +
                "to BepInEx/visir-debug/ (grey = no motion, colour = motion; the Visir should stand out while turning).");
            VerboseLog = Config.Bind("General", "VerboseLog", true,
                "Log every step of drawing and holstering (animator layers, states, model visibility) to BepInEx\\LogOutput.log.");

            MigrateMovedSettings();

            try
            {
                new Harmony(Guid).PatchAll(typeof(Patches));
            }
            catch (Exception e)
            {
                Log.LogError("Failed to patch the game, mod disabled: " + e);
                enabled = false;
                return;
            }
            Log.LogInfo($"{Name} {Version}: DrawKey={DrawKey.Value}, ThanksMessage={ThanksMessage.Value}, StaminaDrainRelativeToRunning={StaminaDrainRelativeToRunning.Value:0.###}, HandPose={Pose.Value}, " +
                        $"RightArmPose={RightArm.Value} ({RightArmClip.Value} x {RightArmAmount.Value:0.##}), Placement={Placement.Value}, " +
                        $"AimAction={AimAction.Value}, AimKey={AimKey.Value}, AimTime={AimTime.Value:0.##}, EyeOffset={AimEyeOffset.Value}, " +
                        $"CameraOffset={CameraOffset.Value}, CameraRotation={CameraRotation.Value}, CameraEffect={CameraEffect.Value}");
        }

        private const string MainSection = "1. Main";

        // Settings moved to another section in a later version are left in the file under the old section, where BepInEx
        // keeps them as orphaned entries. Take their values over (keys are unique across sections) and drop all orphans,
        // so the file has no stale keys (also those of removed settings).
        private void MigrateMovedSettings()
        {
            try
            {
                var orphans = (Dictionary<ConfigDefinition, string>)AccessTools.Property(typeof(ConfigFile), "OrphanedEntries").GetValue(Config, null);
                if (orphans == null || orphans.Count == 0)
                {
                    return;
                }
                var moved = new List<string>();
                foreach (KeyValuePair<ConfigDefinition, string> orphan in orphans.ToList())
                {
                    ConfigDefinition target = Config.Keys.FirstOrDefault(d => d.Key == orphan.Key.Key && d.Section != orphan.Key.Section);
                    if (target != null)
                    {
                        Config[target].SetSerializedValue(orphan.Value);
                        moved.Add($"{orphan.Key.Section}/{orphan.Key.Key} -> {target.Section}");
                    }
                }
                int dropped = orphans.Count;
                orphans.Clear();
                Config.Save();
                Log.LogInfo($"Config: {moved.Count} setting(s) moved to their new section ({string.Join(", ", moved.ToArray())}), " +
                            $"{dropped} old entr{(dropped == 1 ? "y" : "ies")} removed from the file");
            }
            catch (Exception e)
            {
                Log.LogWarning("Config: could not take over the values of moved settings: " + e.Message);
            }
        }

        private int preloadFrames = 5;

        private void Update()
        {
            if (preloadFrames > 0 && --preloadFrames == 0)
            {
                VisirDriver.Preload();
            }

            IEntity player = null;
            try
            {
                player = ServiceLocator.GetService<ISimulation>()?.Player;
            }
            catch (Exception)
            {
            }
            if (!ReferenceEquals(player, lastPlayer))
            {
                lastPlayer = player;
                readySince = -1f;
                loadHandled = false;
            }

            if (player != null)
            {
                try
                {
                    OnLoadedTick(player);
                    HandleKeys(player);
                    VisirDriver.AimKeyHeld = IsHeld(AimKey.Value);
                }
                catch (Exception e)
                {
                    Log.LogError("Update failed: " + e);
                }
            }

            VisirDriver.Tick();
            CloudBoost.SetActive(VisirDriver.CloudBoostWanted());
            CloudBoost.Tick();
            MotionVectorDump.Tick();
            CloudTinter.InspectTestCloud();
        }

        // After the animators have written this frame's pose: the right arm pose goes on top of it.
        private void LateUpdate()
        {
            VisirDriver.LateTick();
        }

        // Once per loaded game, a few seconds after the player can act: diagnostics.
        private void OnLoadedTick(IEntity player)
        {
            if (loadHandled)
            {
                return;
            }
            AttackerPlayerComponent attacker = player.GetComponent<AttackerPlayerComponent>();
            bool ready = !InstanceByRequest<EngineApplication>.Instance.IsPaused && attacker != null && attacker.GetPlayerWeaponService() != null;
            if (!ready)
            {
                readySince = -1f;
                return;
            }
            if (readySince < 0f)
            {
                readySince = Time.unscaledTime;
                return;
            }
            if (Time.unscaledTime - readySince < 3f)
            {
                return;
            }
            loadHandled = true;
            VisirDriver.LogDiagnostics(player);
        }

        private void HandleKeys(IEntity player)
        {
            if (IsPressed(SpawnCloudKey.Value))
            {
                CloudTinter.SpawnTestCloud();
                return;
            }
            if (IsPressed(DumpMotionVectorsKey.Value))
            {
                MotionVectorDump.Request();
                return;
            }
            // When both shortcuts match (Ctrl+5 and 5), the one with more modifiers wins.
            bool draw = IsPressed(DrawKey.Value);
            bool reload = IsPressed(ReloadKey.Value);
            if (reload && draw)
            {
                if (ReloadKey.Value.Modifiers.Count() > DrawKey.Value.Modifiers.Count())
                {
                    draw = false;
                }
                else
                {
                    reload = false;
                }
            }
            if (reload)
            {
                ReloadConfig();
            }
            else if (draw)
            {
                VisirDriver.ToggleByKey(player);
            }
        }

        // BepInEx's KeyboardShortcut.IsDown() does not fire while any unrelated key is held (WASD, Shift while running).
        private static bool IsPressed(KeyboardShortcut shortcut)
        {
            if (shortcut.MainKey == KeyCode.None || !Input.GetKeyDown(shortcut.MainKey))
            {
                return false;
            }
            foreach (KeyCode modifier in shortcut.Modifiers)
            {
                if (!Input.GetKey(modifier))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsHeld(KeyboardShortcut shortcut)
        {
            if (shortcut.MainKey == KeyCode.None || !Input.GetKey(shortcut.MainKey))
            {
                return false;
            }
            foreach (KeyCode modifier in shortcut.Modifiers)
            {
                if (!Input.GetKey(modifier))
                {
                    return false;
                }
            }
            return true;
        }

        private void ReloadConfig()
        {
            try
            {
                Config.Reload();
                Log.LogInfo($"Config reloaded: HandPose={Pose.Value}, RightArmPose={RightArm.Value} ({RightArmClip.Value} x {RightArmAmount.Value:0.##}), " +
                            $"Placement={Placement.Value}, HandlePoint={HandlePoint.Value}, FistPoint={FistPoint.Value}, AimAction={AimAction.Value}, AimTime={AimTime.Value:0.##}, " +
                            $"AimArmAmount={AimArmAmount.Value:0.##}, EyeOffset={AimEyeOffset.Value}, EyeRotation={AimRotation.Value}, " +
                            $"GripRotation={GripRotation.Value}, CameraOffset={CameraOffset.Value}, CameraRotation={CameraRotation.Value}, Scale={ModelScale.Value}");
                Message($"Visir config reloaded: {Pose.Value} pose, {Placement.Value} placement");
                VisirDriver.OnConfigReloaded();
            }
            catch (Exception e)
            {
                Log.LogError("Config reload failed: " + e);
            }
        }

        private const float ThanksTime = 4.5f;
        private static float thanksSince = -100f;
        private static GUIStyle thanksStyle;

        internal static void ShowThanks()
        {
            Log.LogInfo("Message: Thanks, Daniel");
            thanksSince = Time.unscaledTime;
        }

        // Big letters in the middle of the screen, fading in and out.
        private static void DrawThanks()
        {
            float t = Time.unscaledTime - thanksSince;
            if (t < 0f || t > ThanksTime || Event.current.type != EventType.Repaint)
            {
                return;
            }
            float alpha = Mathf.Clamp01(t / 0.5f) * Mathf.Clamp01((ThanksTime - t) / 1f);
            if (thanksStyle == null)
            {
                thanksStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = false };
            }
            thanksStyle.fontSize = Mathf.Max(24, Mathf.RoundToInt(Screen.height / 11f));
            GUI.depth = -1000;
            Color old = GUI.color;
            float shadow = Mathf.Max(2f, Screen.height / 400f);
            var rect = new Rect(0f, Screen.height * 0.5f - Screen.height * 0.1f, Screen.width, Screen.height * 0.2f);
            GUI.color = new Color(1f, 1f, 1f, alpha);
            thanksStyle.normal.textColor = new Color(0f, 0f, 0f, 0.85f);
            GUI.Label(new Rect(rect.x + shadow, rect.y + shadow, rect.width, rect.height), "Thanks, Daniel", thanksStyle);
            thanksStyle.normal.textColor = Color.white;
            GUI.Label(rect, "Thanks, Daniel", thanksStyle);
            GUI.color = old;
        }

        internal static void Message(string text)
        {
            Log.LogInfo("Message: " + text);
            osdText = text;
            osdUntil = Time.unscaledTime + 3f;
        }

        private void OnGUI()
        {
            VisirDriver.DrawOverlay();
            DrawThanks();
            if (osdText == null || Time.unscaledTime > osdUntil || !ShowMessages.Value)
            {
                return;
            }
            GUI.depth = -1000;
            if (osdStyle == null)
            {
                osdStyle = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold };
            }
            var rect = new Rect(24, 64, 900, 40);
            var shadow = new Rect(rect.x + 2, rect.y + 2, rect.width, rect.height);
            osdStyle.normal.textColor = Color.black;
            GUI.Label(shadow, osdText, osdStyle);
            osdStyle.normal.textColor = Color.white;
            GUI.Label(rect, osdText, osdStyle);
        }
    }

    public enum VisirPlacement
    {
        Auto,
        Hand,
        Camera
    }

    public enum CloudBoostMode
    {
        Looking,
        InHands,
        Off
    }

    public enum VisirAimAction
    {
        Block,
        Fire,
        None
    }

    public enum VisirUnfold
    {
        OnDraw,
        OnAim,
        AlwaysOpen
    }

    public enum VisirHolsterFold
    {
        Lower,
        FoldFirst,
        WithHand
    }

    public enum VisirPose
    {
        Lockpick,
        Knife,
        Scalpel,
        Hands,
        VisirLayer
    }

    internal static class VisirTemplate
    {
        internal static readonly Guid Id = new Guid("10b4bab5-4c93-e784-192a-a2a498f41e04");
        internal const string TemplateName = "Visir_Entity";

        internal static IEntity Get()
        {
            try
            {
                return ServiceLocator.GetService<ITemplateService>()?.GetTemplate<IEntity>(Id);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    // Drives the cut PlayerVisirWeaponController.
    internal static class VisirDriver
    {
        private enum Phase
        {
            None,
            Drawing,
            Holding,
            Holstering
        }

        private const string VisirLayerName = "Visir Layer";
        private const string ControlParam = "AttackerPlayer.Weapon.State.Control";
        private const int ControlVisir = 5;
        // Borrowed layers: take-out clips are ~0.5-0.7 s; the vanilla Visir layer's Unholster lasts 1 s.
        private const float SwitchOnDelay = 0.7f;
        private const float HolsterTime = 0.6f;
        private const float HolsterFade = 0.15f;
        private const float FxFadeTime = 0.2f;
        // The Visir leaves the hand for the eye once the aim is this far (the arm starts rising first).
        private const float AimLeaveHand = 0.15f;

        private static readonly int VisirUnholsterHash = Animator.StringToHash(VisirLayerName + ".Unholster");
        private static readonly int VisirHolsterHash = Animator.StringToHash(VisirLayerName + ".Holster");
        private static readonly int ControlHash = Animator.StringToHash(ControlParam);
        private static readonly string[] StateNames = { "Default", "Unholster", "Idle", "Holster", "Left Hand Punch", "Right Hand Punch", "Push", "Uppercut start" };

        private static readonly AccessTools.FieldRef<PlayerVisirWeaponController, Animator> CtlAnimator =
            AccessTools.FieldRefAccess<PlayerVisirWeaponController, Animator>("animator");
        private static readonly AccessTools.FieldRef<PlayerVisirWeaponController, PivotPlayer> CtlPivot =
            AccessTools.FieldRefAccess<PlayerVisirWeaponController, PivotPlayer>("pivot");
        private static readonly AccessTools.FieldRef<PlayerVisirWeaponController, GameObject> CtlGameObject =
            AccessTools.FieldRefAccess<PlayerVisirWeaponController, GameObject>("gameObject");
        private static readonly AccessTools.FieldRef<PlayerVisirWeaponController, IEntity> CtlEntity =
            AccessTools.FieldRefAccess<PlayerVisirWeaponController, IEntity>("entity");
        private static readonly AccessTools.FieldRef<PlayerVisirWeaponController, bool> CtlGeometryVisible =
            AccessTools.FieldRefAccess<PlayerVisirWeaponController, bool>("geometryVisible");
        private static readonly System.Reflection.MethodInfo IsUnholsteredSetter =
            AccessTools.PropertySetter(typeof(AttackerPlayerComponent), nameof(AttackerPlayerComponent.IsUnholstered));

        private static PlayerVisirWeaponController ctl;
        private static Animator animator;
        private static PivotPlayer pivot;
        private static PlayerWeaponServiceNew service;
        private static int visirLayer = -1;
        private static int poseLayer = -1;
        private static string poseLayerName;
        private static VisirPose pose;
        private static Phase phase;
        private static float phaseStart;
        private static bool switchOnPending;
        private static bool switchCompleted;
        private static bool loggedHeld;
        private static float fx;
        private static bool placementChecked;
        private static bool loggedModelInfo;
        // The model's own skeleton root (Visir_Deformation under the right hand's Object_jnt_R) and where it lives.
        private static SkinnedMeshRenderer smr;
        private static Transform rig;
        private static Transform rigHome;
        private static Vector3 rigHomePos;
        private static Quaternion rigHomeRot;
        private static Vector3 rigHomeScale;
        private static VisirPlacement placedAt = VisirPlacement.Hand;
        private static float speed;
        private static float stamina = 1f;
        // The right arm pose borrowed from a block clip, and how far it is raised now (0..1, before RightArmAmount).
        private static RightArmPose armPose;
        private static bool armPoseFailed;
        private static float armRaise;
        private static float armRaiseTarget;
        // Raising the Visir to the eye: the button, how far it is (0 = in the hand, 1 = at the eye), and whether the
        // player is looking through it now (hands and Visir hidden, camera effect on).
        internal static bool AimKeyHeld;
        private static bool aimActionHeld;
        private static GameActionType? aimListenerType;
        private static readonly GameActionHandle AimHandler = OnAimAction;
        private static float aim;
        private static bool looking;
        private static bool eyeRollFlipped;
        private static bool eyeRollChosen;
        private static float eyepieceZ = -0.1f;
        private static float lensZ = 0.1f;
        // Folding (Unfold): 0 = folded, 1 = open as the mesh is. The bones turn by SmoothStep of it, all on one curve.
        // The flaps are opened by 18 degrees in the rest pose (Bot_lnt's rest rotation is 17.9 degrees about x), turning
        // them back about their hinges (the bones' origins) closes them on the mesh's axis; the lens then lies flat inside
        // after 90 degrees about its pins (Lens_jnt's origin). Worked out offline from the mesh: with both on the same
        // curve the lens clears the flaps everywhere (closest, 0.2 mm in mesh units, around 55 %); with the lens ahead
        // of the flaps it goes through them.
        private const float FlapFoldAngle = 18f;
        private const float LensFoldAngle = 90f;
        private static float unfold = 1f;
        private static float drawnAt;
        // Holstering: the hand's holster animation waits until the Visir has folded (FoldBeforeHolster).
        private static bool holsterAnimationPending;
        // FoldOnHolster = Lower: the Visir is moved down out of view by the mod while it folds.
        // The Visir is ~0.17 m from the camera: 0.12 m down takes it out of view. It starts moving a quarter of the way
        // into the folding, easing in.
        private const float LowerDistance = 0.12f;
        private const float LowerStartAt = 0.25f;
        private const float LowerTilt = 20f;
        private const float LowerHolsterTail = 0.3f;
        private static bool lowering;
        private static float lowerStart;
        private static float lowerDuration = 0.5f;
        private static float LowerProgress => Mathf.Clamp01((Time.time - lowerStart) / lowerDuration);
        private static float unfoldTarget = 1f;
        private static int topFlapBone = -1;
        private static int bottomFlapBone = -1;
        private static int lensBone = -1;

        internal static bool UseVisirLayer => Plugin.Pose.Value == VisirPose.VisirLayer;

        private static string LayerName(VisirPose p)
        {
            switch (p)
            {
                case VisirPose.Lockpick:
                    return "Lockpick Layer";
                case VisirPose.Knife:
                    return "Knife Layer";
                case VisirPose.Scalpel:
                    return "Scalpel Layer";
                case VisirPose.Hands:
                    return "Hands Layer";
                default:
                    return VisirLayerName;
            }
        }

        // --- hooks from Harmony ---

        internal static void OnActivate(PlayerVisirWeaponController controller)
        {
            Bind(controller);
            if (animator == null)
            {
                Plugin.Log.LogWarning("Switch-on: Visir Activate called, but the controller has no animator");
                return;
            }
            pose = Plugin.Pose.Value;
            poseLayerName = LayerName(pose);
            poseLayer = animator.GetLayerIndex(poseLayerName);
            if (poseLayer < 0)
            {
                Plugin.Log.LogWarning($"Switch-on: animator has no '{poseLayerName}', falling back to '{VisirLayerName}'");
                pose = VisirPose.VisirLayer;
                poseLayerName = VisirLayerName;
                poseLayer = visirLayer;
            }
            Plugin.Log.LogInfo($"Switch-on: PlayerVisirWeaponController.Activate called; pose layer '{poseLayerName}' = {poseLayer}, " +
                               $"'{VisirLayerName}' = {visirLayer}, VisirGeometry {(pivot?.VisirGeometry != null ? "found" : "NOT FOUND")}");

            if (pose == VisirPose.VisirLayer)
            {
                if (visirLayer >= 0)
                {
                    animator.SetInteger(ControlHash, ControlVisir);
                    animator.Play(VisirUnholsterHash, visirLayer, 0f);
                }
            }
            else
            {
                if (visirLayer >= 0)
                {
                    animator.SetLayerWeight(visirLayer, 0f);
                }
                animator.SetLayerWeight(poseLayer, 1f);
                // The hands state machine (shared by the Hands / Knife / Lockpick / Scalpel layers) is driven by these
                // triggers, as in PlayerUppercotWeaponControllerBase.Activate / Shutdown.
                animator.ResetTrigger("Triggers/Holster");
                animator.SetTrigger("Triggers/Unholster");
            }
            if (phase == Phase.None)
            {
                // Out of the pocket folded; drawn again while being holstered, it goes on from where it is.
                unfold = Plugin.Unfold.Value == VisirUnfold.AlwaysOpen ? 1f : 0f;
                unfoldTarget = unfold;
            }
            phase = Phase.Drawing;
            phaseStart = Time.time;
            drawnAt = Time.time;
            holsterAnimationPending = false;
            lowering = false;
            drawRequestedAt = -100f;
            loggedEye = false;
            loggedStamina = false;
            aimKeyLocked = false;
            staminaPrev = -1f;
            aim = 0f;
            aimActionHeld = false;
            RegisterAim();
            switchOnPending = true;
            switchCompleted = false;
            loggedHeld = false;
            ShowModel(true, "switch-on");
            placementChecked = false;
            PlaceModel(Plugin.Placement.Value == VisirPlacement.Camera ? VisirPlacement.Camera : VisirPlacement.Hand, "switch-on");
            ApplyGlassQueue();
            LogModelInfo();
            LogState("switch-on");
        }

        internal static void OnShutdown(PlayerVisirWeaponController controller)
        {
            if (!ReferenceEquals(controller, ctl) || phase == Phase.None || phase == Phase.Holstering)
            {
                return;
            }
            if (animator == null || service == null)
            {
                // Destroyed with the player object (OnDestroy of the weapon service, leaving the game).
                Unbind();
                return;
            }
            Plugin.Log.LogInfo("Switch-off: PlayerVisirWeaponController.Shutdown called");
            aimActionHeld = false;
            aim = 0f;
            StopLooking();
            phase = Phase.Holstering;
            phaseStart = Time.time;
            // The borrowed holster animation takes the hand out of view within a few frames, so folding along with it
            // would not be seen: the Visir folds in the hand first, then the hand goes down.
            VisirHolsterFold foldMode = Plugin.FoldOnHolster.Value;
            holsterAnimationPending = foldMode != VisirHolsterFold.WithHand && Plugin.Unfold.Value != VisirUnfold.AlwaysOpen &&
                                      unfold > 0f && placedAt != VisirPlacement.Camera && CtlGeometryVisible(ctl);
            lowering = holsterAnimationPending && foldMode == VisirHolsterFold.Lower;
            if (lowering)
            {
                lowerStart = Time.time;
                lowerDuration = Mathf.Max(0.2f, unfold * Plugin.FoldTime.Value);
                Plugin.Log.LogInfo($"Switch-off: lowering the Visir out of view while it folds ({lowerDuration:0.##} s), then the holster animation");
            }
            else if (holsterAnimationPending)
            {
                Plugin.Log.LogInfo($"Switch-off: folding first ({unfold * Plugin.FoldTime.Value:0.##} s), then the holster animation");
            }
            else
            {
                StartHolsterAnimation();
            }
            // Shutdown hides the model at once; keep it in the hand while the holster animation plays. In front of the
            // camera it would hang in the air while the hand goes down, so there it goes at once.
            if (placedAt == VisirPlacement.Camera)
            {
                ShowModel(false, "holster, camera placement");
                RestoreModel();
            }
            else if (CtlGeometryVisible(ctl))
            {
                ShowModel(true, null);
            }
            LogState("switch-off");
        }

        // Prefix of PlayerVisirWeaponController.Update: the vanilla update raises "Visir Layer" to weight 1, which (write
        // defaults, clips for another rig) puts the hands into the bind pose. Skip it unless the vanilla layer is chosen.
        internal static bool AllowVanillaUpdate() => UseVisirLayer;

        // --- every frame ---

        internal static void Tick()
        {
            try
            {
                TickImpl();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Visir driver failed, resetting: " + e);
                Unbind();
            }
        }

        private static void TickImpl()
        {
            if (ctl == null)
            {
                SetFx(0f);
                return;
            }
            if (animator == null || service == null)
            {
                Unbind();
                return;
            }

            if (switchOnPending && Time.time - phaseStart >= SwitchOnDelay)
            {
                // What PlayerWeaponSwitchAnimatorBehaviour does for the other weapons when their unholster state ends.
                switchOnPending = false;
                service.OnWeaponSwitch(WeaponKind.Visir, switchOn: true);
                bool current = ReferenceEquals(service.GetCurrentWeaponController(), ctl);
                switchCompleted = current;
                Plugin.Log.LogInfo($"Switch-on completed: OnWeaponSwitch(Visir, true) sent; current weapon = {service.KindBase}, " +
                                   $"Visir controller current: {current}");
            }

            IWeaponController currentController = service.GetCurrentWeaponController();
            if (lastWasVisir && service.KindBase != WeaponKind.Unknown && service.KindBase != WeaponKind.Visir)
            {
                lastWasVisir = false;
            }
            bool geometry = CtlGeometryVisible(ctl);
            float fxTarget = 0f;
            bool raising = false;
            armRaiseTarget = (phase == Phase.Drawing || phase == Phase.Holding || (phase == Phase.Holstering && holsterAnimationPending)) &&
                             pose != VisirPose.VisirLayer ? 1f : 0f;
            switch (phase)
            {
                case Phase.None:
                    if (visirLayer >= 0 && !ReferenceEquals(currentController, ctl) && animator.GetLayerWeight(visirLayer) > 0f)
                    {
                        animator.SetLayerWeight(visirLayer, 0f);
                    }
                    break;

                case Phase.Drawing:
                case Phase.Holding:
                    if (!ReferenceEquals(currentController, ctl))
                    {
                        Plugin.Log.LogInfo("Visir is no longer the current weapon (" + currentController?.GetType().Name + "); stopping");
                        Finish(callSwitchOff: false);
                        break;
                    }
                    if (pose == VisirPose.VisirLayer)
                    {
                        TickVanillaLayer();
                    }
                    else
                    {
                        // Other controllers zero their own layers whenever geometry visibility is re-applied; keep ours.
                        float want = geometry ? 1f : 0f;
                        if (!Mathf.Approximately(animator.GetLayerWeight(poseLayer), want))
                        {
                            animator.SetLayerWeight(poseLayer, want);
                        }
                        if (visirLayer >= 0 && animator.GetLayerWeight(visirLayer) > 0f)
                        {
                            animator.SetLayerWeight(visirLayer, 0f);
                        }
                        DriveMovementParameters();
                    }
                    if (phase == Phase.Drawing && Time.time - phaseStart >= SwitchOnDelay)
                    {
                        phase = Phase.Holding;
                    }
                    bool modelShown = pivot != null && pivot.VisirGeometry != null && pivot.VisirGeometry.activeInHierarchy;
                    if (phase == Phase.Holding && !placementChecked && Time.time - phaseStart >= SwitchOnDelay + 0.2f)
                    {
                        placementChecked = true;
                        CheckPlacement();
                    }
                    if (phase == Phase.Holding && !loggedHeld && Time.time - phaseStart >= SwitchOnDelay + 0.5f)
                    {
                        loggedHeld = true;
                        LogState("held");
                    }
                    if (!AimKeyHeld)
                    {
                        aimKeyLocked = false;
                    }
                    bool aimWanted = (aimActionHeld || (AimKeyHeld && !aimKeyLocked)) && phase == Phase.Holding && switchCompleted && geometry &&
                                     modelShown && placementChecked && PlayerUtility.IsPlayerCanControlling &&
                                     (aim > 0f || HasStamina());
                    TickAim(aimWanted);
                    raising = aimWanted;
                    TickStamina(aimWanted && aim > 0f);
                    if (looking)
                    {
                        fxTarget = 1f;
                    }
                    break;

                case Phase.Holstering:
                    if (ReferenceEquals(currentController, ctl))
                    {
                        if (holsterAnimationPending)
                        {
                            // Drawn again before the hand went down: it never left.
                            holsterAnimationPending = false;
                            lowering = false;
                        }
                        phase = Phase.Holding;
                        break;
                    }
                    if (holsterAnimationPending && currentController is EmptyWeaponController)
                    {
                        if (geometry && (lowering ? LowerProgress < 1f : unfold > 0f))
                        {
                            // Still folding in the hand: keep the hand pose as while holding.
                            if (pose != VisirPose.VisirLayer && poseLayer >= 0 && !Mathf.Approximately(animator.GetLayerWeight(poseLayer), 1f))
                            {
                                animator.SetLayerWeight(poseLayer, 1f);
                            }
                            if (pose != VisirPose.VisirLayer)
                            {
                                DriveMovementParameters();
                            }
                            break;
                        }
                        StartHolsterAnimation();
                        if (lowering)
                        {
                            // Out of view already: only the end of the hand's animation is left to wait for.
                            phaseStart = Time.time - Mathf.Max(0f, HolsterTime - LowerHolsterTail);
                        }
                    }
                    if (!(currentController is EmptyWeaponController))
                    {
                        // Another weapon was activated directly: get out of its way at once (its controller has already
                        // set the layer weights it needs).
                        Finish(callSwitchOff: true, touchPoseLayer: false);
                        break;
                    }
                    float t = Time.time - phaseStart;
                    int fadeLayer = pose == VisirPose.VisirLayer ? visirLayer : poseLayer;
                    if (fadeLayer >= 0 && t > HolsterTime - HolsterFade)
                    {
                        animator.SetLayerWeight(fadeLayer, Mathf.Clamp01((HolsterTime - t) / HolsterFade));
                    }
                    if (!geometry || placedAt == VisirPlacement.Camera)
                    {
                        ShowModel(false, null);
                    }
                    if (t >= HolsterTime)
                    {
                        Finish(callSwitchOff: true);
                    }
                    break;
            }

            if (phase != Phase.Drawing && phase != Phase.Holding && (looking || aim > 0f))
            {
                aim = 0f;
                StopLooking();
            }
            TickUnfold(raising);
            UpdateVisibility();
            TickFirstLookLog();
            fx = Mathf.MoveTowards(fx, fxTarget, Time.unscaledDeltaTime / FxFadeTime);
            CloudTinter.Apply(Plugin.CloudTint.Value && Plugin.CameraEffect.Value ? fx : 0f, Plugin.CameraEffectIntensity.Value);
            SetFx(Plugin.CameraEffect.Value ? fx * Plugin.CameraEffectIntensity.Value : 0f);
        }

        private static void TickVanillaLayer()
        {
            if (visirLayer < 0)
            {
                return;
            }
            if (animator.GetInteger(ControlHash) != ControlVisir)
            {
                animator.SetInteger(ControlHash, ControlVisir); // reset by ResetAnimator / Rebind
            }
        }

        private static void StartHolsterAnimation()
        {
            holsterAnimationPending = false;
            phaseStart = Time.time;
            if (pose == VisirPose.VisirLayer)
            {
                if (visirLayer >= 0)
                {
                    animator.SetInteger(ControlHash, 0);
                    animator.CrossFadeInFixedTime(VisirHolsterHash, 0.1f, visirLayer);
                }
            }
            else
            {
                animator.ResetTrigger("Triggers/Unholster");
                animator.SetTrigger("Triggers/Holster");
            }
        }

        // --- folding ---

        private static void TickUnfold(bool raising)
        {
            VisirUnfold mode = Plugin.Unfold.Value;
            float target;
            if (mode == VisirUnfold.AlwaysOpen)
            {
                target = 1f;
            }
            else if (phase == Phase.Drawing || phase == Phase.Holding)
            {
                target = mode == VisirUnfold.OnDraw
                    ? (Time.time - drawnAt >= Plugin.UnfoldDelay.Value ? 1f : 0f)
                    : (raising || aim > 0f ? 1f : 0f);
            }
            else
            {
                target = 0f;
            }
            if (target != unfoldTarget)
            {
                unfoldTarget = target;
                if (Plugin.VerboseLog.Value)
                {
                    Plugin.Log.LogInfo($"Visir {(target > 0f ? "unfolding" : "folding")} from {unfold:0.##} ({phase}, {mode})");
                }
                // The sound goes with the opening and the closing, when they are seen.
                if (mode != VisirUnfold.AlwaysOpen && unfold != target && pivot != null && pivot.VisirGeometry != null &&
                    pivot.VisirGeometry.activeInHierarchy)
                {
                    PlaySound();
                }
            }
            if (mode == VisirUnfold.AlwaysOpen)
            {
                unfold = 1f;
                return;
            }
            float rate;
            if (target > unfold)
            {
                rate = 1f / Mathf.Max(0.05f, Plugin.UnfoldTime.Value);
                if (raising)
                {
                    // Be open by the time it is at the eye.
                    float left = Mathf.Max(0.05f, Plugin.AimTime.Value) * (1f - aim);
                    rate = Mathf.Max(rate, (1f - unfold) / Mathf.Max(left, Time.deltaTime));
                }
            }
            else
            {
                rate = 1f / Mathf.Max(0.05f, Plugin.FoldTime.Value);
            }
            unfold = Mathf.MoveTowards(unfold, target, rate * Time.deltaTime);
        }

        // --- the right arm pose, after the animator ---

        internal static void LateTick()
        {
            try
            {
                LateTickImpl();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Right arm pose failed, turned off until the config is reloaded: " + e);
                DisposeArmPose();
                armPoseFailed = true;
            }
        }

        private static void LateTickImpl()
        {
            if (ctl == null || animator == null)
            {
                return;
            }
            // The arm first: the Visir is placed on the hand where the arm pose puts it.
            ApplyArm();
            if (phase != Phase.None && pivot != null && pivot.VisirGeometry != null && pivot.VisirGeometry.activeInHierarchy)
            {
                ApplyPlacement();
                ApplyAim();
                ApplyLowering();
                ApplyVisirRestPose();
            }
        }

        private static void ApplyArm()
        {
            float raiseTime = Mathf.Max(0.05f, Plugin.RightArmRaiseTime.Value);
            armRaise = Mathf.MoveTowards(armRaise, armRaiseTarget, Time.deltaTime / raiseTime);
            if (armRaise <= 0f || !Plugin.RightArm.Value || armPoseFailed || !animator.isActiveAndEnabled)
            {
                return;
            }
            if (armPose == null)
            {
                FindRig();
                armPose = RightArmPose.Create(animator, rigHome, Plugin.RightArmClip.Value, out string error);
                if (armPose == null)
                {
                    armPoseFailed = true;
                    Plugin.Log.LogWarning("Right arm pose off: " + error);
                    return;
                }
                Plugin.Log.LogInfo("Right arm pose: " + armPose.Description);
            }
            float amount = Mathf.Lerp(Plugin.RightArmAmount.Value, Plugin.AimArmAmount.Value, Mathf.SmoothStep(0f, 1f, aim));
            float weight = Mathf.SmoothStep(0f, 1f, armRaise) * amount;
            armPose.Apply(weight, Time.time, out string changed);
            if (changed != null)
            {
                Plugin.Log.LogInfo("Right arm pose check: " + changed);
            }
        }

        private static void DisposeArmPose()
        {
            armPose?.Dispose();
            armPose = null;
        }

        // Walk / run blend and stamina of the borrowed hands layer, as the uppercut-weapon controllers do.
        private static void DriveMovementParameters()
        {
            IEntity entity = CtlEntity(ctl);
            if (entity == null)
            {
                return;
            }
            float target = 0f;
            ControllerComponent controller = entity.GetComponent<ControllerComponent>();
            if (controller != null && controller.IsWalk.Value)
            {
                target = controller.IsRun.Value ? 1f : 0.5f;
                target *= controller.WalkModifier.Value;
            }
            speed = Mathf.MoveTowards(speed, target, Time.deltaTime);
            animator.SetFloat("Speed", speed);
            bool low = entity.GetComponent<ParametersComponent>()?.GetByName<bool>(ParameterNameEnum.LowStamina)?.Value ?? false;
            stamina = Mathf.MoveTowards(stamina, low ? 0f : 1f, Time.deltaTime / 0.33f);
            animator.SetFloat("Stamina", stamina);
            animator.SetFloat("BlockStance", 0f);
        }

        private static void Finish(bool callSwitchOff, bool touchPoseLayer = true)
        {
            phase = Phase.None;
            holsterAnimationPending = false;
            lowering = false;
            aim = 0f;
            StopLooking();
            UpdateVisibility();
            UnregisterAim();
            // Another weapon's arm from now on.
            armRaise = 0f;
            armRaiseTarget = 0f;
            if (visirLayer >= 0)
            {
                animator.SetLayerWeight(visirLayer, 0f);
                if (animator.GetInteger(ControlHash) == ControlVisir)
                {
                    animator.SetInteger(ControlHash, 0);
                }
            }
            if (touchPoseLayer && pose != VisirPose.VisirLayer && poseLayer >= 0)
            {
                animator.SetLayerWeight(poseLayer, 0f);
            }
            if (!ReferenceEquals(service.GetCurrentWeaponController(), ctl))
            {
                ShowModel(false, "holstered");
                RestoreModel();
            }
            switchCompleted = false;
            LogState("finish");
            if (callSwitchOff)
            {
                // What PlayerWeaponSwitchAnimatorBehaviour does when a holster state ends: completes the pending
                // "switch off" command and starts the next one. Harmless if there is none.
                service.OnWeaponSwitch(WeaponKind.Visir, switchOn: false);
                Plugin.Log.LogInfo($"Switch-off completed: OnWeaponSwitch(Visir, false) sent; current weapon = {service.KindBase}");
            }
        }

        private static void ShowModel(bool show, string why)
        {
            if (pivot == null)
            {
                return;
            }
            pivot.VisirGeometryVisible = show;
            if (why != null && Plugin.VerboseLog.Value)
            {
                GameObject geo = pivot.VisirGeometry;
                Plugin.Log.LogInfo($"VisirGeometry {(show ? "shown" : "hidden")} ({why}): " +
                                   (geo == null ? "NOT FOUND" : $"activeSelf={geo.activeSelf}, activeInHierarchy={geo.activeInHierarchy}"));
            }
        }

        private static void Bind(PlayerVisirWeaponController controller)
        {
            if (ReferenceEquals(controller, ctl) && animator != null && service != null)
            {
                return;
            }
            RestoreModel();
            DisposeArmPose();
            smr = null;
            glassMaterial = null;
            rig = null;
            rigHome = null;
            loggedModelInfo = false;
            ctl = controller;
            lastWasVisir = false;
            animator = CtlAnimator(controller);
            pivot = CtlPivot(controller);
            GameObject go = CtlGameObject(controller);
            service = go != null ? go.GetComponent<PlayerWeaponServiceNew>() : null;
            visirLayer = animator != null ? animator.GetLayerIndex(VisirLayerName) : -1;
            Plugin.Log.LogInfo($"Bound to the Visir controller of '{go?.name}': animator '{animator?.runtimeAnimatorController?.name}', " +
                               $"'{VisirLayerName}' = {visirLayer}, weapon service {(service != null ? "found" : "NOT FOUND")}");
        }

        private static void Unbind()
        {
            aim = 0f;
            StopLooking();
            phase = Phase.None;
            UpdateVisibility();
            UnregisterAim();
            RestoreModel();
            DisposeArmPose();
            visirBones = null;
            armRaise = 0f;
            armRaiseTarget = 0f;
            smr = null;
            glassMaterial = null;
            rig = null;
            rigHome = null;
            ctl = null;
            animator = null;
            pivot = null;
            service = null;
            visirLayer = -1;
            poseLayer = -1;
            phase = Phase.None;
            switchOnPending = false;
            switchCompleted = false;
            fx = 0f;
            SetFx(0f);
        }

        // --- where the model is ---

        private static bool FindRig()
        {
            if (rig != null && smr != null)
            {
                return true;
            }
            GameObject geo = pivot != null ? pivot.VisirGeometry : null;
            smr = geo != null ? geo.GetComponent<SkinnedMeshRenderer>() : null;
            Transform root = smr != null ? smr.rootBone : null;
            if (root == null)
            {
                Plugin.Log.LogWarning("Visir_Geo has no SkinnedMeshRenderer root bone; can't move the model");
                return false;
            }
            FindVisirRestPose();
            // The eyepiece end (Top_lnt / Bot_lnt, the flaps) is at the mesh's -z, the lens (Lens_jnt) at +z.
            if (smr.sharedMesh != null)
            {
                eyepieceZ = smr.sharedMesh.bounds.min.z;
                lensZ = smr.sharedMesh.bounds.max.z;
            }
            // Visir_base_jnt (root bone) <- Visir_Deformation <- Object_jnt_R: move Visir_Deformation, the whole Visir skeleton.
            rig = root.parent != null && root.parent.name.StartsWith("Visir", StringComparison.OrdinalIgnoreCase) ? root.parent : root;
            rigHome = rig.parent;
            rigHomePos = rig.localPosition;
            rigHomeRot = rig.localRotation;
            rigHomeScale = rig.localScale;
            Plugin.Log.LogInfo($"Visir skeleton: '{Path(rig)}', home '{rigHome?.name}', local pos {rigHomePos.ToString("F3")}, rot {rigHomeRot.eulerAngles.ToString("F1")}");
            return true;
        }

        // The hands clips still animate the Visir's bones (Visir_base_jnt, Lens_jnt, Top_lnt, Bot_lnt) with values from an
        // older rig: with the knife pose they put the model ~0.8 m away from the hand, above the screen, wherever the
        // skeleton is moved. That is why the first builds never showed it. After the animator, every frame, the mod puts them
        // back into their rest pose, which comes from the mesh's bind poses: a bone's bind pose is the inverse of its
        // transform in mesh space, so a child's local transform is bindpose(parent) * inverse(bindpose(child)), and the
        // root bone's (relative to Visir_Deformation, at the mesh origin) is inverse(bindpose(root)).
        private static Transform[] visirBones;
        private static Vector3[] visirRestPos;
        private static Quaternion[] visirRestRot;

        private static void FindVisirRestPose()
        {
            visirBones = null;
            Mesh mesh = smr != null ? smr.sharedMesh : null;
            Transform[] bones = smr != null ? smr.bones : null;
            if (mesh == null || bones == null || bones.Length == 0 || mesh.bindposes.Length != bones.Length)
            {
                Plugin.Log.LogWarning($"Visir rest pose: {bones?.Length ?? 0} bones, {mesh?.bindposes.Length ?? 0} bind poses; the bones stay as animated");
                return;
            }
            Matrix4x4[] bind = mesh.bindposes;
            var pos = new Vector3[bones.Length];
            var rot = new Quaternion[bones.Length];
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null)
                {
                    Plugin.Log.LogWarning("Visir rest pose: a bone is missing");
                    return;
                }
                int parent = Array.IndexOf(bones, bones[i].parent);
                Matrix4x4 local = parent >= 0 ? bind[parent] * bind[i].inverse : bind[i].inverse;
                pos[i] = local.GetColumn(3);
                rot[i] = local.rotation;
                sb.Append($" {bones[i].name} {pos[i].ToString("F3")} {rot[i].eulerAngles.ToString("F0")} (animated {bones[i].localPosition.ToString("F3")});");
            }
            visirBones = bones;
            visirRestPos = pos;
            visirRestRot = rot;
            topFlapBone = Array.FindIndex(bones, b => b.name == "Top_lnt");
            bottomFlapBone = Array.FindIndex(bones, b => b.name == "Bot_lnt");
            lensBone = Array.FindIndex(bones, b => b.name == "Lens_jnt");
            Plugin.Log.LogInfo("Visir rest pose from bind poses:" + sb);
            if (topFlapBone < 0 || bottomFlapBone < 0 || lensBone < 0)
            {
                Plugin.Log.LogWarning($"Visir folding: bones Top_lnt {topFlapBone}, Bot_lnt {bottomFlapBone}, Lens_jnt {lensBone} (-1 = not found); " +
                                      "those not found stay open");
            }
        }

        private static float cameraScale = 1f;

        private static Transform FindEye()
        {
            Transform t = rigHome;
            while (t != null && t.name != "Camera_Base")
            {
                t = t.parent;
            }
            Transform eye = t != null ? t.Find("fp_cam") : null;
            return eye;
        }

        // The animator binds Visir_Deformation too (some clip of the controller animates it) and writes its default
        // transform back every frame, wherever it is parented, so the placement is applied after the animator, with the
        // rest pose.
        private static void ApplyPlacement()
        {
            if (rig == null)
            {
                return;
            }
            float scale = Plugin.ModelScale.Value;
            if (placedAt == VisirPlacement.Camera)
            {
                if (rig.parent == null || rig.parent == rigHome)
                {
                    return;
                }
                Camera cam = GameCamera.Instance != null ? GameCamera.Instance.Camera : null;
                Vector3 offset = Plugin.CameraOffset.Value;
                if (cam != null)
                {
                    // Keep it beyond the near clip plane.
                    offset.z = Mathf.Max(offset.z, cam.nearClipPlane + 0.12f * scale * cameraScale);
                }
                rig.localPosition = offset;
                rig.localRotation = Quaternion.Euler(Plugin.CameraRotation.Value);
                rig.localScale = Vector3.one * (scale * cameraScale);
            }
            else if (rig.parent == rigHome)
            {
                // HandlePoint of the model at FistPoint of the hand bone, turned about it.
                Quaternion rot = rigHomeRot * Quaternion.Euler(Plugin.GripRotation.Value);
                Vector3 localScale = rigHomeScale * scale;
                rig.localPosition = rigHomePos + Plugin.FistPoint.Value - rot * Vector3.Scale(localScale, Plugin.HandlePoint.Value);
                rig.localRotation = rot;
                rig.localScale = localScale;
            }
        }

        private static void ApplyVisirRestPose()
        {
            if (visirBones == null)
            {
                return;
            }
            for (int i = 0; i < visirBones.Length; i++)
            {
                Transform b = visirBones[i];
                if (b == null)
                {
                    visirBones = null;
                    return;
                }
                b.localPosition = visirRestPos[i];
                b.localRotation = visirRestRot[i];
            }
            if (unfold >= 1f)
            {
                return;
            }
            // The flaps' and the lens' parent is Visir_base_jnt, whose rest pose is the mesh's own frame, so a turn about
            // the parent's x put before the rest rotation is a turn about the mesh's x through the bone's origin.
            float closed = 1f - Mathf.SmoothStep(0f, 1f, unfold);
            Fold(topFlapBone, FlapFoldAngle * closed);
            Fold(bottomFlapBone, -FlapFoldAngle * closed);
            Fold(lensBone, LensFoldAngle * closed);
        }

        private static void Fold(int bone, float angle)
        {
            if (bone >= 0)
            {
                visirBones[bone].localRotation = Quaternion.AngleAxis(angle, Vector3.right) * visirRestRot[bone];
            }
        }

        private static void PlaceModel(VisirPlacement where, string why)
        {
            if (!FindRig())
            {
                return;
            }
            float scale = Plugin.ModelScale.Value;
            if (where == VisirPlacement.Camera)
            {
                Camera cam = GameCamera.Instance != null ? GameCamera.Instance.Camera : null;
                if (cam == null)
                {
                    Plugin.Log.LogWarning("Camera placement: no game camera; leaving the Visir in the hand");
                    where = VisirPlacement.Hand;
                }
                else
                {
                    // The hands are drawn relative to the hands rig's own camera point (Camera_Base/fp_cam), which may
                    // not be where the game camera's transform is; use it when there is one.
                    Transform anchor = FindEye() ?? cam.transform;
                    // The hand bone is scaled (about 0.45); keep the model the size it has in the hand.
                    cameraScale = rigHome != null ? rigHome.lossyScale.x / Mathf.Max(1e-4f, anchor.lossyScale.x) : 1f;
                    rig.SetParent(anchor, false);
                    if (Plugin.VerboseLog.Value)
                    {
                        Plugin.Log.LogInfo($"Camera placement anchor '{Path(anchor)}' at {anchor.position.ToString("F2")} forward {anchor.forward.ToString("F2")}; " +
                                           $"game camera at {cam.transform.position.ToString("F2")} forward {cam.transform.forward.ToString("F2")}");
                    }
                }
            }
            if (where != VisirPlacement.Camera)
            {
                if (rigHome == null)
                {
                    Plugin.Log.LogWarning("Hand placement: the hand bone is gone");
                    return;
                }
                rig.SetParent(rigHome, false);
            }
            placedAt = where;
            ApplyPlacement();
            if (Plugin.VerboseLog.Value)
            {
                Plugin.Log.LogInfo($"[place] Visir model placed: {where} ({why}), parent '{rig.parent?.name}', " +
                                   $"local pos {rig.localPosition.ToString("F3")}, rot {rig.localRotation.eulerAngles.ToString("F1")}, scale {rig.localScale.x:0.###}");
            }
        }

        private static void RestoreModel()
        {
            try
            {
                if (rig == null)
                {
                    return;
                }
                if (rigHome == null)
                {
                    // The player object (with the hand) is gone, the skeleton was left under the camera.
                    UnityEngine.Object.Destroy(rig.gameObject);
                    rig = null;
                    smr = null;
                    glassMaterial = null;
                    return;
                }
                if (rig.parent != rigHome || rig.localPosition != rigHomePos || rig.localRotation != rigHomeRot || rig.localScale != rigHomeScale)
                {
                    rig.SetParent(rigHome, false);
                    rig.localPosition = rigHomePos;
                    rig.localRotation = rigHomeRot;
                    rig.localScale = rigHomeScale;
                }
                placedAt = VisirPlacement.Hand;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Failed to put the Visir model back: " + e.Message);
            }
        }

        // A moment after drawing: is the model on screen? In Auto mode, if not, move it in front of the camera.
        private static void CheckPlacement()
        {
            bool visible = ModelVisible(out string info);
            Plugin.Log.LogInfo($"[check] Visir model {(visible ? "is" : "is NOT")} on screen ({placedAt} placement): {info}");
            if (!visible && Plugin.Placement.Value == VisirPlacement.Auto && placedAt == VisirPlacement.Hand)
            {
                Plugin.Log.LogInfo("[check] The hand pose keeps the model out of view; moving it in front of the camera (Placement = Auto)");
                PlaceModel(VisirPlacement.Camera, "auto: not on screen in the hand");
                // Renderer.isVisible is updated by the next render; the camera effect waits for it.
                loggedHeld = false;
            }
        }

        // Renderer.isVisible says whether a camera drew the model in the last frame. If it is false for the hands mesh too
        // (the hands drawn in a way that doesn't update it), fall back to a frustum test.
        private static bool ModelVisible(out string info)
        {
            info = "";
            GameObject geo = pivot != null ? pivot.VisirGeometry : null;
            Renderer r = smr != null ? smr : (geo != null ? geo.GetComponent<Renderer>() : null);
            if (geo == null || r == null)
            {
                info = "no Visir_Geo renderer";
                return false;
            }
            Camera cam = GameCamera.Instance != null ? GameCamera.Instance.Camera : null;
            Renderer hands = pivot.HandsGeometry != null ? pivot.HandsGeometry.GetComponent<Renderer>() : null;
            bool inMask = cam != null && (cam.cullingMask & (1 << geo.layer)) != 0;
            bool inFrustum = cam != null && GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(cam), r.bounds);
            Vector3 vp = cam != null ? cam.WorldToViewportPoint(r.bounds.center) : Vector3.zero;
            Transform hand = rigHome;
            string handVp = cam != null && hand != null ? cam.WorldToViewportPoint(hand.position).ToString("F2") : "?";
            info = $"active {geo.activeInHierarchy}, renderer enabled {r.enabled}, isVisible {r.isVisible}, in camera frustum {inFrustum}, " +
                   $"layer {geo.layer} in camera mask {inMask}, viewport {vp.ToString("F2")} (x,y 0..1 = on screen, z = distance), " +
                   $"bounds center {r.bounds.center.ToString("F2")} size {r.bounds.size.ToString("F2")}; hand bone viewport {handVp}; " +
                   $"hands mesh isVisible {(hands == null ? "?" : hands.isVisible.ToString())}";
            if (smr != null && cam != null && Plugin.VerboseLog.Value)
            {
                try
                {
                    var sb = new System.Text.StringBuilder("; bones:");
                    foreach (Transform b in smr.bones)
                    {
                        sb.Append(b == null ? " null" : $" '{Path(b)}' world {b.position.ToString("F2")} vp {cam.WorldToViewportPoint(b.position).ToString("F2")} lossyScale {b.lossyScale.ToString("F2")};");
                    }
                    var baked = new Mesh();
                    smr.BakeMesh(baked, true);
                    Vector3 c = smr.transform.TransformPoint(baked.bounds.center);
                    sb.Append($" baked vertex center world {c.ToString("F2")} vp {cam.WorldToViewportPoint(c).ToString("F2")}, renderer transform '{Path(smr.transform)}' lossyScale {smr.transform.lossyScale.ToString("F2")}");
                    UnityEngine.Object.Destroy(baked);
                    info += sb.ToString();
                }
                catch (Exception e)
                {
                    info += "; bone info failed: " + e.Message;
                }
            }
            if (!geo.activeInHierarchy || !r.enabled)
            {
                return false;
            }
            if (r.isVisible)
            {
                return true;
            }
            bool isVisibleWorks = hands != null && hands.isVisible;
            return !isVisibleWorks && inMask && inFrustum;
        }

        private static string Path(Transform t)
        {
            string p = t.name;
            for (int i = 0; i < 4 && t.parent != null; i++)
            {
                t = t.parent;
                p = t.name + "/" + p;
            }
            return p;
        }

        private static void LogModelInfo()
        {
            if (loggedModelInfo || !Plugin.VerboseLog.Value)
            {
                return;
            }
            loggedModelInfo = true;
            try
            {
                Camera cam = GameCamera.Instance != null ? GameCamera.Instance.Camera : null;
                string mats = smr == null ? "?" : string.Join(", ", smr.sharedMaterials.Select(m =>
                    m == null ? "null" : $"{m.name} [{(m.shader == null ? "no shader" : m.shader.name + (m.shader.isSupported ? "" : " NOT SUPPORTED"))}]").ToArray());
                Mesh mesh = smr != null ? smr.sharedMesh : null;
                Renderer hands = pivot?.HandsGeometry != null ? pivot.HandsGeometry.GetComponent<Renderer>() : null;
                Plugin.Log.LogInfo($"Visir model: mesh '{mesh?.name}' {(mesh == null ? 0 : mesh.vertexCount)} vertices, {(mesh == null ? 0 : mesh.bindposes.Length)} bindposes, " +
                                   $"bones {smr?.bones?.Length}, root bone '{smr?.rootBone?.name}', updateWhenOffscreen {smr?.updateWhenOffscreen}, materials: {mats}; " +
                                   $"hands mesh '{pivot?.HandsGeometry?.name}' layer {pivot?.HandsGeometry?.layer} material {hands?.sharedMaterial?.shader?.name}; " +
                                   $"camera '{cam?.name}' at {(cam == null ? "?" : cam.transform.position.ToString("F2"))}, near {cam?.nearClipPlane}, fov {cam?.fieldOfView}, " +
                                   $"cullingMask 0x{(cam == null ? 0 : cam.cullingMask):X8}, cameras: " +
                                   string.Join(", ", Camera.allCameras.Select(c => $"{c.name}(depth {c.depth}, mask 0x{c.cullingMask:X8})").ToArray()));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Model info failed: " + e.Message);
            }
        }

        internal static void OnConfigReloaded()
        {
            // Rebuilt on the next frame with the new clip; the overlay picture is read again when next drawn.
            ReloadOverlay();
            DisposeArmPose();
            armPoseFailed = false;
            if (ctl == null || animator == null || (phase != Phase.Drawing && phase != Phase.Holding))
            {
                return;
            }
            RegisterAim();
            VisirPose newPose = Plugin.Pose.Value;
            if (newPose != pose && newPose != VisirPose.VisirLayer && pose != VisirPose.VisirLayer)
            {
                int newLayer = animator.GetLayerIndex(LayerName(newPose));
                if (newLayer >= 0)
                {
                    animator.SetLayerWeight(poseLayer, 0f);
                    pose = newPose;
                    poseLayerName = LayerName(newPose);
                    poseLayer = newLayer;
                    animator.SetLayerWeight(poseLayer, 1f);
                    animator.ResetTrigger("Triggers/Holster");
                    animator.SetTrigger("Triggers/Unholster");
                    Plugin.Log.LogInfo($"Pose changed to '{poseLayerName}' = {poseLayer}");
                }
            }
            VisirPlacement want = Plugin.Placement.Value == VisirPlacement.Auto ? placedAt : Plugin.Placement.Value;
            PlaceModel(want, "config reloaded");
            ApplyGlassQueue();
            // Check again (and log where the model is) after a moment.
            placementChecked = false;
            phaseStart = Time.time - SwitchOnDelay;
            loggedHeld = false;
        }

        // --- raising the Visir to the eye ---

        // A GameActionService listener, as the weapon controllers listen to Block: the game's key bindings (and
        // rebinding, and the gamepad) apply. The release comes only for a press the listener took.
        private static bool OnAimAction(GameActionType type, bool down)
        {
            if (!down)
            {
                aimActionHeld = false;
                return true;
            }
            if (ctl == null || (phase != Phase.Drawing && phase != Phase.Holding) || !PlayerUtility.IsPlayerCanControlling)
            {
                return false;
            }
            if (!HasStamina())
            {
                if (Plugin.VerboseLog.Value)
                {
                    Plugin.Log.LogInfo("Aim: no stamina, the Visir stays down");
                }
                return true; // taken, so the release comes too, but not held
            }
            aimActionHeld = true;
            return true;
        }

        // --- stamina ---

        // The game's running drain (template StaminaRun_Ability, effect DecreaseStamina, every 0.05 s real time):
        // Stamina -= 0.002 * difficulty(Stamina_Drain) while Walk and Run; 0.001 in StaminaRun_MarbleNest_Ability.
        // Stamina is 0..1. When not running the same ability adds 0.0015 per 0.05 s (0.0025 * max with LowStamina).
        private const float RunDrainPerSecond = 0.002f / 0.05f;
        private const float RunDrainPerSecondMarbleNest = 0.001f / 0.05f;
        private static bool aimKeyLocked;
        private static float staminaPrev = -1f;
        private static bool loggedStamina;

        private static IParameter<float> StaminaParameter()
        {
            IEntity entity = ctl != null ? CtlEntity(ctl) : null;
            return entity?.GetComponent<ParametersComponent>()?.GetByName<float>(ParameterNameEnum.Stamina);
        }

        private static bool HasStamina()
        {
            if (Plugin.StaminaDrainRelativeToRunning.Value <= 0f)
            {
                return true;
            }
            IParameter<float> stamina = StaminaParameter();
            return stamina == null || stamina.Value > 0f;
        }

        private static float StaminaDrainDifficulty()
        {
            try
            {
                return InstanceByRequest<Engine.Source.Difficulties.DifficultySettings>.Instance.GetValueItem("Stamina_Drain")?.Value ?? 1f;
            }
            catch (Exception)
            {
                return 1f;
            }
        }

        private static void TickStamina(bool inUse)
        {
            float use = Plugin.StaminaDrainRelativeToRunning.Value;
            IParameter<float> stamina = use > 0f && inUse ? StaminaParameter() : null;
            if (stamina == null)
            {
                staminaPrev = -1f;
                return;
            }
            float value = stamina.Value;
            if (InstanceByRequest<EngineApplication>.Instance.IsPaused)
            {
                staminaPrev = value;
                return;
            }
            // No recovery meanwhile: the game's regeneration ticks (0.0015-0.0025) are undone; bigger jumps (a drink, a
            // script) are kept.
            if (staminaPrev >= 0f && value > staminaPrev && value - staminaPrev < 0.02f)
            {
                value = staminaPrev;
            }
            float rate = (IsMarbleNest() ? RunDrainPerSecondMarbleNest : RunDrainPerSecond) * StaminaDrainDifficulty() * use;
            value = Mathf.Max(0f, value - rate * Time.unscaledDeltaTime);
            stamina.Value = value;
            staminaPrev = value;
            if (!loggedStamina && Plugin.VerboseLog.Value)
            {
                loggedStamina = true;
                Plugin.Log.LogInfo($"Aim: using stamina at {rate:0.0000} per second (StaminaDrainRelativeToRunning {use:0.###}, difficulty Stamina_Drain {StaminaDrainDifficulty():0.##}), now {value:0.000}");
            }
            if (value <= 0f)
            {
                // As if the button were let go: a new press is needed.
                aimActionHeld = false;
                aimKeyLocked = true;
                staminaPrev = -1f;
                Plugin.Log.LogInfo("Aim: out of stamina, lowering the Visir");
            }
        }

        private static void RegisterAim()
        {
            GameActionType? want = null;
            switch (Plugin.AimAction.Value)
            {
                case VisirAimAction.Block:
                    want = GameActionType.Block;
                    break;
                case VisirAimAction.Fire:
                    want = GameActionType.Fire;
                    break;
            }
            if (want == aimListenerType)
            {
                return;
            }
            UnregisterAim();
            if (want == null)
            {
                return;
            }
            try
            {
                ServiceLocator.GetService<GameActionService>().AddListener(want.Value, AimHandler);
                aimListenerType = want;
                Plugin.Log.LogInfo($"Aim: listening to the game action {want.Value}");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Aim: can't listen to the game's " + want.Value + ": " + e.Message);
            }
        }

        private static void UnregisterAim()
        {
            aimActionHeld = false;
            if (aimListenerType == null)
            {
                return;
            }
            try
            {
                ServiceLocator.GetService<GameActionService>()?.RemoveListener(aimListenerType.Value, AimHandler);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Aim: failed to remove the listener: " + e.Message);
            }
            aimListenerType = null;
        }

        private static void TickAim(bool wanted)
        {
            float time = Mathf.Max(0.05f, Plugin.AimTime.Value);
            if (!wanted && looking)
            {
                StopLooking();
            }
            aim = Mathf.MoveTowards(aim, wanted ? 1f : 0f, Time.deltaTime / time);
            if (aim <= 0f)
            {
                eyeRollChosen = false;
            }
            if (wanted && aim >= 1f && !looking)
            {
                StartLooking();
            }
        }

        internal static bool CloudBoostWanted()
        {
            switch (Plugin.CloudBoostWhen.Value)
            {
                case CloudBoostMode.Looking:
                    return ctl != null && looking;
                case CloudBoostMode.InHands:
                    return ctl != null && (phase == Phase.Drawing || phase == Phase.Holding);
                default:
                    return false;
            }
        }

        private static void StartLooking()
        {
            looking = true;
            if (firstLookFrames < 0 && Plugin.VerboseLog.Value)
            {
                firstLookFrames = 8;
            }
            UpdateVisibility();
            if (Plugin.VerboseLog.Value)
            {
                Plugin.Log.LogInfo("Aim: raised, looking through the Visir");
            }
        }

        // Renderers disabled by the mod (Renderer.enabled, not SetActive, so as not to fight the weapon controllers),
        // and enabled back only by the mod.
        private static readonly List<Renderer> hiddenHands = new List<Renderer>();
        private static readonly List<Renderer> hiddenVisir = new List<Renderer>();

        internal static void UpdateVisibility()
        {
            bool drawn = ctl != null && phase != Phase.None;
            SetHidden(hiddenHands, drawn && (Plugin.HideHands.Value || looking), pivot?.HandsGeometry, pivot?.SleevesGeometry);
            SetHidden(hiddenVisir, drawn && looking && Plugin.HideVisirAtEye.Value, pivot?.VisirGeometry, null);
        }

        private static void SetHidden(List<Renderer> hidden, bool hide, GameObject a, GameObject b)
        {
            if (hide && hidden.Count > 0)
            {
                return; // already hidden
            }
            if (!hide)
            {
                foreach (Renderer r in hidden)
                {
                    if (r != null)
                    {
                        r.enabled = true;
                    }
                }
                hidden.Clear();
                return;
            }
            foreach (GameObject go in new[] { a, b })
            {
                if (go == null)
                {
                    continue;
                }
                foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
                {
                    if (r != null && r.enabled)
                    {
                        r.enabled = false;
                        hidden.Add(r);
                    }
                }
            }
        }

        private static void StopLooking()
        {
            if (!looking)
            {
                return;
            }
            looking = false;
            UpdateVisibility();
            if (Plugin.VerboseLog.Value)
            {
                Plugin.Log.LogInfo("Aim: lowered from the eye");
            }
        }

        // The game camera copies PivotPlayer.AnimatedCameraBone (FirstPersonCameraController), and the mouse pitch goes
        // to CameraControllingBone, an ancestor of both that bone and the hands. The camera runs in UpdateService.LateUpdate,
        // which may come after this mod's LateUpdate: then the bones here are still without this frame's pitch while the
        // camera transform has last frame's, and the pitch applied afterwards turned the Visir (placed from the camera)
        // once more, so where it ended up on screen depended on the vertical angle (earlier builds). Placing it from the bone
        // keeps it right whatever runs first.
        private static Transform EyeBone(Camera cam, out string what)
        {
            Transform bone = pivot != null ? pivot.AnimatedCameraBone : null;
            if (bone != null)
            {
                what = "AnimatedCameraBone";
                return bone;
            }
            what = "camera";
            return cam.transform;
        }

        private static bool loggedEye;

        // After the hand placement: moves the model (in world space) from where the hand holds it towards the eye, its
        // eyepiece at EyeOffset from the camera and the lens pointing ahead.
        // FoldOnHolster = Lower: on top of the hand placement (set anew every frame), move the Visir down and a little
        // right in the camera's frame, easing in so that the folding is seen first, and tilt it a little.
        private static void ApplyLowering()
        {
            if (!lowering || rig == null || placedAt != VisirPlacement.Hand)
            {
                return;
            }
            Camera cam = GameCamera.Instance != null ? GameCamera.Instance.Camera : null;
            if (cam == null)
            {
                return;
            }
            float p = Mathf.Clamp01((LowerProgress - LowerStartAt) / (1f - LowerStartAt));
            float e = p * p;
            Transform c = cam.transform;
            rig.position += (-c.up + 0.2f * c.right) * (LowerDistance * e);
            rig.rotation = Quaternion.AngleAxis(LowerTilt * e, c.right) * rig.rotation;
        }

        private static void ApplyAim()
        {
            if (aim <= AimLeaveHand || rig == null)
            {
                return;
            }
            Camera cam = GameCamera.Instance != null ? GameCamera.Instance.Camera : null;
            if (cam == null)
            {
                return;
            }
            Transform c = EyeBone(cam, out string eyeWhat);
            if (!loggedEye && Plugin.VerboseLog.Value)
            {
                loggedEye = true;
                Plugin.Log.LogInfo($"Aim: placing from the {eyeWhat}; now it differs from the camera transform by " +
                                   $"{Vector3.Distance(c.position, cam.transform.position):0.000} m and {Quaternion.Angle(c.rotation, cam.transform.rotation):0.0} degrees " +
                                   $"(camera pitch {Mathf.DeltaAngle(0f, cam.transform.eulerAngles.x):0.0}; non-zero = the camera is updated after the mod)");
            }
            Vector3 handPos = rig.position;
            Quaternion handRot = rig.rotation;
            Quaternion eyeRot = c.rotation * Quaternion.Euler(Plugin.AimRotation.Value);
            if (!eyeRollChosen)
            {
                // The model is round along its axis: of the two ways up, take the one closer to how the hand holds it,
                // so that it doesn't spin on the way.
                Quaternion flipped = eyeRot * Quaternion.Euler(0f, 0f, 180f);
                eyeRollFlipped = Quaternion.Angle(handRot, flipped) < Quaternion.Angle(handRot, eyeRot);
                eyeRollChosen = true;
            }
            if (eyeRollFlipped)
            {
                eyeRot *= Quaternion.Euler(0f, 0f, 180f);
            }
            Vector3 eyeOffset = Plugin.AimEyeOffset.Value;
            eyeOffset.z = Mathf.Max(eyeOffset.z, cam.nearClipPlane + 0.005f);
            float scale = rig.lossyScale.z;
            Vector3 eyePos;
            float screenY = Plugin.LensScreenY.Value;
            if (screenY >= 0f)
            {
                // The Visir lies along the ray from the camera through the lens centre, so the lens is square to the
                // view (its circle seen face on), the eyepiece EyeOffset.z away; the ray goes through screenY in the
                // middle across. At 0.5 it is the camera's axis: there the camera's projection (the lens glass) and the
                // first-person one of the hands shader (the body, ProtagonistShadersSettings: its own field of view) agree.
                float lensDistance = eyeOffset.z + (lensZ - eyepieceZ) * scale;
                float centre = Mathf.Atan((2f * screenY - 1f) * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad));
                Vector3 dir = c.rotation * Quaternion.AngleAxis(-centre * Mathf.Rad2Deg, Vector3.right) * Vector3.forward;
                eyeRot = Quaternion.LookRotation(dir, c.up) * Quaternion.Euler(Plugin.AimRotation.Value);
                if (eyeRollFlipped)
                {
                    eyeRot *= Quaternion.Euler(0f, 0f, 180f);
                }
                Vector3 lensCentre = c.position + dir * lensDistance;
                eyePos = lensCentre - eyeRot * new Vector3(0f, 0f, lensZ * scale);
            }
            else
            {
                Vector3 eyepiece = c.position + c.rotation * eyeOffset;
                eyePos = eyepiece - eyeRot * new Vector3(0f, 0f, eyepieceZ * scale);
            }
            float b = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(AimLeaveHand, 1f, aim));
            rig.SetPositionAndRotation(Vector3.Lerp(handPos, eyePos, b), Quaternion.Slerp(handRot, eyeRot, b));
        }

        // --- the lens glass and motion vectors ---

        private static Material glassMaterial;
        private static int glassOriginalQueue = -2;

        private static void ApplyGlassQueue()
        {
            try
            {
                if (smr == null && !FindRig())
                {
                    return;
                }
                if (glassMaterial == null)
                {
                    // Renderer.materials makes this renderer's own copies (the hands prefab is the player's only).
                    glassMaterial = smr.materials.FirstOrDefault(m => m != null && m.name.StartsWith("Glass", StringComparison.OrdinalIgnoreCase));
                    if (glassMaterial == null)
                    {
                        Plugin.Log.LogWarning("Visir glass material not found");
                        return;
                    }
                    glassOriginalQueue = glassMaterial.renderQueue;
                }
                int want = Plugin.GlassQueue.Value > 0 ? Plugin.GlassQueue.Value : glassOriginalQueue;
                if (glassMaterial.renderQueue != want)
                {
                    glassMaterial.renderQueue = want;
                    Plugin.Log.LogInfo($"Visir glass '{glassMaterial.name}' ({glassMaterial.shader?.name}) render queue {want} (was {glassOriginalQueue})");
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Visir glass queue: " + e.Message);
            }
        }

        // --- the eyepiece overlay ---

        private const string OverlayFile = "visir-overlay.png";
        // The circle's diameter in the picture, as a part of its width (the PNG is 2048 px with a 2000 px circle).
        private const float OverlayCircle = 2000f / 2048f;
        private static Texture2D overlay;
        private static Texture2D black;
        private static bool overlayMissing;

        internal static void DrawOverlay()
        {
            if (fx <= 0.001f || !Plugin.Overlay.Value || overlayMissing || Event.current.type != EventType.Repaint)
            {
                return;
            }
            if (overlay == null && !LoadOverlay())
            {
                return;
            }
            float d = Screen.height * Plugin.OverlaySize.Value / OverlayCircle;
            var rect = new Rect((Screen.width - d) * 0.5f, (Screen.height - d) * 0.5f, d, d);
            Color old = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, Mathf.Clamp01(fx));
            GUI.DrawTexture(rect, overlay, ScaleMode.StretchToFill, true);
            // Black outside the picture (the screen is wider than the circle).
            if (black == null)
            {
                // Texture2D.blackTexture is transparent black.
                black = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                black.SetPixel(0, 0, Color.black);
                black.Apply();
            }
            if (rect.xMin > 0f)
            {
                GUI.DrawTexture(new Rect(0f, 0f, Mathf.Ceil(rect.xMin) + 1f, Screen.height), black);
                GUI.DrawTexture(new Rect(Mathf.Floor(rect.xMax) - 1f, 0f, Screen.width - rect.xMax + 2f, Screen.height), black);
            }
            if (rect.yMin > 0f)
            {
                GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Mathf.Ceil(rect.yMin) + 1f), black);
                GUI.DrawTexture(new Rect(0f, Mathf.Floor(rect.yMax) - 1f, Screen.width, Screen.height - rect.yMax + 2f), black);
            }
            GUI.color = old;
        }

        private static bool LoadOverlay()
        {
            try
            {
                byte[] data = null;
                string source;
                string file = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? "", OverlayFile);
                if (System.IO.File.Exists(file))
                {
                    data = System.IO.File.ReadAllBytes(file);
                    source = file;
                }
                else
                {
                    using (System.IO.Stream stream = typeof(Plugin).Assembly.GetManifestResourceStream(OverlayFile))
                    {
                        if (stream != null)
                        {
                            data = new byte[stream.Length];
                            int read = 0;
                            while (read < data.Length)
                            {
                                int n = stream.Read(data, read, data.Length - read);
                                if (n <= 0)
                                {
                                    break;
                                }
                                read += n;
                            }
                        }
                    }
                    source = "built in";
                }
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
                if (data == null || !tex.LoadImage(data, true))
                {
                    UnityEngine.Object.Destroy(tex);
                    overlayMissing = true;
                    Plugin.Log.LogWarning("Visir overlay picture not found or not a PNG; overlay off");
                    return false;
                }
                tex.anisoLevel = 4;
                overlay = tex;
                Plugin.Log.LogInfo($"Visir overlay loaded ({source}): {tex.width}x{tex.height}");
                return true;
            }
            catch (Exception e)
            {
                overlayMissing = true;
                Plugin.Log.LogWarning("Visir overlay failed to load, overlay off: " + e.Message);
                return false;
            }
        }

        internal static void ReloadOverlay()
        {
            if (overlay != null)
            {
                UnityEngine.Object.Destroy(overlay);
            }
            overlay = null;
            overlayMissing = false;
        }

        // --- the draw key ---

        internal static void ToggleByKey(IEntity player)
        {
            AttackerPlayerComponent attacker = player.GetComponent<AttackerPlayerComponent>();
            PlayerWeaponServiceNew weapons = attacker?.GetPlayerWeaponService();
            if (weapons == null)
            {
                Plugin.Log.LogWarning("Draw key: no weapon service on the player");
                return;
            }
            if (!PlayerUtility.IsPlayerCanControlling)
            {
                Plugin.Log.LogInfo("Draw key: the player can't act now (paused, window open or cutscene)");
                return;
            }
            if (weapons.KindBase == WeaponKind.Visir)
            {
                Plugin.Log.LogInfo("Draw key: holster requested (HandsHolster)");
                drawRequestedAt = -100f;
                lastWasVisir = true;
                attacker.HandsHolster();
                return;
            }
            Plugin.Log.LogInfo("Draw key: Visir requested (no inventory item)");
            DrawVisir(player, attacker, weapons);
        }

        private static void DrawVisir(IEntity player, AttackerPlayerComponent attacker, PlayerWeaponServiceNew weapons)
        {
            bool first = MarkReceived(player);
            SetUnholstered(attacker, true);
            drawRequestedAt = Time.unscaledTime;
            weapons.SetWeapon(WeaponKind.Visir, null);
            if (first)
            {
                OnFirstDraw();
            }
        }

        // --- the game's holster / unholster key (Q) ---

        // The Visir was the last thing in the hands (put away by Q or by DrawKey, no other weapon drawn since).
        private static bool lastWasVisir;

        // ControllerComponent.UnholsterListener: weapon in the hands -> HandsHolster; hands empty -> HandsUnholster, which
        // draws the current slot's weapon and knows nothing of the Visir. Bring the Visir back if it was the last one.
        internal static bool OnUnholsterKey(ControllerComponent controller, bool down, ref bool result)
        {
            if (!down || InputServices.InputService.Instance.JoystickUsed || !PlayerUtility.IsPlayerCanControlling)
            {
                return true;
            }
            AttackerPlayerComponent attacker = controller.Owner?.GetComponent<AttackerPlayerComponent>();
            if (attacker == null || !IsPlayers(attacker))
            {
                return true;
            }
            if (attacker.IsUnholstered)
            {
                if (KeepsWeapon)
                {
                    lastWasVisir = true;
                    drawRequestedAt = -100f;
                    Plugin.Log.LogInfo("Holster key with the Visir drawn: holstering it, the key brings it back");
                }
                return true;
            }
            PlayerWeaponServiceNew weapons = attacker.GetPlayerWeaponService();
            if (!lastWasVisir || weapons == null)
            {
                return true;
            }
            Plugin.Log.LogInfo("Holster key: bringing the Visir back");
            DrawVisir(controller.Owner, attacker, weapons);
            result = true;
            return false;
        }

        // --- keeping it drawn ---

        private static float drawRequestedAt = -100f;
        private static readonly AccessTools.FieldRef<AttackerPlayerComponent, WeaponKind[]> SlotWeapons =
            AccessTools.FieldRefAccess<AttackerPlayerComponent, WeaponKind[]>("avaliableWeapons");
        private static readonly AccessTools.FieldRef<AttackerPlayerComponent, int> LastNumberKey =
            AccessTools.FieldRefAccess<AttackerPlayerComponent, int>("lastAlphaNumericalWeapon");
        private static readonly System.Reflection.MethodInfo CurrentWeaponSetter =
            AccessTools.PropertySetter(typeof(AttackerPlayerComponent), nameof(AttackerPlayerComponent.currentWeapon));

        // The Visir is drawn, being drawn, or was asked for a moment ago (the switch may wait for another weapon's holster).
        internal static bool KeepsWeapon =>
            (ctl != null && (phase == Phase.Drawing || phase == Phase.Holding)) || Time.unscaledTime - drawRequestedAt < 2f;

        internal static void SetUnholstered(AttackerPlayerComponent attacker, bool value)
        {
            IsUnholsteredSetter?.Invoke(attacker, new object[] { value });
        }

        internal static bool IsPlayers(AttackerPlayerComponent attacker)
        {
            try
            {
                return ReferenceEquals(attacker?.Owner, ServiceLocator.GetService<ISimulation>()?.Player);
            }
            catch (Exception)
            {
                return false;
            }
        }

        // Number keys 1-4 while the Visir is in the hands. The game toggles (holsters) when the key's slot is already the
        // current one, and the Visir taken out with DrawKey leaves the current slot as it was: draw the slot's weapon instead.
        internal static bool OnNumberKey(AttackerPlayerComponent attacker, int index)
        {
            if (!KeepsWeapon || !IsPlayers(attacker))
            {
                return true;
            }
            WeaponKind[] kinds = SlotWeapons(attacker);
            if (kinds == null || index < 0 || index >= kinds.Length || kinds[index] == WeaponKind.Unknown || CurrentWeaponSetter == null)
            {
                return true; // empty slot: as the game does (fists, or holster on the second press)
            }
            Plugin.Log.LogInfo($"Weapon key {index + 1} with the Visir drawn: switching to {kinds[index]}");
            drawRequestedAt = -100f;
            CurrentWeaponSetter.Invoke(attacker, new object[] { index });
            LastNumberKey(attacker) = index;
            attacker.HandsUnholster();
            return false;
        }

        // ResetWeaponNode (blueprints) -> PlayerVisirWeaponController.Reset -> PlayerAnimatorState.ResetAnimator: the
        // "Reset" trigger takes the hands state machine back to Default, so the borrowed hand pose would drop the hand.
        internal static void OnReset(PlayerVisirWeaponController controller)
        {
            if (!ReferenceEquals(controller, ctl) || animator == null || (phase != Phase.Drawing && phase != Phase.Holding))
            {
                return;
            }
            Plugin.Log.LogInfo("Visir controller reset (ResetWeapon): raising the hand again");
            if (pose == VisirPose.VisirLayer)
            {
                if (visirLayer >= 0)
                {
                    animator.SetInteger(ControlHash, ControlVisir);
                    animator.Play(VisirUnholsterHash, visirLayer, 0f);
                }
            }
            else
            {
                animator.ResetTrigger("Triggers/Holster");
                animator.SetTrigger("Triggers/Unholster");
            }
        }

        // --- extras ---

        // "The player has got the Visir in this game": the boolean player parameter Visir (ParameterNameEnum.Visir = 36, in
        // Player_Entity and every player variant, read by nothing in the game or its scripts). Parameters are saved by
        // name when they differ from the template, so it stays with the save; without the mod it is ignored. If a player
        // has no such parameter, the mod remembers it until the game is closed.
        private static readonly HashSet<IEntity> receivedNoParameter = new HashSet<IEntity>();

        // True the first time in this game (and marks it).
        private static bool MarkReceived(IEntity player)
        {
            try
            {
                IParameter<bool> parameter = player.GetComponent<ParametersComponent>()?.GetByName<bool>(ParameterNameEnum.Visir);
                if (parameter != null)
                {
                    if (parameter.Value)
                    {
                        return false;
                    }
                    parameter.Value = true;
                    return true;
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("The player's Visir parameter: " + e.Message);
            }
            return receivedNoParameter.Add(player);
        }

        internal static bool Received(IEntity player)
        {
            IParameter<bool> parameter = player?.GetComponent<ParametersComponent>()?.GetByName<bool>(ParameterNameEnum.Visir);
            return parameter != null ? parameter.Value : receivedNoParameter.Contains(player);
        }

        private static bool IsMarbleNest()
        {
            try
            {
                return string.Equals(InstanceByRequest<GameDataService>.Instance.GetCurrentGameData()?.Name, "MarbleNest",
                    StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }

        // As if the item had been received: the game's item notification with the Visir's icon, and the thanks.
        private static void OnFirstDraw()
        {
            bool marbleNest = IsMarbleNest();
            Plugin.Log.LogInfo($"First draw of the Visir in this game (Marble Nest: {marbleNest})");
            try
            {
                IEntity template = VisirTemplate.Get();
                if (template != null)
                {
                    ServiceLocator.GetService<NotificationService>()?.AddNotify(NotificationEnum.ItemRecieve, template);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Item notification failed: " + e.Message);
            }
            if (Plugin.ThanksMessage.Value && !marbleNest)
            {
                Plugin.ShowThanks();
            }
        }

        private static AudioClip sound;
        private static bool soundMissing;

        private static void PlaySound()
        {
            if (!Plugin.Sound.Value || soundMissing)
            {
                return;
            }
            try
            {
                if (sound == null)
                {
                    sound = Resources.Load<AudioClip>("audio/sounds/ui/headupdisplay/vizir_on_off_sound");
                    if (sound == null)
                    {
                        soundMissing = true;
                        Plugin.Log.LogWarning("Sound vizir_on_off_sound not found");
                        return;
                    }
                }
                SoundUtility.PlayAudioClip2D(sound, ScriptableObjectInstance<GameSettingsData>.Instance?.ProtagonistHitsMixer,
                    Plugin.SoundVolume.Value, 0f, usePause: false, "Pathologic2Visir");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Failed to play the Visir sound: " + e);
            }
        }

        private static VisirCameraFx fxComponent;
        private static Shader fxShader;
        private static bool fxBroken;
        private static bool fxOn;

        private static bool LoadFxShader()
        {
            if (fxShader != null)
            {
                return true;
            }
            if (fxBroken)
            {
                return false;
            }
            fxShader = Resources.Load<Shader>("shaders/effects/camera/vizir/vizir");
            if (fxShader == null || !fxShader.isSupported)
            {
                fxBroken = true;
                fxShader = null;
                Plugin.Log.LogWarning("Vizir camera shader not found or not supported; camera effect off");
                return false;
            }
            Plugin.Log.LogInfo("Vizir camera shader loaded: " + fxShader.name);
            return true;
        }

        // The first look used to load everything at once: the eyepiece picture (a 2048 px PNG decoded with mipmaps), the
        // camera shader from Resources, and its first draw (the driver builds the shader then). Done once at game start,
        // in the menu, instead; the shader is drawn once into a tiny render texture.
        internal static void Preload()
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var parts = new List<string>();
            try
            {
                if (Plugin.Overlay.Value && overlay == null && !overlayMissing)
                {
                    long t = watch.ElapsedMilliseconds;
                    LoadOverlay();
                    parts.Add($"overlay {watch.ElapsedMilliseconds - t} ms");
                }
                if (Plugin.CameraEffect.Value && LoadFxShader())
                {
                    long t = watch.ElapsedMilliseconds;
                    var material = new Material(fxShader) { hideFlags = HideFlags.HideAndDontSave };
                    RenderTexture a = RenderTexture.GetTemporary(16, 16, 0);
                    RenderTexture b = RenderTexture.GetTemporary(16, 16, 0);
                    material.SetFloat("_Intensity", 1f);
                    Graphics.Blit(a, b, material);
                    RenderTexture.ReleaseTemporary(a);
                    RenderTexture.ReleaseTemporary(b);
                    UnityEngine.Object.Destroy(material);
                    parts.Add($"camera shader {watch.ElapsedMilliseconds - t} ms");
                }
                if (Plugin.Sound.Value && sound == null && !soundMissing)
                {
                    sound = Resources.Load<AudioClip>("audio/sounds/ui/headupdisplay/vizir_on_off_sound");
                    parts.Add("sound");
                }
                if (black == null)
                {
                    black = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                    black.SetPixel(0, 0, Color.black);
                    black.Apply();
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Preload failed (loaded on first use instead): " + e.Message);
            }
            Plugin.Log.LogInfo($"Preloaded for the first look in {watch.ElapsedMilliseconds} ms: {string.Join(", ", parts.ToArray())}");
        }

        // Diagnostics: the frame times right after the first look of the session.
        private static int firstLookFrames = -1;
        private static readonly List<string> firstLookTimes = new List<string>();

        private static void TickFirstLookLog()
        {
            if (firstLookFrames <= 0)
            {
                return;
            }
            firstLookTimes.Add($"{Time.unscaledDeltaTime * 1000f:0}");
            if (--firstLookFrames == 0)
            {
                Plugin.Log.LogInfo("First look, frame times (ms): " + string.Join(" ", firstLookTimes.ToArray()));
            }
        }

        private static void SetFx(float intensity)
        {
            bool on = intensity > 0.001f && !fxBroken;
            if (on != fxOn)
            {
                fxOn = on;
                if (Plugin.VerboseLog.Value)
                {
                    Plugin.Log.LogInfo("Camera effect " + (on ? "on" : "off"));
                }
            }
            if (!on)
            {
                // Disabled: OnRenderImage is not called, the camera's effect chain is as in vanilla.
                if (fxComponent != null && fxComponent.enabled)
                {
                    fxComponent.enabled = false;
                }
                return;
            }
            Camera cam = GameCamera.Instance != null ? GameCamera.Instance.Camera : null;
            if (cam == null)
            {
                return;
            }
            if (!LoadFxShader())
            {
                return;
            }
            if (fxComponent == null || fxComponent.gameObject != cam.gameObject)
            {
                fxComponent = cam.GetComponent<VisirCameraFx>() ?? cam.gameObject.AddComponent<VisirCameraFx>();
                fxComponent.Init(fxShader);
            }
            fxComponent.Intensity = intensity;
            if (!fxComponent.enabled)
            {
                fxComponent.enabled = true;
            }
        }

        // --- diagnostics ---

        private static string StateName(int layer)
        {
            if (layer < 0)
            {
                return "-";
            }
            AnimatorStateInfo st = animator.GetCurrentAnimatorStateInfo(layer);
            string layerName = animator.GetLayerName(layer);
            foreach (string s in StateNames)
            {
                if (st.fullPathHash == Animator.StringToHash(layerName + "." + s))
                {
                    return $"{s}@{st.normalizedTime:0.00}";
                }
            }
            return $"#{st.shortNameHash}@{st.normalizedTime:0.00}";
        }

        private static void LogState(string tag)
        {
            if (!Plugin.VerboseLog.Value || animator == null)
            {
                return;
            }
            try
            {
                GameObject geo = pivot?.VisirGeometry;
                Renderer r = geo != null ? geo.GetComponent<Renderer>() : null;
                GameObject hands = pivot?.HandsGeometry;
                string poseInfo = poseLayer >= 0 && poseLayer != visirLayer
                    ? $"'{poseLayerName}' weight {animator.GetLayerWeight(poseLayer):0.00} state {StateName(poseLayer)}, "
                    : "";
                string visirInfo = visirLayer >= 0 ? $"'{VisirLayerName}' weight {animator.GetLayerWeight(visirLayer):0.00} state {StateName(visirLayer)}" : "no Visir layer";
                Plugin.Log.LogInfo($"[{tag}] phase {phase}, current weapon {service?.KindBase}, switch completed {switchCompleted}; " +
                                   poseInfo + visirInfo + "; " +
                                   $"Visir_Geo {(geo == null ? "NOT FOUND" : $"active {geo.activeInHierarchy}, renderer {(r == null ? "none" : $"enabled {r.enabled}, visible {r.isVisible}")}")}; " +
                                   $"hands {(hands == null ? "?" : hands.activeInHierarchy.ToString())}; placement {placedAt}");
                if (geo != null && geo.activeInHierarchy)
                {
                    bool v = ModelVisible(out string info);
                    Plugin.Log.LogInfo($"[{tag}] model on screen: {v}; {info}");
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("LogState failed: " + e.Message);
            }
        }

        internal static void LogDiagnostics(IEntity player)
        {
            try
            {
                GameObject go = ((IEntityView)player).GameObject;
                PivotPlayer p = go != null ? go.GetComponent<PivotPlayer>() : null;
                Animator a = go != null ? go.GetComponent<Animator>() : null;
                string layers = a == null ? "no animator" : string.Join(", ", new[] { VisirLayerName, LayerName(Plugin.Pose.Value) }
                    .Distinct().Select(n => $"'{n}' = {a.GetLayerIndex(n)}").ToArray());
                AttackerPlayerComponent attacker = player.GetComponent<AttackerPlayerComponent>();
                string slots = attacker == null ? "?" : string.Join(", ", attacker.AvailableWeaponItems.Select((e, i) => i + "=" + (e?.Name ?? "-")).ToArray());
                Plugin.Log.LogInfo($"Game loaded ({InstanceByRequest<GameDataService>.Instance.GetCurrentGameData()?.Name}). Player object '{go?.name}', " +
                                   $"animator '{a?.runtimeAnimatorController?.name}': {layers}; " +
                                   $"PivotPlayer: VisirGeometry {(p?.VisirGeometry != null ? "found" : "NOT FOUND")}; " +
                                   $"weapon slots: {slots}; Visir received in this game: {Received(player)}; " +
                                   $"camera bones: controlling '{(p?.CameraControllingBone != null ? Path(p.CameraControllingBone) : "?")}', " +
                                   $"animated '{(p?.AnimatedCameraBone != null ? Path(p.AnimatedCameraBone) : "?")}'");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Diagnostics failed: " + e.Message);
            }
        }
    }

    // A pose for the right arm only, taken from a clip of the hands animator. The animator itself can't do it: its layers
    // have no avatar masks, so a block state moves both arms. Instead the clip is played onto a bare copy of the right
    // arm's bones (same names and paths under an empty root with its own Animator, no renderers) by a manually evaluated
    // PlayableGraph, and the live right arm bones are blended towards that copy after the animator has written this
    // frame's pose. (AnimationClip.SampleAnimation moves nothing in the built game: these clips can only be played by an
    // Animator.)
    internal sealed class RightArmPose
    {
        private const string TopBone = "Scapula_R";
        private const string FallbackTopBone = "Shoulder_R";
        private const string ClipPathRoot = "Camera_Base";

        private GameObject shadowRoot;
        private PlayableGraph graph;
        private AnimationClipPlayable clipPlayable;
        private readonly Transform[] live;
        private readonly Transform[] shadow;
        private readonly AnimationClip clip;
        private bool loggedFirst;
        private int evaluated;
        internal readonly string Description;

        private RightArmPose(GameObject shadowRoot, Transform[] live, Transform[] shadow, AnimationClip clip, string description)
        {
            this.shadowRoot = shadowRoot;
            this.live = live;
            this.shadow = shadow;
            this.clip = clip;
            Description = description;
            Animator shadowAnimator = shadowRoot.AddComponent<Animator>();
            shadowAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            shadowAnimator.applyRootMotion = false;
            graph = PlayableGraph.Create("Pathologic2Visir_RightArmPose");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            AnimationPlayableOutput output = AnimationPlayableOutput.Create(graph, "RightArm", shadowAnimator);
            clipPlayable = AnimationClipPlayable.Create(graph, clip);
            clipPlayable.SetApplyFootIK(false);
            output.SetSourcePlayable(clipPlayable);
            graph.Play();
        }

        internal static RightArmPose Create(Animator animator, Transform handBone, string clipName, out string error)
        {
            error = null;
            Transform root = animator.transform;
            if (handBone == null)
            {
                error = "the right hand bone was not found";
                return null;
            }
            Transform top = null;
            for (Transform t = handBone; t != null && t != root; t = t.parent)
            {
                if (t.name == TopBone)
                {
                    top = t;
                    break;
                }
                if (t.name == FallbackTopBone)
                {
                    top = t; // keep going: Scapula_R is above it
                }
            }
            if (top == null)
            {
                error = $"no {TopBone} / {FallbackTopBone} above {handBone.name}";
                return null;
            }
            AnimationClip clip = animator.runtimeAnimatorController != null
                ? animator.runtimeAnimatorController.animationClips.FirstOrDefault(c => c != null && c.name == clipName)
                : null;
            if (clip == null)
            {
                error = $"animator '{animator.runtimeAnimatorController?.name}' has no clip '{clipName}'";
                return null;
            }

            var chain = new List<Transform>();
            Transform p = top.parent;
            for (; p != null && p != root; p = p.parent)
            {
                chain.Insert(0, p);
            }
            if (p != root)
            {
                error = top.name + " is not under the animator";
                return null;
            }
            // The hands clips bind paths from Camera_Base ("Camera_Base/Main/DeformationSystem/..."), without the
            // MoveRoot that the 2.1 hands prefab has above it (the player's Avatar maps them); the copy must match the clips.
            int start = chain.FindIndex(c => c.name == ClipPathRoot);
            if (start > 0)
            {
                chain.RemoveRange(0, start);
            }

            var shadowRoot = new GameObject("Pathologic2Visir_RightArmPose") { hideFlags = HideFlags.HideAndDontSave };
            Transform parent = shadowRoot.transform;
            foreach (Transform c in chain)
            {
                parent = MakeNode(c, parent);
            }
            var live = new List<Transform>();
            var shadow = new List<Transform>();
            Mirror(top, parent, live, shadow);
            string path = string.Join("/", chain.Select(c => c.name).ToArray()) + "/" + top.name;
            return new RightArmPose(shadowRoot, live.ToArray(), shadow.ToArray(), clip,
                $"clip '{clip.name}' ({clip.length:0.##} s, legacy {clip.legacy}), {live.Count} bones from '{path}'");
        }

        private static Transform MakeNode(Transform source, Transform parent)
        {
            var go = new GameObject(source.name) { hideFlags = HideFlags.HideAndDontSave };
            Transform t = go.transform;
            t.SetParent(parent, false);
            t.localPosition = source.localPosition;
            t.localRotation = source.localRotation;
            t.localScale = source.localScale;
            return t;
        }

        private static void Mirror(Transform source, Transform parent, List<Transform> live, List<Transform> shadow)
        {
            // The Visir's own skeleton hangs under the hand; it is placed by the mod, not by clips.
            if (source.name.StartsWith("Visir", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            Transform copy = MakeNode(source, parent);
            live.Add(source);
            shadow.Add(copy);
            for (int i = 0; i < source.childCount; i++)
            {
                Mirror(source.GetChild(i), copy, live, shadow);
            }
        }

        // weight 0: the animator's pose; 1: the clip's pose. Bones the clip doesn't animate keep the animator's pose.
        internal void Apply(float weight, float time, out string firstFrameInfo)
        {
            firstFrameInfo = null;
            if (shadowRoot == null)
            {
                return;
            }
            for (int i = 0; i < live.Length; i++)
            {
                if (live[i] == null)
                {
                    return; // the player object is being destroyed
                }
                shadow[i].localPosition = live[i].localPosition;
                shadow[i].localRotation = live[i].localRotation;
            }
            float length = clip.length > 0f ? clip.length : 1f;
            clipPlayable.SetTime(Mathf.Repeat(time, length));
            graph.Evaluate(0f);

            // Checked on the third frame, in case the graph binds the Animator only on its first evaluation.
            if (!loggedFirst && ++evaluated >= 3)
            {
                loggedFirst = true;
                int moved = 0;
                float maxAngle = 0f;
                string maxBone = "-";
                for (int i = 0; i < live.Length; i++)
                {
                    float a = Quaternion.Angle(live[i].localRotation, shadow[i].localRotation);
                    if (a > 0.5f || (live[i].localPosition - shadow[i].localPosition).sqrMagnitude > 1e-6f)
                    {
                        moved++;
                    }
                    if (a > maxAngle)
                    {
                        maxAngle = a;
                        maxBone = live[i].name;
                    }
                }
                firstFrameInfo = $"the clip moves {moved} of {live.Length} bones away from the current pose, most '{maxBone}' by {maxAngle:0.#} degrees" +
                                 (moved == 0 ? " (nothing: the clip may not sample onto these bones)" : "");
            }

            if (weight <= 0f)
            {
                return;
            }
            for (int i = 0; i < live.Length; i++)
            {
                Transform l = live[i];
                Transform s = shadow[i];
                l.localRotation = Quaternion.Slerp(l.localRotation, s.localRotation, weight);
                l.localPosition = Vector3.Lerp(l.localPosition, s.localPosition, weight);
            }
        }

        internal void Dispose()
        {
            if (graph.IsValid())
            {
                graph.Destroy();
            }
            if (shadowRoot != null)
            {
                UnityEngine.Object.Destroy(shadowRoot);
                shadowRoot = null;
            }
        }
    }

    // Full-screen pass with the game's unused Vizir shader. Its pixel shader (DX11 disassembly):
    // out = lerp(c, float4(2 * c.b, c.g, 2 * c.r, 0), _Intensity).
    internal sealed class VisirCameraFx : MonoBehaviour
    {
        private static readonly int IntensityId = Shader.PropertyToID("_Intensity");
        private Material material;
        internal float Intensity;

        internal void Init(Shader shader)
        {
            if (material == null)
            {
                material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            }
        }

        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            if (material == null || Intensity <= 0f)
            {
                Graphics.Blit(source, destination);
                return;
            }
            material.SetFloat(IntensityId, Intensity);
            Graphics.Blit(source, destination, material);
        }

        private void OnDestroy()
        {
            if (material != null)
            {
                Destroy(material);
            }
        }
    }

    // Debug: copies the camera's motion vector buffer (BuiltinRenderTextureType.MotionVectors, RGHalf, in UV units per
    // frame) before the image effects of one frame and saves it as a PNG: 0.5 grey = no motion, red / green = x / y.
    internal static class MotionVectorDump
    {
        private const float Scale = 40f;
        private static Camera camera;
        private static CommandBuffer buffer;
        private static RenderTexture target;
        private static int frames;
        private static string stamp;

        internal static void Request()
        {
            if (buffer != null)
            {
                return;
            }
            Camera cam = GameCamera.Instance != null ? GameCamera.Instance.Camera : null;
            if (cam == null)
            {
                Plugin.Message("Motion vectors: no game camera");
                return;
            }
            int w = cam.pixelWidth;
            int h = cam.pixelHeight;
            target = new RenderTexture(w, h, 0, RenderTextureFormat.RGHalf) { name = "Pathologic2Visir_MotionVectors" };
            target.Create();
            buffer = new CommandBuffer { name = "Pathologic2Visir_MotionVectorDump" };
            buffer.Blit(BuiltinRenderTextureType.MotionVectors, target);
            camera = cam;
            camera.AddCommandBuffer(CameraEvent.BeforeImageEffects, buffer);
            frames = 2;
            stamp = DateTime.Now.ToString("HHmmss");
            Plugin.Log.LogInfo($"Motion vectors: dump requested, {w}x{h}, depthTextureMode {cam.depthTextureMode}, camera '{cam.name}'");
        }

        private static string Dir()
        {
            string dir = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "visir-debug");
            System.IO.Directory.CreateDirectory(dir);
            return dir;
        }

        internal static void Tick()
        {
            if (buffer == null || --frames > 0)
            {
                return;
            }
            if (camera != null)
            {
                camera.RemoveCommandBuffer(CameraEvent.BeforeImageEffects, buffer);
            }
            buffer.Release();
            buffer = null;
            RenderTexture rt = target;
            target = null;
            AsyncGPUReadback.Request(rt, 0, request =>
            {
                try
                {
                    if (request.hasError)
                    {
                        Plugin.Log.LogWarning("Motion vectors: readback failed");
                        return;
                    }
                    Unity.Collections.NativeArray<ushort> data = request.GetData<ushort>();
                    int w = request.width;
                    int h = request.height;
                    var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                    var pixels = new Color32[w * h];
                    float max = 0f;
                    for (int i = 0; i < w * h; i++)
                    {
                        float x = Mathf.HalfToFloat(data[2 * i]);
                        float y = Mathf.HalfToFloat(data[2 * i + 1]);
                        max = Mathf.Max(max, Mathf.Abs(x), Mathf.Abs(y));
                        pixels[i] = new Color(0.5f + x * Scale, 0.5f + y * Scale, 0.5f);
                    }
                    tex.SetPixels32(pixels);
                    tex.Apply();
                    string file = System.IO.Path.Combine(Dir(), $"motion-{stamp}.png");
                    System.IO.File.WriteAllBytes(file, tex.EncodeToPNG());
                    UnityEngine.Object.Destroy(tex);
                    Plugin.Log.LogInfo($"Motion vectors: saved {file} ({w}x{h}, largest {max:0.####} of the screen per frame, shown x{Scale})");
                    Plugin.Message("Motion vectors saved");
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning("Motion vectors: " + e);
                }
                finally
                {
                    rt.Release();
                    UnityEngine.Object.Destroy(rt);
                }
            });
        }
    }

    // Tints the plague clouds while looking through the Visir. Every PlagueCloudParticles renderer applies one static
    // MaterialPropertyBlock (PlagueCloudParticles.mpb) in its Update, with its particle positions; a _Color put into that
    // block reaches every cloud on its next update, so the mod does no work per cloud. Cleared again when not looking
    // (the clouds put their positions back into it before applying it).
    internal static class CloudTinter
    {
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly AccessTools.FieldRef<MaterialPropertyBlock> Block =
            AccessTools.StaticFieldRefAccess<MaterialPropertyBlock>(AccessTools.Field(typeof(PlagueCloudParticles), "mpb"));
        // _Color of the clouds' material "PlagueCloud" (Pathologic/GPU Paricles/Quad Multiplied); read from a live cloud.
        internal static Color BaseColor = new Color(1f, 1f, 1f, 0.6352941f);
        internal static bool BaseColorRead;
        private static bool tinted;
        private static bool logged;

        internal static void Apply(float amount, float filterIntensity)
        {
            if (amount <= 0.001f)
            {
                if (tinted)
                {
                    tinted = false;
                    Block()?.Clear();
                }
                return;
            }
            MaterialPropertyBlock block = Block();
            if (block == null)
            {
                return; // no cloud has started yet
            }
            // The camera shader shows lerp(c, (2 c.b, c.g, 2 c.r), i): to see colour T on screen, multiply the scene by T
            // with red and blue swapped as much as the shader swaps them.
            Color t = Plugin.CloudTintColor.Value;
            // Only red lights up: overlapping particles multiply, so green / blue above 1 would go to white.
            t.r *= Plugin.CloudTintBrightness.Value;
            float i = Mathf.Clamp01(filterIntensity);
            var m = new Color(Mathf.Lerp(t.r, t.b, i), t.g, Mathf.Lerp(t.b, t.r, i));
            Color c = BaseColor;
            var tint = new Color(c.r * Mathf.Lerp(1f, m.r, amount), c.g * Mathf.Lerp(1f, m.g, amount), c.b * Mathf.Lerp(1f, m.b, amount), c.a);
            block.SetColor(ColorId, tint);
            if (!tinted && !logged && Plugin.VerboseLog.Value)
            {
                logged = true;
                Plugin.Log.LogInfo($"Plague clouds tinted: _Color {tint} (material {BaseColor}{(BaseColorRead ? "" : ", assumed")})");
            }
            tinted = true;
        }

        private static GameObject testCloud;
        private static float inspectAt = -1f;

        internal static void InspectTestCloud()
        {
            if (inspectAt < 0f || Time.time < inspectAt)
            {
                return;
            }
            inspectAt = -1f;
            if (testCloud == null)
            {
                return;
            }
            Camera cam = GameCamera.Instance != null ? GameCamera.Instance.Camera : null;
            foreach (PlagueCloudParticles p in testCloud.GetComponentsInChildren<PlagueCloudParticles>(true))
            {
                MeshRenderer r = p.GetComponent<MeshRenderer>();
                Material m = r != null ? r.sharedMaterial : null;
                Plugin.Log.LogInfo($"Test cloud particles '{p.name}' active {p.gameObject.activeInHierarchy} at {p.transform.position.ToString("F1")}: " +
                                   $"renderer {(r == null ? "none" : $"enabled {r.enabled}, visible {r.isVisible}, layer {r.gameObject.layer} in mask {(cam != null && (cam.cullingMask & (1 << r.gameObject.layer)) != 0)}")}, " +
                                   $"material '{m?.name}' ({m?.shader?.name}, supported {m?.shader?.isSupported}), emission {p.Emission}, radius {p.EmissionRadius}, " +
                                   $"life {p.LifeTime}, max points {p.MaxPointCount}, kernel {p.KernelShader?.name} supported {p.KernelShader?.isSupported}");
            }
        }

        internal static void OnCloudStarted(PlagueCloudParticles cloud)
        {
            if (BaseColorRead)
            {
                return;
            }
            Material mat = cloud.GetComponent<MeshRenderer>()?.sharedMaterial;
            if (mat != null && mat.HasProperty(ColorId))
            {
                BaseColor = mat.GetColor(ColorId);
                BaseColorRead = true;
            }
        }

        internal static void SpawnTestCloud()
        {
            Camera cam = GameCamera.Instance != null ? GameCamera.Instance.Camera : null;
            GameObject prefab = null;
            foreach (string path in new[] { "characters/plague/plaguecloud/plaguecloud_static", "characters/plague/plaguecloud/plaguecloud", "characters/plague/plaguecloud/plaguecloud_dummy" })
            {
                prefab = Resources.Load<GameObject>(path);
                if (prefab != null && prefab.GetComponentInChildren<PlagueCloudParticles>(true) != null)
                {
                    break;
                }
                prefab = null;
            }
            if (cam == null || prefab == null)
            {
                Plugin.Message("Test cloud: " + (cam == null ? "no camera" : "prefab not found"));
                return;
            }
            Vector3 pos = cam.transform.position + cam.transform.forward * 1.5f;
            GameObject go = UnityEngine.Object.Instantiate(prefab, pos, Quaternion.identity);
            go.name = "Pathologic2Visir_TestCloud";
            foreach (PlagueCloud pc in go.GetComponentsInChildren<PlagueCloud>(true))
            {
                pc.Movement = PlagueCloud.MovementType.Custom;
                pc.Visibility = PlagueCloud.VisibilityType.Attack;
            }
            UnityEngine.Object.Destroy(go, 60f);
            testCloud = go;
            inspectAt = Time.time + 3f;
            Plugin.Message("Test plague cloud placed for 60 s");
            Plugin.Log.LogInfo($"Test cloud '{prefab.name}' at {pos.ToString("F1")}: {go.GetComponentsInChildren<PlagueCloudParticles>(true).Length} particle systems, components: " + string.Join(", ", go.GetComponents<Component>().Select(c => c == null ? "null" : c.GetType().Name).ToArray()));
        }
    }

    // While the Visir is in use: static plague clouds show up from farther away, patrolling ones too, and moving ones slow
    // down. The distances live in the clouds' behaviour trees (resources.assets, behaviourtrees/plaguecloud_ai/...) as
    // IsDistanceLess conditions to the player: 10 m in plaguecloud_static_ai (then StanceVisible unless the lamp is on),
    // 15 m in plaguecloud_patrol_ai (then StanceVisible). No other plague cloud tree uses these two values, so the
    // conditions are told apart by the value. Speeds: NavMeshAgent.speed read by PlagueCloudMovementController.Move (MoveTo,
    // MoveByPath, Follow, Attack), the speed copied by NpcStateMoveCloud / NpcStateMoveByPathCloud (patrols that ignore
    // obstacles) and PlagueCloud.MovementSpeed (scripted movement). Each value is changed for the call and put back after,
    // so nothing stays changed; when the Visir is not in use every patch returns at its first check.
    internal static class CloudBoost
    {
        internal const float StaticTreeDistance = 10f;
        internal const float PatrolTreeDistance = 15f;
        internal const float BulletTreeDistance = 50f;

        internal static bool Active;
        private static readonly AccessTools.FieldRef<BehaviorDesigner.Runtime.Tasks.Task, GameObject> TaskGameObject =
            AccessTools.FieldRefAccess<BehaviorDesigner.Runtime.Tasks.Task, GameObject>("gameObject");
        private static readonly AccessTools.FieldRef<PlagueCloudMovementController, UnityEngine.AI.NavMeshAgent> ControllerAgent =
            AccessTools.FieldRefAccess<PlagueCloudMovementController, UnityEngine.AI.NavMeshAgent>("agent");
        private static readonly AccessTools.FieldRef<NpcStateMoveCloud, float> MoveCloudSpeed =
            AccessTools.FieldRefAccess<NpcStateMoveCloud, float>("speed");
        private static readonly AccessTools.FieldRef<NpcStateMoveByPathCloud, float> MoveByPathCloudSpeed =
            AccessTools.FieldRefAccess<NpcStateMoveByPathCloud, float>("speed");
        private static bool loggedStatic, loggedPatrol, loggedSpeed;

        internal static void SetActive(bool active)
        {
            if (active == Active)
            {
                return;
            }
            Active = active;
            if (Plugin.VerboseLog.Value)
            {
                Plugin.Log.LogInfo(active
                    ? $"Clouds: static and ambush ones show up within {Plugin.StaticCloudDistance.Value:0.#} m, patrolling ones within " +
                      $"{PatrolTreeDistance * Plugin.FlyingCloudRevealScale.Value:0.#} m, bullet ones within " +
                      $"{BulletTreeDistance * Plugin.FlyingCloudRevealScale.Value:0.#} m, moving ones {Plugin.FlyingCloudSlowdown.Value:0.##}x slower ({hidden.Count} waiting ambush / bullet clouds known)"
                    : "Clouds: back to the game's distances and speeds");
            }
        }

        private static float Slow => 1f / Mathf.Max(1f, Plugin.FlyingCloudSlowdown.Value);

        private static void LogSpeed(string what)
        {
            if (!loggedSpeed && Plugin.VerboseLog.Value)
            {
                loggedSpeed = true;
                Plugin.Log.LogInfo("Clouds: slowing a moving cloud (" + what + ")");
            }
        }

        // Returns the original distance to restore, or -1.
        // Which plague cloud tree a task runs in: the name of its ExternalBehaviorTree (PlagueCloud_Static_AI, ...), or
        // "PlagueCloud" when the tree has no external asset but the object carries a PlagueCloud (on a child: the model).
        // null for anything else. Cached per tree.
        private static readonly Dictionary<BehaviorDesigner.Runtime.BehaviorTree, string> treeKinds =
            new Dictionary<BehaviorDesigner.Runtime.BehaviorTree, string>();

        private static string CloudTreeName(BehaviorDesigner.Runtime.Tasks.Task task)
        {
            BehaviorDesigner.Runtime.BehaviorTree owner = task.Owner;
            if (owner == null)
            {
                return null;
            }
            if (treeKinds.TryGetValue(owner, out string kind))
            {
                return kind;
            }
            if (treeKinds.Count > 2000)
            {
                treeKinds.Clear();
            }
            string external = owner.ExternalBehaviorTree != null ? owner.ExternalBehaviorTree.name : null;
            if (external != null && external.IndexOf("PlagueCloud", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                kind = external;
            }
            else if (external == null && owner.GetComponentInChildren<PlagueCloud>(true) != null)
            {
                kind = "PlagueCloud";
            }
            treeKinds[owner] = kind;
            if (kind != null && Plugin.VerboseLog.Value && loggedTrees.Add(kind))
            {
                Plugin.Log.LogInfo($"Clouds: met a cloud with the tree '{kind}' ('{owner.gameObject.name}')");
            }
            return kind;
        }

        private static readonly HashSet<string> loggedTrees = new HashSet<string>();

        private static bool Has(string name, string part) => name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;

        // Returns the original distance to restore, or -1.
        internal static float BeforeDistance(Engine.BehaviourNodes.Conditionals.IsDistanceLess task)
        {
            float d = task.Distance;
            bool isStatic = d == StaticTreeDistance;
            if (!isStatic && d != PatrolTreeDistance)
            {
                return -1f;
            }
            string tree = CloudTreeName(task);
            if (tree == null || (tree != "PlagueCloud" && !Has(tree, isStatic ? "Static" : "Patrol")))
            {
                return -1f;
            }
            task.Distance = isStatic ? Plugin.StaticCloudDistance.Value : PatrolTreeDistance * Plugin.FlyingCloudRevealScale.Value;
            if (Plugin.VerboseLog.Value && (isStatic ? !loggedStatic : !loggedPatrol))
            {
                if (isStatic) loggedStatic = true; else loggedPatrol = true;
                Plugin.Log.LogInfo($"Clouds: {(isStatic ? "static" : "patrolling")} cloud '{TaskGameObject(task)?.name}' checks the player within {task.Distance:0.#} m");
            }
            return d;
        }

        // Ambush and bullet clouds wait invisible (StanceInvisible, then Wait 100000 s) until the tree sets IsAttack: the
        // ambush one when the player is within 6 m and in sight, the bullet one when it hears the player within 50 m.
        // Their distances can't be raised without making them attack from farther away, so instead the mod shows a waiting
        // one (Visible look) while the player is within reach and puts it back to Invisible after; once the tree sets
        // IsAttack or Removing it is left to the tree.
        private sealed class Hidden
        {
            internal BehaviorDesigner.Runtime.BehaviorTree Tree;
            internal PlagueCloud[] Clouds;
            internal bool Bullet;
            internal bool Shown;
        }

        private static readonly Dictionary<BehaviorDesigner.Runtime.BehaviorTree, Hidden> hidden =
            new Dictionary<BehaviorDesigner.Runtime.BehaviorTree, Hidden>();
        private static readonly List<BehaviorDesigner.Runtime.BehaviorTree> gone = new List<BehaviorDesigner.Runtime.BehaviorTree>();
        private static readonly AccessTools.FieldRef<BehaviorDesigner.Runtime.Tasks.Pathologic.PlagueCloud.PlagueCloudBase, PlagueCloud[]> BaseClouds =
            AccessTools.FieldRefAccess<BehaviorDesigner.Runtime.Tasks.Pathologic.PlagueCloud.PlagueCloudBase, PlagueCloud[]>("clouds");
        private static bool loggedShown;

        internal static void OnStanceInvisible(BehaviorDesigner.Runtime.Tasks.Pathologic.PlagueCloud.PlagueCloudBase task)
        {
            BehaviorDesigner.Runtime.BehaviorTree owner = task.Owner;
            if (owner == null || hidden.ContainsKey(owner))
            {
                return;
            }
            string tree = CloudTreeName(task);
            if (tree == null)
            {
                return;
            }
            bool bullet = Has(tree, "Bullet");
            if (!bullet && !Has(tree, "Ambush"))
            {
                return;
            }
            PlagueCloud[] clouds = BaseClouds(task);
            if (clouds == null || clouds.Length == 0)
            {
                return;
            }
            hidden[owner] = new Hidden { Tree = owner, Clouds = clouds, Bullet = bullet };
        }

        private static bool Flag(BehaviorDesigner.Runtime.BehaviorTree tree, string name) =>
            tree.GetVariable(name) is BehaviorDesigner.Runtime.SharedBool b && b.Value;

        private static float nextReveal;

        internal static void Tick()
        {
            if (hidden.Count == 0 || (!Active && !anyShown) || Time.unscaledTime < nextReveal)
            {
                return;
            }
            nextReveal = Time.unscaledTime + 0.1f;
            Camera cam = GameCamera.Instance != null ? GameCamera.Instance.Camera : null;
            Vector3 eye = cam != null ? cam.transform.position : Vector3.zero;
            bool shownNow = false;
            foreach (KeyValuePair<BehaviorDesigner.Runtime.BehaviorTree, Hidden> kv in hidden)
            {
                Hidden h = kv.Value;
                if (h.Tree == null)
                {
                    gone.Add(kv.Key);
                    continue;
                }
                bool waiting = !Flag(h.Tree, "IsAttack") && !Flag(h.Tree, "Removing") && !Flag(h.Tree, "Detonate");
                float reach = h.Bullet ? BulletTreeDistance * Plugin.FlyingCloudRevealScale.Value : Plugin.StaticCloudDistance.Value;
                bool show = Active && waiting && cam != null && h.Tree.isActiveAndEnabled &&
                            (h.Tree.transform.position - eye).sqrMagnitude < reach * reach;
                if (show != h.Shown && (show || waiting))
                {
                    foreach (PlagueCloud c in h.Clouds)
                    {
                        if (c != null)
                        {
                            c.Visibility = show ? PlagueCloud.VisibilityType.Visible : PlagueCloud.VisibilityType.Invisible;
                        }
                    }
                    if (!show && Plugin.VerboseLog.Value)
                    {
                        Plugin.Log.LogInfo($"Clouds: hiding the {(h.Bullet ? "bullet" : "ambush")} cloud '{h.Tree.gameObject.name}' again " +
                                           $"({Vector3.Distance(h.Tree.transform.position, eye):0} m away)");
                    }
                    if (show && !loggedShown && Plugin.VerboseLog.Value)
                    {
                        loggedShown = true;
                        Plugin.Log.LogInfo($"Clouds: showing a waiting {(h.Bullet ? "bullet" : "ambush")} cloud '{h.Tree.gameObject.name}' " +
                                           $"{Vector3.Distance(h.Tree.transform.position, eye):0} m away");
                    }
                }
                h.Shown = show;
                shownNow |= show;
            }
            anyShown = shownNow;
            foreach (BehaviorDesigner.Runtime.BehaviorTree t in gone)
            {
                hidden.Remove(t);
                treeKinds.Remove(t);
            }
            gone.Clear();
        }

        private static bool anyShown;

        internal static void LogCloudEvent(Vector3? position, string cloud, string what)
        {
            Camera cam = GameCamera.Instance != null ? GameCamera.Instance.Camera : null;
            string distance = position.HasValue && cam != null
                ? $"{Vector3.Distance(position.Value, cam.transform.position):0.0} m from the camera"
                : "distance unknown";
            Plugin.Log.LogInfo($"Clouds: '{cloud}' {what}, {distance}; Visir in use: {Active}");
        }

        internal static float BeforeMove(PlagueCloudMovementController controller)
        {
            UnityEngine.AI.NavMeshAgent agent = ControllerAgent(controller);
            if (agent == null)
            {
                return -1f;
            }
            float speed = agent.speed;
            agent.speed = speed * Slow;
            LogSpeed("NavMeshAgent");
            return speed;
        }

        internal static void AfterMove(PlagueCloudMovementController controller, float speed)
        {
            UnityEngine.AI.NavMeshAgent agent = ControllerAgent(controller);
            if (agent != null)
            {
                agent.speed = speed;
            }
        }

        internal static float BeforeMoveCloud(NpcStateMoveCloud state)
        {
            ref float speed = ref MoveCloudSpeed(state);
            float original = speed;
            speed *= Slow;
            LogSpeed("straight, ignoring obstacles");
            return original;
        }

        internal static void AfterMoveCloud(NpcStateMoveCloud state, float speed) => MoveCloudSpeed(state) = speed;

        internal static float BeforeMoveByPathCloud(NpcStateMoveByPathCloud state)
        {
            ref float speed = ref MoveByPathCloudSpeed(state);
            float original = speed;
            speed *= Slow;
            LogSpeed("by path, ignoring obstacles");
            return original;
        }

        internal static void AfterMoveByPathCloud(NpcStateMoveByPathCloud state, float speed) => MoveByPathCloudSpeed(state) = speed;
    }

    internal static class Patches
    {
        [HarmonyPostfix]
        [HarmonyPatch(typeof(BehaviorDesigner.Runtime.Tasks.Pathologic.PlagueCloud.PlagueCloudBase), nameof(BehaviorDesigner.Runtime.Tasks.Pathologic.PlagueCloud.PlagueCloudBase.OnUpdate))]
        private static void StanceInvisibleRan(BehaviorDesigner.Runtime.Tasks.Pathologic.PlagueCloud.PlagueCloudBase __instance)
        {
            try
            {
                if (__instance is BehaviorDesigner.Runtime.Tasks.Pathologic.PlagueCloud.StanceInvisible)
                {
                    CloudBoost.OnStanceInvisible(__instance);
                }
                else if (__instance is BehaviorDesigner.Runtime.Tasks.Pathologic.PlagueCloud.StanceAttack && Plugin.VerboseLog.Value)
                {
                    CloudBoost.LogCloudEvent(__instance.Owner != null ? __instance.Owner.transform.position : (Vector3?)null,
                        __instance.Owner != null ? __instance.Owner.gameObject.name : "?", "attack stance (StanceAttack)");
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Cloud stance hook: " + e.Message);
            }
        }

        // Diagnostics: a plague cloud's tree fires its infection ability (SendEvent "Ability" Plague_Cloud_Attack; the ability
        // hits the player within 3 m of the cloud).
        [HarmonyPostfix]
        [HarmonyPatch(typeof(Engine.Source.Commons.Abilities.Controllers.BehaviorTreeAbilityController), "OnAbility")]
        private static void AbilityFired(Engine.Source.Commons.Abilities.Controllers.BehaviorTreeAbilityController __instance, string name, bool enable)
        {
            if (!Plugin.VerboseLog.Value || name == null || name.IndexOf("Cloud", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return;
            }
            try
            {
                var item = Traverse.Create(__instance).Field("abilityItem").GetValue<Engine.Source.Commons.Abilities.AbilityItem>();
                IEntity owner = item?.Ability?.Owner;
                Vector3? pos = owner is Engine.Source.Commons.IEntityView v ? v.Position : (Vector3?)null;
                CloudBoost.LogCloudEvent(pos, owner?.Name ?? "?", $"ability event '{name}' ({enable}), ability item {item?.Active}");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Cloud ability hook: " + e.Message);
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(Engine.BehaviourNodes.Conditionals.IsDistanceLess), nameof(Engine.BehaviourNodes.Conditionals.IsDistanceLess.OnUpdate))]
        private static void DistancePrefix(Engine.BehaviourNodes.Conditionals.IsDistanceLess __instance, out float __state)
        {
            __state = CloudBoost.Active ? CloudBoost.BeforeDistance(__instance) : -1f;
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(Engine.BehaviourNodes.Conditionals.IsDistanceLess), nameof(Engine.BehaviourNodes.Conditionals.IsDistanceLess.OnUpdate))]
        private static void DistanceRestore(Engine.BehaviourNodes.Conditionals.IsDistanceLess __instance, float __state)
        {
            if (__state >= 0f)
            {
                __instance.Distance = __state;
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlagueCloudMovementController), nameof(PlagueCloudMovementController.Move))]
        private static void MovePrefix(PlagueCloudMovementController __instance, out float __state)
        {
            __state = CloudBoost.Active ? CloudBoost.BeforeMove(__instance) : -1f;
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(PlagueCloudMovementController), nameof(PlagueCloudMovementController.Move))]
        private static void MoveRestore(PlagueCloudMovementController __instance, float __state)
        {
            if (__state >= 0f)
            {
                CloudBoost.AfterMove(__instance, __state);
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(NpcStateMoveCloud), nameof(NpcStateMoveCloud.OnUpdateMove))]
        private static void MoveCloudPrefix(NpcStateMoveCloud __instance, out float __state)
        {
            __state = CloudBoost.Active ? CloudBoost.BeforeMoveCloud(__instance) : -1f;
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(NpcStateMoveCloud), nameof(NpcStateMoveCloud.OnUpdateMove))]
        private static void MoveCloudRestore(NpcStateMoveCloud __instance, float __state)
        {
            if (__state >= 0f)
            {
                CloudBoost.AfterMoveCloud(__instance, __state);
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(NpcStateMoveByPathCloud), nameof(NpcStateMoveByPathCloud.OnUpdateMove))]
        private static void MoveByPathCloudPrefix(NpcStateMoveByPathCloud __instance, out float __state)
        {
            __state = CloudBoost.Active ? CloudBoost.BeforeMoveByPathCloud(__instance) : -1f;
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(NpcStateMoveByPathCloud), nameof(NpcStateMoveByPathCloud.OnUpdateMove))]
        private static void MoveByPathCloudRestore(NpcStateMoveByPathCloud __instance, float __state)
        {
            if (__state >= 0f)
            {
                CloudBoost.AfterMoveByPathCloud(__instance, __state);
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlagueCloud), "Update")]
        private static void CloudUpdatePrefix(PlagueCloud __instance, out float __state)
        {
            __state = -1f;
            if (CloudBoost.Active && __instance.Movement != PlagueCloud.MovementType.Custom)
            {
                __state = __instance.MovementSpeed;
                __instance.MovementSpeed *= 1f / Mathf.Max(1f, Plugin.FlyingCloudSlowdown.Value);
            }
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(PlagueCloud), "Update")]
        private static void CloudUpdateRestore(PlagueCloud __instance, float __state)
        {
            if (__state >= 0f)
            {
                __instance.MovementSpeed = __state;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlagueCloudParticles), "Start")]
        private static void CloudStarted(PlagueCloudParticles __instance)
        {
            try
            {
                CloudTinter.OnCloudStarted(__instance);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Cloud hook: " + e.Message);
            }
        }

        // Any item added to / removed from the player's storage (outside an inventory window) and closing an inventory
        // window re-apply the current weapon slot: with IsUnholstered it would replace the Visir with the slot's weapon.
        [HarmonyPrefix]
        [HarmonyPatch(typeof(AttackerPlayerComponent), nameof(AttackerPlayerComponent.ApplyInventoryChange))]
        private static void InventoryChangePrefix(AttackerPlayerComponent __instance, out bool __state)
        {
            __state = false;
            try
            {
                if (__instance.IsUnholstered && VisirDriver.KeepsWeapon && VisirDriver.IsPlayers(__instance))
                {
                    VisirDriver.SetUnholstered(__instance, false);
                    __state = true;
                    if (Plugin.VerboseLog.Value)
                    {
                        Plugin.Log.LogInfo("Inventory changed with the Visir drawn: keeping it (the weapon slot is not re-applied)");
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Inventory change hook: " + e.Message);
            }
        }

        [HarmonyFinalizer]
        [HarmonyPatch(typeof(AttackerPlayerComponent), nameof(AttackerPlayerComponent.ApplyInventoryChange))]
        private static void InventoryChangeRestore(AttackerPlayerComponent __instance, bool __state)
        {
            if (__state)
            {
                VisirDriver.SetUnholstered(__instance, true);
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(ControllerComponent), "UnholsterListener")]
        private static bool HolsterKey(ControllerComponent __instance, bool down, ref bool __result)
        {
            try
            {
                return VisirDriver.OnUnholsterKey(__instance, down, ref __result);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Holster key hook: " + e.Message);
                return true;
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(AttackerPlayerComponent), "SetWeaponIndex")]
        private static bool NumberKey(AttackerPlayerComponent __instance, int index)
        {
            try
            {
                return VisirDriver.OnNumberKey(__instance, index);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Weapon key hook: " + e.Message);
                return true;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerVisirWeaponController), nameof(PlayerVisirWeaponController.Reset))]
        private static void ControllerReset(PlayerVisirWeaponController __instance)
        {
            try
            {
                VisirDriver.OnReset(__instance);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Visir reset hook: " + e.Message);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerVisirWeaponController), nameof(PlayerVisirWeaponController.Activate))]
        private static void Activate(PlayerVisirWeaponController __instance)
        {
            try
            {
                VisirDriver.OnActivate(__instance);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Visir Activate hook failed: " + e);
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerVisirWeaponController), nameof(PlayerVisirWeaponController.Shutdown))]
        private static void Shutdown(PlayerVisirWeaponController __instance)
        {
            try
            {
                VisirDriver.OnShutdown(__instance);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Visir Shutdown hook failed: " + e);
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerVisirWeaponController), nameof(PlayerVisirWeaponController.Update))]
        private static bool Update() => VisirDriver.AllowVanillaUpdate();
    }
}
