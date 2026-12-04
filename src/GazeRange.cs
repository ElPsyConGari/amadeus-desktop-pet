using System;

public struct GazeTarget
{
    public float Weight, Yaw, Pitch;
}

public static class GazeRange
{
    public const float DegreesPerRadian = 57.2957795f;

    private static float Clamp(float value, float low, float high)
    {
        return Math.Max(low, Math.Min(high, value));
    }

    public static float Radius(float height) { return Math.Min(.5f * height, 260f); }

    // All positions are in this camera's screen coordinates. The body is a line with rounded ends.
    public static GazeTarget Evaluate(float x, float y, float eyesX, float eyesY,
                                      float feetX, float feetY, float height)
    {
        if (height < 1) return new GazeTarget();
        float dx = x - eyesX, dy = y - eyesY;
        float bodyX = feetX - eyesX, bodyY = feetY - eyesY;
        float lengthSquared = bodyX * bodyX + bodyY * bodyY;
        float t = lengthSquared > 1 ? Clamp((dx * bodyX + dy * bodyY) / lengthSquared, 0, 1) : 0;
        float edgeX = dx - t * bodyX, edgeY = dy - t * bodyY;
        float distance = (float)Math.Sqrt(edgeX * edgeX + edgeY * edgeY);
        float radius = Radius(height);
        float fade = Clamp((distance / radius - .69f) / .31f, 0, 1);
        float weight = 1 - fade * fade * (3 - 2 * fade);
        return new GazeTarget {
            Weight = weight,
            Yaw = 27 * Clamp(dx / (.82f * radius), -1, 1) * weight,
            Pitch = Clamp(21 * dy / (.64f * radius), -7, 21) * weight
        };
    }
}
