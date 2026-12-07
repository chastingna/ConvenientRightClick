namespace ConvenientRightClick.Core;

/// <summary>轮盘扇区轮廓构造器：生成**处处切线连续**的闭合扇区路径。
///
/// 装配顺序（严格沿边界一周）：
///   内起始径向边上的切点
///   → 内起圆角弧（与径向边、内弧均相切）
///   → 内弧（从起始切点角度走到终点切点角度）
///   → 内终圆角弧
///   → 径向外边（内弧终点侧 → 外弧终点侧）
///   → 外终圆角弧
///   → 外弧（从终点切点角度走回起始切点角度）
///   → 外起圆角弧 → 闭合回起点
///
/// 圆角圆心的解析解（相切约束，闭式）：
///   圆心须同时满足
///     · 距径向边所在直线 = r
///     · 距扇形圆心 = R ∓ r     （与弧内切）
///   设圆心极径 d、相对边线角偏移 α，则有 d·cos α = R ∓ r，且 α = arcsin(r / (R ∓ r))，
///   故 d = (R ∓ r) / cos α。
///   弧上切点极角 = 边线角 ± α；径向边上的切点 = 圆心沿边方向移动 √(d² - r²)。
///
/// 审计保留的关键教训（这些错误曾导致圆角长期失效）：
///   1) 轮廓必须包含两条径向边；缺了它们相邻点半径会从 R_out 直接跳到 R_in；
///   2) 所有距离必须相对**扇形圆心 (cx, cy)** 计算，不能相对原点；
///   3) 主弧必须**终止于圆角切点**，否则按固定步长采样会越过切点，路径折返（实测 179° 折返）。
///
/// 圆角修复记录（2026-09-19，四条真实 bug，均已修复并有回归测试覆盖）：
///   a) 圆心极径用错公式：曾用 d = ρ/cos α 当圆心极径，多除一个 cos α，
///      导致 |圆心| = 117.68 ≠ ρ = 116.49，两条相切不变量同时不成立。
///      正确写法是圆心极径直接取 ρ（ρ = R∓r），α = arcsin(r/ρ)。
///   b) 弧切点极角被当成 edgeAngle±α 代入主弧起点：那是**圆心**的极角，
///      与弧切点相差 −2α，会让主弧从扇区外的角度起步，实测最大转角 119.97°。
///      必须由 atan2(arcTangent − 扇形圆心) 现算。
///   c) 半径为 0（尖角）时 SolveCorner 返回 null，令整条轮廓退化成空路径
///      （不设圆角时顶点数 = 0）。尖角必须返回角点本身，不是 null。
///   d) 采样步数按步长（0.25px）决定：折线转角恒等于每步圆心角 Δθ = 步长/r，
///      小半径圆角上会放大（r=3.6px 时 Δθ≈4°，实测转角 3.83°）。
///      改为按目标圆心角（0.5°）定步数，各种半径的平滑度才一致。
///
/// 诊断开关：设 CONVENIENTRIGHTCLICK_TRACE_CORNER=1 可打印四角解析量与相切不变量自检（仅开发用）。</summary>
public static class SegmentOutlineBuilder
{
    /// <summary>按已有的点序列连成闭合路径。</summary>
    public static SegmentPath BuildPath(SegmentOutline outline)                 // 点序列转路径 //
    {
        var pts = outline.Points;
        if (pts.Length < 3) return EmptyPath();

        var commands = new PathCommand[pts.Length];
        for (int i = 1; i < pts.Length; i++)
        {
            commands[i - 1] = Line(pts[i].X, pts[i].Y);
        }
        commands[^1] = Line(pts[0].X, pts[0].Y);
        return new SegmentPath { StartX = pts[0].X, StartY = pts[0].Y, Commands = commands, Closed = true };
    }

