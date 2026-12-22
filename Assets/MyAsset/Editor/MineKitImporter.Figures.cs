using UnityEngine;

namespace Game.Editor
{
    public sealed partial class MineKitImporter
    {
        private sealed partial class Builder
        {
            internal void Cast()
            {
                Knight();
                Sister();
                Sentinel("Warden", red, false);
                Sentinel("Captain", red, true);
                Sentinel("Sentry", teal, false);
                Sentinel("Miner", gilt, false);
                Sentinel("Seer", teal, true);
                Sentinel("Invoker", red, true);
                Sentinel("Colossus", dark, false);
            }

            private void Knight()
            {
                // 腕、脚、得物は既存の関節とアクション別クリップに任せる。
                Tier(new(0, .39f, 0), .35f, .23f, .35f, dark, .69f);
                Tier(new(0, .42f, 0), .35f, .34f, .034f, gilt, .72f);
                Tier(new(0, .67f, 0), .247f, .24f, .10f, Paint("774233"), .87f);
                Tier(new(0, .77f, 0), .24f, .36f, .39f, Paint("577285"), .69f);
                Tier(new(0, 1.14f, 0), .36f, .26f, .10f, gilt, .71f);
                Tier(new(0, 1.24f, 0), .175f, .15f, .18f, dark);
                // 背中の外套と刺繍は後方視点でも姿勢を見分けやすい形にする。
                for (int n = -2; n <= 2; ++n)
                {
                    float y = .24f + Mathf.Abs(n) * .063f;
                    float z = -.36f + n * n * .016f;
                    Vector3 a = new Vector3(n * .124f - .062f, y, z);
                    Vector3 b = new Vector3(n * .124f + .062f, y, z);
                    Vector3 c = new Vector3(n * .108f + .054f, 1.21f, -.225f);
                    Vector3 d = new Vector3(n * .108f - .054f, 1.21f, -.225f);
                    Quad(b, a, d, c, Paint(n % 2 == 0 ? "8a2430" : "aa3034"));
                    Quad(b, a, Vector3.Lerp(a, d, .042f), Vector3.Lerp(b, c, .042f), gilt);
                }
                Block(new(0, .868f, -.293f), .27f, .036f, .041f, gilt);
                Block(new(0, .796f, -.307f), .036f, .37f, .069f, gilt);
                Block(new(0, .868f, -.322f), .077f, .077f, .018f, crystal, 45);
                Tier(new(0, 1.17f, 0), .36f, .279f, .106f, red, .85f);
                Tier(new(0, 1.29f, .041f), .133f, .20f, .18f, ivory, 1.16f);
                Tier(new(0, 1.47f, .041f), .20f, .19f, .1f, ivory);
                foreach (int side in new[] { -1, 1 })
                {
                    Block(new(.088f * side, 1.45f, .231f), .093f, .09f, .067f, dark, 13 * side);
                    Block(new(.082f * side, 1.45f, .269f), .031f, .036f, .019f, crystal, 45);
                    Block(new(.219f * side, 1.505f, .001f), .058f, .225f, .195f, gilt, 8 * side);
                }
                for (int i = -2; i <= 2; ++i) { Block(new(i * .044f, 1.338f, .21f), .036f, .058f, .061f, ivory); }
                Tier(new(0, 1.529f, 0), .261f, .255f, .037f, gilt, 1.09f);
                Tier(new(0, 1.564f, 0), .259f, .22f, .118f, stone, 1.11f);
                Tier(new(0, 1.682f, 0), .22f, .074f, .094f, dark, 1.11f);
                Tier(new(0, 1.756f, 0), .106f, .06f, .075f, gilt);
                Tier(new(0, 1.822f, -.026f), .055f, .069f, .083f, red, 2);
                Block(new(0, 1.858f, -.174f), .098f, .157f, .325f, red);
                Block(new(0, 1.794f, -.347f), .096f, .153f, .142f, Paint("862136"));
                Finish("Knight", new(0, .86f, 0), new(.62f, .85f, .62f));
            }

