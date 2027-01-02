using System.Linq;
using Game.Core;
using Game.Runtime;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Editor
{
    internal static partial class LongExpeditionBuilder
    {
        private const string k_RelayPath = "Assets/MyAsset/Data/LongExpedition/LongExpeditionRelay.prefab";
        private const string k_CachePath = "Assets/MyAsset/Data/LongExpedition/LongExpeditionCache.prefab";
        private static ConsumableDefinition s_Flask;
        private static GameObject s_Logbook;

        // 仕掛けの文言と出口で読む記録を行程順に並べる。分岐をどちらから回っても話がつながる。
        private static readonly (string first, string second, string record)[] s_Incidents =
        {
            ("取水門を上げる", "舟溜まりを満たす", "水面に小さな靴が浮く。内側に「鐘守見習い」とある。"),
            ("濁り水を抜く", "沈んだ桟橋を上げる", "泥の下から、裸足の足跡が続いている。"),
            ("船灯をともす", "係留鎖を外す", "無人の舟の舳先に、炭で描いた太陽が残る。"),
            ("水車を回す", "巻き上げ機をつなぐ", "水門の向こうに赤い炉の光。番人が道を塞いでいる。"),

            ("送風弁を開ける", "焚口を開く", "灰の中に、まだ熱いスープの皿が二枚。"),
            ("鉱車の向きを変える", "転轍機を固定する", "鉱車の車輪に新しい包帯が巻かれている。音を消したのか。"),
            ("炉床を冷やす", "鋳型を割る", "鋳型には鐘の舌だけがない。誰かが持ち出したらしい。"),
            ("鎖を張る", "吊り荷を下ろす", "荷札に「水晶庭園へ」とある。行く手に番人の影。"),

            ("光を集める", "天窓を開く", "光の中で、子どもの背丈の影が一瞬だけ重なった。"),
            ("枯れた苗床に水を引く", "根を覆う塩を洗う", "芽吹いた結晶の間に、もう片方の靴がある。"),
            ("反射鏡を傾ける", "石英の幕を上げる", "壁に映る手紙には「お父さんを連れ戻す」とある。"),
            ("低い音叉を鳴らす", "高い音叉を鳴らす", "二つの音が重なる。奥で番人が目を覚ました。"),

            ("北風を通す", "南風を通す", "風に乗って、誰かが数をかぞえる声がする。"),
            ("古い旗を下ろす", "弔いの旗を掲げる", "旗の裏に二十四の印。消えていないのは、最後の一つ。"),
            ("棺の留め金を外す", "石蓋を引く", "空の棺に、鐘守の外套と書庫の貸出票だけが残っている。"),
            ("風琴の栓を抜く", "風袋を膨らませる", "低い唸りとともに扉が開く。番人の先は書庫だ。"),

            ("目録を繰る", "貸出簿を開く", "最後の借り手は鐘守。書名は『夜を越す舟』。"),
            ("禁書棚を動かす", "封蝋を溶かす", "本の余白に走り書き。「鐘を鳴らせば、帰る道がわかる」"),
            ("写本を重ねる", "透かしを読む", "紙越しに見えたのは、鐘守が灯した帰り道の地図だ。"),
            ("しおりを引く", "隠し棚を開く", "聖堂へ続く階段だ。最後の頁を番人が守っている。"),

            ("夜番の燭台をともす", "朝番の燭台をともす", "祭壇の足元に、小さな包みが置いてある。"),
            ("包みの封を解く", "緩んだ鐘綱を張る", "布の中に鐘の舌と手紙。「鳴らして。父はまだ下にいる」"),
            ("鐘の舌を吊るす", "振り子を巻き上げる", "遠くで櫂が水を打つ。あの舟が戻ってくる。"),
            ("銀の鎖を解く", "鉄の鎖を解く", "番人の先に暁鐘がある。二人に帰り道を知らせよう。"),

            // 潮灯諸島　海霧に取り残された六隻に、岬から帰港の合図を送る。
            ("流木の鐘を打つ", "漂着旗を揚げる", "暁鐘の余韻が消える。白い海霧の奥で、六つの汽笛が応えた。"),
            ("潮位計を引き上げる", "砂州の杭を立てる", "杭に結んだ伝言。「六隻とも沖で待つ。岬の灯を頼む」"),
            ("救命艇を起こす", "舳先の綱を引く", "艇の底に戻り潮の時刻表。次に砂州が沈むのは朝だ。"),
            ("水門の重りを落とす", "排水弁を開く", "潮が引いた。網守の向こう、藻棚の一角だけが青く光る。"),

            ("藻棚を引き寄せる", "浮き輪を巻き取る", "シスターが藻をすくう。「この青、灯台の絵と同じね」"),
            ("手前の樽をつなぐ", "沖側の樽を寄せる", "樽には「光藻油」の焼き印。六本とも中身は空だ。"),
            ("刈り刃を下ろす", "圧搾機を回す", "瓶の底に青い油がたまる。ほんの一滴で芯が白く燃えた。"),
            ("干し網を巻く", "出荷台を上げる", "古い送り状に「予備の鏡は沈都の役場へ」。まずは番兵だ。"),

            ("屋根橋を渡す", "雨戸を開ける", "水没した路地に魚の看板。屋根を伝えば市場へ行けそうだ。"),
            ("競り場の水を抜く", "魚籠をつり上げる", "籠の底に市長の伝言。「役場の鍵は半鐘の綱に」"),
            ("広場の半鐘を鳴らす", "鐘綱を手繰る", "ころりと貝殻の鍵が落ちた。遠くから汽笛が一つ返る。"),
            ("市長室の錠を外す", "公用の帳簿を開く", "保管棚は空だ。鏡を積んだ旗艦は、入り江で座礁した。"),

            ("錨を巻き上げる", "絡まる帆を落とす", "折れた帆柱に波の紋。旗艦の紋章は翼のはずだ。"),
            ("竜骨の支柱を上げる", "船底の戸を引く", "板の間に真鍮の翼が挟まっている。頭上は船長室だ。"),
            ("海図を広げる", "羅針盤の留め具を外す", "海図を貫く赤い線。船長の字で「星の道をトワに託す」"),
            ("船倉の蓋を開く", "揚貨機を動かす", "甲板に大鏡がせり上がる。白く曇った面に船長の影。"),

            ("塩田に海水を引く", "畦の板を抜く", "塩職人の覚書。「曇った鏡は、窯で焼いた塩で磨け」"),
            ("風よけを畳む", "塩をかき寄せる", "光を透かすと赤い砂が見える。これでは鏡に傷がつく。"),
            ("倉庫の鎧戸を開く", "細目のふるいを揺らす", "さらさらの白い結晶が残った。あとは窯の熱を借りよう。"),
            ("塩焼き窯をたく", "焼き塩を砕く", "鏡をひと拭きする。そこに映った鏡守がこちらを向いた。"),

            ("灯台の鎖を巻く", "荷車を引き上げる", "船灯の掛け鉤が六つ。脇に「七つ目は水先人トワのために」。"),
            ("光藻油を注ぐ", "油管の栓を抜く", "芯の先まで油が届く。吹き抜けの上で、ガラスが軋んだ。"),
            ("砕けた鏡を外す", "旗艦の鏡をはめる", "鏡に高原の雪が映る。雪原で誰かが手旗を振っている。"),
            ("灯室の扉を開く", "反射台を海へ向ける", "六隻が待っている。灯守を退け、岬の潮灯をともそう。"),

            // 星渡り高原　船団を導くために山を登った水先人へ、星図で帰路を示す。
            ("牧場の柵を開く", "羊の鈴を鳴らす", "柵に濡れた手旗。「水先人トワ、星図を映しに頂へ」"),
            ("迷い羊の囲いを開く", "壊れた柵を戻す", "羊の毛に青い糸。旗のほつれが風見の丘まで続いている。"),
            ("風見鶏を回す", "吹き流しを揚げる", "風が一瞬やんだ。峠の方から、かすかな笛の音がする。"),
            ("牧笛に風を通す", "関所の角笛を吹く", "返事は短く二度。シスターが顔を上げる。「助けを呼ぶ音よ」"),

            ("導水板を傾ける", "水路の霜を落とす", "水が止まっている。橋も風車も、この水路で動くらしい。"),
            ("雨受けの幕を広げる", "庭の貯水槽を開く", "水は樋をさかのぼり、庭へ戻った。流れを変える必要がある。"),
            ("樋の向きを戻す", "逆止弁を下ろす", "水が雲を切って走る。遠くの塔で水位の鐘が鳴り始めた。"),
            ("水圧を上げる", "橋の留め金を抜く", "水の重みで橋が下りる。橋守の背後で風車が動き出す。"),

            ("尾根の風車を解放する", "補助翼を開く", "四つ羽の大風車だけが回らない。帆の一枚が裂けている。"),
            ("帆布を切り出す", "縫い機を踏む", "帆の切れ端に走り書き。「峠の火を消さないで。トワ」"),
            ("歯車の砂を落とす", "駆動軸をつなぐ", "小屋の床下に太い導線。峠の避難所に熱を送る仕組みだ。"),
            ("替え帆を張る", "暖房線をつなぐ", "羽根がひと回りした。鉄騎の向こう、雪の中に明かりがともる。"),

            ("雪よけの幕を下ろす", "道標の雪を払う", "旗竿が二本、雪に刺さっている。もう笛の音は聞こえない。"),
            ("避難所の炉を開く", "凍った帳面を開く", "最後の頁。「六隻を帰す。夜のうちに天文台へ」"),
            ("氷柱を切り離す", "渡り綱を張る", "氷の下に足跡。登った跡はあるのに、下りた跡がない。"),
            ("霜門を温める", "警鐘を止める", "槍兵の頭上で手旗が揺れた。短く二度。まだ間に合う。"),

            ("外輪の雪を落とす", "観測窓を開く", "窓から谷底が見える。雲に閉ざされた細い道で、手旗が動く。"),
            ("日時計の針を立てる", "時刻盤を合わせる", "日の出まであと少し。星が消える前に、谷に道を描こう。"),
            ("子午線を照らす", "南北の軸を合わせる", "床の線がまっすぐ北を指す。先端に天球儀のくぼみがある。"),
            ("天球儀を回す", "星図の筒を外す", "筒から古い星図が滑り出た。門番の先に投影台がある。"),

            ("登り口の鎖を引く", "頂の覆いを開ける", "星図には二本の線。海の船を導く航路と、山を下りる帰路。"),
            ("流星の軌跡を追う", "観測台を谷へ向ける", "雲が切れ、港に六つの灯が見えた。もう船は迷わない。"),
            ("北極星を捉える", "鏡を下へ傾ける", "光がトワの足元に落ちる。手旗が大きく一度、円を描いた。"),
            ("帰路の星図を広げる", "投影台の焦点を結ぶ", "守護者を退け、星図を谷に映そう。今度は彼女が帰る番だ。"),
        };

        // 寄り道で見つける水先人の日誌。抜けた頁があっても本筋は伝わる。
        private static string PilotsLog(int index) => index switch
        {
            25 => "トワの日誌　六隻の船長たち。私に笛を教えたのはあの六人だ。",
            27 => "トワの日誌　一人乗りの小舟を借りた。陸には私が行く。",
            29 => "トワの日誌　光藻は握ると光を失う。両手でそっとすくうこと。",
            31 => "トワの日誌　母は爪に光藻油を塗った。暗い船でも顔が見えた。",
            33 => "トワの日誌　私の家の屋根に、今は魚屋が店を出している。",
            35 => "トワの日誌　半鐘は朝市の合図だった。あの音がすると腹が鳴る。",
            37 => "トワの日誌　船長は海図を逆さに読む。帰る時に迷わぬように。",
            39 => "トワの日誌　船長が残した星の道。船乗りの私に山が登れるかな。",
            41 => "トワの日誌　母の形見は塩の小瓶。懐かしくなると一粒なめる。",
            43 => "トワの日誌　この塩で鏡が磨けるなら、母の小瓶にも出番がある。",
            45 => "トワの日誌　七つ目の鉤を頼んだら、灯守に笑われた。",
            47 => "トワの日誌　山から船を導けたら、七つ目の灯は私が掛けよう。",

            49 => "トワの日誌　雲の波は音がしない。羊の鈴がありがたい。",
            51 => "トワの日誌　短く二度は助けの笛。牧人にも通じるだろうか。",
            53 => "トワの日誌　山の水は甘い。塩をひとつまみ入れたら海になった。",
            55 => "トワの日誌　凍った樋に耳を当てた。遠い港の鐘が聞こえた。",
            57 => "トワの日誌　山の人も帆を張るんだ。空に浮かぶ船のよう。",
            59 => "トワの日誌　帆の繕い方なら任せて。船で最初に覚えた仕事だ。",
            61 => "トワの日誌　寒くて指が曲がらない。母の塩で氷を溶かした。",
            63 => "トワの日誌　鈴の音を追ったら崖だった。目印に旗を一本残す。",
            65 => "トワの日誌　谷の底なら吹雪を避けられる。身を低くして進もう。",
            67 => "トワの日誌　旗が重い。夜が明けたら、誰か窓を開けてくれるかな。",
            69 => "トワの日誌　船長は出航のたび、帰りの海図に私の名を書いた。",
            71 => "トワの日誌　六隻を導くことばかり考えて、自分の帰りを忘れてた。",
            _ => throw new System.ArgumentOutOfRangeException(nameof(index)),
        };

        // 操作キーは現在の割り当てに合わせてHUDが案内する。複製元の固定キーは看板に残さない。
        private static void SetWorldSign(GameObject source, string label)
        {
            TextMesh sign = source.GetComponentInChildren<TextMesh>(true);
            if (sign == null) { return; }
            sign.gameObject.name = "Interaction sign";
            sign.text = label;
        }

        private static void PrepareEvents(Scene mock, Scene grotto)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(k_RelayPath) == null)
            {
                GameObject relay = new GameObject("LongExpeditionRelay");
                try
                {
                    GameObject handle = Object.Instantiate(EventSource<Lever3D>(grotto, "Detonator"), relay.transform);
                    handle.name = "Handle";
                    SetWorldSign(handle, "LEVER");
                    handle.transform.localPosition = Vector3.zero;
                    Lever3D lever = handle.GetComponent<Lever3D>();
                    using SerializedObject data = new SerializedObject(lever);
                    data.FindProperty("linkedExplosives").ClearArray();
                    data.FindProperty("showControl").boolValue = true;
                    // 使用済みかはフラグで切り替える。使用前のセーブを復元したらもう一度引ける。
                    data.FindProperty("singleUse").boolValue = false;
                    data.ApplyModifiedPropertiesWithoutUndo();
                    Set(handle.GetComponent<NpcInteraction3D>(), "interactionRadius", 2.5f);

                    EventBlock(relay, "Plinth", new Vector3(0, .08f, 0), new Vector3(1.6f, .16f, 1.6f), Stone);
                    EventBlock(handle, "Signal", new Vector3(0, 2.25f, 0), Vector3.one * .77f, Gold)
                        .transform.localRotation = Quaternion.Euler(35f, 45f, 0);
                    GameObject lit = new GameObject("Lit");
                    lit.transform.SetParent(relay.transform, false);
                    EventBlock(lit, "Wick", new Vector3(0, .7f, 0), new Vector3(.56f, 1.4f, .56f), Stone);
                    EventBlock(lit, "Flame", new Vector3(0, 1.96f, 0), new Vector3(.65f, 1.35f, .65f), Teal)
                        .transform.localRotation = Quaternion.Euler(0, 45f, 0);
                    lit.SetActive(false);
                    PrefabUtility.SaveAsPrefabAsset(relay, k_RelayPath);
                }
                finally { Object.DestroyImmediate(relay); }
            }

            if (AssetDatabase.LoadAssetAtPath<GameObject>(k_CachePath) == null)
            {
                GameObject chest = Object.Instantiate(EventSource<WorldItemPickup3D>(grotto, "Grotto cache"));
                try
                {
                    chest.name = "LongExpeditionCache";
                    SetWorldSign(chest, "CACHE");
                    chest.transform.position = Vector3.zero;
                    Set(chest.GetComponent<NpcInteraction3D>(), "interactionRadius", 2.5f);
                    Set(chest.GetComponent<WorldItemPickup3D>(), "placementId", "");
                    EventBlock(chest, "Footing", new Vector3(0, .06f, 0), new Vector3(1.85f, .12f, 1.45f), Stone);
                    EventBlock(chest, "Cloth", new Vector3(0, .14f, 0), new Vector3(1.75f, .05f, 1.35f), Red);
                    PrefabUtility.SaveAsPrefabAsset(chest, k_CachePath);
                }
                finally { Object.DestroyImmediate(chest); }
            }
            s_Logbook = Module("PilotsLog", root =>
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    Part(root, "Pedestal", new Vector3(8 * side, .7f, 0), new Vector3(1.5f, 1.4f, 1), Stone);
                    Part(root, "Open book", new Vector3(8 * side, 1.8f, 0), new Vector3(1.25f, .7f, .18f), Gold);
                    Part(root, "Spine", new Vector3(8 * side, 1.8f, 0), new Vector3(.12f, .9f, .22f), Teal);
                }
            });
            using SerializedObject supplies = new SerializedObject(
                EventSource<ConsumablePickup3D>(mock, "Ember flask supplies").GetComponent<ConsumablePickup3D>());
            s_Flask = (ConsumableDefinition)supplies.FindProperty("item").objectReferenceValue;
        }

        private static GameObject EventSource<T>(Scene scene, string name) where T : Component
            => scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true))
                .Single(item => item.name == name).gameObject;

        private static GameObject EventBlock(GameObject parent, string name, Vector3 local, Vector3 size, Material material)
        {
            GameObject part = Block(name, local, size, material, false);
            part.transform.SetParent(parent.transform, false);
            return part;
        }

        private static GameObject EventInstance(string path, Vector3 position)
        {
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(path));
            instance.transform.position = position;
            PrefabUtility.RecordPrefabInstancePropertyModifications(instance.transform);
            return instance;
        }

        private static void AddEvents(int index, string title, Vector3 entry, Vector3 first, Vector3 second,
            Vector3 cache, Vector3 exit, GameObject gate)
        {
            string id = $"long-expedition.{index:00}";
            (string a, string b, string record) = s_Incidents[index - 1];
            bool either = LongExpeditionRoute.EitherRelay(index);
            bool hasLog = index > LongExpeditionRoute.ChapterLength && either;
            FlagCondition firstUsed = new FlagCondition(FlagConditionScope.Global, id + ".first");
            FlagCondition secondUsed = new FlagCondition(FlagConditionScope.Global, id + ".second");
            FlagConditionSet open = new FlagConditionSet(either ? FlagConditionMode.Any : FlagConditionMode.All,
                firstUsed, secondUsed);
            string objective = hasLog ? "金の菱形一つで開通、二つで出口に日誌"
                : either ? "金の菱形の下でレバーを一つ引く" : "金の菱形の下でレバーを二つ引く";
            if (HasPassphrase(index)) { objective = "金一つで開門　二つで日誌を読み隊長を回避"; }
            if (HasLookout(index)) { objective = "金を二つ　赤の見張りか出口の隊長を倒す"; }
            bool duel = LongExpeditionRoute.CaptainChoice(index);
            if (duel) { objective = CaptainObjective(index); }
            else if (index == 1) { objective = "水車の左は補給、右は堰　金のレバー一つで開門"; }
            EventState("Route", entry, duel ? CaptainPassage(index) : open, 35f, $"{title}　{objective}", $"{title}　開通済み");
            string locked = $"封印中　{objective}";
            if (index > LongExpeditionRoute.ChapterLength && !either)
            {
                // 二つとも必要な区画では、見落とした分岐の位置を出口で案内する。
                LongExpeditionRoute route = LongExpeditionRoute.Get(index);
                string early = route.First < route.A ? "前半の西" : "前半の東";
                string late = route.Second < route.C ? "後半の西" : "後半の東";
                FlagCondition missingFirst = new FlagCondition(FlagConditionScope.Global, id + ".first", false);
                FlagCondition missingSecond = new FlagCondition(FlagConditionScope.Global, id + ".second", false);
                void ReturnHint(string hint, FlagCondition left, FlagCondition right)
                {
                    EventState("Return route", exit, new FlagConditionSet(FlagConditionMode.All, left, right),
                        21f, "", $"封印中　{hint}");
                }
                ReturnHint($"{early}と{late}の金の矢印へ", missingFirst, missingSecond);
                ReturnHint($"{early}の金の矢印へ　{a}", missingFirst, secondUsed);
                ReturnHint($"{late}の金の矢印へ　{b}", firstUsed, missingSecond);
                locked = "";
            }
            if (duel)
            {
                // 中庭までの通路は常時開放。出口は隊長討伐と後半のレバーのどちらでも開く。
                EventState("Seal", exit, new FlagConditionSet(FlagConditionMode.All), 0, "", "", gate);
                EventState("Court approach", exit, CaptainPassage(index), 24, objective, "出口は開いた　西の壁沿いに抜ける");
                open = new FlagConditionSet(FlagConditionMode.Any, firstUsed, secondUsed);
            }
            else { EventState("Seal", exit, open, 21f, locked, $"開通　{record}", gate); }
            AddRelay(first, id + ".first", a, open, record, b);
            AddRelay(second, id + ".second", b, open, duel ? "出口の柵が開いた　西の壁沿いに抜ける" : record, a);
            if (hasLog)
            {
                Vector3 point = exit + Vector3.back * 22;
                GameObject page = Discovery("Hidden record", point, id + ".record", 150, LongExpeditionRoute.Step);
                GameObject book = (GameObject)PrefabUtility.InstantiatePrefab(s_Logbook);
                book.transform.SetParent(page.transform, false);
                page.SetActive(false);
                FlagConditionSet both = new FlagConditionSet(FlagConditionMode.All, firstUsed, secondUsed);
                EventState("Logbook", point, both, 14f, "", PilotsLog(index), null, page);
            }

            GameObject chest = EventInstance(k_CachePath, cache);
            WorldItemPickup3D pickup = chest.GetComponent<WorldItemPickup3D>();
            Set(pickup, "placementId", id + ".cache");
            bool flask = index % 4 == 3;
            if (flask) { Set(pickup, "items.Array.data[0].consumable", s_Flask); }
            Set(pickup, "items.Array.data[0].count", index % 4 == 0 ? 3 : 2);
            string prompt = flask ? "火炎瓶の箱を開ける" : "回復薬の箱を開ける";
            if (index > LongExpeditionRoute.ChapterLength && index % 4 == 1)
            {
                Set(pickup, "items.Array.size", 2);
                Set(pickup, "items.Array.data[1].useConsumableDefinition", true);
                Set(pickup, "items.Array.data[1].consumable", s_Flask);
                Set(pickup, "items.Array.data[1].count", 1);
                prompt = "回復薬と火炎瓶の箱を開ける";
            }
            Set(chest.GetComponent<NpcInteraction3D>(), "interactionPrompt", prompt);
            Discovery("Survey", cache, id + ".survey", 100, 6);
        }

        private static GameObject Discovery(string name, Vector3 position, string id, int experience, float width)
        {
            GameObject survey = new GameObject(name);
            survey.transform.position = position;
            ExplorationExperience3D discovery = survey.AddComponent<ExplorationExperience3D>();
            Set(discovery, "rewardId", id);
            Set(discovery, "experience", experience);
            BoxCollider trigger = survey.GetComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.size = new Vector3(width, 3, 6);
            trigger.center = Vector3.up * 1.5f;
            Rigidbody body = survey.GetComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            return survey;
        }

        private static void AddRelay(Vector3 point, string flag, string action, FlagConditionSet open, string record, string other)
        {
            GameObject station = EventInstance(k_RelayPath, point);
            RaiseSignal(station);
            Lever3D lever = station.GetComponentInChildren<Lever3D>();
            GameObject lit = station.transform.Find("Lit").gameObject;
            Set(lever.GetComponent<NpcInteraction3D>(), "interactionPrompt", action);
            FlagConditionSet used = new FlagConditionSet(FlagConditionMode.All, new FlagCondition(FlagConditionScope.Global, flag));
            ExpeditionFlagState3D state = EventState("Control", point, used, 15f, action, "", lever.gameObject, lit);
            UnityEventTools.AddStringPersistentListener(lever.OnPulled, state.MarkGlobalFlag, flag);
            PrefabUtility.RecordPrefabInstancePropertyModifications(lever);
            ExpeditionFlagState3D feedback = EventState("Response", Vector3.zero, open, 15f, $"残る仕掛け　{other}", record);
            feedback.transform.SetParent(lit.transform, false);
        }

        private static ExpeditionFlagState3D EventState(string name, Vector3 position, FlagConditionSet conditions,
            float radius, string before, string after, GameObject whenUnmet = null, GameObject whenMet = null)
        {
            GameObject root = new GameObject(name);
            root.transform.position = position;
            ExpeditionFlagState3D state = root.AddComponent<ExpeditionFlagState3D>();
            using SerializedObject data = new SerializedObject(state);
            data.FindProperty("conditions").boxedValue = conditions;
            data.FindProperty("hintRadius").floatValue = radius;
            data.FindProperty("hintWhenUnmet").stringValue = before;
            data.FindProperty("hintWhenMet").stringValue = after;
            if (whenUnmet != null) { SetTarget(data.FindProperty("activeWhenUnmet"), whenUnmet); }
            if (whenMet != null) { SetTarget(data.FindProperty("activeWhenMet"), whenMet); }
            data.ApplyModifiedPropertiesWithoutUndo();
            return state;

            static void SetTarget(SerializedProperty targets, GameObject target)
            {
                targets.arraySize = 1;
                targets.GetArrayElementAtIndex(0).objectReferenceValue = target;
            }
        }

        private static void AddFinale(int index, Vector3 point)
        {
            string flag = LongExpeditionRoute.CompletionFlag(index);
            FlagConditionSet complete = new FlagConditionSet(FlagConditionMode.All,
                new FlagCondition(FlagConditionScope.Global, flag));
            void ShowFinale(GameObject effect, string guide)
            {
                effect.SetActive(false);
                EventState("Finale", point, complete, 0f, "", "", null, effect);
                FlagConditionSet ready = new FlagConditionSet(FlagConditionMode.All,
                    new FlagCondition(FlagConditionScope.MapLocal, k_SentinelFlag),
                    new FlagCondition(FlagConditionScope.Global, flag, false));
                EventState("Chapter objective", point, ready, 34f, "", guide);
            }

            if (index == LongExpeditionRoute.ChapterLength * 2)
            {
                AddRelay(point, flag, "潮灯をともす", complete,
                    "六隻が帰港した。残るは水先人トワ。北の星渡り高原へ。", "");
                GameObject lamp = new GameObject("Tide beacon");
                lamp.transform.position = point;
                GameObject lights = new GameObject("Six harbour lights");
                lights.transform.SetParent(lamp.transform, false);
                for (int side = -1; side <= 1; side += 2)
                {
                    Part(lamp, "Pier", new Vector3(side * 4.5f, 3, 0), new Vector3(.8f, 6, .9f), Stone);
                    Part(lamp, "Stripe", new Vector3(side * 4.5f, 4.5f, 0), new Vector3(.9f, 1, 1), Red);
                    for (int ship = 1; ship <= 3; ship++)
                    {
                        float x = side * (ship + .45f);
                        Part(lamp, "Hook", new Vector3(x, 5.5f, 0), new Vector3(.13f, 1, .13f), s_Brass);
                        Part(lights, "Lantern", new Vector3(x, 4.6f, 0), new Vector3(.6f, .9f, .6f), Gold);
                    }
                }
                Part(lamp, "Lintel", new Vector3(0, 6, 0), new Vector3(10.2f, .5f, 1), s_Slate);
                Part(lamp, "Lens", new Vector3(0, 3.55f, 0), new Vector3(2.1f, .35f, 1.7f), s_Brass);
                Part(lights, "Algal flame", new Vector3(0, 4.72f, 0), new Vector3(1.35f, 1.35f, .9f), Teal, 45);
                ShowFinale(lights, "灯台の下の金の菱形へ");
                return;
            }
            if (index == LongExpeditionRoute.ChapterLength * 3)
            {
                AddRelay(point, flag, "帰路の星図を映す", complete,
                    "全72区画 踏破　星の道をトワが下りてゆく。港に七つ目の灯がともった。", "");
                GameObject projector = new GameObject("Star projector");
                projector.transform.position = point;
                GameObject stars = new GameObject("Seven guiding stars");
                stars.transform.SetParent(projector.transform, false);
                Vector3 center = Vector3.up * 5.5f;
                for (int i = 0; i < 12; i++)
                {
                    float roll = i * 30f;
                    Vector3 axis = Quaternion.Euler(0, 0, roll) * Vector3.up;
                    Part(projector, "Meridian", center + axis * 2.35f, new Vector3(1.28f, .13f, .24f), s_Brass, roll);
                }
                Part(stars, "Pole star", center, new Vector3(1.1f, 1.1f, .6f), Gold, 45);
                for (int i = 0; i < 6; i++)
                {
                    Vector3 axis = Quaternion.Euler(0, 0, i * 60f) * Vector3.up;
                    Part(stars, "Star", center + axis * 1.6f, new Vector3(.45f, .45f, .3f), Teal, 45);
                }
                ShowFinale(stars, "天球の下の金の菱形へ");
                return;
            }

            AddRelay(point, flag, "暁鐘を鳴らす", complete,
                "暁鐘遠征 踏破　舟から親子が手を振る。沖に救難旗。北の潮灯諸島へ。", "");
            GameObject bell = new GameObject("Dawn bell");
            bell.transform.position = point;
            foreach (int side in new[] { -1, 1 })
            {
                EventBlock(bell, "Pillar", new Vector3(side * 2, 3, 0), new Vector3(.52f, 6, .52f), Stone);
                EventBlock(bell, "Collar", new Vector3(side * 2, 5.5f, 0), new Vector3(.72f, .2f, .72f), Gold);
            }
            EventBlock(bell, "Beam", new Vector3(0, 6, 0), new Vector3(5.6f, .55f, .65f), Red);
            EventBlock(bell, "Crown", new Vector3(0, 5.5f, 0), Vector3.one * .65f, Gold);
            EventBlock(bell, "Bell", new Vector3(0, 4.5f, 0), new Vector3(1.6f, 1.5f, 1.6f), Gold);
            EventBlock(bell, "Lip", new Vector3(0, 3.75f, 0), new Vector3(2, .25f, 2), Gold);
            EventBlock(bell, "Clapper", new Vector3(0, 3.5f, 0), Vector3.one * .5f, Stone);
            GameObject glow = new GameObject("Dawn");
            glow.transform.SetParent(bell.transform, false);
            for (int i = 0; i < 12; i++)
            {
                Quaternion angle = Quaternion.Euler(0, 0, i * 30f);
                Vector3 origin = new Vector3(0, 4.5f, 0) + angle * (Vector3.up * 3);
                EventBlock(glow, "Ray", origin, new Vector3(.16f, 1.65f, .16f), Gold).transform.localRotation = angle;
            }
            ShowFinale(glow, "鐘の下の金の菱形へ");
        }
    }
}
