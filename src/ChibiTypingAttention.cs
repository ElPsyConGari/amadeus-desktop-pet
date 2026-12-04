using UnityEngine;

// A glance can share the hands with typing. A deliberate visit borrows both
// hands briefly, then gives the work back even if the pointer stays parked.
internal sealed class ChibiTypingAttention
{
    bool inside, answered, parkedOnDelivery;
    Vector2 anchor;
    float entered, stillSince, lookUntil;
    internal float Eyes {get; private set;}
    internal float Head {get; private set;}
    internal GazeTarget Target {get; private set;}

    internal void Reset()
    {
        inside=answered=parkedOnDelivery=false;
        Eyes=Head=lookUntil=0f;
        Target=new GazeTarget();
    }

    internal void Step(float now,float age,Vector2 cursor,GazeTarget gaze,float height)
    {
        // Some input jitter is normal at the edge of the gaze falloff.
        bool near=gaze.Weight>(inside ? .08f : .18f);
        bool atKeyboard=age>=1.55f && age<6.36f;
        if(!atKeyboard){
            // Delivering the laptop usually leaves the pointer over the pet.
            // Only a fresh visit should distract her once it is open.
            Reset();inside=answered=parkedOnDelivery=near;anchor=cursor;
            return;
        }
        if(near){
            Target=gaze;
            float tolerance=Mathf.Clamp(.055f*GazeRange.Radius(height),4f,12f);
            // Moving deliberately from the delivery spot counts as a fresh
            // approach even if it stays inside her personal space.
            if(!inside || (parkedOnDelivery && (cursor-anchor).sqrMagnitude>6.25f*tolerance*tolerance)){
                anchor=cursor;entered=stillSince=now;answered=parkedOnDelivery=false;lookUntil=0f;
            }
            if(!answered && (cursor-anchor).sqrMagnitude>tolerance*tolerance){
                anchor=cursor;stillSince=now;
            }
            if(!answered && now-stillSince>=.40f){
                answered=true;lookUntil=now+1.25f;
            }
        }
        bool looking=near && now<lookUntil;
        bool glancing=near && !answered && now-entered<.65f;
        float dt=Mathf.Min(.12f,Time.unscaledDeltaTime);
        Eyes=Mathf.MoveTowards(Eyes,looking || glancing ? 1f : 0f,dt*9f);
        Head=Mathf.MoveTowards(Head,looking ? 1f : 0f,dt*(looking ? 4.4f : 3.8f));
        inside=near;
    }
}
