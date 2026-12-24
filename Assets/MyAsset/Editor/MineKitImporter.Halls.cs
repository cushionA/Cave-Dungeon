using UnityEngine;

namespace Game.Editor
{
    public sealed partial class MineKitImporter
    {
        private sealed partial class Builder
        {
            internal void Halls()
            {
                // 装飾は壁の外と頭上へ置き、通路・飛翔体・復活地点の判定を変えない。
                System.Random rng = new System.Random(1704);
                for (int i = 0; i < 24; ++i)
                {
                    float x = -10.5f + 2.65f * i;
                    Cliff(x, 54f);
                    Cliff(x, x < 8f ? -26f : -20f);
                    Cliff(-11.7f, 33f - 2.55f * i);
                    Cliff(51.7f, 33f - 2.55f * i);
                }
                for (int i = 1; i <= 8; ++i)
                {
                    Cliff(-11.7f, 33f + 2.55f * i);
                    Cliff(51.7f, 33f + 2.55f * i);
                }
                foreach (int sign in new[] { -1, 1 })
                {
                    for (int i = 0; i < 5; ++i)
                    {
                        Vector3 p = new Vector3(sign * 7.31f, 0, -14f + 3.61f * i);
                        if (sign < 0 || i != 1) { Pillar(p, 5.4f, .42f); }
                    }
                    for (int i = 0; i < 4; ++i)
                    {
                        Vector3 p = new Vector3(sign * 2.79f, 0, 1.88f + 3.37f * i);
                        Pillar(p, 4.68f, .32f);
                        Torch(p - Vector3.right * (sign * .42f) + Vector3.up * 2.18f, i % 2 == 1);
                        Block(p + new Vector3(sign * 1.56f, 2.38f, 1.32f), 2.98f, 5.71f, 3.52f, rock);
                    }
                    Block(new(sign * 4.91f, 2.31f, 1.77f), 4.43f, 4.7f, .44f, rock);
                    Block(new(sign * 4.91f, 2.28f, 1.52f), 4.22f, .14f, .37f, stone);
                    Pennant(new(sign * 3.62f, 3.77f, 1.39f), teal);
                    for (int i = 0; i < 4; ++i)
                    {
                        Vector3 p = new Vector3(sign * 6.99f, 0, 13f + 4.4f * i);
                        Pillar(p, 8.4f, .45f);
                        Torch(p - Vector3.right * (sign * .62f) + Vector3.up * 2.42f, true);
                    }
                    // 両脇の真鍮線は入口から調査地点の手前まで。中央は予告のために空ける。
                    Block(new(sign * 1.243f, .007f, -6.51f), .036f, .011f, 12.05f, gilt);
                    for (int i = 0; i < 10; ++i)
                    {
                        Block(new(sign * 1.243f, .008f, -12.43f + 1.32f * i), .13f, .012f, .13f, gilt, 0, 45);
                    }
                    Block(new(sign * 4.39f, 5.49f, -6.42f), 5.61f, .55f, 18.3f, rock);
                    for (int i = 0; i < 3; ++i) { Gem(new(sign * (5.94f + .304f * i), 0, .934f - i * .32f), i); }
                }
                // 床が届くまでは暗い坑底を見せる。足元の床と通行許可は区画側だけが管理する。
                Block(new(0, -1.42f, 6.96f), 5.1f, .35f, 11f, dark);
                for (int i = 0; i < 11; i++)
                {
                    Block(new(0, -.59f, 1.91f + i), 5.1f, .37f, .38f, rock);
                }
                Arch(new(0, 0, 1.49f), 2.58f, 2.48f);
                Arch(new(0, 0, 12.36f), 2.65f, 2.52f);
                Arch(new(0, 0, 27.42f), 2.93f, 2.58f);
                Arch(new(3.68f, 0, -15.6f), 1.1f, 2.36f);
                Arch(new(6.97f, 0, -10.17f), 2.41f, 2.53f, 90f);
                for (int i = 0; i < 4; ++i)
                {
                    Block(new(0, 5.52f, 1.34f - i * 4.48f), 14.4f, .39f, .48f, dark);
                }
                // 同じセーブ地点、店、装備台を祭壇、赤い日除け、青い剣架で見分ける。
                Shrine(new(-2.6f, .04f, -12.1f));
                Stand(new(3.6f, 0, -4.75f), teal, true);
                Stand(new(-4.4f, 0, -11.4f), red, false);
                Stand(new(-3.6f, 0, -8.4f), dark, true);
                Banner(new(-5.35f, .02f, -13f), red);
                Banner(new(-5.35f, .02f, -9.2f), teal);
                Ring(new(-5.5f, .012f, -1.7f), 1.35f, gilt);
                Ring(new(0, .019f, 19.74f), 5.25f, gilt);
                Ring(new(0, .019f, 19.74f), 5.13f, stone);
                Finish("Mine galleries");

                foreach (float x in new[] { 19.4f, 34.6f })
                {
                    foreach (float z in new[] { -3.6f, 13.6f })
                    {
                        Pillar(new(x, 2.98f, z), 6.19f, 1.16f);
                        Torch(new(x, 3.3f, z - 1.5f), false);
                        Pennant(new(x, 6.45f, z - 1.23f), red);
                    }
                }
                foreach (float x in new[] { 15.17f, 18.25f, 21.33f, 32.67f, 35.75f, 38.83f })
                {
                    Pillar(new(x, 3.15f, 5), 5.29f, .73f);
                    Pennant(new(x, 5.29f, 3.61f), x < 27f ? teal : red);
                }
                foreach (float z in new[] { 2.27f, 7.73f })
                {
                    Arch(new(27f, 0, z), 5.01f, 4.01f);
                    foreach (float x in new[] { 22.09f, 31.91f }) { Torch(new(x, 2.75f, z), false); }
                }
                Arch(new(27f, 0, 45.86f), 3.1f, 3.83f);
                Ring(new(27f, .054f, 45.4f), 1.48f, crystal);
                for (int n = 0; n < 10; ++n)
                {
                    Pillar(new(8.73f, 0, 2.8f + n * 4.98f), 8.7f, .49f);
                    Pillar(new(47.35f, 0, 2.8f + n * 4.98f), 8.7f, .49f);
                }
                Finish("Bridge galleries");
                Supplies();

                void Cliff(float x, float z)
                {
                    float n = (float)rng.NextDouble();
                    float top = 8 + n * 11;
                    Tier(new(x, -2, z), 3.82f, 1.31f, top, Color.Lerp(dark, rock, n), 1f, 7, n * 2f);
                    Tier(new(x, 20, z), .19f, 4.41f, 5.84f, dark, 1, 6);
                }
            }

