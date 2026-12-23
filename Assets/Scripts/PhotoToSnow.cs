using System.Collections;
using Unity.XR.CoreUtils;
using Unity.XR.PXR;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;
using UnityEngine.XR.Management;

public sealed class PhotoToSnow : MonoBehaviour
{
    public Camera head;
    public MeshRenderer photo;
    public SnowScene snow;
    public GameObject frontSurface, surround;
    public Texture2D sectorCoverage;
    public Mesh blendMesh;
    public Material roomMaterial;
    private CommandBuffer composition;
    private bool loadStarted;
    private Material card, blend;
    private Mesh cardMesh;
    private HandJointLocations leftJoints, rightJoints;
    private enum Phase { Card, Loading, Revealing, Open, Closing }
    private Phase phase;
    private bool positioned;
    private readonly ScenePinchGate leftPinch = new ScenePinchGate();
    private readonly ScenePinchGate rightPinch = new ScenePinchGate();
    private Vector3 origin;
    private Quaternion heading;
    private float elapsed;
    private string verificationView;
    private bool verifyCycle;
    private float verifyCloseAt;
#if UNITY_EDITOR
    public static System.Func<HandType, HandAimState?> EditorHandSample;
#endif
    private const float RevealDuration = 2.8f;
    private const float CloseDuration = 2.1f;
    // Offset from the capture point along the street, in Unity world metres.
    private const float EntryAdvance = .24f;
    // Plane fitted to opaque splats on the central road in Expanded C, after flipping Z.
    private static readonly Vector3 SourceRoadNormal = new Vector3(.0077f, 1f, .0440f).normalized;
    private const float SourceRoadDistance = 1.2043f;
    // The authored road and surrounding buildings use a 1.62 m capture camera.
    // Sitting down changes the viewpoint, while the parked cars retain their size.
    private const float DesignEyeHeight = 1.62f;
    private static readonly int FloorY = Shader.PropertyToID("_FloorY");
    private static readonly int FloorAligned = Shader.PropertyToID("_FloorAligned");
    private static readonly int Dissolve = Shader.PropertyToID("_Dissolve");
    private static readonly int RevealInner = Shader.PropertyToID("_RevealCos");
    private static readonly int RevealOuter = Shader.PropertyToID("_RevealOuterCos");
    private static readonly int RevealVisibility = Shader.PropertyToID("_RevealVisibility");
    private static readonly int Centre = Shader.PropertyToID("_Centre");

