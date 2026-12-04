using System;
using System.Collections.Generic;
using Kirurobo;
using UniGLTF.SpringBoneJobs.Blittables;
using UniVRM10;
using UnityEngine;

// Window dragging moves the character across the monitor without translating
// its Unity skeleton. Supply that missing motion to the native hair solver.
internal sealed class ChibiHairMotion
{
    static readonly bool check = Array.IndexOf(Environment.GetCommandLineArgs(), "--amadeus-gesture-check") >= 0;
    static ChibiHairMotion active;
    readonly AmadeusCompanion owner;
    readonly List<Segment> segments = new List<Segment>();
    Vector2 previousPointer, velocity;
    float carryBlend;
    bool wasCarried;

    struct Segment {
        public Transform bone, scalp;
        public Vector3 restingDirection;
        public BlittableJointMutable rest;
        public bool rear, tip;
        public float screenSide;
    }

    ChibiHairMotion(AmadeusCompanion companion)
    {
        owner = companion;
        foreach (var spring in owner.Vrm.SpringBone.Springs) {
            bool rear = spring.Name == "hairBackL" || spring.Name == "hairBackR";
            if (!rear && spring.Name != "hairSideL" && spring.Name != "hairSideR") continue;
            if (spring.Joints.Count != 3) continue;
            var root = spring.Joints[0].transform;
            var scalp = root.parent;
            Vector3 down = (spring.Joints[1].transform.position-root.position).normalized;
            for (int i=0; i<2; ++i) {
                var joint = spring.Joints[i];
                if (!joint) continue;
                segments.Add(new Segment { bone=joint.transform, scalp=scalp, restingDirection=scalp.InverseTransformDirection(down),
                    rest=joint.Blittable, rear=rear, tip=i==1,
                    screenSide=spring.Name.EndsWith("L",StringComparison.Ordinal) ? 1f : -1f });
            }
        }
        Debug.Log("[Amadeus] Hair spring segments: " + segments.Count);
    }

    internal static void Step(AmadeusCompanion companion)
    {
        if (active == null || active.owner != companion) active = new ChibiHairMotion(companion);
        if (active.segments.Count == 0) return;

        bool carried = companion.Actor.GetBool("isDragging");
        Vector2 desktop = UniWindowController.GetCursorPosition();
        if (check) AmadeusProbe.HairInput(companion, ref carried, ref desktop);
        active.Advance(carried, desktop);
    }

    void Advance(bool carried, Vector2 desktop)
    {
        float elapsed = Time.unscaledDeltaTime;
        float dt = Mathf.Clamp(elapsed, .001f, .07f);
        Vector2 target = Vector2.zero;
        if (carried && wasCarried && elapsed < .16f) {
            // Convert native desktop pixels to character heights per second.
            var window = UniWindowController.current;
            float pixelScale = window && Screen.height > 0 ? window.windowSize.y / Screen.height : 1f;
            float onScreen = Mathf.Max(90f, owner.Height * Mathf.Max(.2f,pixelScale));
            target = (desktop - previousPointer) / (dt * onScreen);
            if (target.sqrMagnitude > 2.4f*2.4f) target = target.normalized * 2.4f;
        }
        previousPointer = desktop;
        wasCarried = carried;
        if (!carried && carryBlend == 0 && velocity.sqrMagnitude == 0) return;

        velocity = Vector2.Lerp(velocity, target, 1f - Mathf.Exp(-dt / .060f));
        carryBlend = Mathf.MoveTowards(carryBlend, carried ? 1f : 0f, dt * (carried ? 7f : 3.5f));
        if (!carried && velocity.sqrMagnitude < .0001f) velocity = Vector2.zero;
        // Restore the asset's original parameters exactly after the release.
        bool atRest = !carried && carryBlend == 0 && velocity.sqrMagnitude == 0;
        float scale = Mathf.Max(.05f, Mathf.Abs(owner.Vrm.transform.lossyScale.y));
        var camera = owner.View.transform;
        foreach (var segment in segments) {
            var settings = segment.rest;
            if (!atRest) {
                // Longer locks and free tips travel further than their roots.
                float response = (segment.rear ? .96f : .68f) * (segment.tip ? 1f : .80f);
                float dragX = Mathf.Clamp(-velocity.x * response, -.84f, .84f);
                float vertical = Mathf.Clamp(velocity.y, -1.6f, 1.6f);
                // An upward pull tensions the hair behind the shoulders. Allow
                // the tips to fan slightly, then settle straight under gravity.
                float flare = segment.screenSide * Mathf.Abs(vertical) * (segment.rear ? .10f : .07f);
                // If the pickup pose rotates the scalp sideways or upside
                // down, gravity must overcome the rest-pose spring even
                // after the pointer has stopped moving.
                Vector3 natural = segment.scalp.TransformDirection(segment.restingDirection);
                float inversion = Mathf.SmoothStep(0,1,Mathf.InverseLerp(-.48f,.80f,Vector3.Dot(natural,Vector3.up)));
                flare += segment.screenSide * .13f * inversion * carryBlend;
                Vector3 inertia = camera.right*(dragX + flare)
                                + camera.up*(-vertical * response * .42f)
                                + camera.forward*(Mathf.Max(0,vertical) * response * .17f);
                Vector3 acceleration = settings.gravityDir * settings.gravityPower
                                     + (inertia + Vector3.down * ((.84f+2.0f*inversion) * carryBlend)) * scale;
                settings.gravityPower = acceleration.magnitude;
                settings.gravityDir = settings.gravityPower > .00001f ? acceleration / settings.gravityPower : Vector3.down;
                settings.stiffnessForce *= Mathf.Lerp(1f,segment.tip ? .64f : .78f,carryBlend);
                settings.dragForce = Mathf.Lerp(settings.dragForce, segment.tip ? .30f : .40f, carryBlend);
            }
            owner.Vrm.Runtime.SpringBone.SetJointLevel(segment.bone, settings);
        }
    }
}