            private void Supplies()
            {
                Color oak = Paint("794031");
                // 取得すると同時に既存の Available loot が消える。寸法は配置済みの子に合わせる。
                Block(new(0, -.075f, 0), .75f, .18f, .49f, oak);
                Block(new(0, .039f, 0), .715f, .084f, .48f, dark);
                Block(new(0, .116f, 0), .70f, .106f, .12f, oak);
                Block(new(.17f, .12f, 0), .109f, .096f, .53f, gilt);
                foreach (int side in new[] { -1, 1 })
                {
                    Block(new(-.23f, .12f, .174f * side), .058f, .077f, .374f, stone, 0, 21 * side);
                    Block(new(-.049f, .12f, .179f * side), .047f, .044f, .46f, ivory, 0, 58 * side);
                    Block(new(.31f * side, -.02f, 0), .046f, .284f, .51f, gilt);
                }
                Block(new(0, .134f, 0), .456f, .042f, .037f, crystal);
                Finish("Heavy bow", default, new(.32f, .32f, .32f));

                Block(new(0, -.043f, 0), .81f, .41f, .52f, oak);
                Block(new(0, .177f, 0), .85f, .079f, .56f, dark);
                foreach (int side in new[] { -1, 1 })
                {
                    Block(new(.27f * side, -.012f, 0), .064f, .465f, .55f, gilt);
                    Block(new(0, -.034f, .265f * side), .834f, .045f, .029f, dark);
                }
                Finish("Coffer", default, new(.84f, .5f, .55f));
                Block(new(0, -.03f, 0), .89f, .162f, .616f, oak);
                Block(new(0, .05f, 0), .86f, .084f, .452f, oak);
                Block(new(0, -.094f, -.316f), .154f, .21f, .051f, gilt);
                Block(new(0, -.09f, -.352f), .07f, .07f, .032f, crystal, 45);
                foreach (int side in new[] { -1, 1 })
                {
                    Block(new(.27f * side, -.013f, 0), .069f, .211f, .632f, gilt);
                }
                Finish("Hasp", default, new(.65f, .14f, .38f));
            }

            private void Gem(Vector3 p, int i)
            {
                float size = .64f + i * .30f;
                Tier(p, .24f, .19f, size, teal, 1, 5, .2f);
                Tier(p + new Vector3(.2f, size, 0f), .19f, .012f, .31f, crystal, 1, 5, .043f);
            }

