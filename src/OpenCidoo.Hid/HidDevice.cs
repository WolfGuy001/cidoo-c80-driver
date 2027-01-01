using System.ComponentModel;
using System.Runtime.InteropServices;
using OpenCidoo.Core.Protocol;
using OpenCidoo.Core.Transport;
using OpenCidoo.Hid.Native;
using Microsoft.Win32.SafeHandles;

namespace OpenCidoo.Hid;

/// <summary>
/// Raw Win32 HID transport: opens the device path with CreateFile and exchanges 64-byte reports
/// (report ID 0x01 + 63-byte packet) using overlapped ReadFile/WriteFile.
/// </summary>
public sealed class HidDevice : IHidTransport
{
    private readonly HidDeviceInfo _info;
    private readonly object _writeLock = new();
    private readonly object _stateLock = new();
    private SafeFileHandle? _handle;
    private CancellationTokenSource? _cts;
    private Thread? _readThread;
    private volatile bool _isOpen;

    public HidDevice(HidDeviceInfo info)
    {
        _info = info ?? throw new ArgumentNullException(nameof(info));
    }

    public HidDeviceInfo Info => _info;

    public bool IsOpen => _isOpen;

    public event Action<byte[]>? PacketReceived;
    public event Action? Closed;

    public Task OpenAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_stateLock)
        {
            if (_isOpen)
                return Task.CompletedTask;

            SafeFileHandle handle = NativeMethods.CreateFile(
                _info.DevicePath,
                NativeMethods.GenericRead | NativeMethods.GenericWrite,
                NativeMethods.FileShareReadWrite,
                IntPtr.Zero,
                NativeMethods.OpenExisting,
                NativeMethods.FileFlagOverlapped,
                IntPtr.Zero);
            if (handle.IsInvalid)
            {
                int error = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw new Win32Exception(error, $"Failed to open HID device '{_info.DevicePath}'.");
            }

            var cts = new CancellationTokenSource();
            _handle = handle;
            _cts = cts;
            _isOpen = true;
            _readThread = new Thread(() => ReadLoop(handle, cts.Token))
            {
                IsBackground = true,
                Name = "OpenCidoo.Hid.ReadLoop",
            };
            _readThread.Start();
        }

        return Task.CompletedTask;
    }

    public Task WritePacketAsync(ReadOnlyMemory<byte> packet, CancellationToken cancellationToken = default)
    {
        if (packet.Length != Packet.Length)
            throw new ArgumentException($"Packet must be exactly {Packet.Length} bytes.", nameof(packet));

        SafeFileHandle? handle = _handle;
        if (!_isOpen || handle is null)
            throw new InvalidOperationException("HID device is not open.");

        var report = new byte[Packet.Length + 1];
        report[0] = Packet.ReportId;
        packet.Span.CopyTo(report.AsSpan(1));

        return Task.Run(() => WriteCore(handle, report, cancellationToken), cancellationToken);
    }

    public async Task CloseAsync()
    {
        SafeFileHandle? handle;
        CancellationTokenSource? cts;
        Thread? thread;

        lock (_stateLock)
        {
            handle = _handle;
            cts = _cts;
            thread = _readThread;
            _handle = null;
            _cts = null;
            _readThread = null;
            _isOpen = false;
        }

        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            if (handle is not null && !handle.IsInvalid)
                NativeMethods.CancelIoEx(handle, IntPtr.Zero);

            if (thread is not null && thread.IsAlive)
                await Task.Run(() => thread.Join(TimeSpan.FromSeconds(2))).ConfigureAwait(false);

            cts.Dispose();
        }

        handle?.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync().ConfigureAwait(false);
    }

    private void ReadLoop(SafeFileHandle handle, CancellationToken cancellationToken)
    {
        int inputLength = Math.Max(_info.InputReportLength, Packet.Length + 1);
        var buffer = new byte[inputLength];
        using var readEvent = new ManualResetEvent(false);
        var overlapped = new NativeOverlapped
        {
            EventHandle = readEvent.SafeWaitHandle.DangerousGetHandle(),
        };
        var waitHandles = new WaitHandle[] { readEvent, cancellationToken.WaitHandle };
        bool faulted = false;

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                readEvent.Reset();
                bool ok = NativeMethods.ReadFile(handle, buffer, buffer.Length, out int bytesRead, ref overlapped);
                if (!ok)
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == NativeMethods.ErrorIoPending)
                    {
                        int signaled = WaitHandle.WaitAny(waitHandles);
                        if (signaled == 1)
                        {
                            // Closing: cancel the pending read and wait for it to finish before
                            // the stack-allocated OVERLAPPED goes out of scope.
                            NativeMethods.CancelIoEx(handle, IntPtr.Zero);
                            NativeMethods.GetOverlappedResult(handle, ref overlapped, out _, wait: true);
                            break;
                        }

                        if (!NativeMethods.GetOverlappedResult(handle, ref overlapped, out bytesRead, wait: false))
                        {
                            error = Marshal.GetLastWin32Error();
                            if (error == NativeMethods.ErrorOperationAborted)
                                break;
                            faulted = true;
                            break;
                        }
                    }
                    else if (error == NativeMethods.ErrorOperationAborted)
                    {
                        break;
                    }
                    else
                    {
                        faulted = true;
                        break;
                    }
                }

                if (bytesRead > 0)
                    DispatchInput(buffer, bytesRead);
            }
        }
        catch
        {
            faulted = true;
        }
        finally
        {
            _isOpen = false;
            if (faulted && !cancellationToken.IsCancellationRequested)
            {
                try
                {
                    Closed?.Invoke();
                }
                catch
                {
                    // Subscriber errors are not fatal for the reader thread.
                }
            }
        }
    }

    private void DispatchInput(byte[] buffer, int bytesRead)
    {
        // Windows includes the report ID as the first byte of every HID input report.
        if (bytesRead < 2 || buffer[0] != Packet.ReportId)
            return;

        var packet = new byte[Packet.Length];
        int payloadLength = Math.Min(bytesRead - 1, Packet.Length);
        Buffer.BlockCopy(buffer, 1, packet, 0, payloadLength);

        try
        {
            PacketReceived?.Invoke(packet);
        }
        catch
        {
            // Subscriber errors are not fatal for the reader thread.
        }
    }

    private void WriteCore(SafeFileHandle handle, byte[] report, CancellationToken cancellationToken)
    {
        lock (_writeLock)
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var writeEvent = new ManualResetEvent(false);
            var overlapped = new NativeOverlapped
            {
                EventHandle = writeEvent.SafeWaitHandle.DangerousGetHandle(),
            };

            bool ok = NativeMethods.WriteFile(handle, report, report.Length, out int written, ref overlapped);
            if (!ok)
            {
                int error = Marshal.GetLastWin32Error();
                if (error != NativeMethods.ErrorIoPending)
                    throw new Win32Exception(error, "HID write failed.");

                int signaled = WaitHandle.WaitAny(new WaitHandle[] { writeEvent, cancellationToken.WaitHandle });
                if (signaled == 1)
                {
                    NativeMethods.CancelIoEx(handle, IntPtr.Zero);
                    NativeMethods.GetOverlappedResult(handle, ref overlapped, out _, wait: true);
                    throw new OperationCanceledException(cancellationToken);
                }

                if (!NativeMethods.GetOverlappedResult(handle, ref overlapped, out written, wait: false))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "HID write failed.");
            }

            if (written != report.Length)
                throw new IOException($"Short HID write: {written}/{report.Length} bytes.");
        }
    }
}
