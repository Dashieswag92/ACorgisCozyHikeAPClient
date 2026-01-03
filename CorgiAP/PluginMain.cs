using System;
using System.Linq;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using PixelCrushers.DialogueSystem.SequencerCommands;
using UnityEngine;
using Object = UnityEngine.Object;
using DG.Tweening;
using MoreMountains.Tools;
using Cinemachine;
using KinematicCharacterController.Examples;
using BepInEx.Logging;
using DG.Tweening.Core;
using DG.Tweening.Plugins.Options;
using Scalisco.SoundSystem;

namespace CorgiAP;

[BepInPlugin("CorgiAP", "Corgi AP", "1.0.0")]
public class PluginMain : BaseUnityPlugin
{
    private readonly Harmony _harmony = new("CorgiAP");
    private static ManualLogSource logger;

    private void Awake()
    {
        _harmony.PatchAll();
        logger = Logger;
    }


    [HarmonyPatch(typeof(CameraTargetAction))]
    public class CameraTargetAction_Patches
    {
        [HarmonyPatch("DoAction_Template")]
        [HarmonyPrefix]
        private static bool OnDoAction_Template(CameraTargetAction __instance)
        {
            logger.LogWarning("CameraTargetAction");
            if (!__instance.isActiveAndEnabled)
                return false;
            var player = __instance.playerCamSelector.GetPlayers()
                .OrderBy(x => Vector3.Distance(x.transform.position, __instance.transform.position)).First();
            if (__instance.stopMovement)
            {
                player.AllowMovement(false, nameof(CameraTargetAction));
            }

            player.PlayerReferences.ShowCinematicBars();
            player.PlayerReferences.BackupVCam.GetComponent<FreeLookRecenter>()
                .LockHeadingToTarget(__instance.newTarget);

            if (__instance.autoUndoTime <= 0.0)
                return false;
            FunctionTimer.Create(__instance.autoUndoTime, __instance.UndoAction);

            return false;
        }
    }


    [HarmonyPatch(typeof(QuickCameraCutsceneAction))]
    public class QuickCameraCutsceneAction_Patches
    {
        [HarmonyPatch("DoAction_Template")]
        [HarmonyPrefix]
        private static bool OnDoAction_Template(QuickCameraCutsceneAction __instance)
        {
            logger.LogWarning("QuickCameraCutsceneAction");
            var player = __instance.playerCamSelector.GetPlayers()
                .OrderBy(x => Vector3.Distance(x.transform.position, __instance.transform.position)).First();
            player.AllowMovement(false, "CamCutscene");
            player.PlayerReferences.ShowCinematicBars();
            __instance.playerDuplicatedCams.GetOrCreatePlayerVcam(player.player.transform, __instance.cameraToCutTo)
                .gameObject.SetActive(true);
            Sequence s = DOTween.Sequence();
            float num = 0.0f;
            for (int index = 0; index < __instance.enableTimes.Count && index < __instance.enableObjects.Count; ++index)
            {
                float interval = __instance.enableTimes[index] - num;
                if (interval > 0.0)
                    s.AppendInterval(interval);
                int idx = index;
                s.AppendCallback((TweenCallback)(() =>
                {
                    if (!__instance.enableObjects[idx])
                        return;
                    __instance.enableObjects[idx].SetActive(true);
                }));
                num = __instance.enableTimes[index];
            }

            if (__instance.enableTimes.Count > 0)
            {
                float enableTime = __instance.enableTimes[__instance.enableTimes.Count - 1];
                s.AppendInterval(Mathf.Max(0.0f, enableTime - num));
            }

            s.AppendCallback((TweenCallback)(() => __instance.UndoAction_Template()));
            return false;
        }
    }


    [HarmonyPatch(typeof(StateMachineCharacterController))]
    public class StateMachineCharacterController_Patches
    {
        [HarmonyPatch((nameof(StateMachineCharacterController.OnConversationStart)))]
        [HarmonyPrefix]
        [HarmonyPatch([typeof(Transform)])]
        public static bool OnConversationStart(StateMachineCharacterController __instance, Transform npc)
        {
            logger.LogWarning("StateMachineCharacterController");
            var player = StubbyPlayerInfo.LocalPlayers
                .OrderBy(x => Vector3.Distance(x.transform.position, __instance.transform.position)).First();
            __instance.playerReferences.SetDialogueToPlayer();
            DisablePlayerFeatures(__instance, player, npc);
            player.StubbyPlayerInput.UIActionMapToggler.Toggle(true);
            DisableSplitscreenExcept(__instance.playerReferences.StubbyPlayerInfo);
            PlayerLookAtController.AllowLookAtCamera = false;
            __instance.CalculateConversationCameraRotation(npc, __instance.transform);
            return false;
        }