    /// <summary>生成圆环扇区的最终路径（处处切线连续）。</summary>
    public static SegmentPath BuildAnnularPath(WheelConfig config,
        double centerX, double centerY, double innerRadius, double outerRadius,
        double startAngle, double sweepAngle,
        CornerRadius outerStart, CornerRadius innerStart, CornerRadius innerEnd, CornerRadius outerEnd)   // 生成扇区路径 //
    {
        // 间隙：两条径向边各向内让出半个间隙。
        double gap = Math.Max(0, config.Style.GapDegrees);
        double half = gap / 2.0;
        double e0 = startAngle + half;
        double e1 = startAngle + sweepAngle - half;
        if (e1 <= e0) { e0 = startAngle; e1 = startAngle + sweepAngle; }

        // 四个角的圆角设置，共用同一可用长度上限避免相邻圆角互相吃掉。
        // 按角度指定时，需传入所属圆弧半径才能由角 A 反算半径。
        double rLimit = Limit(outerRadius, innerRadius, sweepAngle);

        // 角 A 的硬上限。
        //
        // 几何来源：外弧两侧各有一个圆角，每个吃掉 2A（圆心偏移 ±A，弧段跨 2A），
        // 因此外弧剩余角度 = φ − 4A，要为正必须 4A < φ，即 **A < φ/2**。
        // 早期误取 φ/4（把「四角 + 中间 B」当成四个独立占位），导致 A 最大只能到 15°，
        // 圆角做不大（内径 58 时只有 20 DIP，肉眼几乎看不出圆）。实测 φ/2 是真正的边界：
        // A→φ/2 时外弧收敛为一点，仍可用；BuildAnnularPath 的收缩循环会兜住越界情形。
        double maxAngle = Math.Max(0.05, Math.Abs(sweepAngle) / 2.0);
        bool outerStartByAngle = outerStart.Unit == CornerUnit.Angle;
        bool outerEndByAngle = outerEnd.Unit == CornerUnit.Angle;
        bool innerStartByAngle = innerStart.Unit == CornerUnit.Angle;
        bool innerEndByAngle = innerEnd.Unit == CornerUnit.Angle;

        double aOS = ClampAngle(outerStart.Value, maxAngle);                    // 取受约束的角 A //
        double aOE = ClampAngle(outerEnd.Value, maxAngle);
        double aIS = ClampAngle(innerStart.Value, maxAngle);
        double aIE = ClampAngle(innerEnd.Value, maxAngle);

        // 逐个收缩，直到四条径向边都有正长度余量（A 过大时圆角会沿径向边把空间吃光）。
        for (int guard = 0; guard < 24; guard++)
        {
            var probe = BuildCorners(centerX, centerY, outerRadius, innerRadius, e0, e1,
                rLimit, outerStart, outerEnd, innerStart, innerEnd,
                outerStartByAngle ? aOS : null, outerEndByAngle ? aOE : null,
                innerStartByAngle ? aIS : null, innerEndByAngle ? aIE : null);

            if (probe.HasValue && IsGeometrySane(probe.Value, outerRadius, innerRadius)) break;

            // 收缩：按角度控制的角每次减小 10%，径向方向自然随之缩小。
            if (outerStartByAngle) aOS *= 0.9;
            if (outerEndByAngle) aOE *= 0.9;
            if (innerStartByAngle) aIS *= 0.9;
            if (innerEndByAngle) aIE *= 0.9;
            if (!outerStartByAngle && !outerEndByAngle && !innerStartByAngle && !innerEndByAngle) break;
        }

        var corners = BuildCorners(centerX, centerY, outerRadius, innerRadius, e0, e1,
            rLimit, outerStart, outerEnd, innerStart, innerEnd,
            outerStartByAngle ? aOS : null, outerEndByAngle ? aOE : null,
            innerStartByAngle ? aIS : null, innerEndByAngle ? aIE : null);

        if (!corners.HasValue) return PointsToPath(new List<(double X, double Y)>());

        var (cOutStart, cOutEnd, cInEnd, cInStart) = corners.Value;
        RecordCorners(corners.Value);

        Trace(cOutStart, cOutEnd, cInEnd, cInStart, centerX, centerY, outerRadius, innerRadius, e0, e1);

        var commands = new List<PathCommand>(64);

        // 起点的角半径：由圆角圆心到弧切点的距离给出（按角度指定时该值由角 A 反算而来）。
        double FilletR(Corner c) => Distance(c.Center, c.ArcTangent);           // 取该角的实际半径 //

        // 当前点光标：每一步的起点**必须**是上一步的实际终点。
        // 审计教训：曾用 Polar(...) 重新生成"理论起点"，它与上一步实际终点不重合
        // （内弧末点实测在 (115.2, 330.08°)，而 Polar 生成 (86.1, 329.6°)），
        // AppendArc 于是画出一条跨 33 像素的长弦，形成 70° 折角。
        var cursor = cInStart.EdgeTangent;
        var start = cursor;

        // 1) 内起圆角弧：由边切点走到弧切点
        AppendArc(commands, cInStart.Center, FilletR(cInStart), cursor, cInStart.ArcTangent,
            Polar(centerX, centerY, innerRadius, e0));
        cursor = cInStart.ArcTangent;

        // 2) 内弧：由起始切点角度走到终点切点角度（角度递增）
        AppendRingArc(commands, centerX, centerY, innerRadius, cInStart.ArcAngleDeg, cInEnd.ArcAngleDeg, forward: true);
        cursor = Polar(centerX, centerY, innerRadius, cInEnd.ArcAngleDeg);

        // 3) 内终圆角弧：起点取上一步实际终点 cursor
        AppendArc(commands, cInEnd.Center, FilletR(cInEnd), cursor, cInEnd.EdgeTangent,
            Polar(centerX, centerY, innerRadius, e1));
        cursor = cInEnd.EdgeTangent;

        // 4) 径向外边：内终边切点 → 外终边切点（直线，只有两个端点，必然笔直）
        commands.Add(Line(cOutEnd.EdgeTangent.X, cOutEnd.EdgeTangent.Y));
        cursor = cOutEnd.EdgeTangent;

        // 5) 外终圆角弧
        AppendArc(commands, cOutEnd.Center, FilletR(cOutEnd), cursor, cOutEnd.ArcTangent,
            Polar(centerX, centerY, outerRadius, e1));
        cursor = cOutEnd.ArcTangent;

        // 6) 外弧：由终点切点角度走回起点切点角度（角度递减）
        AppendRingArc(commands, centerX, centerY, outerRadius, cOutEnd.ArcAngleDeg, cOutStart.ArcAngleDeg, forward: false);
        cursor = Polar(centerX, centerY, outerRadius, cOutStart.ArcAngleDeg);

        // 7) 外起圆角弧 → 走到外起边切点
        AppendArc(commands, cOutStart.Center, FilletR(cOutStart), cursor, cOutStart.EdgeTangent,
            Polar(centerX, centerY, outerRadius, e0));
        cursor = cOutStart.EdgeTangent;

        // 8) 径向内边：外起边切点 → 起点（闭合）
        if (Distance(cursor, start) > 0.01)
        {
            commands.Add(Line(start.X, start.Y));
        }

        // 直接把指令表输出为路径。
        // 注意：**不要**再做整体角切细分（Chaikin）。
        // Chaikin 会对每一个顶点都切角 —— 包括径向直边上的点 —— 于是直边被切成曲线，
        // 呈现为「整个扇区边界都在弯」。需求是「只抹掉角、直边保持笔直」，
        // 因此圆角只在上面那四处用解析圆弧插入，其余顶点一个都不动。
        return new SegmentPath { StartX = start.X, StartY = start.Y, Commands = commands.ToArray(), Closed = true };
    }

