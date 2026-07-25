using System.Security.Principal;

namespace MemoryExpand.ElevatedHelper;

public interface ICurrentIdentity
{
    string UserSid { get; }
}

public sealed class WindowsCurrentIdentity : ICurrentIdentity
{
    public string UserSid
    {
        get
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException("The elevated helper is supported only on Windows.");
            }

            using var identity = WindowsIdentity.GetCurrent();
            return identity.User?.Value
                ?? throw new InvalidOperationException("Windows user SID could not be determined.");
        }
    }
}

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public static SystemClock Instance { get; } = new();

    private SystemClock() { }

    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
