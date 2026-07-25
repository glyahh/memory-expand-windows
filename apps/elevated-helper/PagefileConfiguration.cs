using System.Management;

namespace MemoryExpand.ElevatedHelper;

public sealed record ConfiguredPagefile(
    string Name,
    int InitialSizeMiB,
    int MaximumSizeMiB);

public sealed record PagefileConfigurationSnapshot(
    bool AutomaticManagementEnabled,
    IReadOnlyList<ConfiguredPagefile> Settings);

public interface IPagefileConfigurationManager
{
    PagefileConfigurationSnapshot Capture();

    void Apply(PagefileTarget target, PagefileConfigurationSnapshot snapshot);

    void Restore(PagefileConfigurationSnapshot snapshot);
}

public sealed class PagefileConfigurationException(string message) : Exception(message);

public sealed class WindowsPagefileConfigurationManager : IPagefileConfigurationManager
{
    public PagefileConfigurationSnapshot Capture()
    {
        try
        {
            var automaticManagementEnabled = ReadAutomaticManagementEnabled();
            using var searcher = new ManagementObjectSearcher("SELECT Name, InitialSize, MaximumSize FROM Win32_PageFileSetting");
            using var results = searcher.Get();
            var settings = results.Cast<ManagementObject>()
                .Select(setting => new ConfiguredPagefile(
                    Name: Convert.ToString(setting["Name"]) ?? throw new PagefileConfigurationException("Windows returned an unnamed pagefile setting."),
                    InitialSizeMiB: Convert.ToInt32(setting["InitialSize"] ?? 0),
                    MaximumSizeMiB: Convert.ToInt32(setting["MaximumSize"] ?? 0)))
                .ToArray();
            return new PagefileConfigurationSnapshot(automaticManagementEnabled, settings);
        }
        catch (PagefileConfigurationException)
        {
            throw;
        }
        catch (ManagementException exception)
        {
            throw new PagefileConfigurationException($"Unable to read Windows pagefile settings: {exception.ErrorCode}.");
        }
    }

    public void Apply(PagefileTarget target, PagefileConfigurationSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(snapshot);

        try
        {
            DisableAutomaticManagement();
            CreateOrUpdateTarget(target);
            RemovePreviousSettings(target.PagefilePath);
        }
        catch (PagefileConfigurationException)
        {
            throw;
        }
        catch (ManagementException exception)
        {
            throw new PagefileConfigurationException($"Unable to write Windows pagefile settings: {exception.ErrorCode}.");
        }
    }

    public void Restore(PagefileConfigurationSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        try
        {
            if (snapshot.AutomaticManagementEnabled)
            {
                RemovePreviousSettings(targetPagefilePath: null);
                SetAutomaticManagement(enabled: true);
                return;
            }

            SetAutomaticManagement(enabled: false);
            foreach (var setting in snapshot.Settings)
            {
                CreateOrUpdateTarget(new PagefileTarget(
                    DriveLetter: setting.Name[..1].ToUpperInvariant(),
                    PagefilePath: setting.Name,
                    InitialSizeMiB: setting.InitialSizeMiB,
                    MaximumSizeMiB: setting.MaximumSizeMiB));
            }
            RemovePreviousSettings(snapshot.Settings.Select(setting => setting.Name));
        }
        catch (PagefileConfigurationException)
        {
            throw;
        }
        catch (ManagementException exception)
        {
            throw new PagefileConfigurationException($"Unable to restore Windows pagefile settings: {exception.ErrorCode}.");
        }
    }

    private static bool ReadAutomaticManagementEnabled()
    {
        using var searcher = new ManagementObjectSearcher("SELECT AutomaticManagedPagefile FROM Win32_ComputerSystem");
        using var results = searcher.Get();
        using var computer = results.Cast<ManagementObject>().FirstOrDefault()
            ?? throw new PagefileConfigurationException("Windows did not return the computer pagefile policy.");
        return Convert.ToBoolean(computer["AutomaticManagedPagefile"] ?? false);
    }

    private static void DisableAutomaticManagement()
    {
        SetAutomaticManagement(enabled: false);
    }

    private static void SetAutomaticManagement(bool enabled)
    {
        using var searcher = new ManagementObjectSearcher("SELECT AutomaticManagedPagefile FROM Win32_ComputerSystem");
        using var results = searcher.Get();
        using var computer = results.Cast<ManagementObject>().FirstOrDefault()
            ?? throw new PagefileConfigurationException("Windows did not return the computer pagefile policy.");
        computer["AutomaticManagedPagefile"] = enabled;
        computer.Put();
    }

    private static void CreateOrUpdateTarget(PagefileTarget target)
    {
        using var searcher = new ManagementObjectSearcher("SELECT * FROM Win32_PageFileSetting");
        using var results = searcher.Get();
        var existing = results.Cast<ManagementObject>().FirstOrDefault(setting =>
            string.Equals(Convert.ToString(setting["Name"]), target.PagefilePath, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            using (existing)
            {
                existing["InitialSize"] = target.InitialSizeMiB;
                existing["MaximumSize"] = target.MaximumSizeMiB;
                existing.Put();
            }
            return;
        }

        using var pagefileClass = new ManagementClass("Win32_PageFileSetting");
        using var created = pagefileClass.CreateInstance()
            ?? throw new PagefileConfigurationException("Windows could not create the target pagefile setting.");
        created["Name"] = target.PagefilePath;
        created["InitialSize"] = target.InitialSizeMiB;
        created["MaximumSize"] = target.MaximumSizeMiB;
        created.Put();
    }

    private static void RemovePreviousSettings(string? targetPagefilePath)
    {
        RemovePreviousSettings(targetPagefilePath is null ? Enumerable.Empty<string>() : [targetPagefilePath]);
    }

    private static void RemovePreviousSettings(IEnumerable<string> retainedPaths)
    {
        var retained = retainedPaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        using var searcher = new ManagementObjectSearcher("SELECT * FROM Win32_PageFileSetting");
        using var results = searcher.Get();
        foreach (var setting in results.Cast<ManagementObject>())
        {
            using (setting)
            {
                if (!retained.Contains(Convert.ToString(setting["Name"]) ?? string.Empty))
                {
                    setting.Delete();
                }
            }
        }
    }
}
