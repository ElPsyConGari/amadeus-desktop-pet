using System;
using System.Collections.Generic;
using System.IO;
using UniVRM10;
using UnityEngine;

// The Q model is authored standing upright with both hands beside its coat.
// Only the generic feminine introduction and its standing/petting body are replaced.
public sealed class QuietArrival : MonoBehaviour
{
    const string BaseIdle = "Base Layer.Idle";
    const string HeadPat = "Base Layer.Head Pat";
    const string PortraitIdle = "Base Layer.Big Screen";
    const string WalkIdle = "Locomotion Layer.Idle";
    const string EatIdle = "Eat Layer.Idle";
    static readonly HumanBodyBones[] StanceBones = {
        HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest,
        HumanBodyBones.Neck, HumanBodyBones.Head,
        HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
        HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
        HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
        HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot
    };

    static QuietArrival active;
    static VRMLoader hiddenFor;
    static readonly List<Renderer> placeholder = new List<Renderer>();
    readonly List<Transform> bones = new List<Transform>();
    readonly List<Quaternion> rest = new List<Quaternion>();
    readonly List<Vector3> bindPositions = new List<Vector3>();
    readonly HashSet<Transform> armBones = new HashSet<Transform>();
    readonly Dictionary<Transform,Quaternion> skirtStance = new Dictionary<Transform,Quaternion>();
    Transform hips, chest;
    Vector3 restHips, breathAxis;
    Animator actor;
    AnimatorOverrideController arrivalController;
    int walkLayer, eatLayer;
    float amount = 1f, portraitArmAmount;

    internal Vector3 AuthoredLeft {get;private set;}
    internal void VisitRelaxedPose(Action<Transform,Vector3,Quaternion> collect) {
        for(int i=0;i<bones.Count;i++)collect(bones[i],bindPositions[i],rest[i]);
    }

    public static bool SuppressCover(PetVoiceReactionHandler handler, PetVoiceReactionHandler.VoiceRegion region)
    {
        // The native "Intimate Down" hover sets this one parameter for its body and face layers.
        return region != null && region.hoverAnimationParameter == "IntimeRegion" &&
               handler.avatarAnimator && handler.avatarAnimator.GetComponent<QuietArrival>();
    }

    static string DefaultAvatarPath()
    {
        string root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        string installed = Path.Combine(root, "Amadeus", "Kurisu.vrm");
        if (File.Exists(installed)) return installed;
        string workspace = Path.GetFullPath(Path.Combine(root, "..", "avatar", "Kurisu-wardrobe.vrm"));
        return File.Exists(workspace) ? workspace : null;
    }

    public static bool ResetToKurisu(VRMLoader loader)
    {
        string path = DefaultAvatarPath();
        if (path == null) return false;
        var settings = SaveLoadHandler.Instance;
        if (settings && settings.data != null) {
            settings.data.enableRandomAvatar = false;
            settings.data.enableWindowSitting = true;
            settings.data.selectedModelPath = path;
            settings.SaveToDisk();
        }
        loader.LoadVRM(path);
        return true;
    }

    public static bool ShowBundledLibrary(AvatarLibraryMenu menu, List<AvatarLibraryMenu.AvatarEntry> entries,
        Action<GameObject,AvatarLibraryMenu.AvatarEntry> setup)
    {
        string path = DefaultAvatarPath();
        if (path == null || !menu.contentParent || !menu.avatarItemPrefab) return false;
        var entry = entries?.Find(e => e != null && string.Equals(e.filePath, path, StringComparison.OrdinalIgnoreCase));
        if (entry == null) entry = new AvatarLibraryMenu.AvatarEntry {
            filePath = path, displayName = "Amadeus | Chibi Kurisu", author = "ElPsyConGari / Amadeus desktop pet project",
            version = "1.15", fileType = "VRM1.X"
        };
        foreach (Transform child in menu.contentParent) {
            child.gameObject.SetActive(false);
            Destroy(child.gameObject);
        }
        var row = Instantiate(menu.avatarItemPrefab, menu.contentParent);
        setup(row, entry);
        foreach (string control in new[] { "Remove", "Upload", "UploadBar", "NSFW" }) {
            var part = row.transform.Find(control);
            if (part) part.gameObject.SetActive(false);
        }
        if (entry.polygonCount == 0) {
            var polygons = row.transform.Find("Polygons");
            if (polygons) polygons.gameObject.SetActive(false);
        }
        return true;
    }