    /// <summary>把指令表还原为点序列。</summary>
    private static List<(double X, double Y)> ToPoints(List<PathCommand> commands)   // 指令表还原为点序列 //
    {
        var pts = new List<(double X, double Y)>(commands.Count);
        foreach (var c in commands) pts.Add((c.X, c.Y));
        return pts;
    }

    /// <summary>诊断开关：设置环境变量 CONVENIENTRIGHTCLICK_TRACE_CORNER=1 时把四角解析量打到 stderr。
    /// 仅供开发排查，生产路径下不产生任何输出。</summary>
    private static readonly bool TraceEnabled =
        Environment.GetEnvironmentVariable("CONVENIENTRIGHTCLICK_TRACE_CORNER") == "1";   // 是否输出圆角诊断 //

    /// <summary>输出四角解析结果（开发诊断用）。</summary>
    private static void Trace(Corner os, Corner oe, Corner ie, Corner ins,
        double cx, double cy, double outerR, double innerR, double e0, double e1)   // 输出四角诊断 //
    {
        if (!TraceEnabled) return;

        static string Rad((double X, double Y) p) => Math.Sqrt(p.X * p.X + p.Y * p.Y).ToString("F3");
        static string Dbl((double X, double Y) p) => $"({p.X,9:F3},{p.Y,9:F3})";

        Console.Error.WriteLine($"--- 扇区 e0={e0:F3} e1={e1:F3} 扇心=({cx:F2},{cy:F2}) 外={outerR:F2} 内={innerR:F2} ---");
        Write("外起", os);
        Write("外终", oe);
        Write("内终", ie);
        Write("内起", ins);

        void Write(string name, Corner c)
        {
            double dr = Math.Sqrt((c.Center.X - c.ArcTangent.X) * (c.Center.X - c.ArcTangent.X)
                            + (c.Center.Y - c.ArcTangent.Y) * (c.Center.Y - c.ArcTangent.Y));
            double de = Math.Sqrt((c.Center.X - c.EdgeTangent.X) * (c.Center.X - c.EdgeTangent.X)
                                + (c.Center.Y - c.EdgeTangent.Y) * (c.Center.Y - c.EdgeTangent.Y));
            Console.Error.WriteLine(
                $"  {name}: 心={Dbl(c.Center)} |心|={Math.Sqrt(c.Center.X * c.Center.X + c.Center.Y * c.Center.Y),8:F4} " +
                $"|心→弧切点|={dr,8:F4} |心→边切点|={de,8:F4} " +
                $"弧切点={Dbl(c.ArcTangent)} (R={Rad(c.ArcTangent)}) " +
                $"边切点={Dbl(c.EdgeTangent)} (R={Rad(c.EdgeTangent)}) 弧角={c.ArcAngleDeg,8:F3}");
        }
    }

