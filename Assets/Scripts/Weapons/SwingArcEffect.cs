using System.Collections;
using UnityEngine;

namespace JohnCross
{
    // White slash that sweeps across a melee swing's arc, then fades out. Drawn as a ring-segment mesh
    // in the player's local space (local up = aim direction), so it rotates with the player.
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class SwingArcEffect : MonoBehaviour
    {
        const int Segments = 24;

        [SerializeField] float innerRadius = 0.35f;
        [SerializeField] float fadeDuration = 0.15f;
        [SerializeField, Range(0f, 1f)] float maxAlpha = 0.75f;

        Mesh _mesh;
        MeshRenderer _renderer;
        Coroutine _routine;
        readonly Vector3[] _vertices = new Vector3[(Segments + 1) * 2];
        readonly Color[] _colors = new Color[(Segments + 1) * 2];

        public bool IsPlaying => _routine != null;

        void Awake()
        {
            _renderer = GetComponent<MeshRenderer>();
            _renderer.enabled = false;

            _mesh = new Mesh { name = "SwingArc" };
            _mesh.MarkDynamic();
            var triangles = new int[Segments * 6];
            for (int i = 0; i < Segments; i++)
            {
                int v = i * 2, t = i * 6;
                triangles[t] = v; triangles[t + 1] = v + 2; triangles[t + 2] = v + 1;
                triangles[t + 3] = v + 1; triangles[t + 4] = v + 2; triangles[t + 5] = v + 3;
            }
            _mesh.vertices = _vertices;
            _mesh.colors = _colors;
            _mesh.triangles = triangles;
            GetComponent<MeshFilter>().sharedMesh = _mesh;
        }

        void OnDestroy()
        {
            if (_mesh != null) Destroy(_mesh);
        }

        void OnDisable()
        {
            _routine = null;
            if (_renderer != null) _renderer.enabled = false;
        }

        public void Play(float arcAngle, float radius, float duration)
        {
            if (_routine != null) StopCoroutine(_routine);
            _routine = StartCoroutine(Animate(arcAngle, radius, duration));
        }

        IEnumerator Animate(float arcAngle, float radius, float duration)
        {
            float half = arcAngle / 2f;
            _renderer.enabled = true;

            // Sweep: the arc grows from +half to the blade's current angle, matching the sword swing.
            for (float t = 0f; t < duration; t += Time.deltaTime)
            {
                Build(half, Mathf.Lerp(half, -half, t / duration), radius, 1f);
                yield return null;
            }

            // Fade the full arc out.
            for (float t = 0f; t < fadeDuration; t += Time.deltaTime)
            {
                Build(half, -half, radius, 1f - t / fadeDuration);
                yield return null;
            }

            _renderer.enabled = false;
            _routine = null;
        }

        // Angles are degrees counter-clockwise from local up.
        void Build(float fromAngle, float toAngle, float radius, float fade)
        {
            for (int i = 0; i <= Segments; i++)
            {
                float k = i / (float)Segments;
                float a = Mathf.Lerp(fromAngle, toAngle, k) * Mathf.Deg2Rad;
                var dir = new Vector3(-Mathf.Sin(a), Mathf.Cos(a), 0f);
                _vertices[i * 2] = dir * innerRadius;
                _vertices[i * 2 + 1] = dir * radius;

                // Brightest at the leading edge and the outer rim, transparent toward the centre.
                float alpha = maxAlpha * fade * Mathf.Lerp(0.25f, 1f, k);
                _colors[i * 2] = new Color(1f, 1f, 1f, 0f);
                _colors[i * 2 + 1] = new Color(1f, 1f, 1f, alpha);
            }
            _mesh.vertices = _vertices;
            _mesh.colors = _colors;
            _mesh.RecalculateBounds();
        }
    }
}
