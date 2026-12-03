using Bulbul;
using UnityEngine;

public sealed partial class SatoneTouch
{
    private HeroineService eyeOwner, shyOwner;
    private FaceReaction closedEyes, shyFace;
    private bool wantEyesClosed;
    private float eyesWeight, shyStarted, releaseHeadPoseAt;
    private BoneReaction shyHead, shyChest;
    private ArmReach reach;

    private sealed class FaceReaction
    {
        internal SkinnedMeshRenderer Face;
        internal int[] Index;
        internal float[] Baseline, Target;

        internal void Set(float amount)
        {
            if (!Face) return;
            for (int i = 0; i < Index.Length; i++)
                if (Index[i] >= 0) Face.SetBlendShapeWeight(Index[i], Mathf.Lerp(Baseline[i], Target[i], amount));
        }
    }

    private sealed class ArmReach
    {
        internal HeroineService Owner;
        internal Transform Shoulder, Elbow, Hand, OtherShoulder;
        internal float Start;
        private Quaternion shoulderOriginal, elbowOriginal, shoulderApplied, elbowApplied;
        private bool overridden;

        internal void ReleaseFrame()
        {
            if (!overridden) return;
            if (Shoulder && Quaternion.Angle(Shoulder.localRotation, shoulderApplied) < 0.1f)
                Shoulder.localRotation = shoulderOriginal;
            if (Elbow && Quaternion.Angle(Elbow.localRotation, elbowApplied) < 0.1f)
                Elbow.localRotation = elbowOriginal;
            overridden = false;
        }

        internal void Pose(Camera view, float weight)
        {
            ReleaseFrame();
            if (!view || !Shoulder || !Elbow || !Hand || weight <= 0f) return;
            Vector3 origin = Shoulder.position, elbow = Elbow.position, wrist = Hand.position;
            float upper = Vector3.Distance(origin, elbow), lower = Vector3.Distance(elbow, wrist);
            if (upper < 0.01f || lower < 0.01f) return;
            var toward = (view.transform.position - origin).normalized;
            var outward = OtherShoulder ? (origin - OtherShoulder.position).normalized : Vector3.zero;
            var direction = (toward + Vector3.down * 0.31f + outward * 0.13f).normalized;
            var bend = Vector3.ProjectOnPlane(Vector3.down + outward * 0.35f, direction).normalized;
            if (bend.sqrMagnitude < 0.001f) return;
            float distance = Mathf.Clamp((upper + lower) * 0.84f, Mathf.Abs(upper - lower) + 0.001f, upper + lower - 0.001f);
            float projection = (upper * upper + distance * distance - lower * lower) / (2f * distance);
            float perpendicular = Mathf.Sqrt(Mathf.Max(0f, upper * upper - projection * projection));
            var goalElbow = origin + direction * projection + bend * perpendicular;
            var goalWrist = origin + direction * distance;
            shoulderOriginal = Shoulder.localRotation;
            elbowOriginal = Elbow.localRotation;
            var upperDelta = Quaternion.FromToRotation(elbow - origin, goalElbow - origin);
            Shoulder.rotation = Quaternion.Slerp(Quaternion.identity, upperDelta, weight) * Shoulder.rotation;
            var lowerDelta = Quaternion.FromToRotation(Hand.position - Elbow.position, goalWrist - goalElbow);
            Elbow.rotation = Quaternion.Slerp(Quaternion.identity, lowerDelta, weight) * Elbow.rotation;
            shoulderApplied = Shoulder.localRotation;
            elbowApplied = Elbow.localRotation;
            overridden = true;
        }
    }

    private sealed class BoneReaction
    {
        private readonly Transform bone;
        private Quaternion previous, applied;
        private bool overridden;

        internal BoneReaction(Transform bone) { this.bone = bone; }

        internal void Set(Quaternion rotation)
        {
            Release();
            if (!bone) return;
            previous = bone.localRotation;
            bone.rotation = rotation * bone.rotation;
            applied = bone.localRotation;
            overridden = true;
        }

        internal void Release()
        {
            if (overridden && bone && Quaternion.Angle(bone.localRotation, applied) < 0.1f)
                bone.localRotation = previous;
            overridden = false;
        }
    }

    private FaceReaction CaptureFace(string[] names, float[] weights)
    {
        if (!faceModel || !faceModel.sharedMesh) return null;
        var mesh = faceModel.sharedMesh;
        var indices = new int[names.Length];
        var baseline = new float[names.Length];
        bool valid = false;
        for (int i = 0; i < names.Length; i++)
        {
            indices[i] = mesh.GetBlendShapeIndex("blendShape1." + names[i]);
            if (indices[i] < 0) continue;
            baseline[i] = faceModel.GetBlendShapeWeight(indices[i]);
            valid = true;
        }
        return valid ? new FaceReaction { Face = faceModel, Index = indices, Baseline = baseline, Target = weights } : null;
    }