        public static void DisableSplitscreenExcept(StubbyPlayerInfo excludedPlayer, float duration = 0.3f)
        {
            var __instance = LocalMultiplayerController.Instance;
            Tween currentRectTween = __instance.currentRectTween;
            if (currentRectTween != null)
                currentRectTween.Complete();
            if (__instance.inputManager.playerCount == 1)
                return;
            if (__instance.currentFullScreenPlayer != null)
            {
                Debug.LogError("Can't call DisableSplitscreenExcept while another player is already fullscreen!");
            }
            else
            {
                foreach (StubbyPlayerInfo localPlayer in StubbyPlayerInfo.LocalPlayers)
                {
                    Camera playerCam = localPlayer.PlayerReferences.MainCamera;
                    AudioListener component;
                    if (playerCam.TryGetComponent(out component) && component.enabled)
                        __instance.originalAudioListener = component;
                    if (localPlayer != excludedPlayer)
                    {
                        //localPlayer.PlayerReferences.CinemachineBrain.enabled = false;
                        //playerCam.enabled = false;
                        playerCam.depth = -1f;
                    }
                    else
                    {
                        __instance.currentFullScreenPlayer = localPlayer;
                        __instance.previousCameraRect = playerCam.rect;
                        playerCam.depth = 1f;
                        //__instance.currentRectTween = DOTween.To(() => playerCam.rect, x => playerCam.rect = x, LocalMultiplayerController.FULL_SCREEN, duration).SetEase<TweenerCore<Rect, Rect, RectOptions>>(Ease.OutCubic);
                    }
                }
            }
        }

        private static void DisablePlayerFeatures(StateMachineCharacterController __instance, StubbyPlayerInfo player,
            Transform npc)
        {
            __instance._DigController.enabled = false;
            __instance.selector.enabled = false;
            player.ShowSilhouette(false);
            player.AllowMovement(false, "Conversation start");
            player.PlayerReferences.CameraTarget.DOMoveY(player.PlayerReferences.CameraTarget.transform.position.y - 2f,
                0.2f);
            player.BaseScreen.CloseAllPopups();
            player.PlayerReferences.CinemachineScreenPosAdjustment.CenterIdleCameraRuleOfThirds();
            player.ToggleHud(false);
            player.PlayerReferences.Collider.enabled = false;
            if (!(npc != __instance.transform))
                return;
            Transform transform = __instance.transform;
            Vector3 position = npc.transform.position;
            float? nullable1 = new float?(__instance.transform.position.y);
            float? x = new float?();
            float? y = nullable1;
            float? z = new float?();
            Vector3 vector3 = position.With(x, y, z);
            Vector3? nullable2 = new Vector3?();
            ShortcutExtensions.DOLookAt(transform, vector3, 0.3f, AxisConstraint.None, nullable2);
        }
    }



