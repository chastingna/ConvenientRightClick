namespace ConvenientRightClick.Core;

/// <summary>轮盘的瞬时视觉状态：当前选中的扇区与每个扇区的动画进度。</summary>
public sealed class WheelVisualState
{
    private double[] _grow = Array.Empty<double>();
    private double[] _alpha = Array.Empty<double>();
    private bool _initialized;

    /// <summary>当前鼠标指向的扇区索引，-1 表示无选中。</summary>
    public int SelectedIndex { get; private set; } = -1;

    /// <summary>当前指向的二级扇区索引，-1 表示没落在二级扇面里。</summary>
    public int SelectedSubIndex { get; private set; } = -1;

    /// <summary>二级扇区的选中动画进度（与一级同样缓动，避免二级高亮突变）。</summary>
    private double[] _subGrow = Array.Empty<double>();
    private double[] _subAlpha = Array.Empty<double>();

    /// <summary>轮盘整体淡入进度，0 为完全不可见，1 为完全显示。</summary>
    public double RevealProgress { get; private set; }

    /// <summary>取得指定二级扇区当前的半径扩大比例。</summary>
    public double GetSubGrow(int index)                                         // 读取二级扇区扩大比例 //
        => index >= 0 && index < _subGrow.Length ? _subGrow[index] : 0;

    /// <summary>取得指定二级扇区当前的选中混合比例。</summary>
    public double GetSubAlpha(int index)                                        // 读取二级选中混合比例 //
        => index >= 0 && index < _subAlpha.Length ? _subAlpha[index] : 0;

    /// <summary>取得指定扇区当前的半径扩大比例。</summary>
    public double GetGrow(int index)                                           // 读取扇区当前扩大比例 //
        => index >= 0 && index < _grow.Length ? _grow[index] : 0;

    /// <summary>取得指定扇区当前的**选中混合比例**：0 = 完全未选中，1 = 完全选中。
    ///
    /// 注意语义（2026-09 变更）：这里不再是「不透明度系数」。
    /// 配色器拿到它之后，在「扇区不透明度」与「选中不透明度」两个**绝对值**之间插值，
    /// 因此选中扇区的不透明度不会被扇区不透明度缩放（这是需求的硬要求）。</summary>
    public double GetAlpha(int index)                                          // 读取扇区当前选中混合比例 //
        => index >= 0 && index < _alpha.Length ? _alpha[index] : 0;

    /// <summary>指定当前选中的扇区。换父扇区时把二级选中与二级动画一并清零 ——
    /// 否则上一个父扇区选中的第 2 项会在新父扇区展开时亮一瞬。</summary>
    public void SetSelected(int index)                                         // 更新当前选中扇区 //
    {
        if (SelectedIndex != index)
        {
            SelectedSubIndex = -1;
            Array.Clear(_subGrow);
            Array.Clear(_subAlpha);
        }
        SelectedIndex = index;
    }

    /// <summary>指定当前选中的二级扇区。</summary>
    public void SetSelectedSub(int index)                                       // 更新当前选中二级扇区 //
        => SelectedSubIndex = index;

    /// <summary>唤出时淡入的起始进度（0~1）。由调用方设置，默认 0.82。
    ///
    /// ── 为什么起点不能是 0（实测结论，勿改回 0）────────────────────────────────
    /// 现象：每次右键拖动唤出轮盘，都会「先完整出现 → 空一帧(约100ms) → 再出现」。
    ///
    /// 定位过程（逐帧录屏 + 逐帧渲染状态记录，两者交叉比对）：
    ///   · 录屏证明窗口位置与背景都没变，只是轮盘内容消失了几帧；
    ///   · 逐帧渲染记录显示 RevealProgress/可见性/尺寸全部连续，没有中断；
    ///   · 关键时序：窗口显示后的**第 1、2 帧 RevealProgress 仍是 0.000**。
    /// 也就是说窗口已经在屏幕上，但轮盘还是全透明 —— 屏幕上露出的是桌面背景。
    /// 对深色轮盘 + 亮色桌面，这一两帧与前后形成强烈反差，观感就是「闪一下」。
    ///
    /// 验证：让 RevealProgress 从第一帧就是 1.0，闪烁**完全消失**（但淡入也没了）。
    ///
    /// 结论：只要**首帧不透明**（屏幕上始终有轮盘），就不存在闪烁；
    /// 起始进度不需要取到 1.0 —— 取 0.82 既消除空帧，又保留由弱到强的淡入观感。
    /// 所以默认值取 0.82 而非 0 或 1。若将来改动几何/尺寸导致闪烁回归，
    /// 先把本值临时设为 1.0 做对照，确认是首帧透明度问题后再下调。</summary>
    public double RevealStartProgress { get; set; } = 0.82;

    /// <summary>把轮盘重新装配为 N 个扇区。appear=true 时表示这是**新一次唤出**，
    /// 除了按 RevealStartProgress 设定起始进度，还会把选中态动画清零。</summary>
    public void Reset(int segmentCount, bool appear)                           // 重建扇区动画数组 //
    {
        if (_grow.Length != segmentCount)
        {
            _grow = new double[segmentCount];
            _alpha = new double[segmentCount];   // 默认 0 = 未选中
        }
        if (appear)
        {
            // 不能用 0：那会让窗口显示后的头几帧完全透明，形成「闪烁」。
            RevealProgress = Math.Clamp(RevealStartProgress, 0, 1);
            _initialized = true;

            // 新一次唤出必须丢弃上一次的选中动画残留：
            // 否则上个手势选中的扇区会以「仍处于选中过渡中」的状态出现在新一次唤出里。
            Array.Clear(_grow);
            Array.Clear(_alpha);
            Array.Clear(_subGrow);
            Array.Clear(_subAlpha);
            SelectedSubIndex = -1;
        }
        else if (!_initialized)
        {
            RevealProgress = 1;
            _initialized = true;
        }
    }

