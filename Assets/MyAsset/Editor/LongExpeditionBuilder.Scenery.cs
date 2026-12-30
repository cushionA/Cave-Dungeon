using System;
using UnityEngine;

namespace Game.Editor
{
    internal static partial class LongExpeditionBuilder
    {
        // 沿道の景色は奥行きをずらしたレリーフにする。すべて壁の厚み1.3 mに収め、カメラ・射線用の当たり判定は親だけに置く。
        private static void Relief(GameObject root, string name, Material material,
            float x, float y, float width, float height, float angle = 0, float layer = 1)
        {
            const float thickness = .32f;
            Part(root, name, new Vector3(x, y, (layer + .5f) * thickness),
                new Vector3(width, height, thickness), material, angle);
        }

        private static void Strand(GameObject root, bool vista)
        {
            Relief(root, "Tide", s_Enamel, 0, 1.55f, 19, 1.2f, layer: 0);
            for (int i = -1; i <= 1; i++)
            {
                float x = 6 * i;
                Relief(root, "Breaker", s_Enamel, x, 2.04f, 5.8f, .64f, 7, .5f);
                Relief(root, "Foam", s_Cloth, x + 1, 2.4f, 3.4f, .12f, 7);
                if (vista && i == 0) { continue; }
                Relief(root, "Groyne", s_Timber, x - .8f, 2.15f, .52f, 3.5f, 14, 2);
                Relief(root, "Driftwood", s_Timber, x + .6f, 1.9f, .38f, 2.7f, -23, 3);
            }
            if (!vista) { return; }
            Relief(root, "Stranded keel", s_Timber, 0, 2.68f, 7.7f, 1.25f, -5, 2);
            Relief(root, "Mast", s_Timber, -.4f, 5, .23f, 6, -5, 2);
            Relief(root, "Sail", s_Cloth, 1, 5.09f, 2.35f, 3.25f, -5, 3);
            Relief(root, "Pennant", Red, -.9f, 7.52f, 1.56f, .47f, -5, 3);
            for (int s = -1; s <= 1; s += 2)
            {
                Relief(root, "Bow", s_Timber, 3.74f * s, 3 - s * .32f, 1.2f, 1.95f, -s * 45 - 5, 2);
                Relief(root, "Port", s_Brass, s * 2, 2.7f - s * .17f, .45f, .45f, -5, 3);
            }
        }

        private static void Kelp(GameObject root, bool vista)
        {
            float height = vista ? 5.65f : 3.68f;
            Relief(root, "Drying rack", s_Timber, 0, height, 17, .33f);
            Relief(root, "Float line", s_Brass, 0, 1.9f, 19, .14f);
            for (int i = -4; i <= 4; i++)
            {
                float x = i * 1.85f;
                if (Math.Abs(i) == 4 || i == 0)
                {
                    Relief(root, "Pole", s_Timber, x, height * .5f + .6f, .35f, height, layer: 2);
                    Relief(root, "Lashing", s_Brass, x, height - .33f, .5f, .27f, layer: 3);
                    continue;
                }
                float length = height - (i % 2 == 0 ? 1.13f : 2.05f);
                Relief(root, "Kelp", s_Enamel, x, height - length * .5f, .8f, length, 7 * Math.Sign(i), 2);
                if (vista)
                {
                    Relief(root, "Blade", s_Enamel, x - .55f, height - 1.55f, .34f, 3.2f, -11, 3);
                }
                Relief(root, "Cork", s_Cloth, x, 1.9f, .36f, .3f, layer: 3);
            }
        }

        private static void Drowned(GameObject root, bool vista)
        {
            for (int i = -1; i <= 1; i++)
            {
                float x = i * 6;
                float y = vista && i == 0 ? 6 : 3.6f + i * .65f;
                Relief(root, "Flooded home", Stone, x, y * .5f, 5.8f, y, layer: 0);
                Relief(root, "Gable", s_Slate, x, y - .8f, 2.8f, 2.8f, 45);
                for (int s = -1; s <= 1; s += 2)
                {
                    Relief(root, "Eave", Red, x + s * 1.43f, y + .34f, 3.75f, .4f, -s * 26, 2);
                    Relief(root, "Window", s_Enamel, x + s * 1.28f, y - 1.1f, .73f, 1.55f, layer: 2);
                }
            }
            Relief(root, "High water", s_Enamel, 0, 1.45f, 19, .95f, layer: 3);
            if (vista)
            {
                Relief(root, "Clock face", s_Cloth, 0, 5, 1.55f, 1.55f, layer: 2);
                Relief(root, "Frozen hands", s_Slate, .21f, 5.24f, .13f, .75f, -40, 3);
                Relief(root, "Hour", s_Slate, -.18f, 4.99f, .45f, .13f, layer: 3);
            }
        }

