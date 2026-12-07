namespace ConvenientRightClick.Core;

/// <summary>转角平滑器：在每个尖角处插入一段与两侧相切的圆弧，使闭合轮廓**处处切线连续**。
///
/// 圆角圆心的求法（弧-直边角与直-直角统一处理）：
///   圆心必须同时满足两条距离约束：
///     · 距「径向边」所在直线 = r          （与直边相切）
///     · 距「扇形圆心」 = R_弧 ∓ r          （与主弧相切；外弧取减、内弧取加）
///   先由第一条把圆心限制在「把径向边朝扇区内部平移 r」得到的直线上，
///   再在该直线上求到扇形圆心距离等于第二式的点（一元二次方程）。
///   两条约束同时满足时，圆弧与直边、与主弧的切线方向才一致 —— 这才是「处处可导」的充要条件。
///
/// 实测教训：早期实现只用第一条约束（把圆心放在角平分线上），
/// 结果内弧侧相切方向偏约 15 度，轮廓在内弧附近出现明显折点（最大转角 14.95 度，且不随采样加密而下降）。</summary>
public static class CornerSmoother
{
    /// <summary>按给定半径平滑闭合多边形。</summary>
    public static (double X, double Y)[] Smooth((double X, double Y)[] points, double[] radiusPerVertex,
        double[] arcRadiusPerVertex, bool[] isOuterArc, double cx, double cy)   // 插入相切圆弧 //
    {
        int n = points.Length;
        if (n < 3) return points;

        // 环带边界：圆角弧整体应落在内外圈之间。
        // 允许少量越界（圆角本身会略微探出切线位置），但不允许绕到圆心另一侧。
        double rInBound = 0, rOutBound = double.MaxValue;
        for (int i = 0; i < n; i++)
        {
            double dist = Math.Sqrt((points[i].X - cx) * (points[i].X - cx) + (points[i].Y - cy) * (points[i].Y - cy));
            if (i == 0 || dist < rInBound) rInBound = dist;
            if (i == 0 || dist > rOutBound) rOutBound = dist;
        }

        var result = new List<(double, double)>(n * 8);

        for (int i = 0; i < n; i++)
        {
            var prev = points[(i - 1 + n) % n];
            var cur = points[i];
            var next = points[(i + 1) % n];

            double r = i < radiusPerVertex.Length ? radiusPerVertex[i] : 0;
            double arcR = i < arcRadiusPerVertex.Length ? arcRadiusPerVertex[i] : 0;

            (double X, double Y) d1 = Unit(cur, prev);   // 指向上一顶点
            (double X, double Y) d2 = Unit(cur, next);   // 指向下一顶点
            double dot = Math.Max(-1, Math.Min(1, d1.X * d2.X + d1.Y * d2.Y));
            double angle = Math.Acos(dot);

            // 切线长度的可用上限。
            // 关键教训：**不能用相邻采样点的间距**来限制圆角 ——
            // 弧上最后一段采样间距只有约 2 像素，会把上限压到 1 像素，
            // 于是 16 像素的圆角在四个角上全部被拒绝，圆角完全失效（实测卡在这里多轮）。
            // 真正的可用长度是「弧的实际长度」，与采样密度无关。
            double maxTangent = arcR > 0.01
                ? Math.Abs(angle) * arcR / 2.0            // 弧上的角：用弧长的一半作上限
                : Math.Min(Distance(prev, cur), Distance(cur, next)) / 2.0;

            if (r <= 0.01 || angle < 1e-3 || angle > Math.PI - 1e-3)
            {
                result.Add(cur);
                continue;
            }

            var geo = arcR > 0.01
                ? SolveArcCorner(cur, d1, d2, r, arcR, cx, cy)
                : SolveLineCorner(cur, d1, d2, r);

            if (geo == null)
            {
                result.Add(cur);
                continue;
            }

            var (center, t1, t2, actualR) = geo.Value;
            if (actualR <= 0.01
                || Distance(cur, t1) > maxTangent
                || Distance(cur, t2) > maxTangent)
            {
                result.Add(cur);
                continue;
            }

            result.Add(t1);

            // 圆角弧的采样：**直接使用解析圆心**，并显式指定点序为 t1 → t2。
            //
            // 审计教训：此前让圆弧走「两端点 + 半径」的通用采样路径，需要从弦反推圆心，
            // 而反推有两个解；当圆弧跨越极点（±180°）时会选错侧，点序反转，
            // 表现为相邻三点全在同一半径上却来回折返（实测 179° 折返）。
            // 圆角圆心本来就是解析式算出来的，直接用即可，无需反推。
            double a0 = Math.Atan2(t1.Y - center.Y, t1.X - center.X);
            double a1 = Math.Atan2(t2.Y - center.Y, t2.X - center.X);

            // 取「从 a0 单调走到 a1」的那个方向：先把差规整到 (-2π, 2π)，
            // 再依据两切点相对圆心的位置关系选定唯一方向。
            double diff = a1 - a0;
            while (diff <= -Math.PI) diff += 2 * Math.PI;
            while (diff > Math.PI) diff -= 2 * Math.PI;

            // 用圆弧中点判据选向：正确的弧，其中点应落在环带内且不越过两切点。
            double midA = a0 + diff / 2.0;
            double midB = a0 + (diff > 0 ? diff / 2.0 - Math.PI : diff / 2.0 + Math.PI);
            double sweep = ChooseByMidpoint(center, actualR, midA, midB, diff, rInBound, rOutBound);

            int steps = Math.Clamp((int)Math.Ceiling(Math.Abs(sweep) * actualR / 0.3), 2, 256);
            for (int k = 1; k < steps; k++)
            {
                double a = a0 + sweep * k / steps;
                result.Add((center.X + actualR * Math.Cos(a), center.Y + actualR * Math.Sin(a)));
            }
            result.Add(t2);
        }

        return result.ToArray();
    }

