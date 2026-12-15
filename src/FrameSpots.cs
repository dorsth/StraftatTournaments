// Straftat Tournaments - a STRAFTAT mod (BepInEx 5). Dorsth was here.

using System;
using UnityEngine;

namespace StraftatTournaments
{
    /// <summary>
    /// For the match log: when in each frame your view turned without the mouse. The view is read at four points
    /// of every frame and each change between them (other than the game's own mouse look) is put to that part:
    ///
    ///  0 before Update: physics and network messages, from the frame drawn until this frame's scripts start
    ///  1 in Update, before the game's mouse look
    ///  2 after the mouse look, until the last LateUpdate
    ///  3 after LateUpdate, just before the frame is drawn
    ///
    /// The game's own code (spawning, recoil) turns the view in 0 to 2. Added code that waits for the game to finish
    /// and then turns the view shows up in 3. Only while a match is logged and you're alive; nothing otherwise.
    /// </summary>
    internal static class FrameSpots
    {
        internal static readonly string[] Names = { "beforeUpdate", "updateBeforeMouseLook", "afterMouseLook", "afterLateUpdate" };
        // degrees turned in each part since the match log last read them
        internal static readonly float[] Bucket = new float[4];
        internal static Func<FirstPersonController> Who = () => null;

        private static bool _have, _looked;
        private static float _yaw, _pitch;

        internal static void Install(GameObject host)
        {
            host.AddComponent<Early>();
            host.AddComponent<Late>();
            Application.onBeforeRender += () => Mark(3);
        }

        internal static void Clear()
        {
            for (int i = 0; i < Bucket.Length; i++) Bucket[i] = 0f;
            _have = false;
        }

        // the part that just ended gets the turn since the last point
        private static void Mark(int part)
        {
            try
            {
                FirstPersonController me = Who();
                if (me == null) { _have = false; return; }
                float y = me.transform.eulerAngles.y, p = me.rotationX;
                if (_have) Bucket[part] += Mathf.Abs(Mathf.DeltaAngle(_yaw, y)) + Mathf.Abs(p - _pitch);
                _yaw = y;
                _pitch = p;
                _have = true;
            }
            catch { _have = false; }
        }

        internal static void BeforeMouseLook() => Mark(1);

        // a teleporter just turned the view: the game's own turn, not counted in any part
        internal static void Skip() { _have = false; }

        // the mouse look's own turn isn't counted: start again from here
        internal static void AfterMouseLook()
        {
            _have = false;
            Mark(2);
            _looked = true;
        }

        [DefaultExecutionOrder(-32000)]
        private sealed class Early : MonoBehaviour
        {
            private void Update()
            {
                Mark(0);
                _looked = false;
            }
        }

        [DefaultExecutionOrder(32000)]
        private sealed class Late : MonoBehaviour
        {
            // without a mouse look this frame, all of Update and LateUpdate counts as part 1
            private void LateUpdate() => Mark(_looked ? 2 : 1);
        }
    }
}
