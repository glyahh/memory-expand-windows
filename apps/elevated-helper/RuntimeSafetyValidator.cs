namespace MemoryExpand.ElevatedHelper;

public interface IRuntimeSafetyValidator
{
    void Validate(PagefileTarget target);
}

public sealed class WindowsRuntimeSafetyValidator : IRuntimeSafetyValidator
{
    public void Validate(PagefileTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);

        var root = $"{target.DriveLetter}:\\";
        var drive = new DriveInfo(root);
        if (!drive.IsReady)
        {
            throw new RuntimeSafetyException("The target volume is not ready.");
        }

        if (drive.DriveType != DriveType.Fixed)
        {
            throw new RuntimeSafetyException("The target volume is not a fixed local drive.");
        }

        if (!string.Equals(drive.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase))
        {
            throw new RuntimeSafetyException("The target volume is not NTFS.");
        }

        if (drive.AvailableFreeSpace < (long)target.MaximumSizeMiB * 1024 * 1024)
        {
            throw new RuntimeSafetyException("The target volume does not have enough free space.");
        }

        try
        {
            var attributes = File.GetAttributes(root);
            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                throw new RuntimeSafetyException("The target volume is read-only.");
            }
        }
        catch (RuntimeSafetyException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new RuntimeSafetyException("The target volume cannot be verified as writable.");
        }
    }
}

public sealed class RuntimeSafetyException(string message) : Exception(message);
