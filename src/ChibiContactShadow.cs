using System;
using Kirurobo;
using UniVRM10;
using UnityEngine;
using UnityEngine.Rendering;

// A desktop contact shadow follows the soles. The large light-cast receiver
// remains available to other models when this avatar is disabled or replaced.
public sealed class ChibiContactShadow : MonoBehaviour
{
    static MeshRenderer receiver;
    static int owners;
    static bool receiverWasEnabled;
    Animator actor;
    Transform leftFoot, rightFoot;
    Vector3 leftSole, rightSole;
    GameObject decal;
    Mesh shape;
    MeshRenderer ink;
    Material material;
    UniWindowController window;
    float opacity;
    bool ownsReceiver;

    // Project the same rigid shoe landmarks used by the desktop shadow.
    internal bool TrySolePlane(Vector3 up,out float soleHeight){
        soleHeight=0f;
        if(!shape || !leftFoot || !rightFoot)return false;
        soleHeight=Mathf.Min(Vector3.Dot(up,leftFoot.TransformPoint(leftSole)),
                             Vector3.Dot(up,rightFoot.TransformPoint(rightSole)));
        return true;
    }

    public static void Attach(Animator actor, Vrm10Instance avatar)
    {
        if (actor.GetComponent<ChibiContactShadow>()) return;
        var component = actor.gameObject.AddComponent<ChibiContactShadow>();
        component.actor = actor;
        component.leftFoot = avatar.Humanoid.GetBoneTransform(HumanBodyBones.LeftFoot);
        component.rightFoot = avatar.Humanoid.GetBoneTransform(HumanBodyBones.RightFoot);
        var shoes = Array.Find(actor.GetComponentsInChildren<SkinnedMeshRenderer>(), r =>
            r.sharedMesh && r.sharedMesh.name.StartsWith("Round-toe shoes", StringComparison.Ordinal));
        var shader = Shader.Find("Sprites/Default");
        if (!shader) shader = Shader.Find("UI/Default");
        if (!shoes || !shader || !component.FindSoles(shoes)) { component.enabled = false; return; }
        component.window = UnityEngine.Object.FindFirstObjectByType<UniWindowController>();
        component.shape = BuildShape();
        component.material = new Material(shader);
        component.material.renderQueue = 2990;
        component.decal = new GameObject("Kurisu contact shadow");
        component.decal.layer = shoes.gameObject.layer;
        component.decal.AddComponent<MeshFilter>().sharedMesh = component.shape;
        component.ink = component.decal.AddComponent<MeshRenderer>();
        component.ink.sharedMaterial = component.material;
        component.ink.shadowCastingMode = ShadowCastingMode.Off;
        component.ink.receiveShadows = false;
        component.ink.enabled = false;
        component.HideReceiver();
        Debug.Log("[Amadeus] Sole contact shadow ready; native receiver hidden="+component.ownsReceiver);
    }

    bool FindSoles(SkinnedMeshRenderer shoes)
    {
        // Mesh vertices are still in the original VRM metres here. Each shoe
        // is rigidly weighted, so two bind-space points suffice for all frames.
        if (!leftFoot || !rightFoot) return false;
        Mesh mesh = shoes.sharedMesh;
        Transform[] joints = shoes.bones;
        var left = Array.IndexOf(joints, leftFoot);
        var right = Array.IndexOf(joints, rightFoot);
        var poses = mesh.bindposes;
        var weights = mesh.boneWeights;
        var vertices = mesh.vertices;
        if (left < 0 || right < 0 || left >= poses.Length || right >= poses.Length || weights.Length != vertices.Length) return false;
        float lowL = 1e20f, lowR = 1e20f;
        for (int i = 0; i < vertices.Length; i++) {
            if (weights[i].boneIndex0 == left) lowL = Mathf.Min(lowL,vertices[i].y);
            if (weights[i].boneIndex0 == right) lowR = Mathf.Min(lowR,vertices[i].y);
        }
        int nl = 0, nr = 0;
        for (int i = 0; i < vertices.Length; i++) {
            if (weights[i].boneIndex0 == left && vertices[i].y < lowL + .006f) { leftSole += vertices[i]; nl++; }
            if (weights[i].boneIndex0 == right && vertices[i].y < lowR + .006f) { rightSole += vertices[i]; nr++; }
        }
        if (nl == 0 || nr == 0) return false;
        leftSole = poses[left].MultiplyPoint3x4(leftSole/nl);
        rightSole = poses[right].MultiplyPoint3x4(rightSole/nr);
        return true;
    }