    [HarmonyPatch(typeof(FerrisWheelGrower))]
    public class FerrisWheelGrower_Patches
    {
        [HarmonyPatch("StartNextStage")]
        [HarmonyPrefix]
        [HarmonyPatch([typeof(StubbyPlayerInfo)])]
        private static bool OnStartNextStage(FerrisWheelGrower __instance, StubbyPlayerInfo playerTriggered)
        {
            ++__instance.CurrentStage;
            __instance.CurrentStage = ScaliscoMath.ModWrapped(__instance.CurrentStage, __instance.stages.Count);
            playerTriggered.AllowMovement(false, "Ferris False");
            playerTriggered.PlayerReferences.ShowCinematicBars();
            ScaliscoPositionMover component = __instance.successCamera.GetComponent<ScaliscoPositionMover>();
            component.enabled = false;
            __instance.successCamera.SetActive(true);
            Sequence s = DOTween.Sequence();
            if (__instance.CurrentStage == 1)
            {
                s.AppendInterval(1f).AppendCallback((TweenCallback)(() =>
                {
                    SoundPlayer.PlaySoundFx("CongratsSmall");
                    __instance.TurnOnGondola(true);
                }));
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(CbpCollectionController))]
    public class CbpCollectionController_Patches
    {
        [HarmonyPatch("StartCollect")]
        [HarmonyPrefix]
        public static bool OnStartCollect(CbpCollectionController __instance, Collider playerCollider)
        {
            PlayerReferences playerReferences = playerCollider.GetComponent<PlayerReferences>();
            Vector3 eulerAngles1 = playerReferences.MainCamera.transform.rotation.eulerAngles;
            float? x1 = 0.0f;
            float? nullable = 0.0f;
            float? y1 = new float?();
            float? z1 = nullable;
            Vector3 endValue = eulerAngles1.With(x1, y1, z1);
            playerReferences.transform.DORotate(endValue, 0.4f);
            playerReferences.PlayerAnimationController.PlayAnimation("CBP Collect");
            playerReferences.CharacterInfo.emotionController.SetHappyFor(5f);
            MMSingleton<MusicManager>.Current.Fade(0.0f);
            CinemachineVirtualCameraBase cbpCollectCam =
                playerReferences.StubbyPlayerInfo.CameraReferences.Get("CBPCollectVCam");
            cbpCollectCam.gameObject.SetActive(true);
            cbpCollectCam.transform.position = playerReferences.transform.position - Vector3.forward * 5f;
            Transform transform = cbpCollectCam.transform;
            Vector3 eulerAngles2 = playerReferences.MainCamera.transform.rotation.eulerAngles;
            float? x2 = 0.0f;
            nullable = 0.0f;
            float? y2 = new float?();
            float? z2 = nullable;
            Quaternion quaternion = Quaternion.Euler(eulerAngles2.With(x2, y2, z2));
            transform.rotation = quaternion;
            cbpCollectCam.Priority = 1000;
            Light componentInChildren = cbpCollectCam.GetComponentInChildren<Light>();
            ScaliscoLightEditor camLightEditor = null;
            if ((bool)(Object)componentInChildren)
            {
                camLightEditor = componentInChildren.GetOrAddComponent<ScaliscoLightEditor>();
                camLightEditor.TurnOffInstant();
                camLightEditor.TurnOn();
            }

            FunctionTimer.Create(0.3f,
                () => NotificationPopup.CreateUIFXPopup("Popups/Text/CFXR_CorgiButtPower", playerReferences));
            FunctionTimer.Create(1f, playerReferences.StubbyPlayerInfo.MovementCurrency.ShowUI);
            FunctionTimer.Create(1.5f, () => __instance.itemPicker.Pick(playerCollider));
            var player = StubbyPlayerInfo.LocalPlayers
                .OrderBy(x => Vector3.Distance(playerCollider.transform.position, x.transform.position)).First();
            player.AllowMovement(false, "CBP Collect False", toggleShadows: false);
            FunctionTimer.Create(3f, (Action)(() =>
            {
                player.AllowMovement(true, "CBP Collect False", toggleShadows: false);
                LocalMultiplayerController.Instance.EnableSplitscreen();
                MMSingleton<MusicManager>.Current.Fade(1f, 1f);
                cbpCollectCam.Priority = 0;
                if ((bool)(Object)camLightEditor)
                    camLightEditor.TurnOff();
                FunctionTimer.Create(0.5f, () => cbpCollectCam.gameObject.SetActive(false));
                playerReferences.StubbyPlayerInfo.MovementCurrency.UIAllowHide();
            }));
            return false;
        }
    }

    [HarmonyPatch(typeof(BigChestController))]
    public class BigChestController_Patches
    {
        [HarmonyPatch("OnUse")]
        [HarmonyPrefix]
        public static bool OnUse(BigChestController __instance, Transform player)
        {
            if (__instance.isBeingUsed)
                return false;
            __instance.isBeingUsed = true;
            __instance.vCam.Priority = 10000;
            __instance.vCam.enabled = false;
            __instance.thisPlayer = player;
            __instance.playerWhoUsed = player.GetComponent<PlayerReferences>();
            var playerInfo = StubbyPlayerInfo.LocalPlayers
                .OrderBy(x => Vector3.Distance(player.transform.position, x.transform.position)).First();
            playerInfo.AllowMovement(false, "Big Chest False");
            return false;
        }
    }
}