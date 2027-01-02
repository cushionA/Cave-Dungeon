using UnityEngine;

namespace Game.Editor
{
    public sealed partial class MineKitImporter
    {
        private sealed partial class Builder
        {
            // 暁鐘の道標。輪郭で水車・帆・星盤を、灯りの数で手前と奥の操作場を区別する。
            internal void Journeys()
            {
                Encampment();
                Ramparts();
                Waterwheel();
                Mast();
                Astrolabe();
                Belfry();
                Grille();
                Lintel(false);
                Lintel(true);
                Overlook();
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 p = Vector3.right * (side * 5.62f);
                    Pier(p, 4.5f);
                    Pennant(p + new Vector3(0, 3.9f, -1.1f), teal);
                    Torch(p + new Vector3(-side * .83f, 2, -.92f), false);
                    Vector3 roof = p + Vector3.up * 5.1f;
                    Block(roof, 3.7f, .46f, 3.4f, dark, side * 12);
                    Block(roof + Vector3.up * .3f, 3.5f, .21f, 3.14f, gilt, side * 12);
                    Block(p + new Vector3(-side * 1.68f, 4.15f, 0), 3.4f, .42f, .77f, rock, 32 * side);
                }
                Block(Vector3.up * 5.4f, 11.5f, .62f, 1.48f, rock);
                Block(Vector3.up * 5.05f, 11.7f, .1f, 1.64f, gilt);
                Bell(new Vector3(0, 3.6f, 0));
                Finish("Dawn arch");
                for (int i = 0; i < 2; ++i)
                {
                    Color cloth = i == 0 ? red : gilt;
                    Pier(Vector3.zero, 3.7f);
                    Block(new Vector3(0, 3.45f, -1), 2.4f, .1f, .15f, dark);
                    Block(new Vector3(0, 2.48f, -1), 1.74f, 1.93f, .1f, cloth);
                    Block(new Vector3(0, 1.52f, -1), 1.23f, 1.23f, .1f, cloth, 45);
                    if (i == 0)
                    {
                        Block(new Vector3(0, 2.36f, -1.09f), 1.23f, .93f, .071f, ivory);
                        Block(new Vector3(0, 2.43f, -1.14f), 1.25f, .13f, .06f, red);
                        Block(new Vector3(0, 2.36f, -1.18f), .22f, .28f, .07f, dark);
                    }
                    else
                    {
                        Block(new Vector3(0, 2.36f, -1.12f), .95f, .95f, .13f, dark, 45);
                        Block(new Vector3(0, 2.36f, -1.23f), .63f, .63f, .11f, flame, 45);
                    }
                    Finish(i == 0 ? "Provision standard" : "Lever standard");
                }
            }

            private void Encampment()
            {
                // 野営地の天幕と物資。中央の通路、商人と受け取り地点の手前を空ける。
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 center = new(side * 6.92f, 0, -8);
                    Color cloth = side < 0 ? red : teal;
                    foreach (int sign in new[] { -1, 1 })
                    {
                        Vector3 pole = center + new Vector3(sign * 2.36f, 0, 2.2f);
                        Tier(pole, .11f, .075f, 3.42f, gilt, 1, 6);
                        Block(pole + Vector3.up * 2.69f, .22f, .25f, .24f, flame);
                    }
                    for (int i = -4; i <= 4; ++i)
                    {
                        Vector3 patch = center + Vector3.forward * (i * .63f);
                        Color stripe = i % 3 == 0 ? ivory : cloth;
                        foreach (int sign in new[] { -1, 1 })
                        {
                            Block(patch + new Vector3(sign * 1.24f, 3.38f, 0), 2.88f, .15f, .65f, stripe, -sign * 27);
                            Block(patch + new Vector3(sign * 2.47f, 2.54f, 0), .11f, .49f, .64f, stripe);
                        }
                    }
                    Block(center + Vector3.up * 4.08f, .21f, .16f, 6.15f, gilt);
                    Pennant(center + new Vector3(0, 3.76f, -2.97f), cloth);
                    for (int i = -1; i <= 1; ++i)
                    {
                        Vector3 box = center + new Vector3(i * .97f, .41f, -1.85f);
                        Block(box, .93f, .82f, .88f, rock);
                        Block(box + Vector3.up * .36f, .97f, .18f, .92f, gilt);
                        Block(box, .2f, .91f, .945f, dark);
                        Tier(box + Vector3.up * .49f, .24f, .09f, .48f, i == 0 ? flame : crystal, 1, 6);
                    }
                    // 遠征床の読み込み前も、北へ続く坑道の輪郭を見せる。
                    for (int i = 0; i < 4; ++i)
                    {
                        Vector3 start = new(side * (5.75f + .84f * i), 0, i * 3.18f);
                        Pier(start, 5.31f);
                        Torch(start + new Vector3(-side * 1.05f, 2, -.28f), i % 2 == 0);
                        Block(start + new Vector3(-side * 2, 5.02f, 0), 4.97f, .46f, .87f, stone, -side * 23);
                        Block(start + new Vector3(-side * 4.17f, 6.03f, 0), 8.4f, .4f, .92f, rock);
                    }
                }
                Block(new Vector3(0, -.11f, 7.25f), 18, .18f, 14.5f, rock);
                for (int side = -1; side <= 1; side += 2)
                {
                    Block(new Vector3(side * 3.64f, .024f, 6.7f), .13f, .035f, 13.4f, crystal);
                }
                Finish("Market tents");
            }

