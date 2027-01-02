using NUnit.Framework;
using Unity.Collections;
using UnityEngine;

namespace FrameBoost.Editor.Tests
{
    // The BVH used on the web. Rays fall through any triangle that is missing from it.
    public class FrameBoostWebTests
    {
        [TestCase(1, 10f, 0f)]
        [TestCase(5, 10f, 0f)]
        [TestCase(2000, 10f, 0f)]
        [TestCase(300, 0f, 0f)] // all in the same place
        [TestCase(300, 0.001f, 1000f)] // tiny and far away, where rounding matters
        public void TreeHasEveryTriangleOnce(int count, float spread, float away)
        {
            var random = new System.Random(1);
            Vector3 Point(float size) => new Vector3((float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble()) * size;
            Vector3[] low = new Vector3[count], high = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                low[i] = Vector3.one * away + Point(spread);
                high[i] = low[i] + (spread > 0 ? Point(spread / 10) : Vector3.one);
            }
            using NativeArray<FrameBoostSoftScene.Node> tree = FrameBoostSoftScene.Split(low, high, count, 4, out NativeArray<int> order, out int nodes);
            using NativeArray<int> _ = order;

            var seen = new int[count];
            for (int i = 0; i < nodes; i++)
            {
                FrameBoostSoftScene.Node box = tree[i];
                for (int k = box.first; k < box.first + box.count; k++)
                {
                    seen[order[k]]++;
                    Assert.IsTrue(Contains(box, low[order[k]], high[order[k]]), "a triangle sticks out of its box");
                }
                for (int k = box.first; box.count == 0 && k < box.first + 2; k++)
                    Assert.IsTrue(Contains(box, tree[k].low, tree[k].high), "a small box sticks out of the big one");
            }
            Assert.That(seen, Is.All.EqualTo(1));
        }

        static bool Contains(FrameBoostSoftScene.Node box, Vector3 low, Vector3 high) =>
            Vector3.Min(box.low, low) == box.low && Vector3.Max(box.high, high) == box.high;
    }
}