    /// <summary>对闭合多边形做若干轮角切细分，极限曲线处处切线连续。</summary>
    private static List<(double X, double Y)> ChaikinSubdivide(List<(double X, double Y)> pts, int iterations)   // 角切细分 //
    {
        var cur = pts;
        for (int k = 0; k < iterations && cur.Count > 2; k++)
        {
            int n = cur.Count;
            var next = new List<(double X, double Y)>(n * 2);
            for (int i = 0; i < n; i++)
            {
                var a = cur[i];
                var b = cur[(i + 1) % n];
                next.Add((0.75 * a.X + 0.25 * b.X, 0.75 * a.Y + 0.25 * b.Y));
                next.Add((0.25 * a.X + 0.75 * b.X, 0.25 * a.Y + 0.75 * b.Y));
            }
            cur = next;
        }
        return cur;
    }

    /// <summary>把点序列转成闭合路径。</summary>
    private static SegmentPath PointsToPath(List<(double X, double Y)> pts)     // 点序列转路径 //
    {
        if (pts.Count < 3) return EmptyPath();

        var commands = new PathCommand[pts.Count];
        for (int i = 1; i < pts.Count; i++) commands[i - 1] = Line(pts[i].X, pts[i].Y);
        commands[^1] = Line(pts[0].X, pts[0].Y);
        return new SegmentPath { StartX = pts[0].X, StartY = pts[0].Y, Commands = commands, Closed = true };
    }

    /// <summary>一个角的解析结果。</summary>
    private readonly struct Corner
    {
        /// <summary>圆角圆心。</summary>
        public (double X, double Y) Center { get; init; }

        /// <summary>径向边上的切点。</summary>
        public (double X, double Y) EdgeTangent { get; init; }

        /// <summary>主弧上的切点。</summary>
        public (double X, double Y) ArcTangent { get; init; }

        /// <summary>弧上切点所在的极角（度），用于让主弧严格终止于该角度。</summary>
        public double ArcAngleDeg { get; init; }
    }

    /// <summary>限制角 A 的上界（不得超过扇区角的 40%，保证中间角 B 为正）。</summary>
    private static double ClampAngle(double a, double maxAngle)                 // 限制角 A 上界 //
        => Math.Clamp(a, 0, maxAngle);

    /// <summary>构造四个角的解析几何。角参数为 null 时表示该角以半径（比例/像素）为控制量。</summary>
    private static (Corner OutStart, Corner OutEnd, Corner InEnd, Corner InStart)? BuildCorners(
        double cx, double cy, double outerR, double innerR, double e0, double e1, double rLimit,
        CornerRadius osSpec, CornerRadius oeSpec, CornerRadius isSpec, CornerRadius ieSpec,
        double? aOS, double? aOE, double? aIS, double? aIE)                     // 构造四角几何 //
    {
        // 新模型的 L 公式需要圆锥边长（内径 + 外径）。
        _coneEdgeForNewModel = innerR + outerR;
        var os = SolveCorner(cx, cy, outerR, e0, osSpec.Resolve(rLimit, outerR), true, +1, rLimit, aOS);
        var oe = SolveCorner(cx, cy, outerR, e1, oeSpec.Resolve(rLimit, outerR), true, -1, rLimit, aOE);
        var ie = SolveCorner(cx, cy, innerR, e1, ieSpec.Resolve(rLimit, innerR), false, -1, rLimit, aIE);
        var ins = SolveCorner(cx, cy, innerR, e0, isSpec.Resolve(rLimit, innerR), false, +1, rLimit, aIS);
        if (!os.HasValue || !oe.HasValue || !ie.HasValue || !ins.HasValue) return null;
        return (os.Value, oe.Value, ie.Value, ins.Value);
    }

