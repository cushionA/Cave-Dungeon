using System;
using System.Collections.Generic;
using Sirenix.OdinInspector;
using UnityEngine;

namespace Game.Core
{

    /// <summary>
    /// 7属性別のガードカット率。
    /// </summary>
    [Serializable, InlineProperty]
    public struct GuardStats
    {
        [HorizontalGroup("Cuts", LabelWidth = 40)]
        [LabelText("斬"), Range(0f, 1f)] public float slashCut;
        [HorizontalGroup("Cuts", LabelWidth = 40)]
        [LabelText("打"), Range(0f, 1f)] public float strikeCut;
        [HorizontalGroup("Cuts", LabelWidth = 40)]
        [LabelText("突"), Range(0f, 1f)] public float pierceCut;

        [HorizontalGroup("MagicCuts", LabelWidth = 40)]
        [LabelText("炎"), Range(0f, 1f)] public float fireCut;
        [HorizontalGroup("MagicCuts", LabelWidth = 40)]
        [LabelText("雷"), Range(0f, 1f)] public float thunderCut;
        [HorizontalGroup("MagicCuts", LabelWidth = 40)]
        [LabelText("聖"), Range(0f, 1f)] public float lightCut;
        [HorizontalGroup("MagicCuts", LabelWidth = 40)]
        [LabelText("闇"), Range(0f, 1f)] public float darkCut;

        [LabelText("受け値"), Range(0f, 1f)]
        [Tooltip("通常ガードのスタミナ消費、またはMPバリアの消費を軽減する割合。0.7で70%軽減。")]
        public float guardStrength;
        [Tooltip("通常・ジャストガード成功時に、耐性適用後の状態異常の蓄積を軽減する。")]
        [Range(0f, 1f)] public float statusCut;
        [EnumToggleButtons] public GuardDirection guardDirection;
        [LabelText("3D水平ガード角"), Range(0f, 360f)]
        [Tooltip("前方／後方を中心にした水平全角。0は従来の半周。Bothは全周。")]
        public float horizontalGuardAngle3D;
        [LabelText("ジャストガード発生待ち（秒）"), MinValue(0)]
        [Tooltip("通常ガードは即時。ジャストガード成功から2秒未満の次の構えでは、この待ち時間を省く。")]
        public float justGuardStartTime;
        [LabelText("ジャストガード持続（秒）"), MinValue(0)]
        [Tooltip("発生してからの受付時間。0なら共通の0.1秒。")]
        public float justGuardDuration;
    }
}