            private void Pillar(Vector3 p, float h, float r)
            {
                Tier(p, r, .95f * r, h, rock, 1, 8);
                for (int i = 0; i < 5; ++i)
                {
                    Tier(p + Vector3.up * (h * i / 5), r * 1.05f, r, .082f, stone, 1, 8);
                }
                foreach (float y in new[] { .16f, h - .49f })
                {
                    Tier(p + Vector3.up * y, 1.24f * r, 1.17f * r, .22f, stone, 1, 8);
                    Tier(p + Vector3.up * (y + .21f), 1.18f * r, 1.17f * r, .042f, gilt, 1, 8);
                }
            }

            private void Arch(Vector3 p, float r, float h, float yaw = 0)
            {
                Quaternion q = Quaternion.Euler(0, yaw, 0);
                foreach (int sign in new[] { -1, 1 })
                {
                    Pillar(p + q * Vector3.right * (sign * (r + .27f)), h, .32f);
                }
                for (int i = -6; i <= 6; ++i)
                {
                    float angle = i * 180f / 13;
                    Vector3 normal = Quaternion.Euler(0, 0, angle) * Vector3.up;
                    Vector3 center = p + Vector3.up * h + q * normal * (r + .27f);
                    Block(center, (r + .28f) * .234f, i == 0 ? .87f : .56f, .81f, i == 0 ? gilt : stone, angle, yaw);
                    Block(center - q * normal * .316f, (r - .055f) * .241f, .061f, .774f, gilt, angle, yaw);
                }
            }

            private void Pennant(Vector3 p, Color c)
            {
                Block(p, 1.28f, .068f, .082f, gilt);
                Block(p + Vector3.down, .914f, 2, .05f, c);
                Block(p + Vector3.down * 2, .646f, .646f, .051f, c, 45);
                Block(p + Vector3.down, .445f, .445f, .074f, gilt, 45);
                Block(p + Vector3.down, .255f, .255f, .08f, c, 45);
                Block(p + Vector3.down, .056f, 1.51f, .079f, gilt);
            }

            private void Torch(Vector3 p, bool blue)
            {
                Tier(p, .103f, .235f, .31f, gilt, 1, 8);
                Tier(p + Vector3.up * .294f, .17f, .04f, .481f, blue ? crystal : flame, 1, 5, .064f);
                Tier(p + new Vector3(-.105f, .272f, 0), .093f, .01f, .278f, ivory, 1, 5, -.061f);
            }

            private void Banner(Vector3 p, Color cloth)
            {
                Tier(p, .071f, .048f, 2.45f, gilt, 1, 6);
                Pennant(p + Vector3.up * 2.395f, cloth);
            }

            private void Ring(Vector3 p, float r, Color c)
            {
                for (int i = 0; i < 48; ++i)
                {
                    float yaw = 7.5f * i;
                    Block(p + Quaternion.Euler(0, yaw, 0) * Vector3.forward * r,
                        r * .123f, .006f, i % 4 == 0 ? .13f : .032f, c, 0, yaw);
                }
            }

            private void Shrine(Vector3 p)
            {
                Ring(p, .881f, crystal);
                Tier(p, .55f, .4f, .31f, stone, 1, 8);
                Tier(p + Vector3.up * .304f, .414f, .326f, .367f, dark, 1, 8);
                Tier(p + Vector3.up * .658f, .362f, .436f, .106f, gilt, 1, 8);
                Tier(p + Vector3.up * .855f, .013f, .192f, .326f, crystal, 1, 5);
                Tier(p + Vector3.up * 1.18f, .192f, .013f, .446f, crystal, 1, 5);
            }

            private void Stand(Vector3 p, Color c, bool rack)
            {
                foreach (int sign in new[] { -1, 1 })
                {
                    Block(p + new Vector3(sign * .662f, .893f, .278f), .09f, 1.81f, .129f, gilt);
                    if (rack)
                    {
                        Block(p + new Vector3(.15f * sign, 1.076f, .21f), .083f, 1.28f, .083f, ivory, sign * 24);
                        Block(p + new Vector3(.322f * sign, .78f, .21f), .315f, .06f, .12f, gilt, sign * 24);
                    }
                }
                Block(p + new Vector3(0, 1.78f, .276f), 1.67f, .13f, rack ? .22f : 1.31f, c);
                Block(p + new Vector3(0, .204f, 0), 1.39f, .406f, .71f, dark);
                Block(p + new Vector3(0, .642f, 0), 1.43f, .091f, .74f, gilt);
                if (!rack) { Torch(p + new Vector3(.407f, .682f, -.092f), false); }
            }
        }
    }
}
