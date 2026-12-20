using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AtlasNet.Native
{
    /// <summary>Clips AtlasNet region half-space planes against a display rectangle for debug overlays.</summary>
    internal static class NativeRegionOutline
    {
        public static readonly Rect DefaultBounds = new Rect(-65f, -40f, 130f, 80f);

        public static void Build(JObject shape, List<Vector2> outline) => Build(shape, outline, DefaultBounds);

        public static void Build(JObject shape, List<Vector2> outline, Rect bounds)
        {
            outline.Clear();
            if (shape?["min"] is not JArray min || shape["max"] is not JArray max) return;
            int z = shape.Value<int>("dimension") == 2 ? 1 : 2;
            if (min.Count <= z || max.Count <= z) return;
            float left = Mathf.Max(bounds.xMin, (float?)min[0] ?? bounds.xMin);
            float right = Mathf.Min(bounds.xMax, (float?)max[0] ?? bounds.xMax);
            float bottom = Mathf.Max(bounds.yMin, (float?)min[z] ?? bounds.yMin);
            float top = Mathf.Min(bounds.yMax, (float?)max[z] ?? bounds.yMax);
            if (left >= right || bottom >= top) return;
            outline.Add(new Vector2(left, bottom));
            outline.Add(new Vector2(right, bottom));
            outline.Add(new Vector2(right, top));
            outline.Add(new Vector2(left, top));
            if (shape["planes"] is not JArray planes) return;
            foreach (var plane in planes)
            {
                if (plane["normal"] is not JArray normal || normal.Count <= z) continue;
                Clip(outline, new Vector2((float)normal[0], (float)normal[z]), plane.Value<float>("offset"));
            }
        }

        private static void Clip(List<Vector2> polygon, Vector2 normal, float offset)
        {
            if (polygon.Count == 0) return;
            var input = polygon.ToArray();
            polygon.Clear();
            var previous = input[input.Length - 1];
            float distance = Vector2.Dot(normal, previous) - offset;
            foreach (var current in input)
            {
                float next = Vector2.Dot(normal, current) - offset;
                if ((distance <= 0) != (next <= 0))
                    polygon.Add(Vector2.Lerp(previous, current, distance / (distance - next)));
                if (next <= 0) polygon.Add(current);
                previous = current;
                distance = next;
            }
        }
    }
}
