using UnityEngine;

// The loaded avatar root contains both the normalized Animator and its rendered
// VRM skeleton. Its origin stays at the desktop anchor as the character turns.
internal sealed class ChibiTurntable
{
    readonly Transform avatar;
    readonly Quaternion forward;

    internal float Yaw { get; private set; }

    internal ChibiTurntable(AmadeusCompanion owner)
    {
        avatar = owner.Actor.transform;
        forward = avatar.localRotation;
    }

    internal void SetYaw(float degrees)
    {
        if (!avatar || float.IsNaN(degrees) || float.IsInfinity(degrees)) return;

        float yaw = degrees % 360f;
        if (yaw > 180f) yaw -= 360f;
        if (yaw < -180f) yaw += 360f;
        Yaw = yaw;
        avatar.localRotation = Quaternion.AngleAxis(yaw, Vector3.up) * forward;
    }
}
