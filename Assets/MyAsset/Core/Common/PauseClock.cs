namespace Game.Core
{
    /// <summary>
    /// ポーズで止める前の時間の速さを覚え、再開するときに戻す値を決める。
    /// 時間がすでに止まっている（ほかの画面が止めている）ときはポーズしない。
    /// </summary>
    public struct PauseClock
    {
        private float _resumeScale;

        public bool IsPaused { get; private set; }

        /// <summary>ポーズを始められれば true。そのとき時間の速さを 0 にする。</summary>
        public bool TryPause(float currentScale)
        {
            if (IsPaused || !(currentScale > 0f)) { return false; }
            IsPaused = true;
            _resumeScale = currentScale;
            return true;
        }

        /// <summary>
        /// ポーズを終えたあとの時間の速さ。ポーズ中にほかの処理が時間を動かしていたら、その値を優先する。
        /// </summary>
        public float Resume(float currentScale)
        {
            if (!IsPaused) { return currentScale; }
            IsPaused = false;
            return currentScale == 0f ? _resumeScale : currentScale;
        }
    }
}
