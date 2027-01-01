using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Session;

namespace OpenCidoo.Core.Commands;

public sealed record StoringWaitResult(bool FlagSeen, bool TimedOut, long WaitedMs, int Probes);

/// <summary>
/// Mirrors the vendor's <c>_waitStoringDone</c>: polls the <c>isStoringData</c> bit of the handshake
/// response (packet[0x16] bit 1) until the keyboard finishes writing to flash.
/// </summary>
public sealed class StoringWaiter
{
    private readonly DeviceSession _session;
    private readonly int _timeoutMs;
    private readonly int _intervalMs;
    private readonly int _settleMs;
    private bool? _flagSeen;

    public StoringWaiter(DeviceSession session, int timeoutMs = 2000, int intervalMs = 60, int settleMs = 250)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _timeoutMs = timeoutMs;
        _intervalMs = intervalMs;
        _settleMs = settleMs;
    }

    /// <summary>
    /// Polls the storing flag until it clears (or the timeout expires). If the flag was never seen
    /// on previous calls, waits <c>settleMs</c> of clean polls before returning; once a call
    /// completes without ever seeing the flag, later calls stop waiting the settle window.
    /// Returns null when the device does not answer the handshake query (vendor behaviour: skip).
    /// </summary>
    public async Task<StoringWaitResult?> WaitAsync(int layer = 0, CancellationToken cancellationToken = default)
    {
        _ = layer;
        int settle = _flagSeen == false ? 0 : _settleMs;
        long start = Environment.TickCount64;
        bool seen = false;
        bool timedOut = false;
        int probes = 0;

        while (true)
        {
            bool? flag = await QueryFlagAsync(cancellationToken).ConfigureAwait(false);
            probes++;
            if (flag is null)
            {
                if (probes == 1)
                    return null;
                break;
            }

            if (flag.Value)
                seen = true;

            long elapsed = Environment.TickCount64 - start;
            if (flag.Value)
            {
                if (elapsed >= _timeoutMs)
                {
                    timedOut = true;
                    break;
                }
            }
            else if (seen || elapsed >= settle)
            {
                break;
            }

            await Task.Delay(_intervalMs, cancellationToken).ConfigureAwait(false);
        }

        long waited = Environment.TickCount64 - start;
        if (seen)
            _flagSeen = true;
        else if (!timedOut)
            _flagSeen = false;

        return new StoringWaitResult(seen, timedOut, waited, probes);
    }

    private async Task<bool?> QueryFlagAsync(CancellationToken cancellationToken)
    {
        try
        {
            byte[] response = await _session.ExecuteAsync(new CommandRequest
            {
                Name = "queryStoringState",
                Packets = new[] { Packet.Create(CommandId.Handshake) },
                Matcher = packet => packet.Length > 0 && packet[0] == (byte)CommandId.Handshake,
                TimeoutMs = 300,
                Retries = 0,
            }, cancellationToken).ConfigureAwait(false);

            if (!HandshakeParser.TryParse(response, out DeviceStatus? status))
                return null;
            return status.Capabilities.IsStoringData;
        }
        catch (CommandTimeoutException)
        {
            return null;
        }
    }
}