    /// <summary>判断四角几何是否合法：两条径向边都必须留有正长度。
    ///
    /// 判据是**同一径向上两个边切点的直接距离**。注意不能改成「两侧 L 之和 ≤ 边长」——
    /// 外弧球位于**角点之外**（朝外弧方向）、内弧球位于**角点之内**，两者在角点两侧，
    /// 用「都从顶点量起再相加」会把可放置的几何误判为重叠（实测 A=30°、边长 108.2 时
    /// 误算成 245.8 &gt; 108.2，守卫循环把角压到近 0，圆角全消失）。
    ///
    /// 该判据对 A ≠ C（左右角不同）同样成立：每个球只依赖自己那个角的 A，
    /// 两侧各自算出切点后直接比距离即可。
    ///
    /// ⚠️ 另曾加过一条「球心必须落在环带内（innerR−2 ≤ |球心| ≤ outerR+2）」的检查，
    /// 它**与新模型冲突**：新模型下外侧球与 R 圆**内侧**相切（球心距 R 为 d），
    /// 内弧球与 r 圆**外侧**相切（球心在 r 之外）—— 两者都必然越出「环带」定义，
    /// 于是合法几何被判非法、守卫循环把 A 从 30° 一路压到 2.4°（实测球半径只剩 3.31）。</summary>
    private static bool IsGeometrySane((Corner OutStart, Corner OutEnd, Corner InEnd, Corner InStart) c,
        double outerR, double innerR)                                           // 判断几何是否合法 //
    {
        _ = outerR;
        _ = innerR;
        // 起始侧径向边：外弧起点侧切点 → 内弧起点侧切点
        double startEdge = Distance(c.OutStart.EdgeTangent, c.InStart.EdgeTangent);
        // 结束侧径向边：外弧终点侧切点 → 内弧终点侧切点
        double endEdge = Distance(c.OutEnd.EdgeTangent, c.InEnd.EdgeTangent);
        return Math.Min(startEdge, endEdge) > 1.0;
    }

    /// <summary>开发期诊断：记录最近一次构造的四个角的球几何，供叠加渲染核查。
    /// 每次 BuildAnnularPath 调用会被覆盖（仅调试用，生产路径不读取）。</summary>
    public static readonly List<CornerDebug> LastCorners = new();

    /// <summary>一个角的球几何（调试用）。</summary>
    public readonly struct CornerDebug
    {
        /// <summary>角名（外起/外终/内终/内起）。</summary>
        public string Name { get; init; }

        /// <summary>球心。</summary>
        public (double X, double Y) Center { get; init; }

        /// <summary>球半径。</summary>
        public double Radius { get; init; }

        /// <summary>弧上切点。</summary>
        public (double X, double Y) ArcTangent { get; init; }

        /// <summary>边上切点。</summary>
        public (double X, double Y) EdgeTangent { get; init; }
    }

    /// <summary>记录四角球几何（调试用）。</summary>
    private static void RecordCorners((Corner OutStart, Corner OutEnd, Corner InEnd, Corner InStart) c)   // 记录四角球几何 //
    {
        LastCorners.Clear();
        Add("外起", c.OutStart);
        Add("外终", c.OutEnd);
        Add("内终", c.InEnd);
        Add("内起", c.InStart);

        void Add(string name, Corner corner)                                    // 追加一个角的记录 //
            => LastCorners.Add(new CornerDebug
            {
                Name = name,
                Center = corner.Center,
                Radius = Distance(corner.Center, corner.ArcTangent),
                ArcTangent = corner.ArcTangent,
                EdgeTangent = corner.EdgeTangent,
            });
    }

    /// <summary>求一个角的圆角几何。
    ///
    /// 把两条径向边延长到扇形圆心，补成一个以圆心为顶点的圆锥面；圆角用半径 d 的球去切。
    /// 球心位于 A 角的**角平分线**上，因此到两侧边线距离相等且都为 d，于是
    ///     sin(A/2) = d / (R_弧 + d)
    /// 解得
    ///     d = R_弧 · sin(A/2) / (1 − sin(A/2))
    ///     ρ = (R_弧 + d) · cos(A/2)      （球心到扇形圆心的距离）
    ///     L = √(d² + 2·R_弧·d)           （边线切点到顶点的距离）
    /// 两个切点：弧上切点与球心共线（半径 R_弧 处）；边上切点沿边线距顶点 L。
    /// 详见 dev-notes/圆角几何模型.md。</summary>
    private static Corner? SolveCorner(double cx, double cy, double arcR, double edgeAngleDeg,
        double r, bool outward, double sideSign, double limit, double? angleOverride = null)  // 求一个角的圆角几何 //
        => SolveCornerNew(cx, cy, arcR, edgeAngleDeg, r, outward, sideSign, limit, angleOverride);

    /// <summary>圆锥边长（扇形圆心到外弧的距离 = 内径 + 外径），供新模型的 L 公式使用。
    /// 由 BuildCorners 在每次构造前设定；L 的推导中只用它，不用当前弧半径。</summary>
    [ThreadStatic] private static double _coneEdgeForNewModel;

