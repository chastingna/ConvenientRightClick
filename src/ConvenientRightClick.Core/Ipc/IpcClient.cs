using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using ConvenientRightClick.Contracts;

namespace ConvenientRightClick.Core;

/// <summary>命名管道客户端：设置程序通过它与运行时通信，运行时未启动时快速失败。</summary>
public static class IpcClient
{
    /// <summary>发送一条请求并等待应答，失败时返回 null。</summary>
    public static IpcMessage? Send(IpcMessage request, int timeoutMs = IpcConstants.TimeoutMs)   // 发送请求并等待应答 //
    {
        try
        {
            using var client = new NamedPipeClientStream(".", IpcConstants.PipeName, PipeDirection.InOut);
            client.Connect(timeoutMs);
            using var writer = new StreamWriter(client, new UTF8Encoding(false), 1024, true) { AutoFlush = true };
            using var reader = new StreamReader(client, Encoding.UTF8, false, 1024, true);

            writer.WriteLine(JsonSerializer.Serialize(request));
            string? line = reader.ReadLine();
            if (string.IsNullOrWhiteSpace(line)) return null;
            return JsonSerializer.Deserialize<IpcMessage>(line);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>通知运行时重新读取配置，返回是否已送达。</summary>
    public static bool NotifyReload()                                           // 通知运行时重载配置 //
    {
        var reply = Send(new IpcMessage
        {
            Kind = IpcMessageKind.ReloadConfig,
            Id = Guid.NewGuid().ToString("N"),
        });
        return reply != null && reply.Kind == IpcMessageKind.Ack;
    }

    /// <summary>请求运行时暂停或恢复轮盘接管。</summary>
    public static bool SetPaused(bool paused)                                   // 请求暂停或恢复轮盘 //
    {
        var reply = Send(new IpcMessage
        {
            Kind = IpcMessageKind.SetPaused,
            Id = Guid.NewGuid().ToString("N"),
            Paused = paused,
        });
        return reply != null && reply.Kind == IpcMessageKind.Ack;
    }

    /// <summary>判断运行时是否在线并返回状态，离线时返回 null。</summary>
    public static IpcMessage? QueryStatus(int timeoutMs = IpcConstants.TimeoutMs)   // 查询运行时状态 //
    {
        var reply = Send(new IpcMessage
        {
            Kind = IpcMessageKind.QueryStatus,
            Id = Guid.NewGuid().ToString("N"),
        }, timeoutMs);
        return reply != null && reply.Kind == IpcMessageKind.StatusReply ? reply : null;
    }

    /// <summary>判断运行时是否在线。</summary>
    public static bool IsRuntimeRunning()                                       // 判断运行时是否在线 //
        => QueryStatus(400) != null;
}