    /// <summary>立即把轮盘置为完全显示状态，用于预览这类无需淡入的场景。</summary>
    public void SetRevealedImmediately()                                       // 立即完成淡入 //
    {
        RevealProgress = 1;
        _initialized = true;
    }

    /// <summary>直接设定淡入进度。
    ///
    /// 供「先画好再显示，然后才开始淡入」这一流程使用：窗口显示前先按 1.0 绘制一次，
    /// 把分层窗口的合成表面填满（避免显示时露出空表面），显示之后再归 0 交给动画。
    /// 与 Reset 的区别：Reset 会重建扇区数组并受 RevealStartProgress 影响，
    /// 这里只改进度值，不动其它状态。</summary>
    public void SetRevealProgressRaw(double progress)                          // 直接设定淡入进度 //
    {
        RevealProgress = Math.Clamp(progress, 0, 1);
        _initialized = true;
    }

    /// <summary>按时间推进动画，dtMs 为本次间隔毫秒数。</summary>
    public void Advance(WheelConfig config, double dtMs)                       // 推进选中与淡入动画 //
    {
        int n = config.Segments.Count;
        if (_grow.Length != n) Reset(n, false);

        // 单帧时间上限：首帧、系统卡顿或断点续跑时 dt 可能远大于一帧（实测遭遇 140ms），
        // 不做限制会让淡入一次跳过一半以上，看起来就是「没有淡入、直接弹出」。
        // 60ms 足够覆盖正常掉帧，又能保证动画始终是渐进的。
        double dt = Math.Clamp(dtMs, 1, 60);

        double fade = Math.Max(1, config.Style.FadeInMs);
        double revealStep = dt / fade;
        if (RevealProgress < 1)
        {
            RevealProgress = Math.Min(1, RevealProgress + revealStep);
        }

        double trans = config.Style.SelectTransitionMs;
        double k = trans <= 1 ? 1.0 : Math.Min(1.0, dt / trans);
        // ease-out 缓动，避免选中态生硬跳变。
        double eased = 1 - Math.Pow(1 - k, 3);

        for (int i = 0; i < n; i++)
        {
            bool isSelected = i == SelectedIndex;
            double targetGrow = isSelected ? config.Style.SelectGrowRatio : 0;
            // 混合比例：选中 → 1，未选中 → 0。
            // 具体取哪个不透明度由配色器决定（扇区不透明度 / 选中不透明度）。
            double targetAlpha = isSelected ? 1.0 : 0.0;

            _grow[i] += (targetGrow - _grow[i]) * eased;
            _alpha[i] += (targetAlpha - _alpha[i]) * eased;
            if (Math.Abs(targetGrow - _grow[i]) < 0.0005) _grow[i] = targetGrow;
            if (Math.Abs(targetAlpha - _alpha[i]) < 0.0005) _alpha[i] = targetAlpha;
        }

        AdvanceSub(config, eased);
    }

    /// <summary>推进二级扇区的选中动画。二级数量随父扇区而定，父扇区变了就重建数组。</summary>
    private void AdvanceSub(WheelConfig config, double eased)                   // 推进二级选中动画 //
    {
        int count = SubCountOf(config, SelectedIndex);
        if (_subGrow.Length != count)
        {
            _subGrow = new double[count];
            _subAlpha = new double[count];
        }

        for (int i = 0; i < count; i++)
        {
            bool isSelected = i == SelectedSubIndex;
            double targetGrow = isSelected ? config.Style.SelectGrowRatio : 0;
            double targetAlpha = isSelected ? 1.0 : 0.0;

            _subGrow[i] += (targetGrow - _subGrow[i]) * eased;
            _subAlpha[i] += (targetAlpha - _subAlpha[i]) * eased;
            if (Math.Abs(targetGrow - _subGrow[i]) < 0.0005) _subGrow[i] = targetGrow;
            if (Math.Abs(targetAlpha - _subAlpha[i]) < 0.0005) _subAlpha[i] = targetAlpha;
        }
    }

    /// <summary>取某个一级扇区的二级扇区数量；不是二级目录时为 0。</summary>
    private static int SubCountOf(WheelConfig config, int index)                // 取二级扇区数量 //
    {
        if (index < 0 || index >= config.Segments.Count) return 0;
        var segment = config.Segments[index];
        if (segment.Action.Kind != ActionKind.SubMenu) return 0;
        return segment.SubMenu?.Count ?? 0;
    }

    /// <summary>把全部扇区动画立即收敛到当前选中态，用于静态预览抓帧。</summary>
    public void SnapToTarget(WheelConfig config)                               // 立即收敛到目标动画状态 //
    {
        int n = config.Segments.Count;
        if (_grow.Length != n) Reset(n, false);
        RevealProgress = 1;
        for (int i = 0; i < n; i++)
        {
            bool isSelected = i == SelectedIndex;
            _grow[i] = isSelected ? config.Style.SelectGrowRatio : 0;
            _alpha[i] = isSelected ? 1.0 : 0.0;
        }

        int count = SubCountOf(config, SelectedIndex);
        _subGrow = new double[count];
        _subAlpha = new double[count];
        for (int i = 0; i < count; i++)
        {
            bool isSelected = i == SelectedSubIndex;
            _subGrow[i] = isSelected ? config.Style.SelectGrowRatio : 0;
            _subAlpha[i] = isSelected ? 1.0 : 0.0;
        }
    }
}