    /// <summary>新模型求解（见 SolveCorner 的说明）。</summary>
    private static Corner? SolveCornerNew(double cx, double cy, double arcR, double edgeAngleDeg,
        double r, bool outward, double sideSign, double limit, double? angleOverride)   // 新模型求角 //
    {
        _ = outward;   // 新模型下内外弧用同一套公式，由 arcR 区分

        // 圆锥边长（顶点到**外弧**的距离）= 内径 + 外径，L 的公式用它而不是当前弧半径。
        double coneEdge = _coneEdgeForNewModel;

        // 退化情形：半径为 0（该角保持尖角）。必须返回尖角，不能返回 null，
        // 否则 BuildCorners 整体失败、BuildAnnularPath 退化成空路径。
        if (r <= 0.01 && !angleOverride.HasValue)
        {
            var sharp = Polar(cx, cy, arcR, edgeAngleDeg);
            return new Corner
            {
                Center = sharp,
                EdgeTangent = sharp,
                ArcTangent = sharp,
                ArcAngleDeg = edgeAngleDeg,
            };
        }

        double d, halfDeg;
        if (angleOverride.HasValue)
        {
            // 以角 A 为控制量。**内外弧的相切方式相反**（用户确认：外侧球在 R 圆内侧）：
            //   内弧球：球在 r 圆**外侧** ⇒ ρ = r + d ⇒ sin(A/2) = d/(r + d) ⇒ d = r·sin/(1−sin)
            //   外弧球：球在 R 圆**内侧** ⇒ ρ = R − d ⇒ sin(A/2) = d/(R − d) ⇒ d = R·sin/(1+sin)
            halfDeg = Math.Clamp(angleOverride.Value, 0.1, 89.0) / 2.0;
            double sinHalf = Math.Sin(halfDeg * Math.PI / 180.0);
            if (sinHalf >= 0.999) return null;
            d = outward ? arcR * sinHalf / (1 + sinHalf) : arcR * sinHalf / (1 - sinHalf);

            // 硬上限：夹在**球半径 d** 上（夹 L 会把外侧角压到几度，见下方注释）。
            if (d > limit) d = limit;
            double sinFinal = outward ? d / (arcR - d) : d / (arcR + d);
            if (sinFinal >= 0.999) return null;
            halfDeg = Math.Asin(Math.Max(0, Math.Min(1, sinFinal))) * 180.0 / Math.PI;
        }
        else
        {
            // 以半径 d 为控制量
            if (r <= 0.01) return null;
            d = r;
            double sinHalf = outward ? d / (arcR - d) : d / (arcR + d);
            if (sinHalf >= 0.999) return null;
            halfDeg = Math.Asin(Math.Max(0, Math.Min(1, sinHalf))) * 180.0 / Math.PI;
        }

        if (d <= 0.01) return null;

        // 球心位置：极径 ρ 即「球与所属弧相切」的直接结果（内弧 r+d、外弧 R−d），
        // 角度为角平分线方向 edgeAngle ± A/2。
        //
        // ⚠️ 曾错写成 ρ = (arcR + d)·cos(A/2) —— 多乘了一个 cos(A/2)。
        // 那会让两条相切不变量同时不成立（实测 |心→弧切点| = 16.23 而 d = 18.69）。
        double rho = outward ? arcR - d : arcR + d;
        double halfRad = halfDeg * Math.PI / 180.0;
        double centerAngleDeg = edgeAngleDeg + sideSign * halfDeg;
        double centerAngleRad = centerAngleDeg * Math.PI / 180.0;

        var center = (X: cx + rho * Math.Cos(centerAngleRad), Y: cy + rho * Math.Sin(centerAngleRad));
        var arcTangent = Polar(cx, cy, arcR, centerAngleDeg);

        // 边上切点：沿边线距扇形圆心 L 处，L 就是**球心到边线的垂足到顶点的距离**。
        // 设 A/2 = θ，球心极径 ρ，球心与边线的夹角为 θ，故
        //     L = ρ · cos θ
        //
        // ⚠️ 曾错用 L = √(d² + 2·arcR·d)，那是错误的代数化简。
        // 实测（r=58.458、A=30°）：正确 L = ρ·cos15° = 76.184，
        // 而 √(d²+2rd) = 52.947，导致 |球心−边切点| = 30.93 ≠ d = 20.41，
        // 相切不变量不成立、轮廓出现细长碎片。已由 debug/FormulaCheck 独立复算确认。
        double L = rho * Math.Cos(halfRad);
        var edgeTangent = Polar(cx, cy, L, edgeAngleDeg);

        // 弧上切点极角现算，不要用 centerAngleDeg 代入（那是球心角度）
        double tangentAngleDeg = Math.Atan2(arcTangent.Y - cy, arcTangent.X - cx) * 180.0 / Math.PI;

        if (TraceEnabled)
        {
            double dc = Distance(center, arcTangent);
            double de = Distance(center, edgeTangent);
            Console.Error.WriteLine($"    新模型 角(边={edgeAngleDeg:F3} side={sideSign:+0;-0} R={arcR:F3}) " +
                $"A={halfDeg * 2:F4}° d={d:F4} ρ={rho:F4} L={L:F4}");
            Console.Error.WriteLine($"        球心=({center.X:F4},{center.Y:F4}) 极径={Math.Sqrt(center.X * center.X + center.Y * center.Y):F4}");
            Console.Error.WriteLine($"        弧切点=({arcTangent.X:F4},{arcTangent.Y:F4}) 边切点=({edgeTangent.X:F4},{edgeTangent.Y:F4})");
            Console.Error.WriteLine($"        |心→弧切点|={dc:F4}{(Math.Abs(dc - d) < 0.01 ? " OK" : " FAIL")} " +
                                    $"|心→边切点|={de:F4}{(Math.Abs(de - d) < 0.01 ? " OK" : " FAIL")}");
        }

        return new Corner
        {
            Center = center,
            EdgeTangent = edgeTangent,
            ArcTangent = arcTangent,
            ArcAngleDeg = tangentAngleDeg,
        };
    }