            private void Ramparts()
            {
                // 射線を切る崩れ壁。裏から回り込めるよう、通路を横断しない長さにする。
                for (int i = -2; i <= 2; ++i)
                {
                    int n = 3 - Mathf.Abs(i);
                    for (int row = 0; row <= n; ++row)
                    {
                        Block(new Vector3(i * 1.02f, row * .58f + .29f, 0), 1, .56f, 1.4f, row % 2 != 0 ? stone : rock);
                    }
                    Block(new Vector3(i * 1.02f, n * .58f + .61f, 0), 1, .1f, 1.49f, gilt);
                }
                Pennant(new Vector3(0, 2.38f, -.79f), red);
                Finish("Broken parapet");
                // 峠から見える灯台。進行方向の片側に立て、足元の分岐にも同じ印を反復。
                Pier(Vector3.zero, 5.56f);
                for (int i = 0; i < 3; ++i)
                {
                    Vector3 p = Vector3.up * (6.12f + i * .42f);
                    Tier(p, 1.15f, 1.15f, .34f, crystal, 1, 8);
                    Tier(p + Vector3.up * .34f, 1.19f, 1.19f, .08f, gilt, 1, 8);
                }
                Tier(Vector3.up * 7.35f, 1.68f, 0, 2.22f, teal, 1, 8);
                Tier(Vector3.up * 8.98f, .61f, 0, 1.24f, flame, 1, 8);
                Finish("Road light");
            }

            private void Pier(Vector3 p, float h)
            {
                Block(p + Vector3.up * h * .5f, 1.36f, h, 1.36f, rock);
                foreach (float y in new[] { .24f, .72f, h - .43f })
                {
                    Block(p + Vector3.up * y, 1.85f, .44f, 1.85f, stone);
                    Block(p + Vector3.up * (y + .23f), 1.89f, .052f, 1.89f, gilt);
                }
                Tier(p + Vector3.up * h, .92f, .33f, .83f, dark, 1, 4);
                Tier(p + Vector3.up * (h + .83f), .37f, 0, .91f, flame, 1, 4);
            }

            private void Waterwheel()
            {
                for (int i = 0; i < 24; ++i)
                {
                    float angle = i * 15;
                    Vector3 ray = Quaternion.Euler(0, 0, angle) * Vector3.up;
                    Block(ray * 3.19f, .26f, .72f, 1.68f, i % 3 == 0 ? gilt : teal, angle);
                    Block(ray * 2.92f, .83f, .39f, 1.39f, rock, angle);
                    Block(ray * 2.92f + Vector3.back * .72f, .82f, .14f, .11f, gilt, angle);
                    Block(ray * 2.57f, .71f, .065f, .91f, crystal, angle);
                    if (i % 3 != 0) { continue; }
                    Block(ray * 1.49f, .36f, 2.86f, 1, stone, angle);
                    Block(ray * 1.49f + Vector3.back * .52f, .105f, 2.86f, .08f, gilt, angle);
                    Block(ray * 2.91f + Vector3.back * .83f, .37f, .37f, .15f, crystal, angle + 45);
                }
                for (int i = 0; i < 4; ++i) { Block(Vector3.zero, 1.32f, 1.32f, 1.72f, gilt, i * 22.5f); }
                Block(Vector3.back * .9f, 1.06f, 1.06f, .22f, dark, 45);
                Block(Vector3.back * 1.1f, .76f, .76f, .21f, crystal, 45);
                Finish("Intake wheel");
            }

