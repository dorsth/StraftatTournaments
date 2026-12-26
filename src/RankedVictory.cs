// Straftat Tournaments - a STRAFTAT mod (BepInEx 5).

using System;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace StraftatTournaments
{
    internal static class RankedVictory
    {
        private const string Column = "DT_RankedVictory";
        private const float Width = 3.4f; // world units, native row spacing is 3
        private static Material _blue;

        private static Material BoardMaterial()
        {
            if (_blue) return _blue;
            var shader = Shader.Find("Unlit/Color");
            if (!shader || !shader.isSupported) shader = Graphic.defaultGraphicMaterial.shader;
            _blue = new Material(shader)
            {
                name = "Ranked results blue",
                color = new Color32(102, 147, 255, 255),
                renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry,
                hideFlags = HideFlags.HideAndDontSave
            };
            return _blue;
        }

        internal static void Apply(Harmony h) =>
            h.Patch(AccessTools.Method(typeof(VictoryMenuUI), "Start"),
                postfix: new HarmonyMethod(typeof(RankedVictory), nameof(Show)));

        // Mirror VictoryMenuUI.Start. Within each team the native player order
        // matters, especially when teammates have identical display names.
        private static void Show(VictoryMenuUI __instance, GameObject ___cellParent)
        {
            RectTransform[] labels = null;
            GameObject board = null;
            try
            {
                var players = ClientInstance.playerInstances;
                var score = ScoreManager.Instance;
                int count = RankedClient.Handoff.ActivePlayerCount;
                if (!__instance || !___cellParent || !score || count == 0 || players == null || players.Count != count) return;

                var rows = ___cellParent.transform;
                var plane = __instance.transform.Find("Plane");
                if (rows.parent != __instance.transform || rows.childCount != count || !plane || plane.Find(Column) ||
                    !plane.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh ||
                    !plane.TryGetComponent<MeshRenderer>(out var surface) || !surface.enabled || !surface.sharedMaterial) return;
                var bounds = filter.sharedMesh.bounds;
                float span = bounds.size.z * plane.localScale.z;
                if (span < 20f || span > 24f || bounds.size.y > 0.01f ||
                    Vector3.Dot(plane.forward, rows.forward) < 0.99f) return;
                int teamA = 0, teamB = 1;
                if (count == 2 && (!score.PlayerIdToTeamId.TryGetValue(0, out teamA) ||
                    !score.PlayerIdToTeamId.TryGetValue(1, out teamB))) return;
                int pointsA = score.GetPoints(teamA), pointsB = score.GetPoints(teamB);
                if (pointsA == pointsB) return;
                var entries = new (ulong id, int tier, string label)[count];
                int index = 0;
                if (pointsB > pointsA) (teamA, teamB) = (teamB, teamA);
                foreach (int team in new[] { teamA, teamB })
                {
                    var ids = score.GetPlayerIdsForTeam(team);
                    if (ids == null || ids.Count != count / 2) return;
                    foreach (int id in ids)
                    {
                        if (!players.TryGetValue(id, out var player) || !player || !ValidRow(rows.GetChild(index), player) ||
                            !RankedEmblems.TryPlayer(player.PlayerSteamID, out int tier, out string label)) return;
                        for (int j = 0; j < index; j++) if (entries[j].id == player.PlayerSteamID) return;
                        entries[index++] = (player.PlayerSteamID, tier, label);
                    }
                }

                // +Z points left. Keep the centre of the badge column unchanged.
                float ratio = Width / span;
                float centre = bounds.max.z + bounds.extents.z * ratio;
                var mid = plane.TransformPoint(new Vector3(bounds.center.x, bounds.center.y, centre));
                float offset = rows.InverseTransformPoint(mid).z;
                if (offset < 3f || offset > 4.4f) return;
                // Four native rows at 3 units each can push the last player below
                // the blue board. Fit them within its actual vertical bounds.
                float scale = 1f, centreY = 0f;
                if (count == DuoRoster.Size)
                {
                    var edge = bounds.center;
                    edge.x = bounds.max.x;
                    centreY = rows.InverseTransformPoint(mid).y;
                    float height = 2f * Mathf.Abs(rows.InverseTransformPoint(plane.TransformPoint(edge)).y - centreY);
                    scale = Mathf.Clamp(height / (3f * count), 0.6f, 1f);
                }
                labels = new RectTransform[count];
                for (int i = 0; i < count; i++)
                {
                    var entry = entries[i];
                    labels[i] = Add(rows.GetChild(i), offset / scale, entry.tier, entry.label, entry.id);
                }
                // Draw a single unlit mesh spanning both areas. Keep the right
                // edge fixed and the original plane's collider and transform intact.
                board = new GameObject(Column) { layer = plane.gameObject.layer };
                board.transform.SetParent(plane, false);
                board.transform.localScale = new Vector3(1f, 1f, 1f + ratio);
                board.transform.localPosition = Vector3.back * (bounds.min.z * ratio);
                board.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                var renderer = board.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = BoardMaterial();
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                if (count == DuoRoster.Size)
                {
                    for (int i = 0; i < count; i++)
                    {
                        var row = rows.GetChild(i);
                        var position = row.localPosition;
                        position.y = centreY + ((count - 1) * 0.5f - i) * 3f * scale;
                        row.localPosition = position;
                        row.localScale *= scale;
                    }
                }
                surface.enabled = false;
            }
            catch (Exception e)
            {
                if (labels != null)
                    foreach (var label in labels) if (label) Object.Destroy(label.gameObject);
                if (board) Object.Destroy(board);
                TournamentPlugin.WarnOnce("Ranked.Victory", e);
            }
        }

        private static bool ValidRow(Transform row, ClientInstance player) =>
            row.childCount >= 5 && row.GetChild(2).TryGetComponent<TMP_Text>(out var name) &&
            name.text == player.PlayerName && row.GetChild(4).TryGetComponent<Canvas>(out var canvas) &&
            canvas.renderMode == RenderMode.WorldSpace && canvas.transform.childCount > 0 &&
            canvas.transform.GetChild(0).GetComponent<RawImage>() != null;

        private static RectTransform Add(Transform row, float z, int tier, string label, ulong player)
        {
            var root = UI.Node(Column, row.GetChild(4));
            try
            {
                root.sizeDelta = new Vector2(150f, 140f);
                root.localScale = Vector3.one * 0.02f;
                root.SetPositionAndRotation(row.TransformPoint(new Vector3(0.45f, 0f, z)), row.GetChild(2).rotation);
                var rank = UI.Label(root, "", 22f, Color.white, TextAlignmentOptions.Midline, false);
                var elo = UI.Label(root, "", 32f, Color.white, TextAlignmentOptions.Midline, false);
                UI.At(elo.rectTransform, 0f, 66f, 150f, 40f);
                void Paint(int level, string value)
                {
                    if (!rank || !elo) return;
                    UI.At(rank.rectTransform, 0f, level == 0 ? 54f : 34f, 150f, 32f);
                    rank.color = RankedEmblems.Ink(level);
                    rank.text = level == 0 ? value : RankedEmblems.Tiers[level];
                    elo.text = level == 0 ? "" : value.Replace(" Elo", "");
                }
                Paint(tier, label);
                RankedEmblems.Watch(rank, player, Paint);
                return root;
            }
            catch
            {
                Object.Destroy(root.gameObject);
                throw;
            }
        }
    }
}
