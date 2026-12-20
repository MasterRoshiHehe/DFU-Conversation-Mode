// Conversation Mode - quick visual feedback (v0.27.0)
// Dodge pulse (user): a dodged slap or punch kicks the view out and back in. The portrait stays put in the world
// (InWorldPortrait.FreezeWorld) so it shrinks with everything else, and the NPC's sprite fades in behind it for
// the moment the view is wide (same trick as the "eyes up here" pan), then hides again.
// Opinion shake (user, Stardew style): when an NPC thinks less of the player, the portrait shakes sideways
// (InWorldPortrait.Shake; called from NpcDisposition.Adjust).

using UnityEngine;

namespace ConversationMode
{
    public partial class ConversationModeMain
    {
        const float DodgeOut = 0.07f, DodgeBack = 0.28f, DodgeWiden = 1.25f;
        float dodgeT = -1f, dodgeBaseFov;
        bool dodgeSprite, dodgeFroze;
        float dodgeQueued = -1f;   // v0.38.3 (user: no dodge effect): a dodge during the eyes-up pan or zoom waits for it

        public void DodgePulse()
        {
            if (activeWindow == null || zoomCamera == null || dodgeT >= 0f)
                return;
            if (eyesT >= 0f || fovT < 1f)
            {
                dodgeQueued = Time.realtimeSinceStartup;
                return;
            }
            dodgeQueued = -1f;
            dodgeT = 0f;
            dodgeBaseFov = zoomCamera.fieldOfView;
            dodgeFroze = !InWorldPortrait.FreezeWorld;
            InWorldPortrait.FreezeWorld = true;
            dodgeSprite = hideNpcSprite && hiddenRenderers.Count > 0;
            if (dodgeSprite)
            {
                RestoreNpc();
                StartSpriteFade();
                SetSpriteAlpha(0f);
            }
            Debug.Log("[ConversationMode] Dodge pulse" + (dodgeSprite ? " (sprite behind the portrait)." : "."));
        }

        void TickDodgePulse()
        {
            if (dodgeQueued >= 0f && dodgeT < 0f)
            {
                if (activeWindow == null || Time.realtimeSinceStartup - dodgeQueued > 4f) dodgeQueued = -1f;
                else if (eyesT < 0f && fovT >= 1f) DodgePulse();
            }
            if (dodgeT < 0f) return;
            if (activeWindow == null || zoomCamera == null) { EndDodgePulse(); return; }
            dodgeT += Time.unscaledDeltaTime;
            float k;
            if (dodgeT < DodgeOut) { float a = dodgeT / DodgeOut; k = 1f - (1f - a) * (1f - a); }
            else { float b = Mathf.Clamp01((dodgeT - DodgeOut) / DodgeBack); k = 1f - b * b * (3f - 2f * b); }
            zoomCamera.fieldOfView = dodgeBaseFov * Mathf.Lerp(1f, DodgeWiden, k);
            if (dodgeSprite) SetSpriteAlpha(Mathf.Clamp01(k * 3f));
            if (dodgeT >= DodgeOut + DodgeBack) EndDodgePulse();
        }

        void EndDodgePulse(bool ending = false)
        {
            if (activeWindow == null || ending) dodgeQueued = -1f;
            if (dodgeT < 0f) return;
            dodgeT = -1f;
            if (zoomCamera != null) zoomCamera.fieldOfView = dodgeBaseFov;
            if (dodgeFroze && eyesT < 0f) InWorldPortrait.FreezeWorld = false;
            dodgeFroze = false;
            if (dodgeSprite)
            {
                SetSpriteAlpha(0f);
                EndSpriteFade();
                dodgeSprite = false;
                if (hideNpcSprite && LitPanel.Visible && activeWindow != null)
                    HideNpc();
            }
        }
    }
}