    private void BeginEyeClose(HeroineService service)
    {
        StopShyReaction();
        releaseHeadPoseAt = 0f;
        if (wantEyesClosed && eyeOwner == service) return;
        if (closedEyes == null)
        {
            bool combined = faceModel && faceModel.sharedMesh && faceModel.sharedMesh.GetBlendShapeIndex("blendShape1.Eye_blink") >= 0;
            closedEyes = combined
                ? CaptureFace(new[] { "Eye_blink", "Mouth_smile", "Eyeblow_smile_L", "Eyeblow_smile_R" },
                    new[] { 100f, 52f, 32f, 32f })
                : CaptureFace(new[] { "Eye_blink_L", "Eye_blink_R", "Mouth_smile", "Eyeblow_smile_L", "Eyeblow_smile_R" },
                    new[] { 100f, 100f, 52f, 32f, 32f });
            if (closedEyes == null) return;
            eyeOwner = service;
        }
        wantEyesClosed = true;
        if (!service.IsSleeping() && !service.IsPlayingPomodoroAction())
            LookTowardUser(service, 1f, 0f, float.PositiveInfinity);
        Logger.LogInfo("Head pet started the eyes-closed smile and camera-facing pose.");
    }

    private void EndEyeClose()
    {
        releaseHeadPoseAt = 0f;
        if (wantEyesClosed && float.IsPositiveInfinity(restoreAt)) RestoreGaze();
        wantEyesClosed = false;
    }

    private void BeginArmReach(HeroineService service, bool left)
    {
        var upper = FindBone(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
        var elbow = FindBone(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
        var hand = FindBone(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
        if (!upper || !elbow || !hand) return;
        if (reach != null)
        {
            if (reach.Shoulder == upper && Time.realtimeSinceStartup - reach.Start < 0.25f) return;
            reach.ReleaseFrame();
        }
        reach = new ArmReach { Owner = service, Shoulder = upper, Elbow = elbow, Hand = hand,
            OtherShoulder = FindBone(left ? HumanBodyBones.RightUpperArm : HumanBodyBones.LeftUpperArm),
            Start = Time.realtimeSinceStartup };
        Logger.LogInfo("Touch requested " + (left ? "left" : "right") + " hand reach.");
    }

    private void BeginShyReaction(HeroineService service)
    {
        var now = Time.realtimeSinceStartup;
        if (shyOwner && now - shyStarted < 2f) return;
        StopShyReaction();
        EndEyeClose();
        if (closedEyes != null)
        {
            closedEyes.Set(0f);
            eyesWeight = 0f;
            closedEyes = null;
            eyeOwner = null;
        }
        shyFace = CaptureFace(new[] { "Eye_look_down", "Eyeblow_smile_L", "Eyeblow_smile_R" },
            new[] { 62f, 52f, 52f });
        shyHead = new BoneReaction(FindBone(HumanBodyBones.Head));
        var chest = FindBone(HumanBodyBones.Chest);
        shyChest = new BoneReaction(chest ? chest : FindBone(HumanBodyBones.Spine));
        shyOwner = service;
        shyStarted = now;
        Logger.LogInfo("Upper-body touch started the shy recoil, glance down and return.");
    }

    private void UpdateShyPose(float age)
    {
        float flinch = Fade(age / 0.14f) * (1f - Fade((age - 0.14f) / 0.39f));
        float bashful = Fade((age - 0.12f) / 0.38f) * (1f - Fade((age - 1.16f) / 0.64f));
        if (shyFace != null) shyFace.Set(bashful);
        var camera = Camera.main;
        var head = FindBone(HumanBodyBones.Head);
        if (!camera || !head) return;
        var toward = Vector3.ProjectOnPlane(camera.transform.position - head.position, Vector3.up).normalized;
        var right = Vector3.Cross(toward, Vector3.up);
        if (right.sqrMagnitude < 0.01f) return;
        shyChest.Set(Quaternion.AngleAxis(5f * flinch - 5f * bashful, right));
        shyHead.Set(Quaternion.AngleAxis(11f * bashful, Vector3.up) *
            Quaternion.AngleAxis(3f * flinch - 12f * bashful, right));
    }

    private void StopShyReaction()
    {
        if (shyFace != null) shyFace.Set(0f);
        if (shyHead != null) shyHead.Release();
        if (shyChest != null) shyChest.Release();
        shyFace = null;
        shyHead = shyChest = null;
        shyOwner = null;
    }

    private void LateUpdate()
    {
        if (instance != this) return;
        bool inRoom = IsNormalRoom();
        float now = Time.realtimeSinceStartup;
        if (closedEyes != null)
        {
            if (!inRoom || !CanTouch(eyeOwner) || !Application.isFocused ||
                (releaseHeadPoseAt > 0f && now >= releaseHeadPoseAt)) EndEyeClose();
            eyesWeight = Mathf.MoveTowards(eyesWeight, wantEyesClosed ? 1f : 0f, Time.unscaledDeltaTime * 4.5f);
            closedEyes.Set(eyesWeight);
            if (!wantEyesClosed && eyesWeight <= 0f) { closedEyes = null; eyeOwner = null; }
        }
        if (reach != null)
        {
            float age = now - reach.Start;
            if (!inRoom || !CanTouch(reach.Owner) || age >= 1.15f || !Application.isFocused)
            {
                reach.ReleaseFrame();
                reach = null;
            }
            else reach.Pose(Camera.main, Mathf.Min(Fade(age / 0.30f), Fade((1.15f - age) / 0.42f)));
        }
        if (shyOwner)
        {
            float age = now - shyStarted;
            if (!inRoom || !CanTouch(shyOwner) || age >= 1.80f || !Application.isFocused)
                StopShyReaction();
            else UpdateShyPose(age);
        }
    }

    private static float Fade(float value)
    {
        value = Mathf.Clamp01(value);
        return value * value * (3f - 2f * value);
    }

    private void StopTouchVisuals()
    {
        if (closedEyes != null) closedEyes.Set(0f);
        StopShyReaction();
        if (reach != null) reach.ReleaseFrame();
    }
}