            private void Sister()
            {
                Color veil = Paint("373050");
                Tier(new(0, .05f, 0), .364f, .215f, .77f, veil, .92f);
                Tier(new(0, .079f, 0), .365f, .359f, .04f, gilt, .93f);
                Tier(new(0, .811f, 0), .215f, .29f, .367f, veil, .82f);
                Tier(new(0, .805f, 0), .23f, .235f, .06f, gilt);
                Tier(new(0, 1.05f, 0), .395f, .222f, .22f, ivory, .74f);
                Tier(new(0, 1.25f, 0), .203f, .25f, .215f, ivory, .9f);
                Tier(new(0, 1.45f, 0), .25f, .116f, .215f, veil, .96f);
                Block(new(0, 1.389f, .163f), .31f, .213f, .129f, Paint("c9977d"));
                Block(new(0, 1.538f, .191f), .388f, .091f, .102f, ivory);
                Block(new(0, 1.066f, .285f), .112f, .112f, .047f, gilt, 45);
                for (int side = -1; side <= 1; side += 2)
                {
                    Block(new(.073f * side, 1.41f, .229f), .047f, .029f, .022f, dark);
                    Block(new(.211f * side, 1.257f, -.064f), .134f, .624f, .298f, veil, 10 * side);
                    Block(new(.077f * side, .54f, .281f), .069f, .64f, .055f, ivory, 4 * side);
                }
                Block(new(0, 1.121f, -.176f), .399f, .85f, .245f, veil);
                Block(new(0, 1.109f, -.314f), .037f, .246f, .039f, crystal);
                Block(new(0, 1.15f, -.314f), .161f, .037f, .039f, crystal);
                Finish("Sister", new(0, .81f, 0), new(.65f, .81f, .65f));
            }

            private void Sentinel(string name, Color cloth, bool mage)
            {
                bool captain = name == "Captain";
                bool boss = name == "Colossus";
                bool worker = name == "Miner";
                Color gem = cloth == teal ? crystal : flame;
                Tier(new(0, .08f, 0), mage ? .37f : .29f, .216f, .72f, mage ? cloth : dark, .81f);
                Tier(new(0, .15f, 0), .326f, .322f, .032f, gilt, .84f);
                Tier(new(0, .71f, 0), .276f, .351f, .48f, mage ? dark : cloth, .72f);
                Tier(new(0, .704f, 0), .275f, .28f, .073f, gilt, .81f);
                Tier(new(0, 1.093f, 0), .435f, .252f, .157f, cloth, .71f);
                foreach (int side in new[] { -1, 1 })
                {
                    Block(new(.35f * side, .898f, .041f), .142f, .428f, .18f, dark, 5 * side);
                    Tier(new(.36f * side, 1.047f, 0), .162f, .082f, .192f, mage ? cloth : stone);
                    if (boss || captain) { Tier(new(.186f * side, 1.444f, 0), .10f, .012f, .393f, gilt, 1, 6, .2f * side); }
                    Block(new(.14f * side, .123f, .064f), .179f, .228f, .327f, dark);
                }
                Tier(new(0, 1.228f, 0), .172f, .23f, .196f, dark);
                Block(new(0, 1.386f, .196f), .282f, .046f, .06f, gem);
                Tier(new(0, 1.43f, 0), .261f, .243f, .062f, worker ? gilt : cloth);
                Tier(new(0, 1.49f, 0), .24f, .05f, mage ? .423f : .171f, mage ? cloth : stone, 1, 8, mage ? .155f : 0);
                if (mage)
                {
                    Tier(new(-.403f, .042f, .245f), .035f, .041f, 1.683f, gilt);
                    Tier(new(-.403f, 1.717f, .245f), .112f, .016f, .249f, gem, 1, 5);
                }
                if (worker) { Block(new(0, 1.531f, .224f), .122f, .109f, .093f, flame); }
                Finish(name, new(0, .81f, 0), new(.64f, .81f, .64f));
            }
        }
    }
}