            private void Mast()
            {
                Tier(Vector3.zero, 1.6f, .97f, 1.23f, rock, 1, 8);
                Tier(Vector3.up, .24f, .12f, 8.44f, gilt);
                for (int i = 0; i < 2; ++i)
                {
                    float y = 4.5f + i * 3.1f;
                    Block(Vector3.up * y, 7.42f - i, .18f, .28f, dark);
                    for (int n = 0; n < 9; ++n)
                    {
                        float u = (n - 4) * .25f;
                        Block(new Vector3(u * (3.04f - i * .46f), y - 1.24f + u * u * .16f, -.45f - .55f * (1 - u * u)),
                            .79f - i * .115f, 2.52f, .24f, n % 3 == 0 ? red : ivory, 0, -u * 22);
                    }
                }
                Pennant(new Vector3(.56f, 9.3f, 0), teal);
                Finish("Tide mast");
            }

            private void Astrolabe()
            {
                for (int i = 0; i < 32; ++i)
                {
                    float angle = i * 11.25f;
                    Vector3 ray = Quaternion.Euler(0, 0, angle) * Vector3.up;
                    Block(ray * 3.55f, .74f, .16f, .47f, gilt, angle);
                    Block(ray * 2.81f, .59f, .08f, .53f, crystal, angle);
                    if (i % 4 == 0) { Block(ray * 3.15f, .31f, 1.45f, .6f, ivory, angle); }
                }
                for (int i = 0; i < 4; ++i) { Block(Vector3.zero, .18f, i % 2 == 0 ? 5.3f : 3.1f, .54f, flame, i * 45); }
                Block(Vector3.zero, 1.41f, 1.41f, 1.22f, gilt, 45);
                Block(Vector3.back * .64f, .98f, .98f, .4f, crystal, 45);
                Finish("Pole star");
            }

            private void Bell(Vector3 p)
            {
                Tier(p, .22f, .23f, .38f, dark);
                Tier(p + Vector3.up * .23f, .87f, .58f, .42f, gilt);
                Tier(p + Vector3.up * .33f, .86f, .86f, .075f, flame);
                Tier(p + Vector3.up * .63f, .6f, .53f, .67f, gilt);
                Tier(p + Vector3.up * 1.29f, .54f, .12f, .4f, gilt);
            }

