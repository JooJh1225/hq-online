// Guest, character select: the cursor sounds.
//
// The guest's two cursor FSMs replay the host's states (FsmRemote), and entering a character's
// state runs its AudioPlay action like in the normal game. Players reported that the guest heard
// nothing there, so after each replayed state this checks every AudioPlay in it: if its
// AudioSource is missing, switched off or did not start, the clip is played on the mod's own 2D
// source instead, at the action's volume. The
// first few misses are written to the log with the reason, to see what the game did differently.
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace HQOnline
{
    public static class SelectSound
    {
        static AudioSource own;
        public static int Played, Helped;
        static int notes;
        static void Log(string s) { Boot.Log("[select sound] " + s); }

        public static void Reset() { notes = 0; }

        public static void Note()
        {
            Log("audio listeners in the scene: " + Object.FindObjectsOfType<AudioListener>().Length);
        }

        // Right after the guest entered st (FsmRemote.Apply in select mode).
        public static void AfterEnter(Fsm fsm, FsmState st, string label)
        {
            var acts = st.Actions;
            if (acts == null) return;
            foreach (var a in acts)
            {
                var ap = a as AudioPlay;
                if (ap == null) continue;
                GameObject go = null;
                try { go = fsm.GetOwnerDefaultTarget(ap.gameObject); } catch { }
                AudioSource src = go ? go.GetComponent<AudioSource>() : null;
                AudioClip one = ap.oneShotClip != null ? ap.oneShotClip.Value as AudioClip : null;
                bool live = src && src.enabled && src.gameObject.activeInHierarchy;
                // A live source played it already: Play() makes isPlaying true at once; a one-shot
                // on a live source is trusted.
                if (live && (one != null || src.isPlaying)) { Played++; continue; }
                AudioClip clip = one != null ? one : (src ? src.clip : null);
                if (notes < 8)
                {
                    notes++;
                    Log(label + " " + st.Name + ": " + (go ? go.name : "no object")
                        + (src ? "" : ", no AudioSource")
                        + (src && !src.enabled ? ", source off" : "")
                        + (go && !go.activeInHierarchy ? ", object inactive" : "")
                        + (src ? ", volume " + src.volume : "")
                        + ", clip " + (clip ? clip.name : "none")
                        + (clip ? " - playing it on the mod's source" : ""));
                }
                if (clip == null) continue;
                float vol = ap.volume != null && !ap.volume.IsNone ? ap.volume.Value : (src ? src.volume : 1f);
                var o = Own();
                o.pitch = src ? src.pitch : 1f;
                o.PlayOneShot(clip, Mathf.Clamp01(vol));
                Helped++;
            }
        }

        static AudioSource Own()
        {
            if (own) return own;
            var go = new GameObject("HQOnline.SelectSound");
            Object.DontDestroyOnLoad(go);
            own = go.AddComponent<AudioSource>();
            own.playOnAwake = false;
            own.spatialBlend = 0f;
            return own;
        }
    }
}