        private static void Shipwreck(GameObject root, bool vista)
        {
            Relief(root, "Hull", s_Timber, 0, 1.8f, 18, 1.6f, layer: 0);
            for (int i = -3; i <= 3; i++)
            {
                float y = 1.82f + Math.Abs(i) * .26f;
                Relief(root, "Rib", s_Slate, i * 2.3f, y, .43f, 2 * y - 1.1f, -i * 7);
                Relief(root, "Nail", s_Brass, i * 2.3f, y, .23f, .23f, layer: 2);
            }
            if (!vista) { return; }
            Relief(root, "Toppled mast", s_Timber, -.83f, 4.2f, .43f, 8, 26, 2.5f);
            Relief(root, "Yard", s_Timber, -1.6f, 5.78f, 9, .31f, 26, 3);
            for (int i = -2; i <= 2; i++)
            {
                float length = i % 2 == 0 ? 2.75f : 1.5f;
                Relief(root, "Torn canvas", Red, -1.6f + 1.37f * i + .22f * length,
                    5.78f + .67f * i - .45f * length, 1.32f, length, 26, 1.5f);
            }
        }

        private static void Saltpan(GameObject root, bool vista)
        {
            Relief(root, "Brine", s_Enamel, 0, 1.5f, 19, 1, layer: 0);
            for (int i = -2; i <= 2; i++)
            {
                float x = i * 3.6f;
                int tiers = vista ? 6 - 2 * Math.Abs(i) : (i % 2 == 0 ? 2 : 3);
                for (int t = 0; t < tiers; t++)
                {
                    Relief(root, "Salt cake", t % 2 == 0 ? s_Cloth : Stone, x, 1.36f + .66f * t,
                        3.35f - t * .47f, .66f, layer: 2);
                }
                if (vista)
                {
                    Relief(root, "Flake", s_Cloth, x, 1.33f + .66f * tiers, .79f, .79f, 45, 3);
                }
            }
        }

        private static void Lighthouse(GameObject root, bool vista)
        {
            Relief(root, "Breakwater", Stone, 0, 1.58f, 19, 1.2f, layer: 0);
            for (int i = -3; i <= 3; i++)
            {
                Relief(root, "Merlon", s_Slate, 2.6f * i, 2.33f, 1.4f, 1.2f);
                Relief(root, "Stripe", Red, 2.6f * i, 2.1f, 1.42f, .32f, layer: 2);
            }
            if (!vista) { return; }
            for (int i = 0; i < 4; i++)
            {
                Relief(root, "Beacon tower", i % 2 == 0 ? s_Cloth : Red, 0, 1.67f + 1.27f * i,
                    4.55f - .68f * i, 1.27f, layer: 3);
            }
            Relief(root, "Balcony", s_Slate, 0, 6.1f, 4, .35f, layer: 2);
            Relief(root, "Lantern", Gold, 0, 7, 2.25f, 1.46f, layer: 1);
            Relief(root, "Cowl", Red, 0, 7.95f, 3, .52f, layer: 3);
            Relief(root, "Finial", s_Brass, 0, 8.55f, .28f, .82f, layer: 2);
        }

        private static void Upland(GameObject root, bool vista)
        {
            Relief(root, "Fence", s_Timber, 0, 1.79f, 19, .26f, layer: 2);
            for (int i = -2; i <= 2; i++)
            {
                float x = 3.52f * i;
                Relief(root, "Fence post", s_Timber, x, 1.64f, .26f, 1.68f, layer: 3);
                if (vista && Math.Abs(i) <= 1)
                {
                    float y = i == 0 ? 5.1f : 3.85f;
                    Relief(root, "Pine trunk", s_Timber, x, 2, .62f, 2.5f, layer: 0);
                    for (int t = 0; t < 3; t++)
                    {
                        float size = 2.52f - .53f * t;
                        Relief(root, "Bough", s_Enamel, x, y + 1.1f * t - 1.4f, size, size, 45, .5f + t * .5f);
                    }
                }
                else
                {
                    Relief(root, "Cloud bank", s_Cloth, x, 1.66f, 3.49f, 1.28f, layer: 0);
                    Relief(root, "Cloud crest", s_Cloth, x - .53f, 2.5f, 1.5f, 1.6f, 45);
                }
            }
        }

        private static void Aqueduct(GameObject root, bool vista)
        {
            Relief(root, "Trough", Stone, 0, 5.43f, 20, .79f, layer: 0);
            Relief(root, "Water line", s_Enamel, 0, 5.92f, 20, .37f);
            for (int i = -1; i <= 1; i++)
            {
                float x = 6.4f * i;
                Relief(root, "Roman pier", Stone, x, 2.94f, 1.44f, 4.28f, layer: 0);
                Relief(root, "Keystone", s_Brass, x, 5.26f, 2.58f, .39f);
                for (int side = -1; side <= 1; side += 2)
                {
                    Relief(root, "Spandrel", Stone, x + side * 1.43f, 4.34f, 2.94f, .7f, side * 37);
                }
                if (vista)
                {
                    Relief(root, "Cascade", s_Enamel, x, 3.51f, 1.13f, 4.93f, layer: 2);
                    Relief(root, "Foam", Teal, x + .29f, 3.59f, .12f, 4.24f, layer: 2.5f);
                    Relief(root, "Splash", s_Cloth, x, 1.3f, 2.08f, .48f, layer: 3);
                }
            }
        }

