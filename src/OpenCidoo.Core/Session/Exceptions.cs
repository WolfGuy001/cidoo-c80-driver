namespace OpenCidoo.Core.Session;

public class CidooException : Exception
{
    public CidooException(string message) : base(message) { }

    public CidooException(string message, Exception innerException) : base(message, innerException) { }
}

public sealed class DeviceNotConnectedException : CidooException
{
    public DeviceNotConnectedException() : base("Device is not connected.") { }
}

public sealed class CommandTimeoutException : CidooException
{
    public CommandTimeoutException(string commandName, int attempts, int timeoutMs)
        : base($"Command '{commandName}' timed out after {attempts} attempt(s) ({timeoutMs} ms each).")
    {
        CommandName = commandName;
        Attempts = attempts;
        TimeoutMs = timeoutMs;
    }

    public string CommandName { get; }
    public int Attempts { get; }
    public int TimeoutMs { get; }
}

public sealed class InvalidResponseException : CidooException
{
    public InvalidResponseException(string message) : base(message) { }
}
