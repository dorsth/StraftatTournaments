using UnityEngine;
using UnityEngine.UI;

namespace StraftatTournaments
{
    // Extend the browser's own RawImage. In particular, the original end of
    // the filter row must move, or it shows through the new opening.
    internal sealed class RankedRail : BaseMeshEffect
    {
        private RectTransform slot;

        internal void Bind(RectTransform anchor)
        {
            slot = anchor;
            graphic.SetVerticesDirty();
        }

        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive() || !slot || mesh.currentVertCount != 4) return;
            UIVertex bl = default, tr = default;
            mesh.PopulateUIVertex(ref bl, 0);
            mesh.PopulateUIVertex(ref tr, 2);
            // Work in the filter row's local units, independent of pixel size,
            // Canvas scale, the texture's uvRect and the browser's pivot.
            var center = transform.InverseTransformPoint(slot.position);
            var unit = transform.InverseTransformVector(slot.parent.TransformVector(Vector3.one));
            if (unit.x <= 0 || unit.y <= 0) return;
            float left = (bl.position.x - center.x) / unit.x, right = (tr.position.x - center.x) / unit.x;
            float bottom = (bl.position.y - center.y) / unit.y, top = (tr.position.y - center.y) / unit.y;
            if (left > -442 || right < 148 || bottom > -38 || top < 32) return;
            float du = (tr.uv0.x - bl.uv0.x) / (right - left);
            float dv = (tr.uv0.y - bl.uv0.y) / (top - bottom);

            void Vertex(float x, float y, float source, bool transparent)
            {
                var v = bl;
                v.position.x = center.x + x * unit.x;
                v.position.y = center.y + y * unit.y;
                v.uv0.x += (source - left) * du;
                v.uv0.y += (y - bottom) * dv;
                if (transparent) v.color.a = 0;
                mesh.AddVert(v);
            }

            void Strip(float x0, float x1, float y0, float y1, float u0, float u1,
                       bool fadeBottom = false, bool fadeTop = false)
            {
                int i = mesh.currentVertCount;
                Vertex(x0, y0, u0, fadeBottom);
                Vertex(x0, y1, u0, fadeTop);
                Vertex(x1, y1, u1, fadeTop);
                Vertex(x1, y0, u1, fadeBottom);
                mesh.AddTriangle(i, i + 1, i + 2);
                mesh.AddTriangle(i + 2, i + 3, i);
            }

            mesh.Clear();
            // Refresh is centered 104 units before Ranked. Cover the half-pixel
            // fringe of its 48-unit face so filtering cannot reveal the dark backing.
            const float refreshLeft = -104 - 23.5f, refreshRight = -104 + 23.5f;
            Strip(left, right, 32, top, left, right);
            Strip(left, right, bottom, -38, left, right);
            Strip(left, -143, -38, 32, left, -143);
            // Keep the Refresh icon and its original hit area in place.
            Strip(-143, refreshLeft, -38, 32, -143, -130);
            Strip(refreshLeft, refreshRight, -38, 32, refreshLeft, refreshRight);
            Strip(148, right, -38, 32, 148, right);

            // Use the native 1v1 / All divider. Keep each shoulder continuous
            // across the edge of the opening so no sliver of another tab shows.
            const float endOfDuel = -208.5f, startOfAll = -193f;
            Strip(refreshRight, -64, -38, 32, endOfDuel + 1, startOfAll);
            Strip(-64, -52, -38, 32, startOfAll, startOfAll + 12);
            Strip(-52, 52, -38, 32, -421, -285);
            Strip(52, 68, -38, 32, endOfDuel - 12, endOfDuel + 4);
            // Join metal to metal, clear of Refresh's dark vertical outline.
            Strip(68, 106, -38, 32, -75, -37);
            Strip(106, 148, -38, 32, -37, 148);
            // Meet the untouched browser at the two horizontal ridges.
            Strip(-143, 148, 25, 32, -143, 148, fadeBottom:true);
            Strip(-143, 148, -38, -29, -143, 148, fadeTop:true);
        }
    }
}