        private static void Windmill(GameObject root, bool vista)
        {
            Relief(root, "Rail", s_Timber, 0, 2.66f, 19, .35f, layer: 0);
            for (int i = -3; i <= 3; i++)
            {
                if (vista && i == 0) { continue; }
                Relief(root, "Paling", s_Timber, 2.7f * i, 2.12f, .44f, 2.43f, 8, .5f);
                Relief(root, "Streamer", i % 2 == 0 ? Red : s_Cloth, 2.7f * i + .62f, 2.25f, 1.03f, .5f, -15, 1.5f);
            }
            if (!vista) { return; }
            Relief(root, "Millhouse", Stone, 0, 3, 3.82f, 4, layer: .25f);
            Relief(root, "Gable", Red, 0, 4.15f, 3, 3, 45);
            for (int i = 0; i < 4; i++)
            {
                float angle = 24 + i * 90;
                double radians = angle * Math.PI / 180;
                float x = (float)Math.Cos(radians), y = (float)Math.Sin(radians);
                Relief(root, "Spoke", s_Brass, 1.93f * x, 5 + 1.93f * y, 3.87f, .16f, angle, 2);
                Relief(root, "Sail", s_Cloth, 2.52f * x - .44f * y, 5 + 2.52f * y + .44f * x, 2.67f, .88f, angle, 3);
            }
            Relief(root, "Hub", s_Brass, 0, 5, .82f, .82f, 24, 3);
        }

        private static void Icefall(GameObject root, bool vista)
        {
            Relief(root, "Fissure", s_Slate, 0, 1.94f, 19, 2, layer: 0);
            for (int i = -3; i <= 3; i++)
            {
                float x = 2.55f * i;
                float h = vista ? 7 - 1.43f * Math.Abs(i) : (i % 2 == 0 ? 2.36f : 3.79f);
                float tilt = -i * 9;
                Relief(root, "Serac", i % 2 == 0 ? Stone : s_Enamel, x, 1 + h * .5f, 1.99f, h, tilt, i % 2 == 0 ? 1 : 1.5f);
                double radians = tilt * Math.PI / 180;
                Relief(root, "Snowcap", s_Cloth, x - h * .5f * (float)Math.Sin(radians),
                    1 + h * .5f * (1 + (float)Math.Cos(radians)), 2.05f, .52f, tilt, 2);
            }
        }

        private static void Orrery(GameObject root, bool vista)
        {
            Relief(root, "Meridian", s_Brass, 0, 3.3f, 19.5f, .16f, layer: 0);
            for (int i = -3; i <= 3; i++)
            {
                Relief(root, "Degree", Stone, 3 * i, 2.42f, .42f, 3.39f);
                Relief(root, "Tick", s_Brass, 3 * i, 3.88f, .72f, .46f, layer: 2);
            }
            if (!vista) { return; }
            for (int i = 0; i < 10; i++)
            {
                float angle = 36 * i;
                double radians = angle * Math.PI / 180;
                Relief(root, "Orbit", s_Brass, -3 * (float)Math.Sin(radians),
                    4.41f + 3 * (float)Math.Cos(radians), 1.97f, .28f, angle, 2);
            }
            Relief(root, "Axis", s_Cloth, 0, 4.41f, 7.65f, .15f, 23, 2.5f);
            Relief(root, "Sun", Gold, 0, 4.41f, 1.55f, 1.55f, 23, 3);
            Relief(root, "Moon", Teal, -2.76f, 3.24f, .72f, .72f, 23, 3);
        }

        private static void Starpath(GameObject root, bool vista)
        {
            Relief(root, "Night sky", s_Slate, 0, 3.47f, 20, 5.33f, layer: 0);
            for (int i = -3; i <= 3; i++)
            {
                float x = i * 2.6f;
                float y = i % 2 == 0 ? 3.8f : 2.3f;
                if (i < 3)
                {
                    Relief(root, "Chart", s_Enamel, x + 1.3f, 3.05f, 3, .12f, y > 3 ? -30 : 30);
                }
                if (vista && i == 0) { continue; }
                Relief(root, "Star", Teal, x, y, .29f, .29f, 45, 2);
            }
            if (!vista) { return; }
            for (int i = 0; i < 4; i++)
            {
                float length = i % 2 == 0 ? 5.75f : 3.7f;
                Relief(root, "Corona", s_Brass, 0, 4.54f, length, .17f, 45 * i, 2);
            }
            Relief(root, "Pole star", s_Cloth, 0, 4.54f, 1.34f, 1.34f, 45, 3);
        }
    }
}
