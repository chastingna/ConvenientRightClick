namespace ConvenientRightClick.Core;

/// <summary>背景截取的缩放解算：以某个锚点缩放时，**锚点下面的画面必须保持不动**。
///
/// 只做纯数学、不碰 WPF，因此可以直接断言 —— 这段推导很容易写反一个符号，
/// 而"缩小时画面往一边跑"这种事靠肉眼很难说清是不是错觉。
///
/// 截取用的变换是
/// <c>T(外接矩形中心 + 拖动) · R(转角) · S(比例) · T(−图片中心)</c>，
/// 其中只有 <c>S</c> 与缩放有关。记
/// <c>u = R·(图片点 − 图片中心)</c>（与缩放无关），则：
///
///   缩放前：<c>B = c0 + s0·u</c>
///   缩放后：要求 <c>B = c1 + s1·u</c>
///
/// 两式消去 <c>u</c> 得 <c>c1 = B − k·(B − c0)</c>，其中 <c>k = s1/s0</c>。
/// <c>c</c> 就是「外接矩形中心 + 拖动位移」，于是新的拖动位移随之解出。</summary>
public static class CropZoom
{
    /// <summary>解出以 <paramref name="anchor"/>（**外接矩形坐标系**里的点）为锚点、
    /// 让比例乘以 <paramref name="factor"/> 之后应采用的拖动位移。</summary>
    public static (double X, double Y) SolvePan(double boundsWidth, double boundsHeight,
        double panX, double panY, double anchorX, double anchorY, double factor)   // 解算锚点缩放后的位移 //
    {
        double cx = boundsWidth / 2 + panX;
        double cy = boundsHeight / 2 + panY;

        double nx = anchorX - factor * (anchorX - cx);
        double ny = anchorY - factor * (anchorY - cy);

        return (nx - boundsWidth / 2, ny - boundsHeight / 2);
    }
}