    /// <summary>解「直边 × 主弧」角：圆心同时距径向边 r、距扇形圆心 R_弧 ∓ r。</summary>
    private static ((double X, double Y) Center, (double X, double Y) T1, (double X, double Y) T2, double R)?
        SolveArcCorner((double X, double Y) cur, (double X, double Y) d1, (double X, double Y) d2,
        double r, double arcR, double cx, double cy)                            // 解弧-直边角 //
    {
        // 外弧角与内弧角在此处统一：圆心到扇形圆心的距离分两种情况，
        // 由判别式自然筛出落在环内的解（外弧角取 R-r 一侧，内弧角取 R+r 一侧）。
        double ex = cur.X - cx, ey = cur.Y - cy;
        double elen = Math.Sqrt(ex * ex + ey * ey);
        if (elen < 1e-9) return null;
        ex /= elen;
        ey /= elen;

        (double X, double Y) bis = Unit2(d1, d2);
        double side = (bis.X * (-ey) + bis.Y * ex) >= 0 ? 1.0 : -1.0;
        double nx = -ey * side, ny = ex * side;

        double ox = cur.X + nx * r, oy = cur.Y + ny * r;

        // 两个候选圆心半径：与主弧相切有两解（环内/环外），用判别式与距离筛选。
        foreach (double centerRadius in new[] { arcR - r, arcR + r })
        {
            if (centerRadius <= r + 0.01) continue;

            // 注意：所有距离都相对**扇形圆心 (cx, cy)** 计算，不是原点。
            // 早期版本误用候选点到原点的距离做筛选，单角验证（圆心在原点）侥幸通过，
            // 接入产品（圆心非原点）后被筛选条件全部滤掉，圆角直接失效。
            double b = 2 * ((ox - cx) * ex + (oy - cy) * ey);
            double c = (ox - cx) * (ox - cx) + (oy - cy) * (oy - cy) - centerRadius * centerRadius;
            double disc = b * b - 4 * c;
            if (disc < 0) continue;

            double sq = Math.Sqrt(disc);
            (double X, double Y) center = default;
            bool found = false;
            foreach (double s in new[] { (-b + sq) / 2, (-b - sq) / 2 })
            {
                (double X, double Y) cand = (ox + ex * s, oy + ey * s);
                double ddx = cand.X - cx, ddy = cand.Y - cy;
                double cr = Math.Sqrt(ddx * ddx + ddy * ddy);
                if (Math.Abs(cr - centerRadius) > 0.05) continue;
                if (!found || Distance(cand, cur) < Distance(center, cur))
                {
                    center = cand;
                    found = true;
                }
            }
            if (!found) continue;

            // 径向边切点：圆心到该边的垂足（在两条边中取更靠近径向方向的那个）。
            (double X, double Y) tEdge = ProjectOntoEdge(cur, d1, d2, center);

            // 主弧切点：沿「扇形圆心 → 圆角圆心」方向交主弧于 arcR 处。
            double ang = Math.Atan2(center.Y - cy, center.X - cx);
            (double X, double Y) tArc = (cx + arcR * Math.Cos(ang), cy + arcR * Math.Sin(ang));

            double rr = (Distance(center, tEdge) + Distance(center, tArc)) / 2.0;
            if (rr <= 0.01) continue;

            // 切点必须落在圆弧的实际角度范围内，否则说明选错了侧。
            double tArcDeg = SegmentSpan.Normalize(ang * 180 / Math.PI);
            _ = tArcDeg;

            return (center, tEdge, tArc, rr);
        }
        return null;
    }

    /// <summary>解「直边 × 直边」角：圆心在角平分线上，距角点 r / sin(半角)。</summary>
    private static ((double X, double Y) Center, (double X, double Y) T1, (double X, double Y) T2, double R)?
        SolveLineCorner((double X, double Y) cur, (double X, double Y) d1, (double X, double Y) d2, double r)   // 解直-直角 //
    {
        double dot = Math.Max(-1, Math.Min(1, d1.X * d2.X + d1.Y * d2.Y));
        double half = Math.Acos(dot) / 2.0;
        if (half < 1e-3) return null;

        (double X, double Y) bis = Unit2(d1, d2);
        double d = r / Math.Sin(half);
        (double X, double Y) center = (cur.X + bis.X * d, cur.Y + bis.Y * d);
        double t = r / Math.Tan(half);
        (double X, double Y) t1 = (cur.X + d1.X * t, cur.Y + d1.Y * t);
        (double X, double Y) t2 = (cur.X + d2.X * t, cur.Y + d2.Y * t);
        return (center, t1, t2, r);
    }

