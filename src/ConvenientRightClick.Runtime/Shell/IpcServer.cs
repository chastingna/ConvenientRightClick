using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using ConvenientRightClick.Contracts;
using ConvenientRightClick.Core;

namespace ConvenientRightClick.Runtime;

/// <summary>命名管道服务端：接收设置程序的配置热重载与状态查询请求。</summary>
internal sealed class IpcServer : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;

    /// <summary>收到重载配置请求时触发。</summary>
    public event Action? ReloadRequested;

    /// <summary>收到暂停状态设置请求时触发，参数为目标暂停状态。</summary>
    public event Action<bool>? PausedRequested;

    /// <summary>状态查询的应答工厂，返回当前运行时状态。</summary>
    public Func<IpcMessage>? StatusProvider { get; set; }

    /// <summary>最近一次成功处理的请求说明，供排错使用。</summary>
    public string LastNote { get; private set; } = string.Empty;

    /// <summary>启动监听循环。</summary>
    public void Start()                                                         // 启动管道监听 //
    {
        _loop = Task.Run(() => ListenLoopAsync(_cts.Token));
    }

    /// <summary>监听循环：串行处理连接，避免并发写同一份配置。</summary>
    private async Task ListenLoopAsync(CancellationToken token)                 // 管道监听主循环 //
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    IpcConstants.PipeName, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                await HandleConnectionAsync(server, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                LastNote = "管道异常：" + ex.Message;
                // 短暂退避后继续监听，避免异常导致服务消失。
                try { await Task.Delay(200, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    /// <summary>处理一次连接：读取一行 JSON 请求，处理后写回一行应答。</summary>
    private async Task HandleConnectionAsync(Stream stream, CancellationToken token)   // 处理单次 IPC 连接 //
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, false, 1024, true);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false), 1024, true) { AutoFlush = true };

        string? line = await reader.ReadLineAsync().ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(line)) return;

        IpcMessage? request = null;
        try
        {
            request = JsonSerializer.Deserialize<IpcMessage>(line);
        }
        catch (JsonException)
        {
        }

        if (request == null)
        {
            await writer.WriteLineAsync(JsonSerializer.Serialize(new IpcMessage
            {
                Kind = IpcMessageKind.Ack,
                Note = "请求解析失败",
            })).ConfigureAwait(false);
            return;
        }

        IpcMessage reply = new() { Id = request.Id };
        switch (request.Kind)
        {
            case IpcMessageKind.ReloadConfig:
                ReloadRequested?.Invoke();
                reply.Kind = IpcMessageKind.Ack;
                reply.Note = "已重载配置";
                LastNote = reply.Note;
                break;

            case IpcMessageKind.SetPaused:
                PausedRequested?.Invoke(request.Paused);
                reply.Kind = IpcMessageKind.Ack;
                reply.Note = request.Paused ? "已暂停" : "已恢复";
                LastNote = reply.Note;
                break;

            case IpcMessageKind.QueryStatus:
                var status = StatusProvider?.Invoke() ?? new IpcMessage();
                status.Id = request.Id;
                status.Kind = IpcMessageKind.StatusReply;
                reply = status;
                LastNote = "已应答状态查询";
                break;

            default:
                reply.Kind = IpcMessageKind.Ack;
                reply.Note = "未支持的消息类型";
                break;
        }

        await writer.WriteLineAsync(JsonSerializer.Serialize(reply)).ConfigureAwait(false);
    }

    /// <summary>停止监听并释放资源。</summary>
    public void Dispose()                                                       // 停止管道监听 //
    {
        try
        {
            _cts.Cancel();
            _loop?.Wait(200);
        }
        catch (Exception)
        {
        }
        _cts.Dispose();
    }
}

/// <summary>命名管道客户端已移至 Core 层，供设置程序复用。</summary>
