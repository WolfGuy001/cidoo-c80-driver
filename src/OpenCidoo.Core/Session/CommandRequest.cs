using OpenCidoo.Core.Protocol;

namespace OpenCidoo.Core.Session;

/// <summary>One queued exchange: one or more packets to send and optional response matching.</summary>
public sealed record CommandRequest
{
    public required string Name { get; init; }
    public required IReadOnlyList<byte[]> Packets { get; init; }

    /// <summary>Default: the response's first byte equals the request command byte.</summary>
    public Func<byte[], bool>? Matcher { get; init; }

    public bool ExpectResponse { get; init; } = true;

    /// <summary>Per-attempt response timeout. Null = <see cref="SessionOptions.DefaultTimeoutMs"/>.</summary>
    public int? TimeoutMs { get; init; }

    /// <summary>Extra attempts after a timeout. Null = <see cref="SessionOptions.DefaultRetries"/>.</summary>
    public int? Retries { get; init; }

    public static CommandRequest Create(string name, CommandId command) => new()
    {
        Name = name,
        Packets = new[] { Packet.Create(command) },
    };
}

public sealed class SessionOptions
{
    public int DefaultTimeoutMs { get; init; } = 500;
    public int DefaultRetries { get; init; } = 2;

    /// <summary>Gap between packets of a multi-packet request.</summary>
    public int WriteDelayMs { get; init; } = 5;
}

/// <summary>Raw packet passing through the session (for logging / dumps).</summary>
public readonly record struct TraceEntry(bool Outgoing, byte[] Packet);
