// Straftat Tournaments - a STRAFTAT mod (BepInEx 5). Dorsth was here.

using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StraftatTournaments
{
    /// <summary>
    /// The spectator's camera, in place of the game's camera for joining mid match. It works like the game's camera
    /// after you die: it follows a player from behind and shows their name and health, mouse buttons switch player,
    /// the interact key gives a free camera and H hides the text. Until the first player is in, it waits above a spawn
    /// point instead of under the map.
    /// </summary>
    internal static class Spectate
    {
        private static readonly AccessTools.FieldRef<KillCam, TextMeshProUGUI> SwitchText = AccessTools.FieldRefAccess<KillCam, TextMeshProUGUI>("switchCamText");
        private static readonly AccessTools.FieldRef<KillCam, TextMeshProUGUI> NameText = AccessTools.FieldRefAccess<KillCam, TextMeshProUGUI>("playerNameText");
        private static readonly AccessTools.FieldRef<KillCam, TextMeshProUGUI> HpText = AccessTools.FieldRefAccess<KillCam, TextMeshProUGUI>("playerHpText");

        private static readonly List<PlayerHealth> _alive = new List<PlayerHealth>();
        private static float _nextFind;
        private static int _scene = -1, _at;
        private static PlayerHealth _target;
        private static bool _free, _hideHud, _placed;

        /// <summary>Runs instead of the game's KillCam.Update while you're a spectator.</summary>
        internal static void Update(KillCam cam)
        {
            int scene = SceneManager.GetActiveScene().handle;
            if (scene != _scene)
            {
                _scene = scene;
                _target = null;
                _free = _placed = false;
                _nextFind = 0f;
                DG.Tweening.ShortcutExtensions.DOKill(cam.transform);
            }
            var pm = PauseManager.Instance;
            if (pm == null || pm.inMainMenu) return;
            var tr = cam.transform;
            if (tr.parent != null) tr.SetParent(null);

            if (Time.unscaledTime >= _nextFind) Find();
            if (_target != null && !Alive(_target)) _target = null;
            if (_target == null && _alive.Count > 0) { _at = Mathf.Clamp(_at, 0, _alive.Count - 1); _target = _alive[_at]; }

            bool input = !pm.pause && !pm.chatting;
            if (input)
            {
                if (Input.GetKeyDown(KeyCode.H)) _hideHud = !_hideHud;
                if (cam.interact != null && cam.interact.WasPerformedThisFrame()) _free = !_free;
                if (Input.GetMouseButtonDown(0)) Switch(1);
                if (Input.GetMouseButtonDown(1)) Switch(-1);
            }

            if (_free) FreeCam(cam, input);
            else if (_target != null) Follow(tr, _target);
            else if (!_placed) Wait(tr);

            Texts(cam, pm);
        }

        private static void Find()
        {
            _nextFind = Time.unscaledTime + 0.25f;
            _alive.Clear();
            foreach (var p in Object.FindObjectsOfType<PlayerHealth>())
                if (Alive(p)) _alive.Add(p);
            _alive.Sort((a, b) => Id(a).CompareTo(Id(b)));
            if (_target != null) _at = Mathf.Max(0, _alive.IndexOf(_target));
        }

        private static bool Alive(PlayerHealth p)
        {
            return p != null && p.gameObject.activeInHierarchy && !p.isKilled && p.health > 0f;
        }

        private static int Id(PlayerHealth p)
        {
            var c = MatchLog.ClientOf(p);
            return c != null ? c.PlayerId : int.MaxValue;
        }

        private static void Switch(int step)
        {
            _free = false;
            if (_alive.Count == 0) return;
            _at = ((_at + step) % _alive.Count + _alive.Count) % _alive.Count;
            _target = _alive[_at];
        }

        // behind the player and a little above, looking at them: the game's own camera after you die
        private static void Follow(Transform cam, PlayerHealth p)
        {
            var t = p.transform;
            cam.position = t.position + new Vector3(0f, 2.3f, 0f) - t.forward * 2.3f;
            cam.LookAt(t.position + new Vector3(0f, 1.7f, 0f));
            _placed = true;
        }

        // before anyone has spawned: above a spawn point, not under the map
        private static void Wait(Transform cam)
        {
            var sp = Object.FindObjectOfType<SpawnPoint>();
            if (sp == null) return;
            cam.position = sp.transform.position + new Vector3(0f, 2.3f, 0f) - sp.transform.forward * 2.3f;
            cam.rotation = Quaternion.Euler(15f, sp.transform.eulerAngles.y, 0f);
            _placed = true;
        }

        // the game's free camera: move keys, run for faster, Q / ctrl down, E / space up, and the mouse to turn at
        // your in-game sensitivity
        private static void FreeCam(KillCam cam, bool input)
        {
            var tr = cam.transform;
            if (!input) return;
            Patches.Look(tr);
            Vector2 move = cam.move != null ? cam.move.ReadValue<Vector2>() : Vector2.zero;
            bool run = cam.run != null && cam.run.ReadValue<float>() > 0.1f;
            int up = 0;
            if (Input.GetKey(KeyCode.Q) || Input.GetKey(KeyCode.LeftControl)) up = -1;
            if (Input.GetKey(KeyCode.E) || Input.GetKey(KeyCode.Space)) up = 1;
            float speed = (run ? 30f : 15f) * Time.deltaTime;
            tr.Translate((tr.right * move.x + tr.up * up + tr.forward * move.y) * speed, Space.World);
        }

        private static void Texts(KillCam cam, PauseManager pm)
        {
            TextMeshProUGUI sw = SwitchText(cam), name = NameText(cam), hp = HpText(cam);
            string s = "", n = "", h = "";
            if (!_hideHud)
            {
                s = "Mouse Buttons to switch player. " + pm.InteractPromptLetter + " to toggle free cam. H to hide HUD";
                if (_free) h = "Free Camera";
                else if (_target != null)
                {
                    h = "Health : " + Mathf.Ceil(_target.health / 4f * 100f);
                    var c = MatchLog.ClientOf(_target);
                    if (c != null) n = "Player : " + c.PlayerName;
                }
                else h = "Waiting for players";
            }
            if (sw != null && sw.text != s) sw.text = s;
            if (name != null && name.text != n) name.text = n;
            if (hp != null && hp.text != h) hp.text = h;
        }
    }
}