            private void Belfry()
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    Pier(Vector3.right * side * 6.8f, 7.7f);
                    Pennant(new Vector3(side * 5.46f, 6.8f, 0), red);
                    Block(new Vector3(side * 3.12f, 9.5f, 0), 8.2f, .53f, 3.1f, dark, -side * 23);
                    Block(new Vector3(side * 3.12f, 9.81f, 0), 8.24f, .097f, 3.32f, gilt, -side * 23);
                    Block(new Vector3(side * 4.7f, 6.52f, 0), 4.4f, .37f, .71f, gilt, side * 32);
                    Block(new Vector3(side * 2.8f, 8.87f, 0), .34f, 2.7f, 1, stone);
                }
                Block(Vector3.up * 7.94f, 14.7f, .53f, 1.69f, rock);
                Block(Vector3.up * 7.62f, 14.9f, .18f, 1.84f, gilt);
                Bell(Vector3.up * 5.93f);
                Finish("Summit bell");
            }

            private void Grille()
            {
                for (int i = -8; i <= 8; ++i)
                {
                    Vector3 at = Vector3.right * (i * 1.14f);
                    Block(at + Vector3.up * 2.93f, .28f, 5.86f, .39f, dark);
                    Block(at + Vector3.up * .56f, .38f, .35f, .51f, gilt);
                    Block(at + Vector3.up * 3.62f, .33f, .33f, .45f, flame, 45);
                }
                foreach (float h in new[] { 1f, 3.04f, 4.17f }) { Block(Vector3.up * h, 19.86f, .29f, .43f, rock); }
                Block(Vector3.up * 2.56f, 2.19f, 2.19f, .61f, gilt, 45);
                Block(Vector3.up * 2.56f, 1.93f, 1.93f, .73f, red, 45);
                Block(Vector3.up * 2.56f, .87f, .87f, .83f, flame, 45);
                Finish("Relay grille");
            }

            private void Lintel(bool high)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    Pier(Vector3.right * (side * 8.1f), 6);
                    Block(new Vector3(side * 6.12f, 4.58f, 0), 5, .63f, 1.22f, stone, side * 34);
                    Block(new Vector3(side * 6.12f, 4.23f, 0), 5, .133f, 1.31f, gilt, side * 34);
                    Pennant(new Vector3(side * 5.18f, 5.7f, -.36f), high ? teal : red);
                    Block(new Vector3(side * 4.18f, 5.26f, 0), .06f, 1.94f, .08f, dark);
                    Tier(new Vector3(side * 4.18f, 3.98f, 0), .31f, .31f, .61f, flame, 1, 6);
                }
                Block(Vector3.up * 6.07f, 18.6f, .68f, 1.5f, rock);
                Block(Vector3.up * 5.73f, 18.7f, .11f, 1.63f, gilt);
                for (int i = -1; i <= 1; i += 2)
                {
                    float x = high ? i * 1.03f : 0;
                    Block(new Vector3(x, 6.47f, 0), 1.86f, 1.86f, 1.85f, dark, 45);
                    Block(new Vector3(x, 6.47f, 0), 1.42f, 1.42f, 2, high ? crystal : flame, 45);
                    if (!high) { break; }
                }
                Finish(high ? "Twin arch" : "Single arch");
            }

            // 四方から上がれる築堤。分岐を塞がず、格子の外縁では既存床と同じ高さに戻す。
            private void Overlook()
            {
                Vector3 Sw = new(-9, 0, -20), Se = new(9, 0, -20), Nw = new(-9, 0, 20), Ne = new(9, 0, 20);
                Vector3 sw = new(-2.8f, 4, -6), se = new(2.8f, 4, -6), nw = new(-2.8f, 4, 6), ne = new(2.8f, 4, 6);
                Quad(Sw, Nw, nw, sw, rock);
                Quad(ne, Ne, Se, se, rock);
                Quad(Sw, sw, se, Se, stone);
                Quad(nw, Nw, Ne, ne, stone);
                Quad(sw, nw, ne, se, stone);
                Finish("High walk");
                foreach (int side in new[] { -1, 1 })
                {
                    foreach (float x in new[] { 2.36f, 2.61f })
                    {
                        float left = x * side - .055f, right = x * side + .055f;
                        Color c = x < 2.5f ? gilt : crystal;
                        Block(new Vector3(x * side, 4.046f, 0), .11f, .044f, 12, c);
                        Quad(new Vector3(left, .04f, -20), new Vector3(left, 4.04f, -6),
                            new Vector3(right, 4.04f, -6), new Vector3(right, .04f, -20), c);
                        Quad(new Vector3(left, 4.04f, 6), new Vector3(left, .04f, 20),
                            new Vector3(right, .04f, 20), new Vector3(right, 4.04f, 6), c);
                    }
                }
                for (int i = -6; i <= 6; ++i)
                {
                    float y = i == 0 ? 4.034f : 4.015f;
                    Block(new Vector3(0, y, i * .94f), 4.45f, .037f, .88f, i % 2 == 0 ? rock : dark);
                }
                Ring(Vector3.up * 4.09f, 1.51f, flame);
                for (int side = -1; side <= 1; side += 2)
                {
                    Block(new Vector3(.36f * side, 4.09f, 0), .24f, .05f, 1.22f, crystal, 0, -side * 41f);
                }
                Finish("Walk trim");
            }
        }
    }
}