    public static void BeginLoad(VRMLoader loader, string path)
    {
        if (!loader || !loader.mainModel || !loader.mainModel.activeInHierarchy || string.IsNullOrEmpty(path)) return;
        string selected = Path.GetFullPath(path);
        string models = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "Q版"));
        if (!File.Exists(selected) || !(string.Equals(selected, DefaultAvatarPath(), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(selected, Path.Combine(models, "净眼外拉版", "红莉栖-Q版白大褂.vrm"), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(selected, Path.Combine(models, "捏脸弧睫版", "红莉栖-Q版白大褂.vrm"), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(selected, Path.Combine(models, "提起发梢版", "红莉栖-Q版白大褂.vrm"), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(selected, Path.Combine(models, "自然眨眼版", "红莉栖-Q版白大褂.vrm"), StringComparison.OrdinalIgnoreCase))) return;
        if (hiddenFor) return;
        hiddenFor = loader;
        foreach (Renderer r in loader.mainModel.GetComponentsInChildren<Renderer>(true)) {
            if (!r.enabled) continue;
            placeholder.Add(r);
            r.enabled = false;
        }
    }

    public static void FinishLoad(VRMLoader loader)
    {
        if (!hiddenFor || hiddenFor != loader) return;
        foreach (Renderer r in placeholder)
            if (r) r.enabled = true;
        placeholder.Clear();
        hiddenFor = null;
    }

    public static void Assign(Animator a, RuntimeAnimatorController controller)
    {
        var model = a.GetComponentInParent<Vrm10Instance>();
        if (!model) model = a.GetComponentInChildren<Vrm10Instance>();
        QuietArrival stance = null;
        if (a.isHuman && model && model.Vrm && AmadeusCompanion.IsChibi(model.Vrm.Meta.Name)) {
            stance = a.GetComponent<QuietArrival>();
            if (!stance) {
                stance = a.gameObject.AddComponent<QuietArrival>();
                stance.Capture(a);
                ChibiContactShadow.Attach(a,model);
            }
            // If the native loader reinitializes again, even its intermediate
            // entry frame samples a standing pose instead of the greeting.
            if (!stance.arrivalController) {
                foreach (var clip in controller.animationClips) {
                    if (!clip || clip.name != "PET_IDLE_UPDATE2_03") continue;
                    stance.arrivalController = new AnimatorOverrideController(controller);
                    stance.arrivalController["PET_INTRO"] = clip;
                    break;
                }
            }
            if (stance.arrivalController) controller = stance.arrivalController;
        }
        a.runtimeAnimatorController = controller;
        if (!stance || !a.isActiveAndEnabled) return;
        // Bind the native controller and skip both default Intro states in
        // this synchronous model-finalization call, before the next render.
        a.Update(0f);
        stance.walkLayer = a.GetLayerIndex("Locomotion Layer");
        stance.eatLayer = a.GetLayerIndex("Eat Layer");
        a.SetFloat("isFemale", 1f);
        a.SetFloat("isMale", 0f);
        a.SetFloat("IdleIndex", 3f);
        a.CrossFadeInFixedTime(BaseIdle, 0f, 0);
        if (stance.walkLayer >= 0) a.CrossFadeInFixedTime(WalkIdle, 0f, stance.walkLayer);
        a.Update(0f);
        active = stance;
        ApplyBody(a);
        Debug.Log("[Amadeus] Quiet arrival: base=" + a.GetCurrentAnimatorStateInfo(0).IsName("Base Layer.Idle") + ", relaxed bones=" + stance.bones.Count);
    }

    public static void AfterRebind(Animator a)
    {
        var pose = active;
        if (!pose || pose.actor != a || !a.isActiveAndEnabled || !a.runtimeAnimatorController) return;
        bool intro = a.GetCurrentAnimatorStateInfo(0).IsName("Base Layer.Intro");
        bool walkIntro = pose.walkLayer >= 0 && a.GetCurrentAnimatorStateInfo(pose.walkLayer).IsName("Locomotion Layer.Intro");
        if (!intro && !walkIntro) return;
        if (intro) {
            a.SetFloat("IdleIndex",3f);
            a.CrossFadeInFixedTime(BaseIdle,0f,0);
        }
        if (walkIntro) a.CrossFadeInFixedTime(WalkIdle,0f,pose.walkLayer);
        a.Update(0f);
    }

    void OnDestroy()
    {
        if (active == this) active = null;
        if (arrivalController) Destroy(arrivalController);
    }

    static void Align(Transform parent, Transform child, Vector3 direction)
    {
        parent.rotation = Quaternion.FromToRotation(child.position - parent.position, direction) * parent.rotation;
    }

    void Capture(Animator a)
    {
        actor = a;
        hips = a.GetBoneTransform(HumanBodyBones.Hips);
        chest = a.GetBoneTransform(HumanBodyBones.UpperChest);
        restHips = hips.localPosition;
        Transform neck=a.GetBoneTransform(HumanBodyBones.Neck);
        Vector3 up=((neck ? neck : a.GetBoneTransform(HumanBodyBones.Head)).position-hips.position).normalized;
        Vector3 across = a.GetBoneTransform(HumanBodyBones.LeftUpperArm).position - a.GetBoneTransform(HumanBodyBones.RightUpperArm).position;
        Vector3 left = (across - up * Vector3.Dot(across, up)).normalized;
        AuthoredLeft = a.transform.InverseTransformDirection(left);
        Vector3 forward = (a.transform.forward - up * Vector3.Dot(a.transform.forward, up)).normalized;
        // Segment directions come from the approved GLB's shoulder/elbow/wrist
        // landmarks. Imported VRMs initially expose the corresponding T-pose.
        for (int side = 0; side < 2; side++) {
            bool l = side == 0;
            Transform arm = a.GetBoneTransform(l ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
            Transform elbow = a.GetBoneTransform(l ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            Transform wrist = a.GetBoneTransform(l ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            armBones.Add(a.GetBoneTransform(l ? HumanBodyBones.LeftShoulder : HumanBodyBones.RightShoulder));
            armBones.Add(arm); armBones.Add(elbow); armBones.Add(wrist);
            Vector3 outwards = l ? left : -left;
            Align(arm, elbow, .097f * outwards - .273f * up + .002f * forward);
            Align(elbow, wrist, .043f * outwards - .230f * up + .026f * forward);
            // In the bell skirt the wrist rests just outside and in front of
            // the ruffle. Keep the same relaxed bend at the elbow.
            Vector3 reach=(wrist.position-arm.position).normalized;
            var partSkirt=Quaternion.FromToRotation(reach,reach+outwards*.183f+forward*.12f);
            skirtStance[arm]=Quaternion.Inverse(arm.parent.rotation)*partSkirt*arm.rotation;
        }
        foreach (HumanBodyBones name in StanceBones) {
            Transform bone = a.GetBoneTransform(name);
            if (!bone) continue;
            bones.Add(bone);
            rest.Add(bone.localRotation);
            bindPositions.Add(bone.localPosition);
        }
        if (chest) breathAxis = chest.InverseTransformDirection(left);
    }

    static bool IsStandingPart(Animator a, int layer, string state, string other = null)
    {
        if (layer < 0) return true;
        var info = a.IsInTransition(layer) ? a.GetNextAnimatorStateInfo(layer) : a.GetCurrentAnimatorStateInfo(layer);
        return info.IsName(state) || (other != null && info.IsName(other));
    }

    public static void ApplyBody(Animator a)
    {
        var pose = active;
        if (!pose || pose.actor != a) return;
        AfterRebind(a);
        bool standing = IsStandingPart(a, 0, BaseIdle, HeadPat) && IsStandingPart(a, pose.walkLayer, WalkIdle) && IsStandingPart(a, pose.eatLayer, EatIdle);
        float weight = pose.amount = Mathf.MoveTowards(pose.amount, standing ? 1f : 0f, 6f * Time.unscaledDeltaTime);
        // BIG_SCREEN_01 raises both arms across the portrait several seconds in.
        // Keep the coat's relaxed arm pose underneath independent wrist drags.
        // Screen Saver and Alarm are separate native states.
        bool portrait = IsStandingPart(a, 0, PortraitIdle) && IsStandingPart(a, pose.eatLayer, EatIdle);
        float portraitArms = pose.portraitArmAmount = Mathf.MoveTowards(pose.portraitArmAmount, portrait ? 1f : 0f, 7f * Time.unscaledDeltaTime);
        if (weight <= 0f && portraitArms <= 0f) return;
        pose.hips.localPosition = Vector3.Lerp(pose.hips.localPosition, pose.restHips, weight);
        float breath = .38f * Mathf.Sin(Time.unscaledTime * 1.42f);
        var companion=AmadeusCompanion.Current;
        bool skirt=companion && companion.Actor==a && companion.Wardrobe && companion.Wardrobe.WearsMaid;
        for (int i = 0; i < pose.bones.Count; i++) {
            Transform bone = pose.bones[i];
            Quaternion rotation = pose.rest[i];
            Quaternion skirtRotation;
            if(skirt && pose.skirtStance.TryGetValue(bone,out skirtRotation))rotation=skirtRotation;
            if (bone == pose.chest) rotation *= Quaternion.AngleAxis(breath, pose.breathAxis);
            float blend = portraitArms > weight && pose.armBones.Contains(bone) ? portraitArms : weight;
            bone.localRotation = Quaternion.Slerp(bone.localRotation, rotation, blend);
        }
    }
}
