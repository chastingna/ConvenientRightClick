using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace ConvenientRightClick.Settings;

/// <summary>轻量 MVVM 基类：属性变更通知与命令实现，避免引入额外依赖。</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    /// <summary>属性变更事件，供 WPF 绑定系统订阅。</summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>触发属性变更通知。</summary>
    protected void Raise([CallerMemberName] string? name = null)                // 触发属性变更通知 //
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>赋值并在值变化时触发通知，返回是否真的发生了变化。</summary>
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)   // 赋值并通知变更 //
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }
}

/// <summary>简单的中继命令，把执行与可执行判定委托出去。</summary>
public sealed class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Func<object?, bool>? _canExecute;

    /// <summary>构造命令并指定执行体与可执行判定。</summary>
    public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null)   // 构造中继命令 //
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    /// <summary>可执行状态发生变化时触发，供 WPF 重新查询。</summary>
    public event EventHandler? CanExecuteChanged;

    /// <summary>查询命令当前是否可执行。</summary>
    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;   // 查询是否可执行 //

    /// <summary>执行命令体。</summary>
    public void Execute(object? parameter) => _execute(parameter);              // 执行命令体 //

    /// <summary>手动通知界面重新查询可执行状态。</summary>
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);   // 通知可执行状态变化 //
}