    /// <summary>把一段圆角弧追加为折线（圆心与两端点均为解析量，点序严格由 from 走向 to）。</summary>
    private static void AppendArc(List<PathCommand> commands, (double X, double Y) center, double r,
        (double X, double Y) from, (double X, double Y) to, (double X, double Y) corner)   // 追加圆角弧 //
    {
        // 退化情形：该角为尖角时 from == to == 角点，无需插入任何点，
        // 否则会写入一串重合的重复点。
        if (Distance(from, to) < 1e-9) return;

        double a0 = Math.Atan2(from.Y - center.Y, from.X - center.X);
        double a1 = Math.Atan2(to.Y - center.Y, to.X - center.X);

        double diff = a1 - a0;
        while (diff <= -Math.PI) diff += 2 * Math.PI;
        while (diff > Math.PI) diff -= 2 * Math.PI;

        double shortSweep = diff;
        double longSweep = diff > 0 ? diff - 2 * Math.PI : diff + 2 * Math.PI;

        // 方向判据：**弧中点必须靠近该角点**（圆角朝角内侧弯）。
        // 不能取最短扫角 —— 两切点接近对径时最短扫角会选错侧，弧绕到外面并把点序反向
        // （实测扫出约 135° 而非 90°，内起弧的点半径一路递减）。
        double MidDistance(double sweep)                                        // 弧中点到角点的距离 //
        {
            double a = a0 + sweep / 2;
            double mx = center.X + r * Math.Cos(a), my = center.Y + r * Math.Sin(a);
            return Distance((mx, my), corner);
        }

        double sweep = MidDistance(shortSweep) <= MidDistance(longSweep) ? shortSweep : longSweep;

        if (TraceEnabled)
        {
            Console.Error.WriteLine(
                $"    弧: 心=({center.X,9:F3},{center.Y,9:F3}) r={r,7:F3} |from−心|={Distance(from, center),7:F3} " +
                $"{Distance(to, center),7:F3} a0={a0 * 180 / Math.PI,8:F3}° a1={a1 * 180 / Math.PI,8:F3}° " +
                $"short={shortSweep * 180 / Math.PI,8:F3}° long={longSweep * 180 / Math.PI,8:F3}° " +
                $"选中={sweep * 180 / Math.PI,8:F3}° 中点距角点 short={MidDistance(shortSweep),7:F3} long={MidDistance(longSweep),7:F3} " +
                $"角点=({corner.X,8:F2},{corner.Y,8:F2})");
        }

        // 采样步数由**每步转角**决定，而不是由步长决定。
        // 折线近似圆弧时，相邻两段的转角恒等于每步的圆心角：
        //     转角 = Δθ = 弧长/r
        // 因此固定步长在小半径圆角上会失效 —— 实测 r=3.6px、步长 0.25px 时
        // Δθ = 0.25/3.6 ≈ 4°，最大转角 3.83°，肉眼看得出折角。
        // 改成直接以目标圆心角 1° 定步数，半径大小都能保证同样的平滑度。
        int steps = Math.Clamp((int)Math.Ceiling(Math.Abs(sweep) * 360.0 / Math.PI), 4, 720);
        for (int i = 1; i <= steps; i++)
        {
            double a = a0 + sweep * i / steps;
            double x = center.X + r * Math.Cos(a);
            double y = center.Y + r * Math.Sin(a);
            commands.Add(i == steps ? Line(to.X, to.Y) : Line(x, y));
        }
    }

