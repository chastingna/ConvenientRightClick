using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ConvenientRightClick.Settings;

/// <summary>可直接输入的数字显示控件。
///
/// 需求：轮盘样式里的各个数字参数点一下就能改；**只接受数字**，
/// 按了别的字符既不显示也不影响继续输入；输入结束后把超出范围的数夹回区间内。
///
/// 与滑块的分工：滑块负责"随手拖"，本控件负责"要精确就敲一个"。
/// <see cref="Display"/> 由调用方绑定（沿用各参数原有的展示文本，含 px/%/°/ms 单位），
/// <see cref="Value"/> 双向绑定到真正的数值；<see cref="Scale"/> 只影响**编辑框里的数字**，
/// 让百分比这类参数按人看到的量级输入（显示 76%，就敲 76，而不是 0.76）。</summary>
public partial class NumericField : UserControl
{
    /// <summary>数值，双向绑定到真正的模型属性。</summary>
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(NumericField),
        new FrameworkPropertyMetadata(0.0,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>允许的最小值（模型单位）。</summary>
    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(double), typeof(NumericField), new PropertyMetadata(double.NegativeInfinity));

    /// <summary>允许的最大值（模型单位）。</summary>
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(NumericField), new PropertyMetadata(double.PositiveInfinity));

    /// <summary>常态显示的文本，由调用方绑定（带单位的那种）。</summary>
    public static readonly DependencyProperty DisplayProperty = DependencyProperty.Register(
        nameof(Display), typeof(string), typeof(NumericField),
        new PropertyMetadata(string.Empty, OnDisplayChanged));

    /// <summary>编辑框里的数字相对模型的倍率：百分比参数填 100。</summary>
    public static readonly DependencyProperty ScaleProperty = DependencyProperty.Register(
        nameof(Scale), typeof(double), typeof(NumericField), new PropertyMetadata(1.0));

    /// <summary>构造控件并完成显示文本的初始化。</summary>
    public NumericField()                                                       // 构造数字输入控件 //
    {
        InitializeComponent();
        // 粘贴也要拦：光拦键盘挡不住 Ctrl+V 塞进来的字母。
        DataObject.AddPastingHandler(Editor, OnEditorPaste);
        DisplayText.Text = Display;
    }

    /// <summary>数值。</summary>
    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <summary>允许的最小值。</summary>
    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    /// <summary>允许的最大值。</summary>
    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    /// <summary>常态显示文本。</summary>
    public string Display
    {
        get => (string)GetValue(DisplayProperty);
        set => SetValue(DisplayProperty, value);
    }

    /// <summary>编辑框数字相对模型的倍率。</summary>
    public double Scale
    {
        get => (double)GetValue(ScaleProperty);
        set => SetValue(ScaleProperty, value);
    }

    /// <summary>是否正在编辑。</summary>
    private bool _editing;                                                      // 是否正在编辑 //

    /// <summary>显示文本变化时同步到界面。</summary>
    private static void OnDisplayChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)   // 显示文本变化 //
    {
        if (d is NumericField field) field.DisplayText.Text = e.NewValue as string ?? string.Empty;
    }

    /// <summary>点击数字区域：进入编辑态。</summary>
    private void OnRootMouseDown(object sender, MouseButtonEventArgs e)         // 点击进入编辑态 //
    {
        BeginEdit();
        e.Handled = true;
    }

    /// <summary>进入编辑态：把编辑框填成当前值并全选，方便直接覆盖输入。</summary>
    private void BeginEdit()                                                    // 进入编辑态 //
    {
        if (_editing) return;
        _editing = true;
        Editor.Text = FormatForEdit(Value);
        _lastValid = Editor.Text;
        Editor.Visibility = Visibility.Visible;
        DisplayText.Visibility = Visibility.Collapsed;
        Editor.Focus();
        Editor.SelectAll();
    }

    /// <summary>退出编辑态，回到文字显示。</summary>
    private void EndEdit()                                                      // 退出编辑态 //
    {
        _editing = false;
        Editor.Visibility = Visibility.Collapsed;
        DisplayText.Visibility = Visibility.Visible;
    }

    /// <summary>把数值写成编辑框里的文本（不含单位，按倍率换算）。</summary>
    private string FormatForEdit(double value)                                  // 数值转编辑文本 //
    {
        double scaled = value * (Scale == 0 ? 1 : Scale);
        return Math.Round(scaled, 3, MidpointRounding.AwayFromZero).ToString("0.###", CultureInfo.InvariantCulture);
    }

    /// <summary>合法数字的形态：可选负号 + 数字 + 最多一个小数点。中间态（"1."、"-"）也放行，
    /// 否则连着敲就没法输入小数。</summary>
    private static readonly Regex NumberShape = new(@"^-?\d*\.?\d*$", RegexOptions.Compiled);

    /// <summary>按下的字符不是数字就丢弃：不显示、不插入，也不打断继续输入。</summary>
    private void OnEditorTextInput(object sender, TextCompositionEventArgs e)   // 过滤键盘输入 //
    {
        e.Handled = !WouldRemainNumber(Editor, e.Text);
    }

    /// <summary>粘贴同样过滤：整段粘贴进来后不是合法数字形态就整段丢弃。</summary>
    private void OnEditorPaste(object sender, DataObjectPastingEventArgs e)     // 过滤粘贴 //
    {
        if (!e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText, true))
        {
            e.CancelCommand();
            return;
        }
        string text = e.SourceDataObject.GetData(DataFormats.UnicodeText) as string ?? string.Empty;
        if (WouldRemainNumber(Editor, text)) return;
        e.CancelCommand();
    }

    /// <summary>把待插入的文本套到当前选区的预览结果上，判断是否仍是合法数字形态。</summary>
    private static bool WouldRemainNumber(TextBox box, string insert)           // 判断插入后是否仍是数字 //
    {
        string current = box.Text ?? string.Empty;
        int start = Math.Min(box.SelectionStart, current.Length);
        int length = Math.Min(box.SelectionLength, current.Length - start);
        string next = current.Remove(start, length).Insert(start, insert);
        return NumberShape.IsMatch(next);
    }

    /// <summary>最近一次合法的编辑文本，用于把非法输入整段回退掉。</summary>
    private string _lastValid = string.Empty;                                   // 最近一次合法文本 //

    /// <summary>最近一次合法文本对应的选区。回退时要连选区一起还原 ——
    /// 只还原文字的话，「进来就全选、接着敲了一个字母」会把全选打散，
    /// 后面输的数字就变成追加在旧值后面（实测得到 16799 而不是 9999）。</summary>
    private int _lastStart;                                                     // 合法文本的选区起点 //
    private int _lastLength;                                                    // 合法文本的选区长度 //

    /// <summary>是否正在回退非法文本（防止 TextChanged 递归）。</summary>
    private bool _reverting;                                                    // 是否正在回退 //

    /// <summary>文本一变就校验。这是**兜底**：PreviewTextInput 挡得住键盘和粘贴，
    /// 但输入法合成、拖放、以及系统直接改写 Text 都可能绕过去 ——
    /// 实测中文输入法把 a/b/c 合成成中文照样能进编辑框。
    /// 所以最后一道关放在这里：不是合法数字形态就整段回退，界面上永远看不到非法字符。</summary>
    private void OnEditorTextChanged(object sender, TextChangedEventArgs e)     // 文本变化时兜底校验 //
    {
        if (!_editing || _reverting) return;

        string text = Editor.Text ?? string.Empty;
        if (NumberShape.IsMatch(text))
        {
            _lastValid = text;
            _lastStart = Editor.SelectionStart;
            _lastLength = Editor.SelectionLength;
            return;
        }

        _reverting = true;
        Editor.Text = _lastValid;
        Editor.SelectionStart = Math.Min(_lastStart, Editor.Text.Length);
        Editor.SelectionLength = Math.Min(_lastLength, Editor.Text.Length - Editor.SelectionStart);
        _reverting = false;
    }

    /// <summary>编辑框按键：回车提交、Esc 放弃。</summary>
    private void OnEditorKeyDown(object sender, KeyEventArgs e)                 // 编辑框按键 //
    {
        if (e.Key == Key.Enter)
        {
            Commit();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            EndEdit();
            e.Handled = true;
        }
    }

    /// <summary>失焦即提交（点别处、Tab 走开都算）。</summary>
    private void OnEditorLostFocus(object sender, KeyboardFocusChangedEventArgs e)   // 编辑框失焦提交 //
    {
        if (_editing) Commit();
    }

    /// <summary>提交输入：解析 → 夹到允许区间 → 写回；解析不出来就原样保留旧值。</summary>
    private void Commit()                                                       // 提交输入并夹到区间 //
    {
        if (!_editing) return;

        string text = (Editor.Text ?? string.Empty).Trim();
        double scale = Scale == 0 ? 1 : Scale;
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
        {
            double value = parsed / scale;
            // 需求：超出允许范围的数字按区间修正 —— 太小取最小值、太大取最大值。
            double clamped = Math.Clamp(value, Minimum, Maximum);
            if (double.IsNaN(clamped) || double.IsInfinity(clamped)) clamped = Value;
            Value = clamped;
        }

        EndEdit();
    }
}