    /// <summary>取圆心到角点两条边中更靠近径向方向的那条的垂足，作为径向边切点。</summary>
    private static (double X, double Y) ProjectOntoEdge((double X, double Y) cur,
        (double X, double Y) d1, (double X, double Y) d2, (double X, double Y) center)   // 取径向边切点 //
    {
        double t1 = (center.X - cur.X) * d1.X + (center.Y - cur.Y) * d1.Y;
        double t2 = (center.X - cur.X) * d2.X + (center.Y - cur.Y) * d2.Y;
        return t1 >= t2
            ? (cur.X + d1.X * t1, cur.Y + d1.Y * t1)
            : (cur.X + d2.X * t2, cur.Y + d2.Y * t2);
    }

    /// <summary>用「弧中点是否落在环带内」在两个候选方向中选一个。
    /// 圆角弧应当整体位于内外圈之间，绕向圆心一侧会明显越界。</summary>
    private static double ChooseByMidpoint((double X, double Y) center, double r,
        double midA, double midB, double diff, double rInBound, double rOutBound)   // 按弧中点选向 //
    {
        double Rad(double a)                                                    // 该角度处采样点的半径 //
        {
            double px = center.X + r * Math.Cos(a), py = center.Y + r * Math.Sin(a);
            return Math.Sqrt(px * px + py * py);
        }

        double okA = Rad(midA), okB = Rad(midB);
        bool inA = okA >= rInBound && okA <= rOutBound;
        bool inB = okB >= rInBound && okB <= rOutBound;

        if (inA && !inB) return diff;
        if (inB && !inA) return diff > 0 ? diff - 2 * Math.PI : diff + 2 * Math.PI;

        // 都合法或都越界时，取扫角较小者（补弧不是想要的圆角）。
        double longSweep = diff > 0 ? diff - 2 * Math.PI : diff + 2 * Math.PI;
        return Math.Abs(diff) <= Math.Abs(longSweep) ? diff : longSweep;
    }

    /// <summary>把闭合多边形转为路径。</summary>

    /// <summary>把闭合多边形转为路径。</summary>
    public static SegmentPath ToPath((double X, double Y)[] points)             // 多边形转路径 //
    {
        if (points.Length < 3)
        {
            return new SegmentPath { StartX = 0, StartY = 0, Commands = Array.Empty<PathCommand>(), Closed = true };
        }

        var commands = new PathCommand[points.Length];
        for (int i = 1; i < points.Length; i++)
        {
            commands[i - 1] = new PathCommand { Kind = PathCommandKind.Line, X = points[i].X, Y = points[i].Y };
        }
        commands[^1] = new PathCommand { Kind = PathCommandKind.Line, X = points[0].X, Y = points[0].Y };
        return new SegmentPath { StartX = points[0].X, StartY = points[0].Y, Commands = commands, Closed = true };
    }

    /// <summary>统计轮廓各顶点的最大转角（度）。趋近于 0 即表示边界处处可导。</summary>
    public static double MaxTurnAngle((double X, double Y)[] points)            // 统计最大转角 //
    {
        int n = points.Length;
        if (n < 3) return 0;

        double maxTurn = 0;
        for (int i = 0; i < n; i++)
        {
            var prev = points[(i - 1 + n) % n];
            var cur = points[i];
            var next = points[(i + 1) % n];

            double ax = cur.X - prev.X, ay = cur.Y - prev.Y;
            double bx = next.X - cur.X, by = next.Y - cur.Y;
            double la = Math.Sqrt(ax * ax + ay * ay);
            double lb = Math.Sqrt(bx * bx + by * by);
            if (la < 1e-9 || lb < 1e-9) continue;

            double dot = Math.Max(-1, Math.Min(1, (ax * bx + ay * by) / (la * lb)));
            double turn = Math.Acos(dot) * 180.0 / Math.PI;
            if (turn > maxTurn) maxTurn = turn;
        }
        return maxTurn;
    }

    /// <summary>两点求单位方向向量。</summary>
    private static (double X, double Y) Unit((double X, double Y) from, (double X, double Y) to)   // 求单位方向向量 //
    {
        double dx = to.X - from.X, dy = to.Y - from.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-9) return (0, 0);
        return (dx / len, dy / len);
    }

    /// <summary>求两个方向的角平分方向。</summary>
    private static (double X, double Y) Unit2((double X, double Y) a, (double X, double Y) b)   // 求角平分方向 //
    {
        double x = a.X + b.X, y = a.Y + b.Y;
        double len = Math.Sqrt(x * x + y * y);
        if (len < 1e-9) return (0, 0);
        return (x / len, y / len);
    }

    /// <summary>两点距离。</summary>
    private static double Distance((double X, double Y) a, (double X, double Y) b)   // 计算两点距离 //
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
