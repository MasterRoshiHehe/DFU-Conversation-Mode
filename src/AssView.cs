// v0.99.38 A.S.S.: the player's view during a scene stage (spec: "camera view per stage": pitch, height, roll).
// The stage's view is added to the talk's camera pose for the frame's renders only (PushLevelPose / PopLevelPose, like the
// punch recoil), so nothing of the player object moves and nothing needs restoring when the scene ends. The scene's
// picture is placed by its screen rectangle, so only the room behind it turns.
using UnityEngine;
using DaggerfallWorkshop.Game;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        float assPitch, assHeight, assRoll;         // shown now
        float assPitchTo, assHeightTo, assRollTo;   // the stage's view
        const float AssViewSpeed = 3f;              // how fast the view eases to a new stage's (1/s)

        void AssSetView(float pitch, float height, float roll, bool now)
        {
            assPitchTo = Mathf.Clamp(pitch, -Ass.MaxPitch, Ass.MaxPitch);
            assHeightTo = Mathf.Clamp(height, -Ass.MaxHeight, Ass.MaxHeight);
            assRollTo = Mathf.Clamp(roll, -Ass.MaxRoll, Ass.MaxRoll);
            if (now) { assPitch = assPitchTo; assHeight = assHeightTo; assRoll = assRollTo; }
        }

        void AssViewTick(float dt)
        {
            float k = 1f - Mathf.Exp(-AssViewSpeed * dt);
            assPitch = Mathf.Lerp(assPitch, assPitchTo, k);
            assHeight = Mathf.Lerp(assHeight, assHeightTo, k);
            assRoll = Mathf.Lerp(assRoll, assRollTo, k);
            if (Mathf.Abs(assPitch - assPitchTo) < 0.01f) assPitch = assPitchTo;
            if (Mathf.Abs(assHeight - assHeightTo) < 0.001f) assHeight = assHeightTo;
            if (Mathf.Abs(assRoll - assRollTo) < 0.01f) assRoll = assRollTo;
        }

        // From PushLevelPose: adds the scene's view to the main camera for this render. `posed` = the camera is already
        // posed (its true place is saved); the return value says the same after this step.
        bool AssPushView(Camera cam, bool posed)
        {
            if (assScene == null || cam == null || GameManager.Instance == null || cam != GameManager.Instance.MainCamera)
                return posed;
            if (Mathf.Abs(assPitch) < 0.01f && Mathf.Abs(assHeight) < 0.001f && Mathf.Abs(assRoll) < 0.01f)
                return posed;
            if (!posed)
            {
                if (posedCamera != null) return false;
                posedSavedPos = cam.transform.position;
                posedSavedRot = cam.transform.rotation;
                posedCamera = cam;
            }
            cam.transform.position = cam.transform.position + Vector3.up * assHeight;
            cam.transform.rotation = cam.transform.rotation * Quaternion.Euler(assPitch, 0f, assRoll);
            return true;
        }
    }
}