    private IEnumerator Start()
    {
        card = photo.material;
        cardMesh = photo.GetComponent<MeshFilter>().sharedMesh;
        blend = new Material(roomMaterial);
        photo.enabled = false;
#if UNITY_ANDROID && !UNITY_EDITOR
        XRSettings.eyeTextureResolutionScale = frontSurface ? 1f : .75f;
        while (!(XRGeneralSettings.Instance.Manager.activeLoader is PXR_Loader)) yield return null;
        PXR_Manager.EnableVideoSeeThrough = true;
        const string handPermission = "com.picovr.permission.HAND_TRACKING";
        if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(handPermission))
            UnityEngine.Android.Permission.RequestUserPermission(handPermission);
        while (!Tracked()) yield return null;
#endif
#if UNITY_EDITOR
        // Batch Play Mode has no Game view end-of-frame callback.
        if (Application.isBatchMode) yield return null;
        else
#endif
        yield return new WaitForEndOfFrame();
        PositionCard();
        photo.enabled = positioned = true;
        yield return snow.Prepare(frontSurface && surround);
#if UNITY_ANDROID && !UNITY_EDITOR
        // Explicit ADB launch extra for checking the post-pinch frame on an unattended headset.
        using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
        using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
        using (var intent = activity.Call<AndroidJavaObject>("getIntent"))
        {
            verifyCycle = intent.Call<bool>("getBooleanExtra", "verifySnowCycle", false);
            if (verifyCycle || intent.Call<bool>("getBooleanExtra", "verifySnowReveal", false))
            {
                intent.Call("removeExtra", "verifySnowCycle");
                intent.Call("removeExtra", "verifySnowReveal");
                verificationView = intent.Call<string>("getStringExtra", "verifyStreetView");
                intent.Call("removeExtra", "verifyStreetView");
                Debug.Log("[PinchDrop MR] Verifying render after pinch via explicit launch request.");
                phase = Phase.Loading;
            }
        }
#endif
    }

    private static bool Tracked()
    {
        var device = InputDevices.GetDeviceAtXRNode(XRNode.Head);
        return device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && tracked;
    }

    private void PositionCard()
    {
        heading = Quaternion.Euler(0f, head.transform.eulerAngles.y, 0f);
        origin = head.transform.position;
        Vector3 centre = origin + heading * new Vector3(0f, -.095f, .49f);
        photo.transform.SetPositionAndRotation(centre, heading);
    }

    private void Update()
    {
        if (!positioned || snow.Failed) return;
        var left = ReadHand(HandType.HandLeft, ref leftJoints);
        var right = ReadHand(HandType.HandRight, ref rightJoints);
        float now = Time.unscaledTime;
        bool leftPressed = leftPinch.Sample(left.Contact, now);
        bool rightPressed = rightPinch.Sample(right.Contact, now);

        if (phase == Phase.Card)
        {
            // Reacquire only the photo if the headset was resting on a table at startup.
            if (Vector3.Distance(origin, head.transform.position) > .42f ||
                Vector3.Angle(head.transform.forward, photo.transform.position - head.transform.position) > 55f)
            {
                PositionCard();
            }
            if (!(leftPressed && TargetsCard(left)) && !(rightPressed && TargetsCard(right))) return;
            phase = Phase.Loading;
            Debug.Log("[PinchDrop MR] Photo pinched.");
        }
        if (phase == Phase.Open)
        {
            if (leftPressed || rightPressed || (verifyCycle && now >= verifyCloseAt))
            {
                string source = leftPressed ? "left pinch" : rightPressed ? "right pinch" : "verification";
                verifyCycle = false;
                BeginClose(source);
            }
            return;
        }
        if (phase == Phase.Loading)
        {
            if (!loadStarted)
            {
                if (!snow.CanStartLoad) return;
                // The mobile selector takes its first visibility decision at Load.
                // Place the capture camera once, before that decision.
                loadStarted = true;
                Vector3 forward = Vector3.ProjectOnPlane(photo.transform.position - head.transform.position, Vector3.up);
                if (forward.sqrMagnitude < .0001f) forward = heading * Vector3.forward;
                Quaternion streetHeading = Quaternion.LookRotation(forward);
                PlaceSnow(streetHeading);
                snow.LoadAtPose();
            }
            if (!snow.Ready) return;
            elapsed = 0;
            blend.SetVector(Centre, photo.transform.position);
            composition = new CommandBuffer { name = "Blend snow with PICO passthrough" };
            head.AddCommandBuffer(CameraEvent.AfterEverything, composition);
            RecordComposition(true);
            SetTransition(0);
            if (frontSurface) frontSurface.SetActive(true);
            if (surround) surround.SetActive(true);
            snow.SetOpacity(1);
            phase = Phase.Revealing;
            Debug.Log($"[PinchDrop MR] Expanding snow in tracking space. Eye texture {XRSettings.eyeTextureWidth} x {XRSettings.eyeTextureHeight}.");
            return;
        }

        bool closing = phase == Phase.Closing;
        elapsed += Mathf.Min(Time.unscaledDeltaTime, .05f);
        float progress = Mathf.Clamp01(elapsed / (closing ? CloseDuration : RevealDuration));
        SetTransition(closing ? 1 - progress : progress);
        if (progress < 1) return;
        if (closing) FinishClose();
        else FinishOpen();
    }

    private void SetTransition(float reveal)
    {
        float expansion = Mathf.SmoothStep(0, 1, reveal);
        float angle = Mathf.Lerp(10f, 187f, expansion * expansion);
        blend.SetFloat(RevealInner, AngleCos(angle - 5f));
        blend.SetFloat(RevealOuter, AngleCos(angle + 5f));
        blend.SetFloat(RevealVisibility, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.04f, .22f, reveal)));
        card.SetFloat(Dissolve, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.14f, .66f, reveal)));
    }

    private static float AngleCos(float angle) => angle < 180f
        ? Mathf.Cos(angle * Mathf.Deg2Rad) : -1f - .001f * (angle - 180f);

    private void RecordComposition(bool showCard)
    {
        photo.forceRenderingOff = showCard;
        composition.Clear();
        composition.DrawMesh(blendMesh, Matrix4x4.identity, blend, 0, 0);
        // The photo is drawn after the street's alpha mask, so the real room
        // can be restored around it without clipping or darkening the card.
        if (showCard) composition.DrawMesh(cardMesh, photo.localToWorldMatrix, card, 0, 0);
    }

    private void FinishOpen()
    {
        photo.enabled = false;
        RecordComposition(false);
        snow.FinishReveal();
        if (!string.IsNullOrEmpty(verificationView))
        {
            var rig = head.GetComponentInParent<XROrigin>();
            if (rig)
            {
                if (verificationView == "left" || verificationView == "right")
                    rig.transform.RotateAround(head.transform.position, Vector3.up, verificationView == "left" ? -75f : 75f);
                if (verificationView == "lean")
                    rig.transform.position += heading * Vector3.right * .15f;
                if (verificationView == "left-edge-lean" || verificationView == "right-edge-lean")
                {
                    float direction = verificationView == "left-edge-lean" ? -1f : 1f;
                    rig.transform.RotateAround(head.transform.position, Vector3.up, 42f * direction);
                    rig.transform.position += heading * Vector3.right * (.15f * direction);
                }
            }
        }
        verificationView = null;
        phase = Phase.Open;
        verifyCloseAt = Time.unscaledTime + 2f;
        Debug.Log("[PinchDrop MR] Expansion complete. Snow pose fixed.");
    }

    private readonly struct HandSample
    {
        public readonly ScenePinchGate.Contact Contact;
        public readonly HandAimState Aim;
        public readonly Vector3? IndexTip;

        public HandSample(HandAimState aim, bool validAim, Vector3? indexTip, float? distance)
        {
            Aim = validAim ? aim : default;
            IndexTip = indexTip;
            Contact = ScenePinchGate.Classify(validAim ? (aim.aimStatus & HandAimStatus.AimIndexPinching) != 0 : (bool?)null, distance);
        }
    }

    private static HandSample ReadHand(HandType side, ref HandJointLocations joints)
    {
        HandAimState aim = default;
#if UNITY_EDITOR
        if (EditorHandSample != null)
        {
            var sample = EditorHandSample(side);
            if (!sample.HasValue) return default;
            aim = sample.Value;
            return new HandSample(aim, (aim.aimStatus & HandAimStatus.AimComputed) != 0, null, null);
        }
#endif
        bool validAim = PXR_HandTracking.GetAimState(side, ref aim) && (aim.aimStatus & HandAimStatus.AimComputed) != 0;
        if (!PXR_HandTracking.GetJointLocations(side, ref joints) || joints.isActive == 0 ||
            joints.jointCount <= (int)HandJoint.JointIndexTip || joints.jointLocations == null ||
            joints.jointLocations.Length <= (int)HandJoint.JointIndexTip)
            return new HandSample(aim, validAim, null, null);

        var index = TrackedTip(joints.jointLocations[(int)HandJoint.JointIndexTip]);
        var thumb = TrackedTip(joints.jointLocations[(int)HandJoint.JointThumbTip]);
        float scale = joints.handScale > .65f && joints.handScale < 1.45f ? joints.handScale : 1;
        float? gap = index.HasValue && thumb.HasValue ? Vector3.Distance(index.Value, thumb.Value) / scale : (float?)null;
        return new HandSample(aim, validAim, index, gap);
    }

    private static Vector3? TrackedTip(HandJointLocation joint)
    {
        const HandLocationStatus tracked = HandLocationStatus.PositionValid | HandLocationStatus.PositionTracked;
        return (joint.locationStatus & tracked) == tracked ? joint.pose.Position.ToVector3() : (Vector3?)null;
    }

    private void BeginClose(string source)
    {
        // Place the destination in front of the wearer once. The street itself
        // stays anchored while the mask contracts towards this world-space card.
        PositionCard();
        blend.SetVector(Centre, photo.transform.position);
        elapsed = 0;
        phase = Phase.Closing;
        SetTransition(1);
        photo.enabled = true;
        RecordComposition(true);
        Debug.Log($"[PinchDrop MR] Retracting snow to photo ({source}).");
    }

    private void FinishClose()
    {
        snow.Hide();
        if (frontSurface) frontSurface.SetActive(false);
        if (surround) surround.SetActive(false);
        ReleaseComposition();
        photo.forceRenderingOff = false;
        loadStarted = false;
        phase = Phase.Card;
        Debug.Log("[PinchDrop MR] Retraction complete. Photo restored.");
    }

    private void PlaceSnow(Quaternion streetHeading)
    {
        Vector3 eye = head.transform.position;
        Vector3 alongStreet = streetHeading * Vector3.forward;
        var rig = head.GetComponentInParent<XROrigin>();
        if (rig != null && rig.Origin != null && rig.CurrentTrackingOriginMode == TrackingOriginModeFlags.Floor)
        {
            float floorY = rig.Origin.transform.position.y;
            float eyeHeight = eye.y - floorY;
            if (eyeHeight >= .3f && eyeHeight <= 2.35f)
            {
                float scale = DesignEyeHeight / SourceRoadDistance;
                Vector3 captureOrigin = eye - alongStreet * (.54f * scale);
                captureOrigin.y = floorY + SourceRoadDistance * scale;
                Quaternion levelRoad = Quaternion.FromToRotation(SourceRoadNormal, Vector3.up);
                snow.transform.SetPositionAndRotation(captureOrigin, streetHeading * levelRoad);
                snow.transform.localScale = new Vector3(scale, scale, -scale);
                PlaceSurround(captureOrigin, streetHeading);
                blend.SetFloat(FloorY, floorY);
                blend.SetFloat(FloorAligned, 1f);
                Debug.Log($"[PinchDrop MR] Aligned fitted road to tracked floor Y={floorY:F2}; eye height={eyeHeight:F2} m, scene scale={scale:F2}.");
                return;
            }
        }

        float previewScale = DesignEyeHeight / SourceRoadDistance;
        Vector3 previewOrigin = eye - alongStreet * EntryAdvance;
        snow.transform.SetPositionAndRotation(previewOrigin, streetHeading * Quaternion.FromToRotation(SourceRoadNormal, Vector3.up));
        snow.transform.localScale = new Vector3(previewScale, previewScale, -previewScale);
        blend.SetFloat(FloorAligned, 0f);
        PlaceSurround(previewOrigin, streetHeading);
        Debug.LogWarning("[PinchDrop MR] Floor tracking is unavailable; showing the eye-level preview.");
    }

    private void PlaceSurround(Vector3 captureOrigin, Quaternion streetHeading)
    {
        if (!surround) return;
        Shader.SetGlobalMatrix("_StreetWorldToGaussian", snow.transform.worldToLocalMatrix);
        Shader.SetGlobalTexture("_StreetSectorMask", sectorCoverage);
        surround.transform.SetPositionAndRotation(captureOrigin, streetHeading);
        surround.transform.localScale = Vector3.one;
    }

    private bool TargetsCard(HandSample sample)
    {
        var aim = sample.Aim;
        Transform trackingSpace = head.transform.parent;
        if ((aim.aimStatus & HandAimStatus.AimRayValid) != 0)
        {
            var ray = new Ray(trackingSpace.TransformPoint(aim.aimRayPose.Position.ToVector3()),
                trackingSpace.rotation * aim.aimRayPose.Orientation.ToQuat() * Vector3.forward);
            var plane = new Plane(photo.transform.forward, photo.transform.position);
            if (plane.Raycast(ray, out float distance) && InsideCard(ray.GetPoint(distance), .03f)) return true;
        }
        return sample.IndexTip.HasValue && InsideCard(trackingSpace.TransformPoint(sample.IndexTip.Value), .12f);
    }

    private bool InsideCard(Vector3 world, float reach)
    {
        Vector3 local = Quaternion.Inverse(photo.transform.rotation) * (world - photo.transform.position);
        Vector3 size = photo.transform.localScale;
        return Mathf.Abs(local.x) <= size.x*.5f+.035f && Mathf.Abs(local.y) <= size.y*.5f+.035f && Mathf.Abs(local.z) <= reach;
    }

    private void OnApplicationPause(bool paused)
    {
        if (paused)
        {
            leftPinch.Reset();
            rightPinch.Reset();
        }
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!paused && XRGeneralSettings.Instance?.Manager?.activeLoader is PXR_Loader)
            PXR_Manager.EnableVideoSeeThrough = true;
#endif
    }

    private void ReleaseComposition()
    {
        if (composition != null)
        {
            if (head) head.RemoveCommandBuffer(CameraEvent.AfterEverything, composition);
            composition.Release();
            composition = null;
        }
    }

    private void OnDestroy()
    {
        ReleaseComposition();
        if (card) Destroy(card);
        if (blend) Destroy(blend);
    }
}