    static Mesh BuildShape()
    {
        const int segments = 56, rings = 8;
        var vertices = new Vector3[1+rings*segments];
        var colors = new Color32[vertices.Length];
        var uv = new Vector2[vertices.Length];
        var triangles = new int[segments*(3+(rings-1)*6)];
        colors[0] = new Color32(255,255,255,255);
        int cursor = 0;
        for (int ring=1; ring<=rings; ring++) {
            float radius = (float)ring/rings;
            float fade = 1f-radius*radius;
            byte alpha = (byte)Mathf.RoundToInt(255f*fade*fade);
            for (int j=0; j<segments; j++) {
                float a = j*(6.28318531f/segments);
                int i = 1+(ring-1)*segments+j;
                int next = 1+(ring-1)*segments+(j+1)%segments;
                vertices[i] = new Vector3(radius*Mathf.Cos(a),radius*Mathf.Sin(a),0);
                colors[i] = new Color32(255,255,255,alpha);
                if (ring==1) {
                    triangles[cursor++] = 0; triangles[cursor++] = next; triangles[cursor++] = i;
                } else {
                    triangles[cursor++] = i-segments; triangles[cursor++] = next; triangles[cursor++] = i;
                    triangles[cursor++] = i-segments; triangles[cursor++] = next-segments; triangles[cursor++] = next;
                }
            }
        }
        return new Mesh { name="Kurisu soft oval", vertices=vertices, colors32=colors, uv=uv, triangles=triangles };
    }

    void HideReceiver()
    {
        if (ownsReceiver || !ink) return;
        if (owners==0) {
            var original = GameObject.Find("Shadow");
            receiver = original && !original.transform.parent ? original.GetComponent<MeshRenderer>() : null;
            if (!receiver) return;
            receiverWasEnabled = receiver.enabled;
            receiver.enabled = false;
        }
        owners++;
        ownsReceiver = true;
    }

    void LateUpdate()
    {
        var companion = AmadeusCompanion.Current;
        if (!ink || !companion || companion.Actor!=actor || !companion.View || !leftFoot || !rightFoot) {
            if (ink) ink.enabled = false;
            return;
        }
        var camera = companion.View;
        Vector3 l = camera.WorldToScreenPoint(leftFoot.TransformPoint(leftSole));
        Vector3 r = camera.WorldToScreenPoint(rightFoot.TransformPoint(rightSole));
        float h = companion.Height;
        float x = (l.x+r.x)*.5f, y = Mathf.Min(l.y,r.y);
        bool onScreen = l.z>0 && r.z>0 && x>=0 && x<=Screen.width && y>=-2 && y<=Screen.height;
        var state = actor.GetCurrentAnimatorStateInfo(0);
        bool sitting = actor.GetBool("isSitting") || state.IsName("Base Layer.WindowSit") || ChibiRestPose.Sleeping(actor,state);
        bool supported = onScreen && !actor.GetBool("isDragging") && !sitting;
        opacity = Mathf.MoveTowards(opacity,supported ? 1f : 0f,Time.unscaledDeltaTime*(supported?3.4f:7f));
        ink.enabled = opacity>.001f && onScreen;
        if (!ink.enabled) return;
        float rx = Mathf.Min(.145f*h,Screen.width*.40f), ry = Mathf.Min(.015f*h,Screen.height*.09f);
        float z = Mathf.Max(l.z,r.z)+Vector3.Distance(leftFoot.position,rightFoot.position)+.04f;
        var pixel = new Vector3(Mathf.Clamp(x,rx+1,Screen.width-rx-1),
                                Mathf.Clamp(y+.0025f*h,ry+1,Screen.height-ry-1),z);
        var center = camera.ScreenToWorldPoint(pixel);
        decal.transform.position = center;
        decal.transform.rotation = camera.transform.rotation;
        decal.transform.localScale = new Vector3(
            Vector3.Distance(center,camera.ScreenToWorldPoint(pixel+Vector3.right*rx)),
            Vector3.Distance(center,camera.ScreenToWorldPoint(pixel+Vector3.up*ry)),1);
        // Pixels containing only the shadow stay click-through on transparent windows.
        float ceiling = window ? Mathf.Max(0,window.opacityThreshold-.012f) : .085f;
        material.color = new Color(.095f,.080f,.085f,Mathf.Min(.095f,ceiling)*opacity);
    }

    void OnEnable() { HideReceiver(); }

    void OnDisable()
    {
        if (ink) ink.enabled = false;
        if (!ownsReceiver) return;
        ownsReceiver = false;
        if (--owners==0 && receiver) receiver.enabled = receiverWasEnabled;
    }

    void OnDestroy()
    {
        if (decal) Destroy(decal);
        if (shape) Destroy(shape);
        if (material) Destroy(material);
    }
}