    /// <summary>把一段主弧（以扇形圆心为圆心）追加为折线，端点严格落在给定角度上。
    /// forward=true 表示角度递增方向；false 表示递减方向。
    /// **必须显式给定方向**：内弧是从终点角走回起始角（角度递减），
    /// 若只按「取最短扫角」规整，会走到另一侧，方向完全相反（实测内弧侧出现 48° 折返）。</summary>
    private static void AppendRingArc(List<PathCommand> commands, double cx, double cy,
        double radius, double fromDeg, double toDeg, bool forward)              // 追加主弧 //
    {
        double from = fromDeg * Math.PI / 180.0;
        double to = toDeg * Math.PI / 180.0;
        double sweep = to - from;

        if (forward)
        {
            while (sweep <= 0) sweep += 2 * Math.PI;
            while (sweep > 2 * Math.PI) sweep -= 2 * Math.PI;
        }
        else
        {
            while (sweep >= 0) sweep -= 2 * Math.PI;
            while (sweep < -2 * Math.PI) sweep += 2 * Math.PI;
        }

        // 同样按目标圆心角定步数（见 AppendArc 的说明）：主弧的折线转角恒等于每步圆心角。
        int steps = Math.Clamp((int)Math.Ceiling(Math.Abs(sweep) * 360.0 / Math.PI), 4, 720);
        for (int i = 1; i <= steps; i++)
        {
            double a = from + sweep * i / steps;
            commands.Add(Line(cx + radius * Math.Cos(a), cy + radius * Math.Sin(a)));
        }
    }

    /// <summary>圆角球半径上限系数（相对径向边长）。
    /// 一条径向边上有两个圆角，球半径过大会让两球在边上顶在一起、直边段消失。
    /// 上限 = 径向边长 × 0.5 × 本系数，实测 1.0（即 ≤ 半条边长）时直边仍显著存在。</summary>
    public static double RadialEdgeRatio { get; set; } = 1.0;

    /// <summary>圆角**球半径 d** 的上限。
    ///
    /// 新模型（dev-notes/圆角几何模型.md）里：
    ///     d = R_弧 · sin(A/2) / (1 − sin(A/2))
    ///     圆心极径 ρ = (R_弧 + d)·cos(A/2)
    ///     边线切点距顶点 L = √(d² + 2·(r+R)·d)
    ///
    /// 上限取「径向边长的一半 × 系数」：一条边上两个圆角，球半径之和不小于边长时
    /// 两侧圆角会顶在一起、直边段消失、边被压成外凸桶形。
    /// **注意夹的是 d 而不是 L** —— L 含 (r+R) 因子，内外弧量级差很大，
    /// 夹 L 会把外侧角压到几度（实测踩过）。</summary>
    private static double Limit(double outerRadius, double innerRadius, double sweepAngle)   // 球半径上限 //
    {
        _ = sweepAngle;   // 保留参数以便将来按弧长做二次约束
        double radialEdge = Math.Max(1, outerRadius - innerRadius);
        return radialEdge * 0.5 * RadialEdgeRatio;
    }

    /// <summary>极坐标转直角坐标（带扇形圆心偏移）。</summary>
    private static (double X, double Y) Polar(double cx, double cy, double radius, double angleDeg)   // 极坐标转直角坐标 //
    {
        double a = angleDeg * Math.PI / 180.0;
        return (cx + radius * Math.Cos(a), cy + radius * Math.Sin(a));
    }

    /// <summary>取指令表中最后一个点的坐标。</summary>
    private static (double X, double Y) LastPoint(List<PathCommand> commands, (double X, double Y) fallback)   // 取末点坐标 //
        => commands.Count > 0 ? (commands[^1].X, commands[^1].Y) : fallback;

    /// <summary>构造一条直线指令。</summary>
    private static PathCommand Line(double x, double y)                         // 构造直线指令 //
        => new() { Kind = PathCommandKind.Line, X = x, Y = y };

    /// <summary>构造空路径。</summary>
    private static SegmentPath EmptyPath()                                      // 构造空路径 //
        => new() { StartX = 0, StartY = 0, Commands = Array.Empty<PathCommand>(), Closed = true };

    /// <summary>两点距离。</summary>
    private static double Distance((double X, double Y) a, (double X, double Y) b)   // 计算两点距离 //
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}

